using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Parametrizacion;

/// <summary>Claves de los parámetros que lee el código. Sus valores se cambian desde la pantalla de parametrización.</summary>
public static class ClavesParametro
{
    public const string NombreSistema = "sistema.nombre";
    public const string NombreEmpresa = "sistema.empresa";
    public const string Lema = "sistema.lema";
    public const string ZonaHoraria = "sistema.zona_horaria";
    public const string ColorPrimario = "marca.color_primario";
    public const string ColorSecundario = "marca.color_secundario";
    public const string ColorMarino = "marca.color_marino";
    public const string ColorMenuFondo = "marca.color_menu_fondo";
    public const string ColorMenuTexto = "marca.color_menu_texto";
    public const string ColorFondo = "marca.color_fondo";
    public const string ColorSuperficie = "marca.color_superficie";
    public const string ColorExito = "marca.color_exito";
    public const string ColorAdvertencia = "marca.color_advertencia";
    public const string ColorError = "marca.color_error";
    public const string LogoUrl = "marca.logo_url";
    public const string TemaPorDefecto = "marca.tema";
    public const string LongitudMinima = "seguridad.contrasena.longitud_minima";
    public const string RequiereMayuscula = "seguridad.contrasena.requiere_mayuscula";
    public const string RequiereNumero = "seguridad.contrasena.requiere_numero";
    public const string RequiereSimbolo = "seguridad.contrasena.requiere_simbolo";
    public const string VigenciaContrasenaDias = "seguridad.contrasena.vigencia_dias";
    public const string IntentosBloqueo = "seguridad.bloqueo.intentos";
    public const string MinutosBloqueo = "seguridad.bloqueo.minutos";
    public const string MinutosToken = "seguridad.sesion.minutos_token";
    public const string HorasRenovacion = "seguridad.sesion.horas_renovacion";
    public const string MinutosInactividad = "seguridad.sesion.minutos_inactividad";
    public const string SesionesSimultaneas = "seguridad.sesion.maximo_simultaneas";
    public const string MfaObligatorio = "seguridad.mfa.obligatorio";
    public const string MfaEmisor = "seguridad.mfa.emisor";
    public const string BitacoraRetencionDias = "bitacora.retencion_dias";
    public const string BitacoraMaxExportacion = "bitacora.exportacion_maxima";
    public const string ProveedorPredeterminado = "almacenamiento.proveedor_predeterminado";
    public const string ProveedorConfidencial = "almacenamiento.proveedor_confidencial";
    public const string ProveedorRestringido = "almacenamiento.proveedor_restringido";
    public const string TamanoMaximoMb = "almacenamiento.tamano_maximo_mb";
    public const string ExtensionesPermitidas = "almacenamiento.extensiones_permitidas";
    public const string RepositorioSecundario = "almacenamiento.repositorio_secundario";
    public const string RepositorioTerciario = "almacenamiento.repositorio_terciario";
    public const string SincronizacionActiva = "almacenamiento.sincronizacion_activa";
    public const string SincronizacionHoraInicio = "almacenamiento.sincronizacion_hora_inicio";
    public const string SincronizacionHoraFin = "almacenamiento.sincronizacion_hora_fin";
    public const string PrefijoDocumento = "documentos.prefijo";
    public const string DigitosDocumento = "documentos.digitos";
    public const string PrefijoExpediente = "expedientes.prefijo";
    public const string DigitosExpediente = "expedientes.digitos";
    public const string FoliosPorTomo = "expedientes.folios_por_tomo";
    public const string RegistrosHacienda = "registros.hacienda";
    public const string ExigirExpediente = "documentos.exigir_expediente";
    public const string PrefijoActa = "archivo.prefijo_acta";
    public const string PrefijoPrestamo = "archivo.prefijo_prestamo";
    public const string DigitosArchivo = "archivo.digitos";
    public const string PrestamoDiasDefecto = "archivo.prestamo_dias_defecto";
    public const string PrestamoDiasMaximo = "archivo.prestamo_dias_maximo";
    public const string DistribucionDiasAtencion = "archivo.distribucion_dias_atencion";
    public const string ExigirRevision = "redaccion.exigir_revision";
    public const string LugarEmision = "redaccion.lugar";
    public const string FirmaExigirMfa = "firma.exigir_mfa";
    public const string UrlVerificacion = "firma.url_verificacion";
    public const string NivelesIndexados = "busqueda.niveles_indexados";
    public const string BusquedaTamanoMaximoMb = "busqueda.tamano_maximo_mb";
    public const string BusquedaOcr = "busqueda.ocr";
    public const string UrlPublica = "sistema.url_publica";
    public const string CorreoHabilitado = "correo.habilitado";
    public const string CorreoRemitenteNombre = "correo.remitente_nombre";
    public const string CorreoResumenDiario = "correo.resumen_diario";
    public const string EscalamientoDias = "bandeja.escalamiento_dias";
    public const string PlazosHabiles = "bandeja.dias_habiles";
    public const string InformeJefaturas = "bandeja.informe_jefaturas";
    public const string InformeDiaSemana = "bandeja.informe_dia";
    public const string PreservacionVerificar = "preservacion.verificar";
    public const string PortalActivo = "portal.activo";
    public const string MarcaAgua = "descargas.marca_agua";
    public const string PortalTitulo = "portal.titulo";
    public const string PortalPresentacion = "portal.presentacion";
    public const string CodigoPais = "descripcion.codigo_pais";
    public const string CodigoInstitucion = "descripcion.codigo_institucion";
    public const string PreservacionCicloDias = "preservacion.ciclo_dias";
    public const string PreservacionMigrarAuto = "preservacion.migrar_automatico";
    public const string PreservacionHora = "preservacion.hora";
    public const string PreservacionInstitucion = "preservacion.institucion";
    public const string CorreoHoraResumen = "correo.hora_resumen";
    public const string OidcOmitirMfaLocal = "seguridad.oidc.omitir_mfa_local";
    public const string PrefijoLote = "archivo.prefijo_lote";
    public const string OcrPaginasMaximas = "busqueda.ocr_paginas_maximas";
    public const string DigitalizacionControlSeparado = "digitalizacion.control_separado";
    public const string ScimRolPorDefecto = "scim.rol_por_defecto";
    public const string ModeloProductor = "archivo.modelo_productor";
    public const string ValidarSerieProductor = "archivo.validar_serie_productor";
    public const string ComiteColegiado = "archivo.comite_colegiado";
    public const string ComiteQuorum = "archivo.comite_quorum";
    public const string TablasRequierenAprobacion = "archivo.tablas_requieren_aprobacion";
    public const string EliminacionRequiereAval = "archivo.eliminacion_requiere_aval";
    public const string TablasRequierenAvalExterno = "archivo.tablas_requieren_aval_externo";
    public const string SolicitudesPlazoInformacion = "solicitudes.plazo_informacion";
    public const string SolicitudesPlazoPeticion = "solicitudes.plazo_peticion";
    public const string SolicitudesPlazoDatos = "solicitudes.plazo_datos";
    public const string SolicitudesProrrogaMaxima = "solicitudes.prorroga_maxima";
    public const string PortalAdjuntosDias = "portal.adjuntos_dias";
    public const string PapeleraDias = "papelera.dias";
    public const string CitasHabilitadas = "citas.habilitadas";
    public const string CitasHorario = "citas.horario";
    public const string CitasMinutos = "citas.minutos";
    public const string CitasCupos = "citas.cupos";
    public const string CitasDias = "citas.dias_adelanto";
    public const string CitasMotivos = "citas.motivos";
    public const string CorreoPruebaDestino = "correo.prueba_destino";
    public const string SolicitudesAvisoDias = "solicitudes.aviso_dias";
    public const string PrefijoSolicitud = "solicitudes.prefijo";
    public const string FirmaDigitalHabilitada = "firma_digital.habilitada";
    public const string FirmaDigitalIngreso = "firma_digital.ingreso";
    public const string FirmaDigitalAvisoIngreso = "firma_digital.aviso_ingreso";
    public const string FirmaDigitalRemota = "firma_digital.remota";
    public const string FirmaDigitalConfirmacionReforzada = "firma_digital.confirmacion_reforzada";
    public const string FirmaDigitalMinutosSesion = "firma_digital.minutos_sesion";
    public const string FirmaDigitalDiasResellado = "firma_digital.dias_resellado";
    public const string FirmaDigitalExigirSello = "firma_digital.exigir_sello";
    public const string FirmaDigitalMostrarIdentificacion = "firma_digital.mostrar_identificacion";
    public const string FirmaDigitalVersionAgente = "firma_digital.version_agente";
    public const string RubricaIngreso = "firma_digital.rubrica_ingreso";
    public const string RubricaFirma = "firma_digital.rubrica_firma";
    public const string RubricaPortal = "firma_digital.rubrica_portal";
    public const string IngresoSoloFirmaDigital = "seguridad.ingreso_solo_firma_digital";
    public const string IngresoFirmaRoles = "seguridad.ingreso_firma_roles";
    public const string IngresoFirmaUnidades = "seguridad.ingreso_firma_unidades";
    public const string IngresoFirmaDesde = "seguridad.ingreso_firma_desde";
    public const string ScimIdentificacion = "seguridad.scim_identificacion";
    public const string FilasPorPagina = "interfaz.filas_por_pagina";
    public const string FormatoFecha = "interfaz.formato_fecha";
    public const string ResumenIngreso = "interfaz.resumen_ingreso";
    public const string AltaCompletada = "sistema.alta_completada";
    public const string TeamsWebhook = "m365.teams_webhook";
    public const string TeamsAvisos = "m365.teams_avisos";
}

public interface IServicioParametros
{
    Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default);
    Task<string?> TextoAsync(string clave, CancellationToken ct = default);
    Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default);
    Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default);
    void Invalidar();
}

/// <summary>Lee los parámetros con caché en memoria (se invalida al modificarlos).</summary>
public sealed class ServicioParametros(IServiceScopeFactory fabrica, IMemoryCache cache) : IServicioParametros
{
    private const string Llave = "parametros:todos";

    public async Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default)
    {
        var r = await cache.GetOrCreateAsync(Llave, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            await using var alcance = fabrica.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            var lista = await db.Parametros.AsNoTracking().ToListAsync(ct);
            return (IReadOnlyDictionary<string, Parametro>)lista.ToDictionary(p => p.Clave);
        });
        return r!;
    }

    public async Task<string?> TextoAsync(string clave, CancellationToken ct = default)
    {
        var t = await TodosAsync(ct);
        return t.TryGetValue(clave, out var p) ? (p.Valor ?? p.ValorPorDefecto) : null;
    }

    public async Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default)
        => int.TryParse(await TextoAsync(clave, ct), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : porDefecto;

    public async Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default)
        => bool.TryParse(await TextoAsync(clave, ct), out var v) ? v : porDefecto;

    public void Invalidar() => cache.Remove(Llave);

    /// <summary>Valida un valor según el tipo y los límites del parámetro. Devuelve el mensaje de error o null.</summary>
    public static string? Validar(Parametro p, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        switch (p.Tipo)
        {
            case TipoParametro.Entero:
                if (!int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return "Debe ser un número entero.";
                if (p.Minimo is { } min && n < min) return $"El mínimo es {min}.";
                if (p.Maximo is { } max && n > max) return $"El máximo es {max}.";
                break;
            case TipoParametro.Decimal:
                if (!decimal.TryParse(valor, NumberStyles.Number, CultureInfo.InvariantCulture, out _)) return "Debe ser un número.";
                break;
            case TipoParametro.Booleano:
                if (!bool.TryParse(valor, out _)) return "Debe ser verdadero o falso.";
                break;
            case TipoParametro.Color:
                if (!System.Text.RegularExpressions.Regex.IsMatch(valor, "^#[0-9a-fA-F]{6}$")) return "Debe ser un color #RRGGBB.";
                break;
            case TipoParametro.Lista:
                if (!(p.Opciones ?? "").Split('|').Contains(valor)) return "Valor fuera de las opciones permitidas.";
                break;
            case TipoParametro.Url:
                if (!Uri.TryCreate(valor, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return "Debe ser una URL http(s).";
                break;
            case TipoParametro.Correo:
                if (!System.Net.Mail.MailAddress.TryCreate(valor, out _)) return "Correo no válido.";
                break;
            case TipoParametro.Json:
                try { using var _ = System.Text.Json.JsonDocument.Parse(valor); } catch (System.Text.Json.JsonException) { return "JSON no válido."; }
                break;
            case TipoParametro.Texto:
                if (p.Maximo is { } largo && valor.Length > largo) return $"Máximo {largo} caracteres.";
                break;
        }
        return null;
    }
}

/// <summary>
/// Extensiones de archivo que se aceptan al subir. Si el parámetro queda vacío rige la lista predeterminada (no «todo permitido»), y los
/// tipos ejecutables o con contenido activo se rechazan siempre, aunque alguien los agregue al parámetro.
/// </summary>
public static class ExtensionesArchivo
{
    public const string Predeterminadas = "pdf,docx,doc,xlsx,xls,pptx,odt,ods,txt,csv,png,jpg,jpeg,tif,tiff,xml,zip,msg,eml";

    public static readonly IReadOnlySet<string> Prohibidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "exe", "dll", "com", "scr", "msi", "msp", "bat", "cmd", "ps1", "psm1", "vbs", "vbe", "js", "jse", "wsf", "wsh", "hta", "jar",
        "sh", "cpl", "lnk", "reg", "html", "htm", "xhtml", "svg", "mht", "mhtml", "php", "asp", "aspx", "jsp", "py", "pl", "rb",
    };

    public static async Task<string[]> PermitidasAsync(this IServicioParametros parametros, CancellationToken ct = default)
        => Filtrar(await parametros.TextoAsync(ClavesParametro.ExtensionesPermitidas, ct));

    public static string[] Filtrar(string? csv)
    {
        var lista = (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.TrimStart('.').ToLowerInvariant()).Where(e => e.Length > 0 && !Prohibidas.Contains(e)).Distinct().ToArray();
        return lista.Length > 0 ? lista : Predeterminadas.Split(',');
    }
}
