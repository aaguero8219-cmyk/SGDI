using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Pruebas;

/// <summary>
/// Revisión de quien firma: corrige ahí mismo lo que le enviaron (todo) o lo devuelve al autor con un comentario; lo que
/// corrige queda en el historial de la vuelta, comparado con la versión del autor.
/// </summary>
public class PruebasRevisionFirmante
{
    private static readonly Guid Autor = Guid.NewGuid();
    private static readonly Guid Firmante = Guid.NewGuid();

    private static Borrador Nuevo(EstadoBorrador estado = EstadoBorrador.Aprobado) => new()
    {
        Titulo = "Oficio de prueba", TipoDocumental = "OFI", AutorId = Autor, FirmanteId = Firmante, Estado = estado,
        Asunto = "Solicitud de información", Cuerpo = "Primer párrafo.\nSegundo párrafo.", Ronda = 1,
    };

    [Fact]
    public void Quien_firma_corrige_solo_mientras_esta_pendiente_de_su_firma()
    {
        Assert.True(RedaccionRevision.FirmanteCorrige(Nuevo(), Firmante));
        Assert.False(RedaccionRevision.FirmanteCorrige(Nuevo(EstadoBorrador.EnRevision), Firmante));
        Assert.False(RedaccionRevision.FirmanteCorrige(Nuevo(EstadoBorrador.Devuelto), Firmante));
        Assert.False(RedaccionRevision.FirmanteCorrige(Nuevo(EstadoBorrador.Emitido), Firmante));
        // Ni otra persona ni el autor (el autor edita cuando se lo devuelven).
        Assert.False(RedaccionRevision.FirmanteCorrige(Nuevo(), Guid.NewGuid()));
        Assert.False(RedaccionRevision.FirmanteCorrige(Nuevo(), Autor));
        Assert.False(RedaccionRevision.PuedeEditar(Nuevo(), Autor));
        Assert.True(RedaccionRevision.PuedeEditar(Nuevo(EstadoBorrador.Devuelto), Autor));
    }

    [Fact]
    public void Cualquiera_de_los_remitentes_puede_corregirlo()
    {
        var otro = Guid.NewGuid();
        var b = Nuevo();
        b.Remitentes = RedaccionFormulario.AJson(new List<Guid> { Firmante, otro });
        Assert.True(RedaccionRevision.FirmanteCorrige(b, otro));
    }

    [Fact]
    public void La_comparacion_dice_que_cambio_con_el_valor_anterior_y_el_nuevo()
    {
        var antes = RedaccionRevision.Instantanea(Nuevo());
        var b = Nuevo();
        b.Asunto = "Solicitud de información actualizada";
        b.Cuerpo = "Primer párrafo.\nSegundo párrafo corregido.";
        b.NivelAcceso = "CON";
        var cambios = RedaccionRevision.Comparar(antes, RedaccionRevision.Instantanea(b), []);
        Assert.Equal(["Nivel de acceso", "Asunto", RedaccionRevision.CampoCuerpo], cambios.Select(c => c.Campo));
        var asunto = cambios.Single(c => c.Campo == "Asunto");
        Assert.Equal(("Solicitud de información", "Solicitud de información actualizada"), (asunto.Antes, asunto.Despues));
        // El cuerpo va completo para compararlo línea por línea.
        var cuerpo = cambios.Single(c => c.Campo == RedaccionRevision.CampoCuerpo);
        Assert.Equal("Segundo párrafo corregido.", cuerpo.Despues!.Split('\n')[1]);
        Assert.Equal("Nivel de acceso, Asunto y Cuerpo del documento", RedaccionRevision.Resumen(cambios));
    }

    [Fact]
    public void Los_datos_de_la_plantilla_se_nombran_con_su_etiqueta_y_los_remitentes_con_su_nombre()
    {
        var b = Nuevo();
        b.Campos = RedaccionFormulario.AJson(new Dictionary<string, string?> { ["monto"] = "1000" });
        var antes = RedaccionRevision.Instantanea(b);
        var otro = Guid.NewGuid();
        b.Campos = RedaccionFormulario.AJson(new Dictionary<string, string?> { ["monto"] = "1500" });
        b.Remitentes = RedaccionFormulario.AJson(new List<Guid> { Firmante, otro });
        var cambios = RedaccionRevision.Comparar(antes, RedaccionRevision.Instantanea(b), [new CampoPlantilla("monto", "Monto aprobado", "texto", true)],
            new Dictionary<Guid, string> { [Firmante] = "Ana Mora", [otro] = "Luis Rojas" });
        Assert.Contains(new CambioBorrador("Monto aprobado", "1000", "1500"), cambios);
        Assert.Contains(new CambioBorrador("Remitentes", null, "Ana Mora, Luis Rojas"), cambios);
    }

    [Fact]
    public void Sin_cambios_no_hay_nada_que_anotar()
    {
        var b = Nuevo();
        Assert.Empty(RedaccionRevision.Comparar(RedaccionRevision.Instantanea(b), RedaccionRevision.Instantanea(Nuevo()), []));
        Assert.Equal("", RedaccionRevision.Resumen([]));
    }

    [Fact]
    public async Task La_correccion_guarda_la_version_del_autor_y_se_actualiza_en_cada_guardado()
    {
        await using var db = Contexto();
        var reloj = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-14T10:00:00Z"));
        var b = Nuevo();
        db.Borradores.Add(b);
        await db.SaveChangesAsync();

        // Primer guardado de quien firma: cambia el asunto.
        var version = RedaccionRevision.Instantanea(b);
        b.Asunto = "Asunto corregido";
        await RedaccionRevision.RegistrarCorreccionAsync(db, b, Firmante, version, [], reloj, CancellationToken.None);
        await db.SaveChangesAsync();
        Assert.Equal(["Asunto"], (await RedaccionRevision.CorreccionAsync(db, b, Firmante, CancellationToken.None)).Select(c => c.Campo));

        // Segundo guardado: también el título. Se compara siempre con lo que dejó el autor (una sola corrección por vuelta).
        reloj.Advance(TimeSpan.FromMinutes(2));
        version = RedaccionRevision.Instantanea(b);
        b.Titulo = "Oficio corregido";
        await RedaccionRevision.RegistrarCorreccionAsync(db, b, Firmante, version, [], reloj, CancellationToken.None);
        await db.SaveChangesAsync();
        var ev = await db.EventosBorrador.SingleAsync();
        Assert.Equal(TiposEventoBorrador.Correccion, ev.Tipo);
        Assert.Equal(1, ev.Ronda);
        Assert.Equal(["Título", "Asunto"], RedaccionRevision.LeerCambios(ev.Cambios).Select(c => c.Campo));
        Assert.Equal(new CambioBorrador("Asunto", "Solicitud de información", "Asunto corregido"), RedaccionRevision.LeerCambios(ev.Cambios)[1]);

        // Si deshace todo, la corrección desaparece del historial.
        b.Titulo = "Oficio de prueba"; b.Asunto = "Solicitud de información";
        await RedaccionRevision.RegistrarCorreccionAsync(db, b, Firmante, RedaccionRevision.Instantanea(b), [], reloj, CancellationToken.None);
        await db.SaveChangesAsync();
        Assert.Empty(await db.EventosBorrador.ToListAsync());
    }

    [Fact]
    public async Task Lo_corregido_en_Word_queda_anotado_aunque_el_texto_no_cambie()
    {
        await using var db = Contexto();
        var reloj = new FakeTimeProvider();
        var b = Nuevo();
        db.Borradores.Add(b);
        await RedaccionRevision.RegistrarCorreccionAsync(db, b, Firmante, RedaccionRevision.Instantanea(b), [], reloj, CancellationToken.None, RedaccionRevision.CampoWord);
        await db.SaveChangesAsync();
        // Un guardado posterior de los datos no borra la marca de Word.
        await RedaccionRevision.RegistrarCorreccionAsync(db, b, Firmante, RedaccionRevision.Instantanea(b), [], reloj, CancellationToken.None);
        await db.SaveChangesAsync();
        Assert.Equal([RedaccionRevision.CampoWord], (await RedaccionRevision.CorreccionAsync(db, b, Firmante, CancellationToken.None)).Select(c => c.Campo));
    }

    [Fact]
    public async Task Cada_vuelta_tiene_su_propia_correccion()
    {
        await using var db = Contexto();
        var reloj = new FakeTimeProvider();
        var b = Nuevo();
        db.Borradores.Add(b);
        var version = RedaccionRevision.Instantanea(b);
        b.Asunto = "Primera corrección";
        await RedaccionRevision.RegistrarCorreccionAsync(db, b, Firmante, version, [], reloj, CancellationToken.None);
        RedaccionRevision.Anotar(db, b, Firmante, TiposEventoBorrador.Devolucion, "  Falta el anexo.  ", reloj);
        await db.SaveChangesAsync();

        // El autor lo ajusta y lo reenvía: vuelta 2, sin corrección todavía.
        b.Ronda = 2;
        RedaccionRevision.Anotar(db, b, Autor, TiposEventoBorrador.EnvioFirma, null, reloj);
        await db.SaveChangesAsync();
        Assert.Empty(await RedaccionRevision.CorreccionAsync(db, b, Firmante, CancellationToken.None));
        var devolucion = await db.EventosBorrador.SingleAsync(x => x.Tipo == TiposEventoBorrador.Devolucion);
        Assert.Equal("Falta el anexo.", devolucion.Texto);
        Assert.Equal(1, devolucion.Ronda);
    }

    [Fact]
    public void Un_borrador_enviado_antes_del_historial_queda_en_la_primera_vuelta()
    {
        using var db = Contexto();
        var b = Nuevo();
        b.Ronda = 0;
        RedaccionRevision.Anotar(db, b, Firmante, TiposEventoBorrador.Devolucion, "Ajuste el plazo.", new FakeTimeProvider());
        Assert.Equal(1, b.Ronda);
        Assert.Equal(1, db.ChangeTracker.Entries<EventoBorrador>().Single().Entity.Ronda);
    }

    private static SgdiDbContext Contexto() =>
        new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}
