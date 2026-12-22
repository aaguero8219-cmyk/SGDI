using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>
/// Borrado con papeleras: solo se borra lo que no tiene valor de registro, y lo borrado desaparece de todas las consultas
/// (filtro global) salvo de las papeleras.
/// </summary>
public sealed class PruebasBorradoDocumentos
{
    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Documento Doc(SgdiDbContext db, string tipo = "OFI")
    {
        var d = new Documento { Codigo = $"DOC-{Guid.NewGuid():N}"[..20], Titulo = "Borrador de oficio", TipoDocumental = tipo };
        db.Documentos.Add(d);
        return d;
    }

    [Fact]
    public async Task Un_documento_sin_valor_de_registro_se_puede_borrar()
    {
        using var db = Db();
        var d = Doc(db);
        await db.SaveChangesAsync();
        Assert.Null(await ReglasBorrado.MotivoNoBorrableAsync(db, d, default));
    }

    [Fact]
    public async Task Lo_firmado_numerado_retenido_transferido_o_del_libro_de_actas_no_se_borra()
    {
        using var db = Db();
        var numerado = Doc(db); numerado.NumeroOficial = "OF-001-2026";
        var retenido = Doc(db); retenido.BloqueoLegal = true;
        var transferido = Doc(db); transferido.Fase = FaseArchivo.Central;
        var acta = Doc(db, "ACT");
        var anulado = Doc(db); anulado.Estado = EstadoDocumento.Anulado;
        var firmado = Doc(db);
        db.FirmasCertificadas.Add(new FirmaCertificada
        {
            DocumentoId = firmado.Id, VersionFirmada = 1, VersionResultado = 2, FirmanteId = Guid.NewGuid(), Calidad = "Firma", NombreCertificado = "Ana",
            Identificacion = "1", SerieCertificado = "1", EmisorCertificado = "CA", Nivel = "PAdES-BASELINE-LTA", Indicacion = "TOTAL_PASSED",
        });
        var cerrado = new Expediente { Codigo = "EXP-1", Titulo = "Cerrado", Estado = EstadoExpediente.Cerrado };
        db.Expedientes.Add(cerrado);
        var enCerrado = Doc(db); enCerrado.ExpedienteId = cerrado.Id;
        var original = Doc(db);
        var respuesta = Doc(db); respuesta.RespondeAId = original.Id;
        await db.SaveChangesAsync();
        foreach (var (doc, texto) in new[]
                 {
                     (numerado, "número oficial"), (retenido, "bloqueo"), (transferido, "transfirió"), (acta, "libro de actas"), (anulado, "anulado"),
                     (firmado, "firmas"), (enCerrado, "expediente cerrado"), (original, "respuestas"),
                 })
            Assert.Contains(texto, await ReglasBorrado.MotivoNoBorrableAsync(db, doc, default));
    }

    [Fact]
    public async Task Lo_borrado_desaparece_de_las_consultas_y_solo_lo_ven_las_papeleras()
    {
        using var db = Db();
        var visible = Doc(db);
        var borrado = Doc(db);
        borrado.EnPapelera = UbicacionPapelera.Papelera;
        borrado.BorradoEn = DateTimeOffset.UtcNow;
        db.Versiones.Add(new VersionDocumento
        {
            DocumentoId = borrado.Id, Numero = 1, NombreArchivo = "a.pdf", TipoContenido = "application/pdf", HuellaSha256 = new string('a', 64), Proveedor = "Local",
            Ubicacion = "x", DekEnvuelta = "x", KekId = "x",
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Equal([visible.Id], await db.Documentos.Select(d => d.Id).ToListAsync());
        Assert.Null(await db.Documentos.FirstOrDefaultAsync(d => d.Id == borrado.Id));
        Assert.Empty(await db.Versiones.Include(v => v.Documento).Where(v => v.DocumentoId == borrado.Id).ToListAsync());
        Assert.Equal(UbicacionPapelera.Papelera, (await db.Documentos.IgnoreQueryFilters().SingleAsync(d => d.Id == borrado.Id)).EnPapelera);
    }

    [Fact]
    public void Borran_los_perfiles_de_gestion_y_solo_la_administracion_maneja_la_segunda_papelera()
    {
        string[] borran = [RolesSistema.GestorDocumental, RolesSistema.Jefatura, RolesSistema.AdministrativoUnidad, RolesSistema.Colaborador];
        foreach (var r in borran) Assert.Contains(Permisos.DocumentosBorrar, RolesSistema.PermisosDe(RolesSistema.Buscar(r)!));
        Assert.DoesNotContain(Permisos.DocumentosBorrar, RolesSistema.PermisosDe(RolesSistema.Buscar(RolesSistema.Consulta)!));
        var conSegunda = RolesSistema.Catalogo.Where(d => d.Permisos is not ["*"] && d.Permisos.Contains(Permisos.PapeleraAdministrar)).Select(d => d.Codigo).ToList();
        Assert.Equal([RolesSistema.Administrador], conSegunda);
        Assert.Contains(Permisos.Todos, p => p.Codigo == Permisos.DocumentosBorrar);
        Assert.Contains(Permisos.Todos, p => p.Codigo == Permisos.PapeleraAdministrar);
    }
}
