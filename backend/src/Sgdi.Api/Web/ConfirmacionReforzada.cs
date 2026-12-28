using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Web;

/// <summary>
/// Confirmación reforzada con la tarjeta de firma digital para cambios sensibles (identificación de una persona, roles que
/// administran el sistema, integraciones). Si está activa y la solicitud no trae una confirmación válida, se responde 428 con
/// una sesión para el agente. La confirmación es de un solo uso, vence en minutos y queda atada a la persona y a la huella
/// del cambio exacto: el navegador repite la misma solicitud con <c>X-Confirmacion</c> y el servidor comprueba que sea idéntica.
/// </summary>
public sealed class ConfirmacionReforzada(SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, IConfiguration? config = null)
{
    public const string Cabecera = "X-Confirmacion";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string HuellaCambio(string accion, object cambio)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accion + "|" + JsonSerializer.Serialize(cambio, Json))));

    /// <summary>null = puede continuar (no se exige, o la confirmación es válida y se consumió). Si no, la respuesta 428 o de error.</summary>
    public async Task<IResult?> RequerirAsync(HttpContext http, string accion, object cambio, string descripcion, CancellationToken ct)
    {
        if (!await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalConfirmacionReforzada, false, ct)) return null;
        var yo = http.User.IdObligatorio();
        var huella = HuellaCambio(accion, cambio);
        var ahora = reloj.GetUtcNow();
        if (Guid.TryParse(http.Request.Headers[Cabecera].ToString(), out var sid))
        {
            // Un solo uso: se consume solo si está completada, es de esta persona, de este cambio exacto y no venció.
            var filas = await db.SesionesFirma.Where(x => x.Id == sid && x.Tipo == TipoSesionFirma.Confirmacion && x.UsuarioId == yo
                    && x.Estado == EstadoSesionFirma.Completada && x.HuellaCambio == huella && x.VenceEn > ahora.AddMinutes(-5))
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoSesionFirma.Consumida), ct);
            if (filas == 1) return null;
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "confirmacion.invalida", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                $"Se presentó una confirmación con tarjeta inválida, vencida o de otro cambio para «{accion}».", "SesionFirmaDigital", sid.ToString()), ct);
            return Respuestas.Error("La confirmación con tarjeta no es válida para este cambio (venció, ya se usó o el cambio es distinto).", 403);
        }
        var u = await db.Usuarios.AsNoTracking().FirstAsync(x => x.Id == yo, ct);
        if (string.IsNullOrEmpty(u.Identificacion))
            return Respuestas.Error("Este cambio exige confirmar con su tarjeta de firma digital y su cuenta no tiene identificación registrada. Pida a otra persona administradora que la registre.", 409);
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var s = new SesionFirmaDigital
        {
            Tipo = TipoSesionFirma.Confirmacion, HuellaToken = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))),
            Codigo = string.Create(6, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)]; }),
            Origen = $"{http.Request.Scheme}://{http.Request.Host}", UsuarioId = yo, Accion = accion, HuellaCambio = huella,
            Descripcion = descripcion.Length > 300 ? descripcion[..300] : descripcion,
            Desafio = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), Ip = http.Connection.RemoteIpAddress?.ToString(),
            VenceEn = ahora.AddMinutes(await parametros.EnteroAsync(ClavesParametro.FirmaDigitalMinutosSesion, 5, ct)),
        };
        db.SesionesFirma.Add(s);
        await db.SaveChangesAsync(ct);
        return Results.Json(new
        {
            title = "Confirme con su tarjeta", status = 428, detail = $"Este cambio exige confirmar con su tarjeta de firma digital: {descripcion}",
            confirmacion = new { id = s.Id, codigo = s.Codigo, enlace = $"sgdi-firma://confirmar?servidor={Uri.EscapeDataString(s.Origen)}&token={token}", venceEn = s.VenceEn,
                rubrica = config is not null && Funciones.Oidc.Proveedores(config).Any(p => p.Id == Funciones.Oidc.IdRubrica) },
        }, statusCode: StatusCodes.Status428PreconditionRequired);
    }
}
