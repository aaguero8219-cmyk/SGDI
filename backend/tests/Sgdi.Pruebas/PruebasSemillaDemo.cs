using Sgdi.Dominio.Seguridad;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

public sealed class PruebasSemillaDemo : IDisposable
{
    private readonly string _ruta = Path.Combine(Path.GetTempPath(), $"sgdi-demo-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_ruta, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private ServiceProvider Servicios()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Datos:Proveedor"] = "Memoria",
            ["Datos:NombreMemoria"] = Guid.NewGuid().ToString(),
            ["Almacenamiento:SistemaArchivos:Ruta"] = _ruta,
            ["Almacenamiento:Claves:Activa"] = "demo",
            ["Almacenamiento:Claves:Lista:demo"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Firma:Claves:Activa"] = "f1",
            ["Firma:Claves:Lista:f1"] = SelloEcdsaConfigurado.NuevaClave(),
            ["Demo:Activo"] = "true",
        }).Build();
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddSingleton<IConfiguration>(config);
        s.AgregarInfraestructura(config);
        s.AddSingleton<IContextoUsuario>(ContextoSistema.Instancia);
        return s.BuildServiceProvider();
    }

    private static async Task<Dictionary<string, int>> ContarAsync(SgdiDbContext db) => new()
    {
        ["usuarios"] = await db.Usuarios.CountAsync(),
        ["expedientes"] = await db.Expedientes.CountAsync(),
        ["documentos"] = await db.Documentos.CountAsync(),
        ["versiones"] = await db.Versiones.CountAsync(),
        ["prestamos"] = await db.Prestamos.CountAsync(),
        ["distribuciones"] = await db.Distribuciones.CountAsync(),
        ["actas"] = await db.Actas.CountAsync(),
        ["sesiones"] = await db.SesionesComite.CountAsync(),
        ["propuestas"] = await db.PropuestasPlazos.CountAsync(),
        ["solicitudes"] = await db.Solicitudes.CountAsync(),
        ["borradores"] = await db.Borradores.CountAsync(),
        ["lotes"] = await db.Lotes.CountAsync(),
        ["notificaciones"] = await db.Notificaciones.CountAsync(),
    };

    [Fact]
    public async Task Carga_datos_en_todos_los_modulos_y_es_idempotente()
    {
        await using var sp = Servicios();
        Dictionary<string, int> antes;
        await using (var alcance = sp.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            await db.Database.EnsureCreatedAsync();
            await alcance.ServiceProvider.GetRequiredService<Semilla>().EjecutarAsync();
            await alcance.ServiceProvider.GetRequiredService<SemillaDemo>().EjecutarAsync();
            antes = await ContarAsync(db);
        }

        await using (var alcance = sp.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            // Cuentas: una por rol del sistema, con la contraseña común y sin cambio obligatorio ni MFA.
            var contrasenas = alcance.ServiceProvider.GetRequiredService<ServicioContrasenas>();
            var cuentas = SemillaDemo.Cuentas.Select(c => c.Usuario).ToList();
            var demo = await db.Usuarios.Include(u => u.Roles).ThenInclude(r => r.Rol).Where(u => cuentas.Contains(u.NombreUsuario)).ToListAsync();
            Assert.Equal(SemillaDemo.Cuentas.Count, demo.Count);
            Assert.All(demo, u =>
            {
                Assert.False(u.DebeCambiarContrasena);
                Assert.False(u.MfaActivo);
                Assert.NotNull(u.UnidadId);
                Assert.True(contrasenas.Verificar(u, SemillaDemo.ContrasenaPorDefecto, out _));
            });
            Assert.Equal(await db.Roles.CountAsync(r => r.DelSistema && r.Codigo != RolesSistema.AccesoEmergencia), demo.SelectMany(u => u.Roles).Select(r => r.Rol!.Codigo).Distinct().Count());
            Assert.True((await db.Usuarios.SingleAsync(u => u.NombreUsuario == "admin")).DebeCambiarContrasena);

            // Portal ciudadano: cada persona entra con la contraseña común y ve trámites en su situación.
            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<CuentaCiudadana>();
            foreach (var d in SemillaDemo.Ciudadanos)
            {
                var c = await db.CuentasCiudadanas.SingleAsync(x => x.Correo == d.Correo);
                Assert.True(c.Activa && c.CorreoVerificadoEn is not null);
                Assert.NotEqual(Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(c, c.HashContrasena, SemillaDemo.ContrasenaPorDefecto));
                Assert.True(await db.Solicitudes.AnyAsync(s => s.CuentaCiudadanaId == c.Id), $"{d.Nombre} no tiene trámites.");
                Assert.Equal(d.Firma, c.CedulaFirma is not null);
            }
            Assert.True(await db.Solicitudes.AnyAsync(s => s.CuentaCiudadanaId != null && s.Estado == EstadoSolicitud.Prevenida && s.SubsanarAntes != null));
            Assert.True(await db.Solicitudes.AnyAsync(s => s.CuentaCiudadanaId != null && s.Estado == EstadoSolicitud.Atendida && s.Documentos.Any()));
            var paula = SemillaDemo.Ciudadanos.Single(c => c.Correo.StartsWith("paula.", StringComparison.Ordinal)).Correo;
            Assert.True(await db.NotificacionesFormales.AnyAsync(n => n.Correo == paula && n.Error == null));

            // Expedientes en todas las fases y documentos con contenido cifrado y versiones.
            Assert.InRange(antes["expedientes"], 30, 60);
            foreach (var fase in Enum.GetValues<FaseArchivo>()) Assert.True(await db.Expedientes.AnyAsync(e => e.Fase == fase), $"Sin expedientes en {fase}.");
            Assert.True(await db.Expedientes.AnyAsync(e => e.Estado == EstadoExpediente.Abierto) && await db.Expedientes.AnyAsync(e => e.Estado == EstadoExpediente.Cerrado));
            Assert.True(await db.Expedientes.AnyAsync(e => e.BloqueoLegal));
            Assert.True(await db.Documentos.AnyAsync(d => d.Estado == EstadoDocumento.Anulado));
            Assert.True(await db.Documentos.AnyAsync(d => d.ExpedienteId == null));
            Assert.True(await db.Documentos.AnyAsync(d => d.TipoDocumental == "VPU" && d.DocumentoOrigenId != null));
            Assert.True(await db.Versiones.GroupBy(v => v.DocumentoId).AnyAsync(g => g.Count() >= 3));
            Assert.True(await db.Versiones.AnyAsync(v => v.DestruidaEn != null));
            Assert.False(await db.Documentos.AnyAsync(d => d.Codigo == ""));
            // Descripción archivística y portal: el fondo y los expedientes históricos públicos, publicados.
            Assert.True(await db.Descripciones.AnyAsync(d => d.Nivel == Sgdi.Dominio.Archivo.NivelDescripcion.Fondo && d.Publicada));
            Assert.True(await db.Descripciones.AnyAsync(d => d.Nivel == Sgdi.Dominio.Archivo.NivelDescripcion.Expediente && d.Publicada));
            Assert.True(await db.Autoridades.CountAsync(a => a.Publicada) >= 2);
            // Flujo de trabajo de ejemplo con una tarea pendiente de la jefatura.
            Assert.True(await db.FlujosTareas.AnyAsync(x => x.Estado == EstadoTarea.Pendiente && x.RolId != null));
            // Sistema conectado de ejemplo con archivado automático.
            var portal = await db.ClientesApi.SingleAsync(c => c.Nombre == "Portal de trámites en línea");
            Assert.True(await db.PerfilesArchivado.AnyAsync(p => p.ClienteApiId == portal.Id && p.Activo));
            Assert.True(await db.Expedientes.CountAsync(e => e.SistemaOrigenId == portal.Id && e.ClaveExterna != null) >= 4);
            Assert.True(await db.Documentos.AnyAsync(d => d.SistemaOrigenId == portal.Id && d.Metadatos.Any(m => m.Clave == "numero_tramite")));
            foreach (var estado in Enum.GetValues<Sgdi.Dominio.Integraciones.EstadoRecepcion>())
                Assert.True(await db.Recepciones.AnyAsync(r => r.ClienteApiId == portal.Id && r.Estado == estado), $"Sin recepciones {estado}.");
            Assert.False(await db.Recepciones.AnyAsync(r => r.DocumentoId != null && (r.CodigoDocumento == null || r.CodigoDocumento == "")));
            Assert.Empty(await db.Documentos.Where(d => d.ExpedienteId != null && d.Folio == null).ToListAsync());

            // Datos obligatorios: la correspondencia de la historia (con De y Para) queda señalada como tal.
            var documentos = await db.Documentos.ToListAsync();
            Assert.Contains(documentos, d => d.EsCorrespondencia == true);
            Assert.All(documentos, d => Assert.Equal(!string.IsNullOrWhiteSpace(d.Remitente) && !string.IsNullOrWhiteSpace(d.Destinatario), d.EsCorrespondencia));
            Assert.All(documentos, d => Assert.True(d.DatosCompletos, $"{d.Codigo} incompleto: {string.Join(", ", ReglasDocumento.Faltantes(d))}"));

            // El contenido se guardó cifrado y se descifra con su huella.
            var almacenamiento = alcance.ServiceProvider.GetRequiredService<ServicioAlmacenamiento>();
            var version = await db.Versiones.FirstAsync(v => v.DestruidaEn == null && v.TipoContenido == "application/pdf");
            using var salida = new MemoryStream();
            Assert.Equal(version.HuellaSha256, await almacenamiento.LeerAsync(version, salida, default));
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(salida.ToArray(), 0, 4));

            // Archivo, comité, tablas de plazos, transferencias y transparencia.
            foreach (var estado in Enum.GetValues<EstadoActa>()) Assert.True(await db.Actas.AnyAsync(a => a.Estado == estado), $"Sin actas {estado}.");
            Assert.True(await db.Actas.AnyAsync(a => a.Tipo == TipoActa.Eliminacion && a.AvalNumero != null && a.Estado == EstadoActa.Ejecutada));
            Assert.True(await db.SesionesComite.AnyAsync(s => s.Estado == EstadoSesion.Cerrada) && await db.SesionesComite.AnyAsync(s => s.Estado == EstadoSesion.Convocada));
            Assert.True(await db.VotosComite.AnyAsync());
            Assert.True(await db.PropuestasPlazos.AnyAsync(p => p.Estado == EstadoPropuesta.Aprobada) && await db.PropuestasPlazos.AnyAsync(p => p.Estado == EstadoPropuesta.EnRevision));
            Assert.True(await db.VersionesRetencion.CountAsync() >= 2);
            Assert.True(await db.CronogramasTransferencia.AnyAsync(c => c.ActaId != null) && await db.CronogramasTransferencia.AnyAsync(c => c.ActaId == null));
            Assert.True(await db.Clasificacion.AnyAsync(n => n.DeclaratoriaValor) && await db.Clasificacion.AnyAsync(n => n.DatosPersonales == DatosPersonales.Sensibles));
            Assert.True(await db.Ubicaciones.AnyAsync(u => u.Tipo == TipoUbicacion.Caja) && await db.Movimientos.AnyAsync(m => m.ActaId != null));
            Assert.True(await db.Lotes.CountAsync() >= 3 && await db.ItemsLote.AnyAsync(i => i.Estado == EstadoItemLote.Registrado));
            Assert.True(await db.Feriados.CountAsync() >= 10);
            foreach (var estado in new[] { EstadoSolicitud.Recibida, EstadoSolicitud.EnTramite, EstadoSolicitud.Atendida })
                Assert.True(await db.Solicitudes.AnyAsync(s => s.Estado == estado), $"Sin solicitudes {estado}.");
            Assert.True(await db.Solicitudes.AnyAsync(s => s.ProrrogaDias > 0) && await db.SolicitudesDocumentos.AnyAsync());

            // Recepción, préstamos y producción documental en varios estados; firmas y avisos.
            foreach (var estado in Enum.GetValues<EstadoDistribucion>()) Assert.True(await db.Distribuciones.AnyAsync(d => d.Estado == estado), $"Sin distribuciones {estado}.");
            foreach (var estado in Enum.GetValues<EstadoPrestamo>()) Assert.True(await db.Prestamos.AnyAsync(p => p.Estado == estado), $"Sin préstamos {estado}.");
            Assert.True(await db.Prestamos.AnyAsync(p => p.Tipo == TipoPrestamo.Fisico) && await db.Prestamos.AnyAsync(p => p.Tipo == TipoPrestamo.Digital));
            foreach (var estado in Enum.GetValues<EstadoBorrador>()) Assert.True(await db.Borradores.AnyAsync(b => b.Estado == estado), $"Sin borradores {estado}.");
            var firmas = alcance.ServiceProvider.GetRequiredService<ServicioFirma>();
            var firma = await db.Firmas.Include(f => f.Documento).FirstAsync();
            Assert.True(firmas.Valida(firma, firma.Documento!.Codigo));
            Assert.True(await db.Notificaciones.Select(n => n.UsuarioId).Distinct().CountAsync() >= 8);

            // Las fechas siguen la historia ficticia (últimos tres años), no la hora de la carga.
            var minimo = await db.Expedientes.MinAsync(e => e.CreadoEn);
            Assert.True(minimo < DateTimeOffset.UtcNow.AddYears(-2));

            // Una segunda ejecución no duplica nada.
            await alcance.ServiceProvider.GetRequiredService<SemillaDemo>().EjecutarAsync();
            Assert.Equal(antes, await ContarAsync(db));
        }
    }
}
