using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Bitacora;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>
/// Convierte los eventos de seguridad de la bitácora sobre una cuenta (cambio de contraseña, bloqueo, verificación en dos pasos,
/// roles, sesiones…) en un aviso de seguridad para su titular. Así cada cambio sensible le llega por correo, aunque lo haya
/// hecho otra persona, sin que cada pantalla tenga que acordarse de avisar.
/// </summary>
public static class AvisosSeguridad
{
    private sealed record Plantilla(string Titulo, string Mensaje, string Enlace = "/perfil");

    private const string NoFue = " Si no reconoce este cambio, avise de inmediato a soporte.";

    private static readonly Dictionary<string, Plantilla> PorAccion = new(StringComparer.Ordinal)
    {
        ["usuario.alta"] = new("Se creó su cuenta", "Ya tiene acceso al sistema. Ingrese con su usuario y la contraseña temporal que le entregaron; " +
            "el sistema le pedirá cambiarla y le recomendamos activar la verificación en dos pasos.", "/inicio"),
        ["contrasena.cambiada"] = new("Se cambió la contraseña de su cuenta", "La contraseña se cambió y se cerraron las demás sesiones abiertas." + NoFue),
        ["contrasena.restablecida"] = new("Se restableció su contraseña", "Una persona administradora restableció su contraseña. " +
            "Al ingresar con la contraseña temporal deberá definir una nueva." + NoFue, "/inicio"),
        ["cuenta.bloqueada"] = new("Su cuenta se bloqueó temporalmente", "Hubo varios intentos de ingreso fallidos seguidos, así que la cuenta se " +
            "bloqueó unos minutos. Si no fue usted, alguien podría estar intentando adivinar su contraseña: cámbiela al ingresar y avise a soporte.", "/inicio"),
        ["usuario.desbloqueado"] = new("Se desbloqueó su cuenta", "Una persona administradora desbloqueó su cuenta; ya puede ingresar.", "/inicio"),
        ["usuario.activado"] = new("Se reactivó su cuenta", "Su cuenta vuelve a estar activa; ya puede ingresar.", "/inicio"),
        ["mfa.activado"] = new("Activó la verificación en dos pasos", "Desde ahora, al ingresar se le pedirá el código de su aplicación de autenticación." + NoFue),
        ["mfa.desactivado"] = new("Se desactivó la verificación en dos pasos", "Su cuenta ya no pide el código al ingresar. Le recomendamos volver a activarla." + NoFue),
        ["mfa.restablecido"] = new("Se quitó su verificación en dos pasos", "Una persona administradora quitó la verificación en dos pasos de su cuenta. " +
            "Vuelva a activarla en Mi perfil." + NoFue),
        ["sesiones.revocadas"] = new("Se cerraron sus sesiones abiertas", "Una persona administradora cerró todas sus sesiones; deberá ingresar de nuevo." + NoFue, "/inicio"),
        ["usuario.roles_cambiados"] = new("Cambiaron sus roles en el sistema", "Se actualizaron sus roles y, con ellos, las opciones y documentos a los que tiene acceso." + NoFue),
        ["rol.emergencia_otorgada"] = new("Se le otorgó acceso de emergencia", "Tiene un acceso de emergencia temporal; todo lo que haga con él queda registrado." + NoFue),
        ["usuario.firma_vinculada"] = new("Su firma digital quedó vinculada", "Su cuenta quedó ligada a la cédula de su certificado de firma digital: " +
            "desde ahora puede ingresar con su tarjeta." + NoFue),
        ["usuario.firma_vinculo_no_aprobado"] = new("No se aprobó el vínculo de su firma digital", "La administración no aprobó el vínculo que pidió. " +
            "En Mi perfil verá el motivo; si corresponde, pida que revisen su cuenta."),
        ["usuario.certificado_nuevo"] = new("Ingresó con una tarjeta de firma distinta", "Se ingresó a su cuenta con un certificado de firma digital " +
            "distinto de los que había usado antes (por ejemplo, porque renovó su tarjeta)." + NoFue),
        ["usuario.identificacion"] = new("Se registró su identificación", "Se registró o cambió la identificación de su cuenta, que usa el ingreso y la firma con firma digital." + NoFue),
    };

    /// <summary>Acciones de bitácora que generan aviso de seguridad.</summary>
    public static IReadOnlyCollection<string> Acciones => PorAccion.Keys;

    /// <summary>Crea el aviso si el evento es de una cuenta y está en el catálogo. Nunca lanza: la bitácora ya quedó guardada.</summary>
    public static async Task AvisarAsync(IServiceProvider sp, EventoBitacora e, CancellationToken ct)
    {
        if (e.Resultado == ResultadoEvento.Fallo && e.Accion != "cuenta.bloqueada") return;
        if (e.EntidadTipo != "Usuario" || !Guid.TryParse(e.EntidadId, out var usuarioId) || !PorAccion.TryGetValue(e.Accion, out var p)) return;
        await sp.GetRequiredService<ServicioNotificaciones>()
            .SeguridadAsync(usuarioId, new Aviso("seguridad." + e.Accion.Replace('.', '_'), p.Titulo, p.Mensaje, p.Enlace), ct);
    }
}
