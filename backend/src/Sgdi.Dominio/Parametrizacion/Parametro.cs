using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Parametrizacion;

public enum TipoParametro { Texto, Entero, Decimal, Booleano, Color, Lista, Json, Url, Correo }

/// <summary>Parámetro del sistema. Todo comportamiento configurable vive aquí, no en el código.</summary>
public sealed class Parametro : IAuditable, IConFechas
{
    public required string Clave { get; set; }
    public required string Grupo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public TipoParametro Tipo { get; set; }
    public string? Valor { get; set; }
    public string? ValorPorDefecto { get; set; }
    /// <summary>Para <see cref="TipoParametro.Lista"/>: opciones separadas por «|».</summary>
    public string? Opciones { get; set; }
    public int? Minimo { get; set; }
    public int? Maximo { get; set; }
    public bool Editable { get; set; } = true;
    /// <summary>Visible sin sesión (marca, nombre del sistema). Nunca marcar datos sensibles.</summary>
    public bool Publico { get; set; }
    public int Orden { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Elemento de una lista de valores parametrizable (tipos documentales, niveles, etc.).</summary>
public sealed class ElementoCatalogo : Entidad, IAuditable, IConFechas
{
    public required string Catalogo { get; set; }
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public string? Color { get; set; }
    /// <summary>Tipos documentales: plazo de atención sugerido, en días hábiles, al distribuir o asignar uno de este tipo.</summary>
    public int? PlazoDias { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Opción del menú lateral. El menú que ve cada persona sale de aquí filtrado por sus permisos.</summary>
public sealed class OpcionMenu : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Titulo { get; set; }
    public required string Grupo { get; set; }
    public required string Ruta { get; set; }
    public string Icono { get; set; } = "circle";
    public int Orden { get; set; }
    /// <summary>Permiso requerido; nulo = visible para cualquier persona autenticada.</summary>
    public string? Permiso { get; set; }
    public bool Activa { get; set; } = true;
    /// <summary>Módulo aún no construido: se muestra con la etiqueta «Próximamente».</summary>
    public bool EnConstruccion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>
/// Ente externo (institución, empresa o persona fuera de la organización) que envía o recibe correspondencia.
/// Alimenta el remitente y los destinatarios al registrar o redactar documentos, junto con las personas internas.
/// </summary>
public sealed class EnteExterno : Entidad, IAuditable, IConFechas
{
    /// <summary>Nombre de la institución, empresa u organización (o de la persona, si es un particular).</summary>
    public required string Nombre { get; set; }
    public string? Siglas { get; set; }
    /// <summary>Cédula jurídica o física.</summary>
    public string? Identificacion { get; set; }
    /// <summary>Persona de contacto o titular a quien se dirige la correspondencia.</summary>
    public string? Contacto { get; set; }
    public string? Cargo { get; set; }
    public string? Correo { get; set; }
    public string? Telefono { get; set; }
    public string? Direccion { get; set; }
    /// <summary>Clase de ente (ver <see cref="TiposEnteExterno"/>): municipalidad, concejo municipal de distrito, institución pública…</summary>
    public string? Tipo { get; set; }
    public string? Provincia { get; set; }
    public string? Canton { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }

    /// <summary>Cómo se escribe como remitente o destinatario: «Contacto, Cargo, Organización».</summary>
    public string Texto() => string.Join(", ", new[] { Contacto, Cargo, Nombre }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));
}

/// <summary>Clases de ente externo. Los gobiernos locales (municipalidades y concejos municipales de distrito) pueden recibir permisos de lectura en el portal.</summary>
public static class TiposEnteExterno
{
    public const string Municipalidad = "municipalidad";
    public const string ConcejoDistrito = "concejo_distrito";
    public const string InstitucionPublica = "institucion_publica";
    public const string Empresa = "empresa";
    public const string Organizacion = "organizacion";
    public const string Persona = "persona";

    public static readonly IReadOnlyDictionary<string, string> Nombres = new Dictionary<string, string>
    {
        [Municipalidad] = "Municipalidad", [ConcejoDistrito] = "Concejo municipal de distrito", [InstitucionPublica] = "Institución pública",
        [Empresa] = "Empresa", [Organizacion] = "Organización sin fines de lucro", [Persona] = "Persona física",
    };

    public static bool Valido(string? t) => t is null || Nombres.ContainsKey(t);
}
