using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>Lote «1, 2 y 5»: congelamiento legal, metadatos propios por tipo documental y firma de externos.</summary>
public sealed class PruebasLoteTrece
{
    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    // ── 1. Congelamiento legal ──

    [Fact]
    public async Task Los_criterios_se_combinan_y_sin_criterios_no_alcanza_nada()
    {
        var db = Db();
        var unidad = Guid.NewGuid();
        var hoy = DateTimeOffset.UtcNow;
        db.Expedientes.AddRange(
            new Expediente { Codigo = "E1", Titulo = "Contrato A", NivelAcceso = "INT", Serie = "CON", UnidadId = unidad, CreadoEn = hoy },
            new Expediente { Codigo = "E2", Titulo = "Contrato B", NivelAcceso = "INT", Serie = "CON", UnidadId = Guid.NewGuid(), CreadoEn = hoy },
            new Expediente { Codigo = "E3", Titulo = "Acta", NivelAcceso = "INT", Serie = "ACT", UnidadId = unidad, CreadoEn = hoy },
            new Expediente { Codigo = "E4", Titulo = "Eliminado", NivelAcceso = "INT", Serie = "CON", UnidadId = unidad, CreadoEn = hoy, Fase = FaseArchivo.Eliminado });
        db.Documentos.AddRange(
            new Documento { Codigo = "D1", Titulo = "Suelto", TipoDocumental = "OFI", NivelAcceso = "INT", Serie = "CON", UnidadId = unidad, CreadoEn = hoy },
            new Documento { Codigo = "D2", Titulo = "Viejo", TipoDocumental = "OFI", NivelAcceso = "INT", Serie = "CON", UnidadId = unidad, CreadoEn = hoy.AddYears(-3) });
        await db.SaveChangesAsync();

        var (exps, docs) = await CongelamientosApi.CoincidenAsync(db, new(["CON"], unidad, null, null), default);
        Assert.Single(exps);
        Assert.Equal(2, docs.Count);

        var desde = DateOnly.FromDateTime(hoy.AddDays(-1).UtcDateTime);
        (_, docs) = await CongelamientosApi.CoincidenAsync(db, new(["CON"], unidad, desde, null), default);
        Assert.Single(docs);

        (exps, docs) = await CongelamientosApi.CoincidenAsync(db, new([], null, null, null), default);
        Assert.Empty(exps);
        Assert.Empty(docs);
    }

    [Fact]
    public async Task Aplicar_retiene_respeta_bloqueos_propios_y_levantar_solo_libera_lo_suyo()
    {
        var db = Db();
        var resp = Guid.NewGuid();
        var e1 = new Expediente { Codigo = "E1", Titulo = "Contrato", NivelAcceso = "INT", Serie = "CON", ResponsableId = resp };
        var e2 = new Expediente { Codigo = "E2", Titulo = "Contrato 2", NivelAcceso = "INT", Serie = "CON", BloqueoLegal = true, MotivoBloqueo = "Orden judicial 123" };
        db.Expedientes.AddRange(e1, e2);
        var a = new CongelamientoLegal { Codigo = "CL-2026-001", Nombre = "Litigio X", Motivo = "Demanda del proveedor X", Series = "CON" };
        var b = new CongelamientoLegal { Codigo = "CL-2026-002", Nombre = "Auditoría", Motivo = "Auditoría externa 2026", Series = "CON" };
        db.Congelamientos.AddRange(a, b);
        await db.SaveChangesAsync();

        var (nuevos, avisar) = await CongelamientosApi.AplicarAsync(db, a, DateTimeOffset.UtcNow, default);
        Assert.Equal(2, nuevos);
        Assert.Contains(resp, avisar);
        Assert.True(e1.BloqueoLegal);
        Assert.StartsWith("CL-2026-001 ·", e1.MotivoBloqueo);
        Assert.Equal("Orden judicial 123", e2.MotivoBloqueo);   // el bloqueo propio conserva su motivo

        // Volver a aplicar no duplica.
        Assert.Equal(0, (await CongelamientosApi.AplicarAsync(db, a, DateTimeOffset.UtcNow, default)).Nuevos);
        await CongelamientosApi.AplicarAsync(db, b, DateTimeOffset.UtcNow, default);
        Assert.Equal("CL-2026-001", await CongelamientosApi.RetenidoPorAsync(db, CongelamientosApi.Expediente, e1.Id, default));

        // Levantar A: E1 sigue retenido por B (pasa a su motivo); el bloqueo propio de E2 no se toca.
        a.Activo = false;
        await db.SaveChangesAsync();
        await CongelamientosApi.LiberarAsync(db, a, await db.ElementosCongelados.Where(x => x.CongelamientoId == a.Id).ToListAsync(), default);
        await db.SaveChangesAsync();
        Assert.True(e1.BloqueoLegal);
        Assert.StartsWith("CL-2026-002 ·", e1.MotivoBloqueo);
        Assert.Equal("Orden judicial 123", e2.MotivoBloqueo);

        // Levantar B: E1 queda libre; E2 conserva su bloqueo propio.
        b.Activo = false;
        await db.SaveChangesAsync();
        await CongelamientosApi.LiberarAsync(db, b, await db.ElementosCongelados.Where(x => x.CongelamientoId == b.Id).ToListAsync(), default);
        await db.SaveChangesAsync();
        Assert.False(e1.BloqueoLegal);
        Assert.Null(e1.MotivoBloqueo);
        Assert.True(e2.BloqueoLegal);
        Assert.Null(await CongelamientosApi.RetenidoPorAsync(db, CongelamientosApi.Expediente, e1.Id, default));
    }

    [Fact]
    public async Task Un_documento_esta_retenido_si_lo_esta_su_expediente()
    {
        var db = Db();
        var e = new Expediente { Codigo = "E1", Titulo = "Contrato", NivelAcceso = "INT", BloqueoLegal = true, MotivoBloqueo = "CL-2026-001 · X" };
        db.Expedientes.Add(e);
        await db.SaveChangesAsync();
        var d = new Documento { Codigo = "D1", Titulo = "Oferta", TipoDocumental = "OFE", NivelAcceso = "INT", ExpedienteId = e.Id };
        Assert.True(await CongelamientosApi.DocumentoRetenidoAsync(db, d, default));
        Assert.False(await CongelamientosApi.DocumentoRetenidoAsync(db, new Documento { Codigo = "D2", Titulo = "x", TipoDocumental = "OFI", NivelAcceso = "INT" }, default));
    }

    // ── 2. Metadatos propios ──

    [Theory]
    [InlineData("Número de factura", "numero_de_factura")]
    [InlineData("  Monto (₡)  ", "monto")]
    [InlineData("2do pago", "campo_2do_pago")]
    public void La_clave_sale_de_la_etiqueta(string etiqueta, string clave) => Assert.Equal(clave, MetadatosApi.ClaveDe(etiqueta));

    private static List<CampoTipoDocumental> Campos() =>
    [
        new() { TipoDocumental = "FAC", Clave = "numero", Etiqueta = "Número", Tipo = TipoCampoDocumental.Texto, Obligatorio = true },
        new() { TipoDocumental = "FAC", Clave = "monto", Etiqueta = "Monto", Tipo = TipoCampoDocumental.Numero },
        new() { TipoDocumental = "FAC", Clave = "vence", Etiqueta = "Vence", Tipo = TipoCampoDocumental.Fecha },
        new() { TipoDocumental = "FAC", Clave = "moneda", Etiqueta = "Moneda", Tipo = TipoCampoDocumental.Lista, Opciones = "Colones\nDólares" },
        new() { TipoDocumental = "FAC", Clave = "pagada", Etiqueta = "Pagada", Tipo = TipoCampoDocumental.SiNo },
        new() { TipoDocumental = "FAC", Clave = "viejo", Etiqueta = "Viejo", Tipo = TipoCampoDocumental.Texto, Obligatorio = true, Activo = false },
    ];

    [Fact]
    public void Normaliza_numeros_fechas_listas_y_si_no()
    {
        var (valores, errores) = MetadatosApi.Normalizar(Campos(), new Dictionary<string, string?>
        {
            ["numero"] = " F-001 ", ["monto"] = "₡1.234.567,50", ["vence"] = "31/12/2026", ["moneda"] = "colones", ["pagada"] = "Sí", ["otra"] = "se ignora",
        }, estricto: true);
        Assert.Empty(errores);
        var v = valores.ToDictionary(x => x.Clave);
        Assert.Equal("F-001", v["numero"].Valor);
        Assert.Equal(1234567.50m, v["monto"].Numero);
        Assert.Equal(new DateOnly(2026, 12, 31), v["vence"].Fecha);
        Assert.Equal("2026-12-31", v["vence"].Valor);
        Assert.Equal("Colones", v["moneda"].Valor);
        Assert.Equal("si", v["pagada"].Valor);
        Assert.False(v.ContainsKey("otra"));
        Assert.Equal(1234.56m, MetadatosApi.Normalizar(Campos(), new Dictionary<string, string?> { ["monto"] = "1,234.56" }, false).Valores.Single().Numero);
    }

    [Fact]
    public void Señala_errores_por_campo_y_el_obligatorio_solo_en_modo_estricto()
    {
        var (_, errores) = MetadatosApi.Normalizar(Campos(), new Dictionary<string, string?>
        {
            ["monto"] = "mil", ["vence"] = "2026-13-40", ["moneda"] = "Euros", ["pagada"] = "tal vez",
        }, estricto: true);
        Assert.Equal(["metadatos.moneda", "metadatos.monto", "metadatos.numero", "metadatos.pagada", "metadatos.vence"], errores.Keys.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("metadatos.viejo", errores.Keys);   // inactivo: no se exige
        Assert.Empty(MetadatosApi.Normalizar(Campos(), new Dictionary<string, string?>(), estricto: false).Errores);
    }

    // ── 5. Firma de externos ──

    [Fact]
    public void El_correo_se_enmascara_y_el_codigo_se_guarda_como_huella()
    {
        Assert.Equal("m••••••@correo.cr", FirmaExternaApi.Enmascarar("mariaperez@correo.cr"));
        Assert.Equal("a@b.cr", FirmaExternaApi.Enmascarar("a@b.cr"));
        var id = Guid.NewGuid();
        var h = FirmaExternaApi.HuellaCodigo(id, "123456");
        Assert.Equal(64, h.Length);
        Assert.Equal(h, FirmaExternaApi.HuellaCodigo(id, " 123456 "));
        Assert.NotEqual(h, FirmaExternaApi.HuellaCodigo(Guid.NewGuid(), "123456"));   // ligado a la invitación
        Assert.DoesNotContain("123456", h);
    }

    [Fact]
    public async Task La_solicitud_de_rubrica_de_un_externo_no_cuenta_como_firma_previa_de_quien_invito()
    {
        var db = Db();
        var invitador = Guid.NewGuid();
        var doc = Guid.NewGuid();
        db.FirmasRubrica.Add(new SolicitudFirmaRubrica { DocumentoId = doc, VersionNumero = 1, UsuarioId = invitador, Identificacion = "109990999", Calidad = "Firma",
            ReferenciaExterna = "sgdi-x", HuellaOriginal = "h", Estado = EstadoFirmaRubrica.Completada, Externa = true });
        await db.SaveChangesAsync();
        Assert.False(await FirmasPrevias.YaFirmoAsync(db, doc, invitador, null, default));
    }
}
