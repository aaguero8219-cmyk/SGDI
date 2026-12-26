using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Integraciones;

public enum TipoAjuste { Texto, Entero, Booleano, Lista, Url, Correo, Host, Ruta, Secreto }

/// <summary>Ajuste editable desde la pantalla. La lista es cerrada: nada fuera de este catálogo se puede escribir.</summary>
public sealed record DefinicionAjuste(string Grupo, string Campo, string Nombre, TipoAjuste Tipo, string? Ayuda = null, string? Opciones = null,
    bool Destino = false, string? PorDefecto = null);

/// <summary>
/// Catálogo de ajustes de integración. Las llaves maestras (cifrado de archivos y sello de firmas) NO están aquí: van en
/// una bóveda o en la configuración protegida del servidor.
/// </summary>
public static partial class CatalogoAjustes
{
    public const string GrupoCorreo = "Correo:Smtp";
    public const string GrupoNas = "Almacenamiento:SistemaArchivos";
    public const string GrupoS3 = "Almacenamiento:S3";
    public const string GrupoSharePoint = "Almacenamiento:SharePoint";
    public const string GrupoAzureBlob = "Almacenamiento:AzureBlob";
    public const string GrupoFirma = "FirmaDigital";
    public const string GrupoFirmaRemota = "FirmaRemota";
    public const string GrupoRubrica = "Rubrica";
    public const string GrupoAgente = "Agente";
    public const string GrupoIa = "Ia:AzureOpenAI";
    public const string GrupoOffice = "Office:Microsoft365";
    public const string GrupoMigracionSharePoint = "Migracion:SharePoint";
    public const string GrupoMigracionCarpeta = "Migracion:Carpeta";
    public const string GrupoTranscripcion = "Transcripcion";
    public const string PrefijoOidc = "Autenticacion:Oidc:Proveedores";

    public static readonly IReadOnlyList<DefinicionAjuste> Fijos =
    [
        new(GrupoCorreo, "Servidor", "Servidor SMTP", TipoAjuste.Host, "Nombre del servidor de correo saliente.", Destino: true),
        new(GrupoCorreo, "Puerto", "Puerto", TipoAjuste.Entero, PorDefecto: "587"),
        new(GrupoCorreo, "Seguridad", "Seguridad de la conexión", TipoAjuste.Lista, Opciones: "Auto|StartTls|SslOnConnect|Ninguna", PorDefecto: "Auto"),
        new(GrupoCorreo, "Usuario", "Usuario", TipoAjuste.Texto),
        new(GrupoCorreo, "Contrasena", "Contraseña", TipoAjuste.Secreto),
        new(GrupoCorreo, "Remitente", "Correo remitente", TipoAjuste.Correo),

        new(GrupoNas, "Ruta", "Carpeta o recurso del NAS", TipoAjuste.Ruta, "Ruta local o UNC. Cambiarla deja inaccesibles los archivos ya guardados en la anterior.", Destino: true),

        new(GrupoS3, "Bucket", "Bucket", TipoAjuste.Texto, Destino: true),
        new(GrupoS3, "Region", "Región", TipoAjuste.Texto, PorDefecto: "us-east-1"),
        new(GrupoS3, "Url", "URL del servicio (compatible con S3)", TipoAjuste.Url, "Vacío = Amazon S3 por región.", Destino: true),
        new(GrupoS3, "RutaEstilo", "Direccionamiento por ruta", TipoAjuste.Booleano, PorDefecto: "false"),
        new(GrupoS3, "Prefijo", "Prefijo de las claves", TipoAjuste.Texto, PorDefecto: "sgdi/"),
        new(GrupoS3, "ClaveAcceso", "Clave de acceso", TipoAjuste.Texto, "Vacío = credenciales del entorno (rol de la instancia)."),
        new(GrupoS3, "ClaveSecreta", "Clave secreta", TipoAjuste.Secreto),

        new(GrupoRubrica, "Url", "Dirección de RÚBRICA", TipoAjuste.Url, "Dominio del servicio de firma digital. El emisor del ingreso es esta dirección con la barra final.", Destino: true, PorDefecto: "https://firma.crinnovasoft.com"),
        new(GrupoRubrica, "ClienteId", "Identificador de la aplicación (ingreso)", TipoAjuste.Texto, "El client_id que registró RÚBRICA para el SGDI. Dirección de retorno a registrar: https://<sgdi>/api/auth/oidc/rubrica/retorno."),
        new(GrupoRubrica, "ClienteSecreto", "Secreto de la aplicación (ingreso)", TipoAjuste.Secreto, "Solo si la aplicación se registró como confidencial."),
        new(GrupoRubrica, "ClaveApi", "Clave de API (firma de documentos)", TipoAjuste.Secreto, "La entrega RÚBRICA al dar de alta el sistema en «Sistemas integrados»."),
        new(GrupoRubrica, "SecretoAvisos", "Secreto de avisos", TipoAjuste.Secreto, "Comprueba el HMAC de cada entrega. URL de entrega a registrar: https://<sgdi>/api/integracion/rubrica/entrega."),
        new(GrupoRubrica, "UrlRetorno", "URL de retorno permitida", TipoAjuste.Url, "La que devuelve el ping de RÚBRICA (por ejemplo https://<sgdi>/documentos). Vacío = la persona vuelve sola a la pestaña del SGDI."),

        new(GrupoAzureBlob, "Cuenta", "Cuenta de almacenamiento", TipoAjuste.Texto, "Nombre de la cuenta (por ejemplo, «sgdiarchivo»).", Destino: true),
        new(GrupoAzureBlob, "Contenedor", "Contenedor", TipoAjuste.Texto, "Se recomienda con inmutabilidad (WORM) y eliminación temporal activas.", Destino: true),
        new(GrupoAzureBlob, "Url", "URL del servicio", TipoAjuste.Url, "Vacío = https://<cuenta>.blob.core.windows.net. Para nubes soberanas o Azurite.", Destino: true),
        new(GrupoAzureBlob, "Prefijo", "Prefijo de los objetos", TipoAjuste.Texto, PorDefecto: "sgdi/"),
        new(GrupoAzureBlob, "Clave", "Clave de la cuenta", TipoAjuste.Secreto, "Vacío = identidad administrada o Entra ID del servidor (recomendado)."),
        new(GrupoAzureBlob, "CadenaConexion", "Cadena de conexión", TipoAjuste.Secreto, "Opcional: si se indica, reemplaza la cuenta, la URL y la clave."),

        new(GrupoSharePoint, "InquilinoId", "Inquilino (tenant) de Entra ID", TipoAjuste.Texto, Destino: true),
        new(GrupoSharePoint, "ClienteId", "Id de la aplicación", TipoAjuste.Texto, Destino: true),
        new(GrupoSharePoint, "ClienteSecreto", "Secreto de la aplicación", TipoAjuste.Secreto),
        new(GrupoSharePoint, "SitioId", "Id del sitio", TipoAjuste.Texto),
        new(GrupoSharePoint, "BibliotecaId", "Id de la biblioteca", TipoAjuste.Texto),
        new(GrupoSharePoint, "Carpeta", "Carpeta", TipoAjuste.Texto, PorDefecto: "SGDI"),

        new(GrupoFirma, "Servicio", "URL del servicio interno de firma", TipoAjuste.Url, "Por ejemplo http://firma:8095 (red interna).", Destino: true),
        new(GrupoFirma, "Clave", "Clave compartida del servicio", TipoAjuste.Secreto),
        new(GrupoFirma, "SegundosEspera", "Tiempo máximo de espera (segundos)", TipoAjuste.Entero, PorDefecto: "120"),

        new(GrupoFirmaRemota, "UrlApi", "URL de la API CSC v2 del proveedor", TipoAjuste.Url, "Por ejemplo https://proveedor/csc/v2", Destino: true),
        new(GrupoFirmaRemota, "UrlAutorizacion", "URL de autorización OAuth2", TipoAjuste.Url, Destino: true),
        new(GrupoFirmaRemota, "UrlToken", "URL de token OAuth2", TipoAjuste.Url, Destino: true),
        new(GrupoFirmaRemota, "ClienteId", "Id del cliente", TipoAjuste.Texto, Destino: true),
        new(GrupoFirmaRemota, "ClienteSecreto", "Secreto del cliente", TipoAjuste.Secreto),

        new(GrupoOffice, "InquilinoId", "Inquilino (tenant) de Entra ID", TipoAjuste.Texto, Destino: true),
        new(GrupoOffice, "ClienteId", "Id de la aplicación", TipoAjuste.Texto, "Aplicación con permiso Sites.Selected (escritura) sobre el sitio de edición.", Destino: true),
        new(GrupoOffice, "ClienteSecreto", "Secreto de la aplicación", TipoAjuste.Secreto),
        new(GrupoOffice, "SitioId", "Id del sitio de SharePoint", TipoAjuste.Texto, "Las personas que editan necesitan acceso a este sitio con su cuenta de Microsoft 365."),
        new(GrupoOffice, "BibliotecaId", "Id de la biblioteca (drive)", TipoAjuste.Texto),
        new(GrupoOffice, "Carpeta", "Carpeta de las copias de trabajo", TipoAjuste.Texto, PorDefecto: "SGDI-edicion"),

        new(GrupoMigracionSharePoint, "InquilinoId", "Inquilino (tenant) de Entra ID", TipoAjuste.Texto, Destino: true),
        new(GrupoMigracionSharePoint, "ClienteId", "Id de la aplicación", TipoAjuste.Texto, "Aplicación con permiso Sites.Selected (lectura) sobre el sitio de origen, o Sites.Read.All.", Destino: true),
        new(GrupoMigracionSharePoint, "ClienteSecreto", "Secreto de la aplicación", TipoAjuste.Secreto),
        new(GrupoMigracionSharePoint, "Sitio", "Dirección del sitio de origen", TipoAjuste.Url, "Por ejemplo https://empresa.sharepoint.com/sites/Expedientes. Solo se lee: nada se borra ni se cambia en SharePoint.", Destino: true),

        new(GrupoMigracionCarpeta, "Ruta", "Carpeta raíz de origen en el servidor", TipoAjuste.Ruta, "Carpeta de red o NAS montada en el servidor (en Docker, como volumen de solo lectura). Solo se lee y no se puede salir de ella.", Destino: true),

        new(GrupoIa, "Endpoint", "URL del recurso de Azure OpenAI", TipoAjuste.Url, "Por ejemplo https://mi-recurso.openai.azure.com", Destino: true),
        new(GrupoIa, "Clave", "Clave de la API", TipoAjuste.Secreto, "Vacío = identidad administrada o Entra ID del servidor (rol Cognitive Services OpenAI User)."),
        new(GrupoIa, "ModeloChat", "Despliegue del modelo de chat", TipoAjuste.Texto, "Nombre del despliegue (por ejemplo gpt-4.1-mini). Resume y sugiere la clasificación."),
        new(GrupoIa, "ModeloIncrustaciones", "Despliegue de incrustaciones", TipoAjuste.Texto, "Por ejemplo text-embedding-3-small. Vacío = sin búsqueda por significado."),
        new(GrupoIa, "VersionApi", "Versión de la API", TipoAjuste.Texto, PorDefecto: "2024-10-21"),
        new(GrupoIa, "Dimensiones", "Dimensiones de las incrustaciones", TipoAjuste.Entero, "Menos dimensiones ocupan menos espacio; cambiarlo vuelve a indexar.", PorDefecto: "256"),

        new(GrupoTranscripcion, "Proveedor", "Servicio", TipoAjuste.Lista, "AzureSpeech: Azure AI Speech (recomendado: separa voces, hasta 5 horas y 500 MB). AzureOpenAI: gpt-4o-transcribe-diarize (hasta 25 MB). ServidorPropio: Whisper en un servidor de la institución compatible con la API de OpenAI.", Opciones: "AzureSpeech|AzureOpenAI|ServidorPropio", PorDefecto: "AzureSpeech"),
        new(GrupoTranscripcion, "Endpoint", "Dirección del servicio", TipoAjuste.Texto, "Speech: https://<recurso>.cognitiveservices.azure.com o solo la región (eastus2). Azure OpenAI: https://<recurso>.openai.azure.com. Servidor propio: http(s)://servidor:puerto.", Destino: true),
        new(GrupoTranscripcion, "Clave", "Clave", TipoAjuste.Secreto, "Vacío = identidad administrada o Entra ID del servidor (en Speech requiere la dirección con el subdominio del recurso)."),
        new(GrupoTranscripcion, "Modelo", "Modelo o despliegue", TipoAjuste.Texto, "Azure OpenAI: nombre del despliegue (por ejemplo gpt-4o-transcribe-diarize). Servidor propio: el modelo (por ejemplo large-v3). En Speech no se usa."),
        new(GrupoTranscripcion, "Idioma", "Idioma", TipoAjuste.Texto, "Código de idioma de las sesiones.", PorDefecto: "es-CR"),
        new(GrupoTranscripcion, "MaximoHablantes", "Máximo de voces distintas", TipoAjuste.Entero, "Entre 2 y 35. Conviene el número de integrantes más los invitados habituales.", PorDefecto: "12"),
        new(GrupoTranscripcion, "Frases", "Vocabulario propio", TipoAjuste.Texto, "Siglas, cantones y términos que se repiten, separados por punto y coma. Los nombres de los asistentes y los títulos de los puntos se agregan solos."),
        new(GrupoTranscripcion, "VersionApi", "Versión de la API (Azure OpenAI)", TipoAjuste.Texto, PorDefecto: "2025-03-01-preview"),

        new(GrupoAgente, "Version", "Versión vigente del agente de firma", TipoAjuste.Texto, "Por ejemplo 1.1.0. Los agentes anteriores ofrecen actualizarse."),
        new(GrupoAgente, "Url", "Ruta del instalador en este servidor", TipoAjuste.Texto, "Ruta relativa (por ejemplo /descargas/SgdiFirmador-1.1.0.msi): el agente solo descarga del mismo servidor."),
        new(GrupoAgente, "Sha256", "SHA-256 del instalador", TipoAjuste.Texto, "El agente compara la huella y además exige la firma Authenticode de la organización."),
    ];

    /// <summary>Campos de cada proveedor OIDC (Autenticacion:Oidc:Proveedores:{id}:{campo}).</summary>
    public static readonly IReadOnlyList<DefinicionAjuste> CamposOidc =
    [
        new(PrefijoOidc, "Nombre", "Nombre visible", TipoAjuste.Texto),
        new(PrefijoOidc, "Autoridad", "Autoridad (emisor)", TipoAjuste.Url, "URL del emisor; se lee su /.well-known/openid-configuration.", Destino: true),
        new(PrefijoOidc, "ClienteId", "Id del cliente", TipoAjuste.Texto, Destino: true),
        new(PrefijoOidc, "ClienteSecreto", "Secreto del cliente", TipoAjuste.Secreto),
        new(PrefijoOidc, "Alcances", "Alcances", TipoAjuste.Texto, PorDefecto: "openid profile email"),
        new(PrefijoOidc, "CrearUsuarios", "Crear cuentas nuevas", TipoAjuste.Booleano, PorDefecto: "false"),
        new(PrefijoOidc, "RolPorDefecto", "Rol para cuentas nuevas", TipoAjuste.Texto),
        new(PrefijoOidc, "UnidadPorDefecto", "Unidad para cuentas nuevas (código)", TipoAjuste.Texto),
        new(PrefijoOidc, "ExigirCorreoVerificado", "Exigir correo verificado", TipoAjuste.Booleano, PorDefecto: "true"),
        new(PrefijoOidc, "PermitirHttp", "Permitir autoridad http (solo desarrollo)", TipoAjuste.Booleano, PorDefecto: "false"),
    ];

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,29}$")]
    public static partial Regex IdProveedor();

    /// <summary>Busca la definición de una clave completa; null si no es editable.</summary>
    public static DefinicionAjuste? Buscar(string clave)
    {
        var fijo = Fijos.FirstOrDefault(d => $"{d.Grupo}:{d.Campo}".Equals(clave, StringComparison.Ordinal));
        if (fijo is not null) return fijo;
        if (!clave.StartsWith(PrefijoOidc + ":", StringComparison.Ordinal)) return null;
        var partes = clave[(PrefijoOidc.Length + 1)..].Split(':');
        return partes.Length == 2 && IdProveedor().IsMatch(partes[0]) ? CamposOidc.FirstOrDefault(c => c.Campo == partes[1]) : null;
    }

    /// <summary>Grupo de una clave (para OIDC incluye el id del proveedor).</summary>
    public static string GrupoDe(string clave) => clave[..clave.LastIndexOf(':')];
}

/// <summary>
/// Fuente de configuración respaldada en la base. Se agrega al final, así que sus valores ganan a los archivos y variables.
/// Se carga después de migrar y se recarga al guardar; IConfiguration avisa a quien observe cambios.
/// </summary>
public sealed class FuenteAjustesBd : IConfigurationSource
{
    public ProveedorAjustesBd Proveedor { get; } = new();
    public IConfigurationProvider Build(IConfigurationBuilder builder) => Proveedor;
}

public sealed class ProveedorAjustesBd : ConfigurationProvider
{
    public void Reemplazar(IDictionary<string, string?> datos)
    {
        Data = new Dictionary<string, string?>(datos, StringComparer.OrdinalIgnoreCase);
        OnReload();
    }

    public bool Contiene(string clave) => Data.ContainsKey(clave);
}

public sealed record AjusteDto(string Clave, string Grupo, string Campo, string Nombre, string Tipo, string? Valor, bool Secreto, bool Configurado,
    string Origen, string? Ayuda, string? Opciones, bool Destino, string? PorDefecto, DateTimeOffset? ModificadoEn, string? EnUso = null);

/// <summary>Lee, valida, cifra y guarda los ajustes; recarga la configuración en caliente.</summary>
public sealed class ServicioAjustes(SgdiDbContext db, IDataProtectionProvider proteccion, IConfiguration config, TimeProvider reloj)
{
    private const string Proposito = "Sgdi.Ajustes.v1";

    public static async Task CargarAsync(IServiceProvider sp, CancellationToken ct = default)
    {
        await using var alcance = sp.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var protector = alcance.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector(Proposito);
        var fuente = alcance.ServiceProvider.GetRequiredService<FuenteAjustesBd>();
        var filas = await db.Ajustes.AsNoTracking().ToListAsync(ct);
        var datos = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in filas)
        {
            try { datos[f.Clave] = f.Cifrado && f.Valor is not null ? protector.Unprotect(f.Valor) : f.Valor; }
            catch (System.Security.Cryptography.CryptographicException) { /* llave de Data Protection perdida: se ignora y se informa en la pantalla */ }
        }
        fuente.Proveedor.Reemplazar(datos);
    }

    public async Task<IReadOnlyList<AjusteDto>> ListarAsync(CancellationToken ct)
    {
        var filas = await db.Ajustes.AsNoTracking().ToDictionaryAsync(a => a.Clave, ct);
        var lista = new List<AjusteDto>();
        foreach (var d in CatalogoAjustes.Fijos) lista.Add(Dto($"{d.Grupo}:{d.Campo}", d, filas));
        var ids = config.GetSection(CatalogoAjustes.PrefijoOidc).GetChildren().Select(c => c.Key)
            .Concat(filas.Keys.Where(k => k.StartsWith(CatalogoAjustes.PrefijoOidc + ":", StringComparison.Ordinal)).Select(k => k.Split(':')[3]))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order();
        foreach (var id in ids)
            foreach (var d in CatalogoAjustes.CamposOidc)
                lista.Add(Dto($"{CatalogoAjustes.PrefijoOidc}:{id}:{d.Campo}", d with { Grupo = $"{CatalogoAjustes.PrefijoOidc}:{id}" }, filas));
        return lista;
    }

    private AjusteDto Dto(string clave, DefinicionAjuste d, Dictionary<string, AjusteIntegracion> filas)
    {
        var valor = config[clave];
        var secreto = d.Tipo == TipoAjuste.Secreto;
        var origen = filas.ContainsKey(clave) ? "Pantalla" : string.IsNullOrEmpty(valor) ? "Sin configurar" : "Archivo del servidor";
        return new AjusteDto(clave, d.Grupo, d.Campo, d.Nombre, d.Tipo.ToString(), secreto ? null : valor, secreto, !string.IsNullOrEmpty(valor), origen,
            d.Ayuda, d.Opciones, d.Destino, d.PorDefecto, filas.TryGetValue(clave, out var f) ? f.ModificadoEn : null,
            string.IsNullOrEmpty(valor) ? EnUso(d, config[$"{CatalogoAjustes.GrupoAzureBlob}:CadenaConexion"]) : null);
    }

    /// <summary>
    /// Valor vigente de un campo vacío que se toma de otro ajuste. Hoy: la cuenta y la URL de Azure Blob cuando vienen dentro
    /// de la cadena de conexión (secreta). Solo se leen AccountName y los puntos de conexión: la clave nunca sale.
    /// </summary>
    internal static string? EnUso(DefinicionAjuste d, string? cadenaAzureBlob)
    {
        if (d.Grupo != CatalogoAjustes.GrupoAzureBlob || d.Campo is not ("Cuenta" or "Url")) return null;
        var partes = PartesCadena(cadenaAzureBlob);
        if (partes.Count == 0) return null;
        partes.TryGetValue("AccountName", out var cuenta);
        if (d.Campo == "Cuenta") return partes.ContainsKey("UseDevelopmentStorage") ? "Emulador local (Azurite)" : cuenta;
        if (partes.TryGetValue("BlobEndpoint", out var url)) return url;
        if (string.IsNullOrEmpty(cuenta)) return null;
        var protocolo = partes.GetValueOrDefault("DefaultEndpointsProtocol", "https");
        return $"{protocolo}://{cuenta}.blob.{partes.GetValueOrDefault("EndpointSuffix", "core.windows.net")}";
    }

    internal static Dictionary<string, string> PartesCadena(string? cadena)
    {
        var r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(cadena)) return r;
        foreach (var parte in cadena.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = parte.IndexOf('=');
            if (i > 0) r[parte[..i]] = parte[(i + 1)..];
        }
        return r;
    }

    /// <summary>Valida un valor según su tipo. Devuelve el mensaje de error o null.</summary>
    public static string? Validar(DefinicionAjuste d, string? valor)
    {
        if (string.IsNullOrEmpty(valor)) return null;
        if (valor.Length > 2000) return "El valor es demasiado largo.";
        return d.Tipo switch
        {
            TipoAjuste.Entero => int.TryParse(valor, out var n) && n is >= 0 and <= 65535 ? null : "Debe ser un número entre 0 y 65535.",
            TipoAjuste.Booleano => valor is "true" or "false" ? null : "Debe ser true o false.",
            TipoAjuste.Lista => d.Opciones!.Split('|').Contains(valor) ? null : $"Opciones válidas: {d.Opciones!.Replace("|", ", ")}.",
            TipoAjuste.Url => Uri.TryCreate(valor, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) && string.IsNullOrEmpty(u.UserInfo)
                ? null : "Debe ser una URL http o https, sin usuario ni contraseña.",
            TipoAjuste.Correo => System.Net.Mail.MailAddress.TryCreate(valor, out _) ? null : "Correo no válido.",
            TipoAjuste.Host => Uri.CheckHostName(valor) is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6 ? null : "Nombre de servidor no válido.",
            // Sin canalizaciones con nombre ni prefijos de dispositivo (\\.\, \\?\), que permiten forzar autenticaciones del servidor.
            TipoAjuste.Ruta => valor.StartsWith(@"\\.\", StringComparison.Ordinal) || valor.StartsWith(@"\\?\", StringComparison.Ordinal) || valor.Contains("pipe", StringComparison.OrdinalIgnoreCase) && valor.StartsWith(@"\\", StringComparison.Ordinal)
                ? "Ruta no admitida." : null,
            _ => null,
        };
    }

    /// <summary>
    /// Guarda un grupo de ajustes. Un secreto vacío conserva el guardado, salvo que cambie el destino del grupo:
    /// entonces hay que volver a escribirlo (nunca se envía un secreto guardado a un destino distinto).
    /// </summary>
    public async Task<(bool Ok, string? Campo, string? Error)> GuardarAsync(IReadOnlyDictionary<string, string?> valores, Guid usuario, CancellationToken ct)
    {
        var defs = new Dictionary<string, DefinicionAjuste>();
        foreach (var (clave, valor) in valores)
        {
            var d = CatalogoAjustes.Buscar(clave);
            if (d is null) return (false, clave, "Este ajuste no se puede modificar desde la pantalla.");
            if (Validar(d, valor?.Trim()) is { } e) return (false, clave, e);
            defs[clave] = d;
        }
        foreach (var grupo in valores.Keys.Select(CatalogoAjustes.GrupoDe).Distinct())
        {
            var destinoCambia = defs.Where(x => CatalogoAjustes.GrupoDe(x.Key) == grupo && x.Value.Destino)
                .Any(x => !string.Equals(config[x.Key] ?? "", valores[x.Key]?.Trim() ?? "", StringComparison.Ordinal));
            if (!destinoCambia) continue;
            var secretos = (grupo.StartsWith(CatalogoAjustes.PrefijoOidc, StringComparison.Ordinal) ? CatalogoAjustes.CamposOidc : CatalogoAjustes.Fijos.Where(f => f.Grupo == grupo))
                .Where(d => d.Tipo == TipoAjuste.Secreto).Select(d => $"{grupo}:{d.Campo}");
            foreach (var s in secretos)
                if (!string.IsNullOrEmpty(config[s]) && (!valores.TryGetValue(s, out var nuevo) || string.IsNullOrEmpty(nuevo)))
                    return (false, s, "Cambió el destino: vuelva a escribir el secreto (no se envía el guardado a otro destino).");
        }
        var protector = proteccion.CreateProtector(Proposito);
        var ahora = reloj.GetUtcNow();
        foreach (var (clave, valorCrudo) in valores)
        {
            var d = defs[clave];
            var valor = valorCrudo?.Trim();
            var fila = await db.Ajustes.FirstOrDefaultAsync(a => a.Clave == clave, ct);
            if (d.Tipo == TipoAjuste.Secreto && string.IsNullOrEmpty(valor)) continue; // vacío = conservar
            // Vacío en un campo normal: si nada lo define, no se guarda (sin filas vacías); si otro origen lo define, se guarda vacío a propósito.
            if (string.IsNullOrEmpty(valor) && string.IsNullOrEmpty(config[clave])) { if (fila is not null) db.Ajustes.Remove(fila); continue; }
            if (fila is null) db.Ajustes.Add(fila = new AjusteIntegracion { Clave = clave });
            fila.Cifrado = d.Tipo == TipoAjuste.Secreto;
            fila.Valor = fila.Cifrado ? protector.Protect(valor!) : valor;
            fila.ModificadoPor = usuario;
            fila.ModificadoEn = ahora;
        }
        await db.SaveChangesAsync(ct);
        return (true, null, null);
    }

    /// <summary>Quita los ajustes guardados en pantalla de un grupo: vuelve a regir lo del archivo del servidor.</summary>
    public async Task<int> QuitarGrupoAsync(string grupo, CancellationToken ct)
        => await db.Ajustes.Where(a => a.Clave.StartsWith(grupo + ":")).ExecuteDeleteAsync(ct);

    public Task RecargarAsync(IServiceProvider sp, CancellationToken ct) => CargarAsync(sp, ct);

    /// <summary>Valores efectivos de un grupo, sobrescritos con los enviados (para probar antes de guardar).</summary>
    public Dictionary<string, string?> Efectivos(string grupo, IReadOnlyDictionary<string, string?>? enviados)
    {
        var defs = grupo.StartsWith(CatalogoAjustes.PrefijoOidc, StringComparison.Ordinal) ? CatalogoAjustes.CamposOidc : CatalogoAjustes.Fijos.Where(f => f.Grupo == grupo).ToList();
        var r = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var destinoCambia = enviados is not null && defs.Where(d => d.Destino)
            .Any(d => enviados.TryGetValue($"{grupo}:{d.Campo}", out var v) && !string.Equals(config[$"{grupo}:{d.Campo}"] ?? "", v?.Trim() ?? "", StringComparison.Ordinal));
        foreach (var d in defs)
        {
            var clave = $"{grupo}:{d.Campo}";
            string? valor = config[clave];
            if (enviados is not null && enviados.TryGetValue(clave, out var nuevo) && !(d.Tipo == TipoAjuste.Secreto && string.IsNullOrEmpty(nuevo))) valor = nuevo?.Trim();
            // Si el destino cambió y no se escribió el secreto, la prueba se hace SIN el secreto guardado.
            else if (d.Tipo == TipoAjuste.Secreto && destinoCambia) valor = null;
            r[d.Campo] = string.IsNullOrEmpty(valor) ? d.PorDefecto : valor;
        }
        return r;
    }
}
