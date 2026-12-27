using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public enum EstadoChequeo { Ok, Aviso, Error }
public sealed record Chequeo(string Id, string Grupo, string Titulo, EstadoChequeo Estado, string Detalle, string? Accion = null);
public sealed record ResultadoPreparacion(DateTimeOffset Revisado, string Entorno, int Errores, int Avisos, IReadOnlyList<Chequeo> Chequeos);

/// <summary>Lo que escribe el contenedor de respaldos al terminar (deploy/respaldo/respaldar.sh).</summary>
public sealed record MarcaRespaldo(DateTimeOffset Fecha, bool Ok, string? Base, string? Archivos, long? Bytes, string? Mensaje);

/// <summary>
/// Chequeo de preparación para producción: dice qué sigue en modo de pruebas o mal configurado (entorno, claves, PKI y
/// proveedor CSC de pruebas, proveedores OIDC de pruebas, correo, almacenamiento, respaldos). No muestra valores secretos.
/// </summary>
public static class PreparacionApi
{
    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/sistema/preparacion", Revisar).WithTags("Sistema").RequierePermiso(Permisos.ParametrosGestionar);

    private static async Task<IResult> Revisar(HttpContext http, IConfiguration config, IHostEnvironment entorno, SgdiDbContext db, IServicioParametros parametros,
        IServiceProvider sp, TimeProvider reloj, CancellationToken ct)
    {
        var l = new List<Chequeo>();
        void Agregar(string id, string grupo, string titulo, EstadoChequeo e, string detalle, string? accion = null) => l.Add(new Chequeo(id, grupo, titulo, e, detalle, accion));
        static bool Local(string? url) => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host is "firma" or "oidc" or "correo" or "mailpit");

        // ── Plataforma ──
        Agregar("entorno", "Plataforma", "Entorno de ejecución", entorno.IsProduction() ? EstadoChequeo.Ok : EstadoChequeo.Error,
            $"ASPNETCORE_ENVIRONMENT = {entorno.EnvironmentName}.", entorno.IsProduction() ? null : "Defina ASPNETCORE_ENVIRONMENT=Production.");
        var https = http.Request.IsHttps;
        Agregar("https", "Plataforma", "Acceso por HTTPS", https ? EstadoChequeo.Ok : EstadoChequeo.Error,
            https ? "La solicitud llegó por HTTPS." : "La solicitud llegó por HTTP.", https ? null : "Publique detrás del proxy HTTPS (deploy/Caddyfile) y reenvíe X-Forwarded-Proto.");
        var origenes = config.GetSection("Cors:Origenes").Get<string[]>() ?? [];
        Agregar("cors", "Plataforma", "Orígenes CORS", origenes.Any(o => o == "*" || o.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ? EstadoChequeo.Error : EstadoChequeo.Ok,
            origenes.Length == 0 ? "Ninguno (la web se sirve desde el mismo origen)." : string.Join(", ", origenes));
        var migrar = config.GetValue("Datos:MigrarAlIniciar", false);
        Agregar("migraciones", "Plataforma", "Migraciones de la base", EstadoChequeo.Ok,
            migrar ? "Se aplican al iniciar la API (respalde antes de actualizar de versión)." : "No se aplican al iniciar: actívelas (Datos__MigrarAlIniciar=true) al actualizar de versión.");

        // ── Seguridad ──
        var jwt = config["Jwt:Clave"] ?? "";
        Agregar("jwt", "Seguridad", "Clave de las sesiones (JWT)", jwt.Length >= 44 ? EstadoChequeo.Ok : EstadoChequeo.Error,
            jwt.Length >= 44 ? "Configurada con longitud suficiente." : "Falta o es corta (en desarrollo se genera una efímera).", "SGDI_JWT_CLAVE: openssl rand -base64 48.");
        var admin = await db.Usuarios.AsNoTracking().Where(u => u.NombreUsuario == "admin").Select(u => new { u.Activo, u.DebeCambiarContrasena, u.MfaActivo }).FirstOrDefaultAsync(ct);
        Agregar("admin", "Seguridad", "Cuenta inicial «admin»",
            admin is null || !admin.Activo ? EstadoChequeo.Ok : admin.DebeCambiarContrasena ? EstadoChequeo.Error : admin.MfaActivo ? EstadoChequeo.Ok : EstadoChequeo.Aviso,
            admin is null || !admin.Activo ? "Desactivada." : admin.DebeCambiarContrasena ? "Conserva la contraseña inicial." : admin.MfaActivo ? "Contraseña cambiada y con MFA." : "Sin MFA.",
            "Cambie la contraseña, active MFA o desactívela tras crear cuentas nominales.");
        var hoy = reloj.GetUtcNow();
        var adminsSinMfa = await db.Usuarios.AsNoTracking().CountAsync(u => u.Activo && !u.MfaActivo && u.HashContrasena != null &&
            u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > hoy) && (r.Rol!.Codigo == RolesSistema.Administrador || r.Rol.Codigo == RolesSistema.Seguridad || r.Rol.Codigo == RolesSistema.AccesoEmergencia)), ct);
        Agregar("mfa", "Seguridad", "Administradores con MFA", adminsSinMfa == 0 ? EstadoChequeo.Ok : EstadoChequeo.Aviso,
            adminsSinMfa == 0 ? "Todos los administradores con contraseña tienen MFA." : $"{adminsSinMfa} administrador(es) con contraseña y sin MFA.",
            adminsSinMfa == 0 ? null : "Exija MFA en Parametrización › Seguridad.");
        var oidc = config.GetSection("Autenticacion:Oidc:Proveedores").GetChildren().ToList();
        var oidcPruebas = oidc.Where(p => p.Key.Contains("prueba", StringComparison.OrdinalIgnoreCase) || p.GetValue("PermitirHttp", false) || Local(p["Autoridad"])).Select(p => p.Key).ToList();
        Agregar("oidc", "Seguridad", "Proveedores de identidad (OIDC)", oidcPruebas.Count > 0 ? EstadoChequeo.Error : EstadoChequeo.Ok,
            oidc.Count == 0 ? "Ninguno configurado (solo usuario y contraseña)." : oidcPruebas.Count > 0 ? $"De pruebas o sin HTTPS: {string.Join(", ", oidcPruebas)}." : $"{oidc.Count} configurado(s).",
            oidcPruebas.Count > 0 ? "Quite el proveedor de pruebas en Integraciones." : null);
        var redInterna = config.GetValue("Webhooks:PermitirRedInterna", false);
        Agregar("webhooks", "Seguridad", "Webhooks hacia la red interna", redInterna ? EstadoChequeo.Error : EstadoChequeo.Ok,
            redInterna ? "Webhooks:PermitirRedInterna está activo (solo para pruebas)." : "Bloqueados (protección SSRF).", redInterna ? "Quite Webhooks__PermitirRedInterna." : null);

        // ── Almacenamiento ──
        var kek = config["Almacenamiento:Claves:Activa"];
        var kekOk = !string.IsNullOrEmpty(kek) && config[$"Almacenamiento:Claves:Lista:{kek}"] is { } k && Base64Largo(k) == 32;
        Agregar("kek", "Almacenamiento", "Clave maestra de cifrado (KEK)", kekOk ? EstadoChequeo.Ok : EstadoChequeo.Error,
            kekOk ? $"Activa: «{kek}» (32 bytes). Guárdela también fuera del servidor: sin ella no se leen los archivos." : "Falta o no tiene 32 bytes.", kekOk ? null : "SGDI_KEK: openssl rand -base64 32.");
        var ruta = config["Almacenamiento:SistemaArchivos:Ruta"];
        var s3 = config["Almacenamiento:S3:Bucket"];
        var sp365 = config["Almacenamiento:SharePoint:SitioId"];
        var destinos = new[] { string.IsNullOrEmpty(ruta) ? null : "sistema de archivos/NAS", string.IsNullOrEmpty(s3) ? null : "S3", string.IsNullOrEmpty(sp365) ? null : "SharePoint" }.OfType<string>().ToList();
        Agregar("almacen", "Almacenamiento", "Proveedores de almacenamiento", destinos.Count > 0 ? EstadoChequeo.Ok : EstadoChequeo.Error,
            destinos.Count > 0 ? string.Join(", ", destinos) + "." : "Ninguno configurado.");

        // ── Respaldos ──
        var marca = config["Respaldos:Marca"];
        MarcaRespaldo? ultimo = null;
        if (!string.IsNullOrEmpty(marca) && File.Exists(marca))
            try { ultimo = JsonSerializer.Deserialize<MarcaRespaldo>(await File.ReadAllTextAsync(marca, ct), new JsonSerializerOptions(JsonSerializerDefaults.Web)); } catch (JsonException) { }
        var horas = ultimo is null ? (double?)null : (hoy - ultimo.Fecha).TotalHours;
        Agregar("respaldo", "Respaldos", "Último respaldo",
            ultimo is null ? EstadoChequeo.Error : !ultimo.Ok ? EstadoChequeo.Error : horas > 26 ? EstadoChequeo.Error : EstadoChequeo.Ok,
            ultimo is null ? (string.IsNullOrEmpty(marca) ? "No hay respaldos programados (Respaldos:Marca sin configurar)." : "Todavía no hay un respaldo registrado.")
                : !ultimo.Ok ? $"El último respaldo ({ultimo.Fecha:yyyy-MM-dd HH:mm} UTC) falló: {ultimo.Mensaje}"
                : $"{ultimo.Fecha:yyyy-MM-dd HH:mm} UTC (hace {horas:0} h){(ultimo.Bytes is { } b ? $", {b / 1048576.0:0.#} MB" : "")}.",
            ultimo is { Ok: true } && horas <= 26 ? null : "Active el servicio «respaldo» de deploy/compose.prod.yaml y revise su registro.");

        var restauracion = await db.ChequeosServicio.AsNoTracking().FirstOrDefaultAsync(c => c.Servicio == PruebaRestauracion.Servicio, ct);
        var diasRest = restauracion is null ? (double?)null : (hoy - restauracion.RevisadoEn).TotalDays;
        Agregar("restauracion", "Respaldos", "Prueba de restauración (mensual)",
            restauracion is null ? EstadoChequeo.Aviso : !restauracion.Ok ? EstadoChequeo.Error : diasRest > 40 ? EstadoChequeo.Aviso : EstadoChequeo.Ok,
            restauracion is null ? "Todavía no se ha probado restaurar un respaldo."
                : $"{restauracion.RevisadoEn:yyyy-MM-dd} UTC: {restauracion.Detalle}",
            restauracion is { Ok: true } && diasRest <= 40 ? null : "El contenedor de respaldos la corre el día 1 de cada mes (probar-restauracion.sh); requiere el volumen /restauracion y Respaldos:Restauracion:Marca.");

        // ── Firma ──
        var sello = config["Firma:Claves:Activa"];
        Agregar("sello", "Firma", "Clave de sello de firmas electrónicas", !string.IsNullOrEmpty(sello) && !string.IsNullOrEmpty(config[$"Firma:Claves:Lista:{sello}"]) ? EstadoChequeo.Ok : EstadoChequeo.Error,
            string.IsNullOrEmpty(sello) ? "Sin clave: no se pueden emitir ni verificar documentos firmados." : $"Activa: «{sello}».", string.IsNullOrEmpty(sello) ? "SGDI_FIRMA (ver .env.ejemplo)." : null);
        var pades = !string.IsNullOrEmpty(config["Firma:Certificado:Archivo"]) || !string.IsNullOrEmpty(config["Firma:Certificado:Base64"]);
        Agregar("pades", "Firma", "Sello electrónico institucional (certificado de persona jurídica)", pades ? EstadoChequeo.Ok : EstadoChequeo.Error,
            pades ? "Configurado: los PDF emitidos y el índice de cada expediente al cerrarse llevan firma incrustada." : "Sin certificado: el índice electrónico de los expedientes no queda firmado al cierre, como exige la NTN-001 del Archivo Nacional, y los PDF emitidos llevan solo el sello verificable.",
            pades ? null : "Configure el certificado de sello electrónico de la organización (Firma:Certificado), emitido por la jerarquía nacional.");
        var fdHabilitada = await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalHabilitada, false, ct);
        var servicio = config["FirmaDigital:Servicio"];
        if (!fdHabilitada) Agregar("firma-digital", "Firma", "Firma digital certificada", EstadoChequeo.Aviso, "Deshabilitada en Parametrización.");
        else if (string.IsNullOrEmpty(servicio)) Agregar("firma-digital", "Firma", "Firma digital certificada", EstadoChequeo.Error, "Habilitada, pero sin servicio de firma configurado.");
        else
        {
            try
            {
                using var corto = CancellationTokenSource.CreateLinkedTokenSource(ct);
                corto.CancelAfter(TimeSpan.FromSeconds(8));
                var est = await sp.GetRequiredService<ClienteFirmaDigital>().EstadoAsync(corto.Token);
                var pruebas = est.Anclas.Where(a => a.Contains("PRUEBA", StringComparison.OrdinalIgnoreCase) || a.Contains("TEST", StringComparison.OrdinalIgnoreCase)).ToList();
                Agregar("anclas", "Firma", "Anclas de confianza (raíces oficiales)", pruebas.Count > 0 || est.Anclas.Count == 0 ? EstadoChequeo.Error : EstadoChequeo.Ok,
                    pruebas.Count > 0 ? "El servicio confía en la raíz de PRUEBAS (SGDI_FIRMA_PRUEBAS=true)." : est.Anclas.Count == 0 ? "No hay raíces cargadas." : $"{est.Anclas.Count} raíz(ces) cargada(s).",
                    pruebas.Count > 0 || est.Anclas.Count == 0 ? "Quite SGDI_FIRMA_PRUEBAS y copie las raíces oficiales del BCCR en firma-servicio/anclas." : null);
                Agregar("tsa", "Firma", "Sello de tiempo (TSA)", est.Tsa is null || Local(est.Tsa) || est.Tsa.Contains("prueba", StringComparison.OrdinalIgnoreCase) ? EstadoChequeo.Error : EstadoChequeo.Ok,
                    est.Tsa is null ? "Sin TSA configurada." : $"TSA: {est.Tsa}.", "Configure la TSA oficial (SGDI_FIRMA_TSA_URL en el servicio de firma).");
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Agregar("firma-digital", "Firma", "Servicio de firma digital", EstadoChequeo.Error, "No responde.", "Revise el contenedor «firma» y FirmaDigital:Servicio.");
            }
        }
        var csc = config["FirmaRemota:UrlApi"];
        if (await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalRemota, false, ct))
            Agregar("csc", "Firma", "Proveedor de firma remota (CSC)",
                string.IsNullOrEmpty(csc) || Local(csc) || csc.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? EstadoChequeo.Error : EstadoChequeo.Ok,
                string.IsNullOrEmpty(csc) ? "Habilitada sin proveedor." : Local(csc) ? "Apunta al proveedor CSC de PRUEBAS del servicio de firma." : $"Proveedor: {new Uri(csc).Host}.",
                "Configure el proveedor real en Integraciones › Firma remota.");
        var agUrl = config["Agente:Url"];
        Agregar("agente", "Firma", "Instalador publicado del agente", string.IsNullOrEmpty(agUrl) ? EstadoChequeo.Aviso : string.IsNullOrEmpty(config["Agente:Sha256"]) ? EstadoChequeo.Error : EstadoChequeo.Ok,
            string.IsNullOrEmpty(agUrl) ? "No hay instalador publicado: los agentes no se actualizan solos." : $"Versión {config["Agente:Version"]} en {agUrl}.",
            string.IsNullOrEmpty(agUrl) ? "Firme el instalador (agente/empaquetar.ps1) y publíquelo en Integraciones › Agente." : null);

        // ── Correo ──
        var smtp = config["Correo:Smtp:Servidor"];
        Agregar("correo", "Correo", "Servidor de correo saliente",
            string.IsNullOrEmpty(smtp) ? EstadoChequeo.Aviso : smtp is "localhost" or "127.0.0.1" or "correo" or "mailpit" ? EstadoChequeo.Error : EstadoChequeo.Ok,
            string.IsNullOrEmpty(smtp) ? "Sin SMTP: los avisos solo llegan dentro de la aplicación." : $"Servidor: {smtp}.",
            smtp is "localhost" or "127.0.0.1" or "correo" or "mailpit" ? "Apunta al buzón de pruebas: configure el SMTP real." : null);

        // ── Búsqueda ──
        var indexador = sp.GetServices<IHostedService>().OfType<Sgdi.Infraestructura.Busqueda.IndexadorContenido>().FirstOrDefault();
        Agregar("ocr", "Búsqueda", "OCR de escaneos", indexador is { OcrPdf: true } ? EstadoChequeo.Ok : EstadoChequeo.Aviso,
            indexador is null ? "La indexación del contenido está apagada (Busqueda:Indexar)." : indexador.OcrPdf ? "Tesseract y Poppler disponibles: imágenes y PDF escaneados se indexan."
                : indexador.OcrImagenes ? "Sin Poppler: los PDF escaneados no se indexan por su texto." : "Sin Tesseract: los escaneos no se encuentran por su texto.");

        return Results.Ok(new ResultadoPreparacion(hoy, entorno.EnvironmentName, l.Count(c => c.Estado == EstadoChequeo.Error), l.Count(c => c.Estado == EstadoChequeo.Aviso), l));
    }

    private static int Base64Largo(string v)
    {
        try { return Convert.FromBase64String(v).Length; } catch (FormatException) { return 0; }
    }
}
