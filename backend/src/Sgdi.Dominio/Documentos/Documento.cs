using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Documentos;

public enum EstadoExpediente { Abierto, Cerrado }

public enum EstadoDocumento { Registrado, Anulado, Eliminado }

/// <summary>
/// Papeleras de un documento borrado (solo los que no tienen valor de registro): <c>Papelera</c> la ve y restaura quien lo borró;
/// <c>Administracion</c> (la segunda) solo la administración, que lo recupera o lo elimina definitivamente (<c>Eliminado</c>).
/// Fuera de <c>Ninguna</c>, el documento no aparece en ninguna consulta del sistema.
/// </summary>
public enum UbicacionPapelera { Ninguna, Papelera, Administracion, Eliminado }

/// <summary>Niveles de acceso (códigos del catálogo «nivel_acceso»). Definen quién puede ver un documento.</summary>
public static class NivelesAcceso
{
    public const string Publico = "PUB";
    public const string Interno = "INT";
    public const string Confidencial = "CON";
    public const string Restringido = "RES";
}

/// <summary>Agrupación de documentos de un mismo trámite o asunto.</summary>
public sealed class Expediente : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Titulo { get; set; }
    public string? Descripcion { get; set; }
    /// <summary>Código de la serie documental (catálogo «serie_documental»).</summary>
    public string? Serie { get; set; }
    public string NivelAcceso { get; set; } = NivelesAcceso.Interno;
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    /// <summary>Expediente modelo con que se abrió: define los documentos que debe reunir.</summary>
    public Guid? ModeloId { get; set; }
    public Guid? ResponsableId { get; set; }
    public Usuario? Responsable { get; set; }
    public EstadoExpediente Estado { get; set; } = EstadoExpediente.Abierto;
    public DateTimeOffset? CerradoEn { get; set; }
    /// <summary>Fase del ciclo de vida según la tabla de retención de su serie.</summary>
    public FaseArchivo Fase { get; set; } = FaseArchivo.Gestion;
    public DateTimeOffset? TransferidoEn { get; set; }
    /// <summary>Retención por orden legal o administrativa: impide transferirlo o eliminarlo mientras esté activa.</summary>
    public bool BloqueoLegal { get; set; }
    public string? MotivoBloqueo { get; set; }
    /// <summary>Declaratoria de valor científico-cultural: se conserva siempre y no se puede eliminar.</summary>
    public bool DeclaratoriaValor { get; set; }
    public string? DeclaratoriaNumero { get; set; }
    public DateOnly? DeclaratoriaFecha { get; set; }
    /// <summary>Identificador en el sistema anterior (migración): evita importar dos veces lo mismo.</summary>
    public string? ReferenciaMigracion { get; set; }
    /// <summary>Área productora (estructura orgánica) y proceso productor, según el modelo que eligió la organización.</summary>
    public Guid? AreaProductoraId { get; set; }
    public Sgdi.Dominio.Archivo.NodoProductor? AreaProductora { get; set; }
    public Guid? ProcesoProductorId { get; set; }
    public Sgdi.Dominio.Archivo.NodoProductor? ProcesoProductor { get; set; }
    /// <summary>El expediente tiene además carpeta en papel; su ubicación topográfica actual.</summary>
    public bool TieneFisico { get; set; }
    public Guid? UbicacionId { get; set; }
    public UbicacionFisica? Ubicacion { get; set; }
    /// <summary>Documento que guarda el índice electrónico firmado (cada regeneración es una versión nueva).</summary>
    public Guid? IndiceDocumentoId { get; set; }
    /// <summary>Fecha del evento que inicia el plazo de retención (si la serie lo define) y quién la registró.</summary>
    public DateOnly? FechaEvento { get; set; }
    public Guid? EventoRegistradoPor { get; set; }
    public string? EventoNota { get; set; }
    /// <summary>Sistema conectado que abrió el expediente y clave de su trámite (archivado automático).</summary>
    public Guid? SistemaOrigenId { get; set; }
    public string? ClaveExterna { get; set; }
    /// <summary>Organización externa a la que pertenece el asunto (p. ej. una municipalidad): sus personas autorizadas lo consultan en el portal.</summary>
    public Guid? EnteExternoId { get; set; }
    public Sgdi.Dominio.Parametrizacion.EnteExterno? EnteExterno { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<Documento> Documentos { get; set; } = [];
    public List<PermisoRecurso> Permisos { get; set; } = [];
}

/// <summary>Documento registrado. Su contenido vive cifrado en el proveedor de almacenamiento, por versiones.</summary>
public sealed class Documento : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    /// <summary>
    /// Número oficial del documento emitido según la numeración de su tipo documental y su unidad
    /// (OFI: «DTI-OFI-0001-2026»). El código de registro (<see cref="Codigo"/>) sigue siendo el interno.
    /// </summary>
    public string? NumeroOficial { get; set; }
    public required string Titulo { get; set; }
    public string? Asunto { get; set; }
    /// <summary>Códigos de catálogo: tipo_documental, nivel_acceso, soporte, canal_recepcion.</summary>
    public required string TipoDocumental { get; set; }
    public string NivelAcceso { get; set; } = NivelesAcceso.Interno;
    public string Soporte { get; set; } = "ELE";
    public string? CanalRecepcion { get; set; }
    /// <summary>«De» de la correspondencia: persona interna o ente externo (texto «Nombre, Cargo, Unidad»).</summary>
    public string? Remitente { get; set; }
    /// <summary>Número que el remitente le dio a su documento (p. ej. «DFOE-0123-2026»): sirve para detectar registros repetidos.</summary>
    public string? NumeroRemitente { get; set; }
    /// <summary>«Para» de la correspondencia: una o varias personas o entes, separados por «; ».</summary>
    public string? Destinatario { get; set; }
    /// <summary>
    /// Si es correspondencia: entonces lleva «De» (<see cref="Remitente"/>) y «Para» (<see cref="Destinatario"/>).
    /// Nulo solo en documentos registrados antes de esta regla que no se pudo deducir: quedan con datos incompletos.
    /// </summary>
    public bool? EsCorrespondencia { get; set; }
    /// <summary>Unidades a las que va dirigido (al menos una). Un documento interno sin destinatario va a su propia unidad.</summary>
    public List<Guid> UnidadesDestino { get; set; } = [];
    /// <summary>Tiene lo que todo documento exige (<see cref="ReglasDocumento.Faltantes(Documento)"/>); se recalcula al guardar.</summary>
    public bool DatosCompletos { get; set; }
    public DateOnly? FechaDocumento { get; set; }
    public string? PalabrasClave { get; set; }
    public Guid? ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    /// <summary>Número de orden dentro del expediente (foliado). No se reutiliza aunque el documento salga del expediente.</summary>
    public int? Folio { get; set; }
    /// <summary>Serie del cuadro de clasificación, para aplicar la retención a documentos sueltos (sin expediente).</summary>
    public string? Serie { get; set; }
    public FaseArchivo Fase { get; set; } = FaseArchivo.Gestion;
    public DateTimeOffset? TransferidoEn { get; set; }
    public bool BloqueoLegal { get; set; }
    public string? MotivoBloqueo { get; set; }
    /// <summary>Declaratoria de valor científico-cultural: se conserva siempre y no se puede eliminar.</summary>
    public bool DeclaratoriaValor { get; set; }
    public string? DeclaratoriaNumero { get; set; }
    public DateOnly? DeclaratoriaFecha { get; set; }
    /// <summary>Versión pública: copia con datos tachados de otro documento (su origen, versión y fundamento).</summary>
    /// <summary>Sistema conectado que envió el documento y su referencia en ese sistema (archivado automático, idempotente).</summary>
    public Guid? SistemaOrigenId { get; set; }
    public string? ReferenciaExterna { get; set; }
    public List<DocumentoMetadato> Metadatos { get; set; } = [];
    public Guid? DocumentoOrigenId { get; set; }
    /// <summary>Documento al que este responde (respuesta redactada desde el botón «Responder»).</summary>
    public Guid? RespondeAId { get; set; }
    /// <summary>Huella de la clave con la que quien lo presentó consulta su estado en el portal, sin cuenta (correspondencia recibida).</summary>
    public string? ClaveConsultaHuella { get; set; }
    /// <summary>Correo de quien lo presentó, para avisarle cuando cambie el estado (solo si lo pidió en la ventanilla).</summary>
    public string? CorreoSeguimiento { get; set; }
    /// <summary>Último estado del que se le avisó (Recibido, EnTramite, Atendido, Respondido).</summary>
    public string? EstadoAvisado { get; set; }
    /// <summary>Correo capturado del que este documento es un adjunto.</summary>
    public Guid? CorreoOrigenId { get; set; }
    public int? VersionOrigen { get; set; }
    public string? FundamentoTachado { get; set; }
    public int? MarcasTachado { get; set; }
    /// <summary>Identificador en el sistema anterior (migración): evita importar dos veces lo mismo.</summary>
    public string? ReferenciaMigracion { get; set; }
    /// <summary>Área productora (estructura orgánica) y proceso productor, según el modelo que eligió la organización.</summary>
    public Guid? AreaProductoraId { get; set; }
    public Sgdi.Dominio.Archivo.NodoProductor? AreaProductora { get; set; }
    /// <summary>Otras áreas productoras (documentos con varios remitentes de distintas áreas); la principal es <see cref="AreaProductoraId"/>.</summary>
    public List<Guid> AreasProductorasAdicionales { get; set; } = [];
    public Guid? ProcesoProductorId { get; set; }
    public Sgdi.Dominio.Archivo.NodoProductor? ProcesoProductor { get; set; }
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    public EstadoDocumento Estado { get; set; } = EstadoDocumento.Registrado;
    public string? MotivoAnulacion { get; set; }
    /// <summary>Cuándo y quién lo anuló: durante el plazo de la papelera se puede restaurar.</summary>
    public DateTimeOffset? AnuladoEn { get; set; }
    public Guid? AnuladoPorId { get; set; }
    /// <summary>Papelera en la que está (si se borró) y quién lo llevó a cada una.</summary>
    public UbicacionPapelera EnPapelera { get; set; } = UbicacionPapelera.Ninguna;
    public DateTimeOffset? BorradoEn { get; set; }
    public Guid? BorradoPorId { get; set; }
    public string? MotivoBorrado { get; set; }
    public DateTimeOffset? SegundaPapeleraEn { get; set; }
    public Guid? SegundaPapeleraPorId { get; set; }
    public DateTimeOffset? EliminadoDefinitivoEn { get; set; }
    public Guid? EliminadoDefinitivoPorId { get; set; }
    public Guid CreadoPor { get; set; }
    public Usuario? Creador { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<VersionDocumento> Versiones { get; set; } = [];
    public List<Distribucion> Distribuciones { get; set; } = [];
    public List<PermisoRecurso> Permisos { get; set; } = [];
    /// <summary>Si está activo, también aplican los permisos explícitos de su expediente.</summary>
    public bool HeredaPermisos { get; set; } = true;
}

/// <summary>
/// Lo que todo documento debe tener: tipo documental, unidad productora, al menos una unidad destino y la indicación de
/// si es correspondencia; si lo es, también el «De» y el «Para». Las pantallas lo exigen al registrar y al editar; las vías
/// automáticas (sistemas conectados, migración, digitalización por lote) reciben valores por omisión al crear.
/// </summary>
public static class ReglasDocumento
{
    public const string TipoDocumental = "Tipo documental";
    public const string UnidadProductora = "Unidad productora";
    public const string UnidadDestino = "Unidad destino";
    public const string Correspondencia = "Indicar si es correspondencia";
    public const string De = "De (remitente)";
    public const string Para = "Para (destinatario)";

    public static IReadOnlyList<string> Faltantes(Documento d) =>
        Faltantes(d.TipoDocumental, d.AreaProductoraId ?? d.ProcesoProductorId, d.UnidadesDestino, d.EsCorrespondencia, d.Remitente, d.Destinatario);

    public static IReadOnlyList<string> Faltantes(string? tipo, Guid? productor, IReadOnlyCollection<Guid>? destinos, bool? correspondencia, string? de, string? para)
    {
        var f = new List<string>();
        if (string.IsNullOrWhiteSpace(tipo)) f.Add(TipoDocumental);
        if (productor is null) f.Add(UnidadProductora);
        if (destinos is not { Count: > 0 }) f.Add(UnidadDestino);
        if (correspondencia is null) f.Add(Correspondencia);
        else if (correspondencia.Value)
        {
            if (string.IsNullOrWhiteSpace(de)) f.Add(De);
            if (string.IsNullOrWhiteSpace(para)) f.Add(Para);
        }
        return f;
    }

    /// <summary>
    /// Valores por omisión de un documento nuevo que llega por una vía automática: su propia unidad como destino y «no es
    /// correspondencia». Lo que la pantalla o el sistema indicó se respeta.
    /// </summary>
    public static void CompletarAlCrear(Documento d)
    {
        if (d.UnidadesDestino.Count == 0 && d.UnidadId is { } u) d.UnidadesDestino = [u];
        d.EsCorrespondencia ??= false;
    }

    public static void Recalcular(Documento d) => d.DatosCompletos = Faltantes(d).Count == 0;
}

/// <summary>
/// Una versión del archivo. Se guarda cifrada con su propia clave (DEK), que a su vez se guarda envuelta con la
/// clave maestra (KEK) indicada en <see cref="KekId"/>: rotar la KEK no obliga a recifrar los archivos.
/// </summary>
public sealed class VersionDocumento : Entidad, IAuditable, IConCreacion
{
    public Guid DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    public int Numero { get; set; }
    public required string NombreArchivo { get; set; }
    public required string TipoContenido { get; set; }
    public long Tamano { get; set; }
    /// <summary>SHA-256 del contenido original (en claro): prueba de integridad al descargar.</summary>
    public required string HuellaSha256 { get; set; }
    public required string Proveedor { get; set; }
    public required string Ubicacion { get; set; }
    [Sensible] public required string DekEnvuelta { get; set; }
    public required string KekId { get; set; }
    public string Algoritmo { get; set; } = "AES-256-GCM/1MiB";
    public string? Comentario { get; set; }
    /// <summary>Páginas del archivo (PDF o imagen), calculadas al indexar o al foliar; vacío si no se conocen.</summary>
    public int? Paginas { get; set; }
    /// <summary>Destrucción criptográfica: se borró el objeto cifrado y su clave (DEK). El contenido es irrecuperable.</summary>
    public DateTimeOffset? DestruidaEn { get; set; }
    /// <summary>Formato identificado por su firma interna: identificador PRONOM (PUID), nombre, versión y riesgo de obsolescencia.</summary>
    [SinAuditoria] public string? FormatoPuid { get; set; }
    [SinAuditoria] public string? FormatoNombre { get; set; }
    [SinAuditoria] public string? FormatoVersion { get; set; }
    [SinAuditoria] public string? FormatoRiesgo { get; set; }
    /// <summary>Última verificación de integridad (descifrado, autenticación y huella) y su resultado.</summary>
    [SinAuditoria] public DateTimeOffset? VerificadaEn { get; set; }
    [SinAuditoria] public bool? Integra { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Numeración oficial de un tipo documental. La fila sin unidad es la regla del tipo (identificador, formato y dígitos);
/// las filas con unidad solo cambian el identificador para esa unidad. El contador es por tipo, unidad y año.
/// </summary>
public sealed class NumeracionDocumental : Entidad, IAuditable, IConFechas
{
    /// <summary>Código del tipo documental (catálogo tipo_documental).</summary>
    public required string TipoDocumental { get; set; }
    /// <summary>Unidad a la que aplica el identificador propio; null en la regla del tipo.</summary>
    public Guid? UnidadId { get; set; }
    /// <summary>Siglas del tipo (regla del tipo) o identificador propio de la unidad para el tipo (fila de unidad).</summary>
    public string? Identificador { get; set; }
    /// <summary>Formato con {id}, {unidad}, {tipo}, {numero} y {anio}; siempre termina con el año.</summary>
    public string? Formato { get; set; }
    public int? Digitos { get; set; }
    public bool Activa { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Consecutivo atómico por clave y año (DOC-2026-000001, EXP-2026-0001).</summary>
public sealed class Consecutivo
{
    public required string Clave { get; set; }
    public int Anio { get; set; }
    public long Ultimo { get; set; }
}

/// <summary>Metadato propio del sistema que envió el documento (número de trámite, identificación…).</summary>
public sealed class DocumentoMetadato
{
    public Guid DocumentoId { get; set; }
    public required string Clave { get; set; }
    public required string Valor { get; set; }
}

/// <summary>
/// Copia de una versión en un repositorio fuera de línea (secundario o terciario). El objeto es el mismo archivo cifrado
/// del repositorio principal, copiado byte a byte en la misma ubicación: sin la clave de la versión no sirve de nada.
/// </summary>
public sealed class ReplicaVersion
{
    public Guid VersionId { get; set; }
    public required string Proveedor { get; set; }
    public DateTimeOffset CopiadaEn { get; set; }
    public long Tamano { get; set; }
}
