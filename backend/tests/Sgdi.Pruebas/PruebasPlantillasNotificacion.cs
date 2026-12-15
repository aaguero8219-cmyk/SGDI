using Sgdi.Infraestructura.Documentos;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Pruebas;

/// <summary>
/// Plantillas de notificación: hay una para cada aviso que emite el sistema, se aplican con sus variables (con respaldo en el
/// texto del sistema) y solo admiten las variables de su tipo. Además, abrir un documento da el acuse de lo que era para uno.
/// </summary>
public class PruebasPlantillasNotificacion
{
    private static string RaizFuentes()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src", "Sgdi.Api"))) d = d.Parent;
        return Path.Combine(d!.FullName, "src");
    }

    [Fact]
    public void Cada_aviso_que_emite_el_sistema_tiene_su_plantilla()
    {
        var tipos = new HashSet<string>();
        foreach (var f in Directory.EnumerateFiles(RaizFuentes(), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.EndsWith("SemillaDemo.cs")))
        {
            var texto = File.ReadAllText(f);
            foreach (Match m in Regex.Matches(texto, @"Aviso\(""([a-z_]+\.[a-z_]+)""")) tipos.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(texto, @"(?:ExpedienteAsync|SolicitudAsync)\(db, id, ""([a-z_]+\.[a-z_]+)""")) tipos.Add(m.Groups[1].Value);
        }
        tipos.UnionWith(["documento.anulado", "documento.bloqueo_legal", "documento.bloqueo_levantado", "transferencia.programada", "transferencia.recibida"]);
        foreach (var a in AvisosSeguridad.Acciones) tipos.Add("seguridad." + a.Replace('.', '_'));
        Assert.True(tipos.Count > 40, $"Se encontraron pocos tipos ({tipos.Count}); revise la búsqueda.");
        var faltan = tipos.Where(t => CatalogoPlantillas.De(t) is null).OrderBy(t => t).ToList();
        Assert.True(faltan.Count == 0, "Avisos sin plantilla: " + string.Join(", ", faltan));
    }

    [Fact]
    public void Las_plantillas_predeterminadas_son_validas_y_unicas()
    {
        Assert.Equal(CatalogoPlantillas.Todas.Count, CatalogoPlantillas.Todas.Select(d => d.Tipo).Distinct().Count());
        foreach (var d in CatalogoPlantillas.Todas)
        {
            Assert.Empty(PlantillasNotificacionApi.Validar(d, d.Titulo, d.Mensaje));
            Assert.False(string.IsNullOrWhiteSpace(CatalogoPlantillas.Renderizar(d.Titulo, CatalogoPlantillas.Ejemplo(d))), d.Tipo);
        }
    }

    [Fact]
    public void La_plantilla_usa_las_variables_y_si_falta_algo_queda_el_texto_del_sistema()
    {
        var aviso = AvisosBandeja.Asignada("DOC-1", "Prepare la respuesta.", new DateOnly(2026, 12, 17), new DateOnly(2026, 12, 14), "Mariela");
        var (t, m) = ServicioNotificaciones.Aplicar(("Hola {destinatario}: tiene {documento} hasta el {fecha_limite}", "Encargo de {asignado_por}. {indicacion}"),
            aviso, "José", DateTimeOffset.UtcNow);
        Assert.Equal("Hola José: tiene DOC-1 hasta el 17/12/2026", t);
        Assert.Equal("Encargo de Mariela. Prepare la respuesta.", m);
        // Sin variables propias (aviso viejo): la plantilla con {titulo} y {mensaje} reproduce el texto del sistema.
        var simple = new Aviso("prestamo.aprobado", "Préstamo aprobado", "Por 7 días.", null);
        Assert.Equal(("Préstamo aprobado", "Por 7 días."), ServicioNotificaciones.Aplicar(("{titulo}", "{mensaje}"), simple, "X", DateTimeOffset.UtcNow));
        // Variable sin valor que deja vacío el título: se usa el del sistema.
        Assert.Equal("Préstamo aprobado", ServicioNotificaciones.Aplicar(("{documento}", null), simple, "X", DateTimeOffset.UtcNow).Titulo);
        // Sin plantilla: tal cual.
        Assert.Equal(("Préstamo aprobado", "Por 7 días."), ServicioNotificaciones.Aplicar(null, simple, "X", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Solo_se_aceptan_las_variables_del_tipo()
    {
        var d = CatalogoPlantillas.De("distribucion.acuse")!;
        Assert.Empty(PlantillasNotificacionApi.Validar(d, "{unidad} recibió {documento}", "Gracias, {destinatario}."));
        Assert.Contains("titulo", PlantillasNotificacionApi.Validar(d, "{indicacion}", null).Keys);
        Assert.Contains("titulo", PlantillasNotificacionApi.Validar(d, " ", null).Keys);
        Assert.Contains("mensaje", PlantillasNotificacionApi.Validar(d, "Ok", new string('x', 1001)).Keys);
    }

    [Fact]
    public async Task La_plantilla_personalizada_rige_al_crear_el_aviso()
    {
        await using var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var u = new Sgdi.Dominio.Seguridad.Usuario { NombreUsuario = "f", NombreCompleto = "Funcionario", Correo = "f@e" };
        db.Usuarios.Add(u);
        db.PlantillasNotificacion.Add(new Sgdi.Dominio.Notificaciones.PlantillaNotificacion { Tipo = "distribucion.acuse", Titulo = "Acuse: {documento} ({unidad})", Mensaje = "Hola {destinatario}." });
        await db.SaveChangesAsync();
        var s = new ServicioNotificaciones(db, new SinCorreo(), new SinProveedor());
        await s.AUsuariosAsync([u.Id], AvisosBandeja.Acuse("DOC-9", "Finanzas", "/documentos/x"), null, CancellationToken.None);
        var n = await db.Notificaciones.SingleAsync();
        Assert.Equal("Acuse: DOC-9 (Finanzas)", n.Titulo);
        Assert.Equal("Hola Funcionario.", n.Mensaje);
    }

    private sealed class SinCorreo : Sgdi.Infraestructura.Parametrizacion.IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Sgdi.Dominio.Parametrizacion.Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Sgdi.Dominio.Parametrizacion.Parametro>>(new Dictionary<string, Sgdi.Dominio.Parametrizacion.Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(false);
        public void Invalidar() { }
    }

    private sealed class SinProveedor : IProveedorCorreo
    {
        public bool Configurado => false;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class Bitacora : IRegistroBitacora
    {
        public List<NuevoEvento> Eventos { get; } = [];
        public Task RegistrarAsync(NuevoEvento evento, CancellationToken ct = default) { Eventos.Add(evento); return Task.CompletedTask; }
    }

    [Fact]
    public async Task Abrir_el_documento_da_el_acuse_de_lo_que_era_para_uno()
    {
        await using var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var yo = Guid.NewGuid();
        var unidad = Guid.NewGuid();
        var doc = Guid.NewGuid();
        var mia = new Distribucion { DocumentoId = doc, UnidadDestinoId = unidad, UsuarioDestinoId = yo };
        var deUnidad = new Distribucion { DocumentoId = doc, UnidadDestinoId = unidad };
        var deOtro = new Distribucion { DocumentoId = doc, UnidadDestinoId = unidad, UsuarioDestinoId = Guid.NewGuid() };
        db.Distribuciones.AddRange(mia, deUnidad, deOtro);
        await db.SaveChangesAsync();
        var b = new Bitacora();
        Assert.Equal(1, await RecepcionDistribucion.AcusarAlAbrirAsync(db, b, new Solicitante(yo, unidad, new HashSet<string>()), doc, "DOC-1", CancellationToken.None));
        Assert.Equal(EstadoDistribucion.Recibida, mia.Estado);
        Assert.Equal(yo, mia.RecibidoPor);
        Assert.Equal(EstadoDistribucion.Pendiente, deUnidad.Estado);
        Assert.Equal(EstadoDistribucion.Pendiente, deOtro.Estado);
        Assert.Contains("automático", b.Eventos.Single().Descripcion);
        // La segunda vez no hay nada que acusar.
        Assert.Equal(0, await RecepcionDistribucion.AcusarAlAbrirAsync(db, b, new Solicitante(yo, unidad, new HashSet<string>()), doc, "DOC-1", CancellationToken.None));
    }
}
