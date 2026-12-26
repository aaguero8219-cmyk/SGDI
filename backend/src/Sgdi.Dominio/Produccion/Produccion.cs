using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Produccion;

/// <summary>
/// Plantilla de redacción (oficio, memorando, acta…). El cuerpo admite variables <c>{{nombre}}</c> que el sistema
/// completa al crear el borrador (empresa, fecha, autor, unidad…) o al emitir (consecutivo, fecha de emisión).
/// </summary>
public sealed class Plantilla : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public required string TipoDocumental { get; set; }
    public string NivelAccesoSugerido { get; set; } = NivelesAcceso.Interno;
    public string? AsuntoSugerido { get; set; }
    public required string Cuerpo { get; set; }
    public bool Activa { get; set; } = true;
    /// <summary>Plantilla de Word (.docx) con membrete, estilos y variables {{...}}; vacía = se usa el cuerpo de texto.</summary>
    public ArchivoCifrado? Docx { get; set; }
    /// <summary>Sube cada vez que cambia el .docx (forma parte de la clave de edición del editor de oficina).</summary>
    public int VersionDocx { get; set; }
    /// <summary>
    /// Plantilla «de formulario»: quien redacta llena los datos y escribe solo el cuerpo; el sistema lo inserta con su
    /// formato en el lugar de {{cuerpo}} del documento de Word, con el encabezado y el pie de la plantilla.
    /// </summary>
    public bool SoloCuerpo { get; set; }
    /// <summary>La que se ofrece primero al elegir el tipo documental.</summary>
    public bool Predeterminada { get; set; }
    /// <summary>El documento debe firmarse con firma digital certificada antes de enviarse.</summary>
    public bool RequiereFirma { get; set; } = true;
    /// <summary>Datos propios del tipo documental (JSON: lista de <see cref="CampoPlantilla"/>); cada uno es la variable {{clave}}.</summary>
    public string? Campos { get; set; }
    /// <summary>Fondo del documento (membrete en PDF, convertido del Word que se subió): va detrás del texto en cada página.</summary>
    public ArchivoCifrado? Fondo { get; set; }
    /// <summary>Nombre del archivo que se subió como fondo.</summary>
    public string? FondoNombre { get; set; }
    /// <summary>Área del texto sobre el fondo: márgenes en centímetros «superior;derecho;inferior;izquierdo».</summary>
    public string? FondoMargenes { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Dato que la plantilla pide al redactar. Tipo: Texto, TextoLargo, Fecha, Numero o Lista (con Opciones).</summary>
public sealed record CampoPlantilla(string Clave, string Etiqueta, string Tipo, bool Obligatorio, string? Ayuda = null, IReadOnlyList<string>? Opciones = null);

/// <summary>Destino interno del envío: una unidad o una persona de ella, para trámite o para conocimiento.</summary>
public sealed record DestinoEnvio(Guid UnidadId, Guid? UsuarioId, string Tipo, string? Instruccion);

/// <summary>Destinatario externo que recibe el documento firmado por correo.</summary>
public sealed record CorreoEnvio(string Nombre, string Correo);

/// <summary>Resultado del envío a un destino (interno o por correo).</summary>
public sealed record ResultadoEnvio(string Clave, string Destino, string Via, bool Ok, string? Detalle, DateTimeOffset Fecha);

/// <summary>Archivo cifrado fuera de las versiones de documento (el .docx de un borrador o de una plantilla).</summary>
public sealed class ArchivoCifrado
{
    public required string Proveedor { get; set; }
    public required string Ubicacion { get; set; }
    public required string DekEnvuelta { get; set; }
    public required string KekId { get; set; }
    public required string HuellaSha256 { get; set; }
    public long Tamano { get; set; }
}

public enum EstadoBorrador { Borrador, EnRevision, Devuelto, Aprobado, Emitido, Descartado }

/// <summary>Tipos de evento del historial de revisión de un borrador.</summary>
public static class TiposEventoBorrador
{
    public const string EnvioRevision = "envio_revision";
    public const string EnvioFirma = "envio_firma";
    public const string Aprobacion = "aprobacion";
    public const string Devolucion = "devolucion";
    /// <summary>Quien firma corrigió el documento antes de emitirlo (uno por persona y vuelta; se actualiza al guardar).</summary>
    public const string Correccion = "correccion";
    public const string Emision = "emision";
}

/// <summary>Un cambio puntual hecho por quien firma: el dato, y el valor anterior y el nuevo si son cortos.</summary>
public sealed record CambioBorrador(string Campo, string? Antes, string? Despues);

/// <summary>
/// Historial de revisión de un borrador: envíos, aprobaciones, devoluciones con su comentario, correcciones de quien firma
/// (con lo que cambió) y la emisión. Se agrupa por vuelta (<see cref="Borrador.Ronda"/>).
/// </summary>
public sealed class EventoBorrador : Entidad, IConCreacion
{
    public Guid BorradorId { get; set; }
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public int Ronda { get; set; }
    public required string Tipo { get; set; }
    public string? Texto { get; set; }
    /// <summary>Corrección: lo que cambió (JSON: lista de <see cref="CambioBorrador"/>).</summary>
    public string? Cambios { get; set; }
    /// <summary>Corrección: los datos tal como los dejó el autor antes de la primera corrección de la vuelta (JSON).</summary>
    public string? VersionAutor { get; set; }
    public DateTimeOffset? ActualizadoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Documento en redacción. Al emitirse se genera el PDF, se firma, se cifra y queda como documento registrado.</summary>
public sealed class Borrador : Entidad, IAuditable, IConFechas
{
    public Guid? PlantillaId { get; set; }
    public Plantilla? Plantilla { get; set; }
    public required string Titulo { get; set; }
    public required string TipoDocumental { get; set; }
    public string NivelAcceso { get; set; } = NivelesAcceso.Interno;
    public string? Destinatario { get; set; }
    public string? Asunto { get; set; }
    public string Cuerpo { get; set; } = "";
    public Guid? ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    public Guid? UnidadId { get; set; }
    /// <summary>Área productora principal: la de la unidad del remitente principal (o la elegida si se deja una sola).</summary>
    public Guid? AreaProductoraId { get; set; }
    /// <summary>Las áreas de los demás remitentes, en orden y sin repetir (vacío si hay una sola o si se eligió dejar una sola).</summary>
    public List<Guid> AreasProductorasAdicionales { get; set; } = [];
    /// <summary>Con varios remitentes, la persona eligió dejar una sola área productora.</summary>
    public bool UnaSolaArea { get; set; }
    public Guid? ProcesoProductorId { get; set; }
    public Guid AutorId { get; set; }
    public Usuario? Autor { get; set; }
    public Guid? RevisorId { get; set; }
    public Usuario? Revisor { get; set; }
    /// <summary>Quien firma al emitir (vacío = el autor).</summary>
    public Guid? FirmanteId { get; set; }
    public Usuario? Firmante { get; set; }
    /// <summary>
    /// Remitentes del documento (JSON: lista de ids de usuario), en orden; el primero es el principal y queda también en
    /// <see cref="FirmanteId"/>. Todos firman: uno lo emite y los demás lo firman digitalmente después. Vacío = el firmante o el autor.
    /// </summary>
    public string? Remitentes { get; set; }
    /// <summary>Los remitentes firman digitalmente en el orden de la lista: cada uno recibe el aviso cuando le toca.</summary>
    public bool FirmaEnOrden { get; set; }
    public EstadoBorrador Estado { get; set; } = EstadoBorrador.Borrador;
    /// <summary>Cuándo se descartó: durante el plazo de la papelera la persona autora lo puede recuperar.</summary>
    public DateTimeOffset? DescartadoEn { get; set; }
    public string? ObservacionRevision { get; set; }
    /// <summary>Vuelta de revisión: sube cada vez que el autor lo envía a revisión o a firma (agrupa el historial).</summary>
    public int Ronda { get; set; }
    public DateTimeOffset? EnviadoEn { get; set; }
    public DateTimeOffset? RevisadoEn { get; set; }
    public Guid? DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    /// <summary>Documento recibido al que responde: al emitirse, el documento queda ligado y se atiende lo que tenía pendiente quien responde.</summary>
    public Guid? RespondeAId { get; set; }
    /// <summary>Control de concurrencia optimista: dos personas no se pisan los cambios.</summary>
    public int Revision { get; set; } = 1;
    /// <summary>Documento de Word en redacción (editor de oficina); vacío = el cuerpo es texto simple.</summary>
    public ArchivoCifrado? Docx { get; set; }
    /// <summary>Sube cuando el .docx se reemplaza o se cierra una sesión de edición: forma la clave del editor.</summary>
    public int VersionDocx { get; set; }
    /// <summary>Último guardado del .docx (lo usa el guardado forzado para saber que el editor ya entregó los cambios).</summary>
    public DateTimeOffset? DocxGuardadoEn { get; set; }
    /// <summary>
    /// Cuerpo con formato (HTML depurado) de un borrador de plantilla «de formulario»: el .docx guardado es la plantilla
    /// y el documento se arma al vuelo (datos + cuerpo). Vacío = borrador de texto o de Word libre.
    /// </summary>
    public string? CuerpoHtml { get; set; }
    /// <summary>
    /// Cuerpo trabajado en Word de escritorio (un .docx solo con el cuerpo) de un borrador de formulario. Si lo hay, manda
    /// sobre <see cref="CuerpoHtml"/>: el documento se arma con la plantilla del tipo y este cuerpo.
    /// </summary>
    public ArchivoCifrado? CuerpoWord { get; set; }
    /// <summary>Último guardado del cuerpo desde Word (la pantalla lo usa para saber que llegaron cambios).</summary>
    public DateTimeOffset? CuerpoWordGuardadoEn { get; set; }
    /// <summary>Valores de los datos propios de la plantilla (JSON: clave → valor).</summary>
    public string? Campos { get; set; }
    public bool RequiereFirma { get; set; }
    /// <summary>Destinos internos (JSON: lista de <see cref="DestinoEnvio"/>).</summary>
    public string? Destinos { get; set; }
    /// <summary>Destinatarios externos por correo (JSON: lista de <see cref="CorreoEnvio"/>).</summary>
    public string? Correos { get; set; }
    /// <summary>Resultado del envío (JSON: lista de <see cref="ResultadoEnvio"/>).</summary>
    public string? Envio { get; set; }
    public DateTimeOffset? EnviadoDestinosEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>
/// Firma electrónica de una versión: la huella SHA-256 del archivo, quién firmó, cuándo y con qué autenticación,
/// sellados con la clave de firma del sistema (ECDSA P-256). Cualquiera puede verificarla con el código público.
/// </summary>
public sealed class Firma : Entidad, IAuditable, IConCreacion
{
    public Guid DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    public int VersionNumero { get; set; }
    public Guid FirmanteId { get; set; }
    public required string NombreFirmante { get; set; }
    public string? CargoFirmante { get; set; }
    /// <summary>«Firma» o «Visto bueno».</summary>
    public required string Calidad { get; set; }
    public required string HuellaSha256 { get; set; }
    public required string CodigoVerificacion { get; set; }
    public required string MetodoAutenticacion { get; set; }
    public required string Algoritmo { get; set; }
    public required string ClaveId { get; set; }
    public required string Sello { get; set; }
    public string? Ip { get; set; }
    /// <summary>Si el PDF lleva además una firma PAdES incrustada: sujeto y huella SHA-256 del certificado usado.</summary>
    public string? CertificadoPades { get; set; }
    public string? HuellaCertificadoPades { get; set; }
    public DateTimeOffset FirmadoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }

    /// <summary>Texto canónico que se sella. Cambiar cualquier dato invalida el sello.</summary>
    public string Canonico(string codigoDocumento)
        => $"SGDI-FIRMA|v1|{codigoDocumento}|{VersionNumero}|{HuellaSha256}|{FirmanteId}|{NombreFirmante}|{Calidad}|{MetodoAutenticacion}|{FirmadoEn.UtcDateTime:O}|{CodigoVerificacion}";
}

/// <summary>
/// Modelo personal: un borrador o documento redactado que la persona guardó con un nombre («Informe mensual a Finanzas») para
/// empezar desde él con un clic. Al usarlo se crea un borrador nuevo con su tipo, destinatarios, datos y cuerpo.
/// </summary>
public sealed class ModeloPersonal : Entidad, IConCreacion
{
    public Guid UsuarioId { get; set; }
    public required string Nombre { get; set; }
    public Guid BorradorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
