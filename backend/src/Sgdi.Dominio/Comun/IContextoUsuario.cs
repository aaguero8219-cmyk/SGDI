namespace Sgdi.Dominio.Comun;

/// <summary>Quién hace la operación actual y desde dónde. Lo implementa la capa web.</summary>
public interface IContextoUsuario
{
    Guid? UsuarioId { get; }
    string? NombreUsuario { get; }
    Guid? SesionId { get; }
    string? Ip { get; }
    string? Agente { get; }
    string? Correlacion { get; }
}

/// <summary>Contexto vacío para procesos internos (semilla, tareas en segundo plano).</summary>
public sealed class ContextoSistema : IContextoUsuario
{
    public static readonly ContextoSistema Instancia = new();
    public Guid? UsuarioId => null;
    public string? NombreUsuario => "sistema";
    public Guid? SesionId => null;
    public string? Ip => null;
    public string? Agente => null;
    public string? Correlacion => null;
}
