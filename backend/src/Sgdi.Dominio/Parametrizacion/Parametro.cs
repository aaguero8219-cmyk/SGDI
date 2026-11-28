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
