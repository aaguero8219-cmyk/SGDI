using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Pruebas;

/// <summary>Lote «todo menos automatización»: sobres de firma, paquete legal, sala de datos, cámara y tablero de cumplimiento.</summary>
public sealed class PruebasLoteCatorce
{
    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    // ── Paquete del congelamiento ──

    [Theory]
    [InlineData("simple", "simple")]
    [InlineData("con,coma", "\"con,coma\"")]
    [InlineData("comillas \"x\"", "\"comillas \"\"x\"\"\"")]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("-2+3", "\"'-2+3\"")]
    public void El_csv_escapa_y_neutraliza_formulas(string celda, string esperado) => Assert.Equal(esperado, PaqueteLegalApi.Csv([celda]));

    [Fact]
    public void El_csv_deja_vacias_las_celdas_nulas() => Assert.Equal("a,,b", PaqueteLegalApi.Csv(["a", null, "b"]));

    [Theory]
    [InlineData("../../etc/passwd", ".._.._etc_passwd")]
    [InlineData("C:\\x\\y.pdf", "C__x_y.pdf")]
    [InlineData("   ", "archivo")]
    public void Los_nombres_del_zip_no_salen_de_su_carpeta(string nombre, string esperado) => Assert.Equal(esperado, PaqueteLegalApi.Seguro(nombre));

    [Fact]
    public async Task La_constancia_de_custodia_se_genera_con_las_huellas()
    {
        var c = new CongelamientoLegal { Codigo = "CL-2026-001", Nombre = "Litigio X", Motivo = "Demanda del proveedor X", Referencia = "26-000123-1027-CA" };
        var archivos = new List<PaqueteLegalApi.ArchivoPaquete> { new("documentos/E1/D1_v1_a.pdf", new string('B', 64), 2048, "DOC-1", 1, "EXP-1") };
        var pdf = await PaqueteLegalApi.CustodiaAsync(new ParametrosFijos(), c, "Ricardo Alfaro", DateTimeOffset.UtcNow, 1, 1, archivos, 0, 12, new string('C', 64), "ECDSA-P256-SHA256", "k1", default);
        using var p = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var texto = string.Concat(p.GetPages().Select(x => x.Text));
        Assert.Contains("CL-2026-001", texto);
        Assert.Contains(new string('B', 64), texto);
        Assert.Contains(new string('C', 64), texto);
    }

    // ── Captura con cámara ──

    [Fact]
    public void Reconoce_jpeg_y_png_y_rechaza_lo_demas()
    {
        Assert.True(CapturaCamaraApi.EsJpeg([0xFF, 0xD8, 0xFF, 0xE0, 0x00]));
        Assert.True(CapturaCamaraApi.EsPng([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]));
        Assert.False(CapturaCamaraApi.EsJpeg("%PDF-1.7"u8.ToArray()));
        Assert.False(CapturaCamaraApi.EsPng([0x3C, 0x73, 0x76, 0x67]));
    }

    [Fact]
    public void Arma_un_pdf_con_una_pagina_por_foto()
    {
        // PNG de 1×1 píxel blanco.
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4//8/AAX+Av4N70a4AAAAAElFTkSuQmCC");
        var pdf = CapturaCamaraApi.ArmarPdf([png, png, png], "Prueba");
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(3, doc.NumberOfPages);
    }

    // ── Tablero de cumplimiento ──

    [Fact]
    public async Task El_tablero_cuenta_prestamos_vencidos_firmas_salas_y_datos_faltantes()
    {
        var db = Db();
        var ahora = DateTimeOffset.UtcNow;
        var exp = new Expediente { Codigo = "E1", Titulo = "Contratos", NivelAcceso = "INT", Serie = "CON" };
        db.Expedientes.Add(exp);
        db.Prestamos.AddRange(
            new Prestamo { Codigo = "P1", ExpedienteId = exp.Id, Motivo = "Revisión", Estado = EstadoPrestamo.Entregado, VenceEn = ahora.AddDays(-2) },
            new Prestamo { Codigo = "P2", ExpedienteId = exp.Id, Motivo = "Revisión", Estado = EstadoPrestamo.Entregado, VenceEn = ahora.AddDays(1) },
            new Prestamo { Codigo = "P3", ExpedienteId = exp.Id, Motivo = "Revisión", Estado = EstadoPrestamo.Devuelto, VenceEn = ahora.AddDays(-9) });
        var factura = new Documento { Codigo = "D1", Titulo = "Factura", TipoDocumental = "FAC", NivelAcceso = "INT", Serie = "CON" };
        var completa = new Documento { Codigo = "D2", Titulo = "Factura 2", TipoDocumental = "FAC", NivelAcceso = "INT", Serie = "CON", ExpedienteId = exp.Id };
        db.Documentos.AddRange(factura, completa, new Documento { Codigo = "D3", Titulo = "Suelto", TipoDocumental = "OFI", NivelAcceso = "INT" });
        db.CamposTipoDocumental.Add(new CampoTipoDocumental { TipoDocumental = "FAC", Clave = "numero", Etiqueta = "Número", Obligatorio = true });
        db.ValoresMetadato.Add(new ValorMetadato { DocumentoId = completa.Id, Clave = "numero", Valor = "123" });
        db.InvitacionesFirma.Add(new InvitacionFirma { DocumentoId = factura.Id, Nombre = "Ext", Correo = "x@y.com", Metodo = "codigo", TokenHuella = "a", HuellaDocumento = "h", VenceEn = ahora.AddDays(1) });
        db.SobresFirma.Add(new SobreFirma { DocumentoId = factura.Id, Titulo = "Sobre", HuellaDocumento = "h", VenceEn = ahora.AddDays(10) });
        db.SalasDatos.AddRange(
            new SalaDatos { EntidadTipo = "Expediente", EntidadId = exp.Id, Nombre = "Abogada", Correo = "a@b.com", TokenHuella = "t1", VenceEn = ahora.AddDays(5) },
            new SalaDatos { EntidadTipo = "Expediente", EntidadId = exp.Id, Nombre = "Vencida", Correo = "c@b.com", TokenHuella = "t2", VenceEn = ahora.AddDays(-1) },
            new SalaDatos { EntidadTipo = "Expediente", EntidadId = exp.Id, Nombre = "Revocada", Correo = "d@b.com", TokenHuella = "t3", VenceEn = ahora.AddDays(5), Activa = false });
        await db.SaveChangesAsync();

        var t = await CumplimientoApi.CalcularAsync(db, ahora, default);
        int V(string clave) => t.Grupos.SelectMany(g => g.Indicadores).Single(i => i.Clave == clave).Valor;
        Assert.Equal(1, V("prestamos_vencidos"));
        Assert.Equal(1, V("prestamos_por_vencer"));
        Assert.Equal(1, V("firmas_externas"));
        Assert.Equal(1, V("sobres"));
        Assert.Equal(1, V("salas"));
        Assert.Equal(1, V("faltan_datos"));
        Assert.Equal(2, V("sin_expediente"));
        Assert.Equal("alerta", t.Grupos.SelectMany(g => g.Indicadores).Single(i => i.Clave == "prestamos_vencidos").Nivel);
        Assert.True(t.Alertas >= 3);
    }

    // ── Sobres de firma ──

    [Fact]
    public void Las_invitaciones_sueltas_siguen_enviadas_por_defecto()
    {
        var i = new InvitacionFirma { Nombre = "X", Correo = "x@y.com", Metodo = "codigo", TokenHuella = "a", HuellaDocumento = "h" };
        Assert.True(i.Enviada);
        Assert.Null(i.SobreId);
        Assert.Equal(EstadoSobreFirma.EnCurso, new SobreFirma { Titulo = "S", HuellaDocumento = "h" }.Estado);
    }

    [Fact]
    public async Task La_constancia_del_sobre_es_un_pdf_con_todos_los_firmantes()
    {
        var s = new SobreFirma { Titulo = "Contrato", HuellaDocumento = new string('A', 64), VersionNumero = 1, EnOrden = true, CreadoEn = DateTimeOffset.UtcNow };
        var doc = new Documento { Codigo = "DOC-1", Titulo = "Contrato", TipoDocumental = "CON", NivelAcceso = "INT" };
        var firmantes = new[]
        {
            new InvitacionFirma { Nombre = "Ana", NombreFirma = "Ana Pérez", Correo = "ana@x.com", Metodo = "codigo", TokenHuella = "a", HuellaDocumento = "h",
                Estado = EstadoInvitacionFirma.Firmada, ResueltaEn = DateTimeOffset.UtcNow, Ip = "10.0.0.1" },
            new InvitacionFirma { Nombre = "Luis", Correo = "luis@x.com", Metodo = "codigo", TokenHuella = "b", HuellaDocumento = "h", UsuarioId = Guid.NewGuid(),
                Estado = EstadoInvitacionFirma.Firmada, ResueltaEn = DateTimeOffset.UtcNow },
        };
        var pdf = await SobresFirmaApi.ConstanciaAsync(new ParametrosFijos(), s, doc, firmantes, default);
        using var p = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var texto = string.Concat(p.GetPages().Select(x => x.Text));
        Assert.Contains("Ana Pérez", texto);
        Assert.Contains("luis@x.com", texto);
        Assert.Contains(s.HuellaDocumento, texto);
    }

    private sealed class ParametrosFijos : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }
}
