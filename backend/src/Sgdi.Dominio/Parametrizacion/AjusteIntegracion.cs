namespace Sgdi.Dominio.Parametrizacion;

/// <summary>
/// Ajuste de una integración (correo, almacenamiento, proveedores de identidad, firma digital) guardado desde la pantalla.
/// Tiene prioridad sobre los archivos de configuración del servidor. Los secretos se guardan cifrados y nunca se devuelven.
/// </summary>
public sealed class AjusteIntegracion
{
    /// <summary>Clave de configuración, por ejemplo «Correo:Smtp:Servidor».</summary>
    public required string Clave { get; set; }
    /// <summary>Valor en claro, o el valor cifrado (Data Protection) cuando <see cref="Cifrado"/> es verdadero.</summary>
    public string? Valor { get; set; }
    public bool Cifrado { get; set; }
    public Guid? ModificadoPor { get; set; }
    public DateTimeOffset ModificadoEn { get; set; }
}
