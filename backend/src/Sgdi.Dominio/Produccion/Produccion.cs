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
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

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
    public Guid? AreaProductoraId { get; set; }
    public Guid? ProcesoProductorId { get; set; }
    public Guid AutorId { get; set; }
    public Usuario? Autor { get; set; }
    public Guid? RevisorId { get; set; }
    public Usuario? Revisor { get; set; }
    /// <summary>Quien firma al emitir (vacío = el autor).</summary>
    public Guid? FirmanteId { get; set; }
    public Usuario? Firmante { get; set; }
    public EstadoBorrador Estado { get; set; } = EstadoBorrador.Borrador;
    public string? ObservacionRevision { get; set; }
    public DateTimeOffset? EnviadoEn { get; set; }
    public DateTimeOffset? RevisadoEn { get; set; }
    public Guid? DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    /// <summary>Control de concurrencia optimista: dos personas no se pisan los cambios.</summary>
    public int Revision { get; set; } = 1;
    /// <summary>Documento de Word en redacción (editor de oficina); vacío = el cuerpo es texto simple.</summary>
    public ArchivoCifrado? Docx { get; set; }
    /// <summary>Sube cuando el .docx se reemplaza o se cierra una sesión de edición: forma la clave del editor.</summary>
    public int VersionDocx { get; set; }
    /// <summary>Último guardado del .docx (lo usa el guardado forzado para saber que el editor ya entregó los cambios).</summary>
    public DateTimeOffset? DocxGuardadoEn { get; set; }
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
