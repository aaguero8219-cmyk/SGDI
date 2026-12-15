namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>Grupo de avisos que la persona puede activar o desactivar por correo (la campana los muestra siempre).</summary>
public sealed record CategoriaAviso(string Codigo, string Nombre, string Descripcion, string Color, bool Obligatoria, IReadOnlyList<string> Prefijos);

/// <summary>
/// Catálogo de los avisos del sistema. El tipo de cada aviso (<c>distribucion.recibida</c>, <c>borrador.firma</c>…) se asigna a
/// una categoría por su prefijo. Los avisos de seguridad son obligatorios: siempre salen por correo si el envío está habilitado.
/// </summary>
public static class CatalogoAvisos
{
    public const string Seguridad = "seguridad";

    public static readonly IReadOnlyList<CategoriaAviso> Categorias =
    [
        new("bandeja", "Bandeja y trámites", "Documentos que le distribuyen, devoluciones, atenciones y solicitudes asignadas.", "#1e4fd8",
            false, ["distribucion.", "solicitud.", "delegacion."]),
        new("redaccion", "Redacción y firma", "Borradores que debe revisar o firmar, devoluciones, emisión y envío de documentos.", "#6d4bd8",
            false, ["borrador.", "documento."]),
        new("flujos", "Flujos de trabajo", "Tareas de flujo asignadas y flujos finalizados.", "#0d7680", false, ["flujo."]),
        new("prestamos", "Préstamos", "Solicitudes de préstamo, aprobaciones, rechazos y vencimientos.", "#946200", false, ["prestamo."]),
        new("accesos", "Accesos compartidos", "Documentos o expedientes que se comparten con usted y accesos por tipo documental.", "#126f50",
            false, ["acceso."]),
        new("archivo", "Gestión de archivo", "Expedientes, tablas de plazos, comité, actas de disposición y transferencias.", "#3e4f70",
            false, ["expediente.", "plazos.", "comite.", "acta.", "transferencia."]),
        new("digitalizacion", "Digitalización", "Lotes de captura y digitalización.", "#5a3cc4", false, ["lote.", "digitalizacion."]),
        new("sistema", "Administración del sistema", "Alertas de preservación, almacenamiento e integraciones.", "#b45309",
            false, ["preservacion.", "almacenamiento.", "integracion.", "correo."]),
        new("resumen", "Resumen diario", "Un correo por la mañana con sus pendientes vencidos o por vencer.", "#1d4ed8", false, ["resumen."]),
        new(Seguridad, "Seguridad de la cuenta", "Ingresos, cambios de contraseña, verificación en dos pasos, bloqueos y cambios de roles. " +
            "Siempre se envían: es su forma de enterarse si alguien más usa su cuenta.", "#b03030", true, ["seguridad."]),
    ];

    private static readonly CategoriaAviso General = new("general", "Avisos generales", "Otros avisos del sistema.", "#1e4fd8", false, []);

    /// <summary>Categoría de un tipo de aviso (por prefijo); los desconocidos van a «general».</summary>
    public static CategoriaAviso De(string tipo) =>
        Categorias.FirstOrDefault(c => c.Prefijos.Any(p => tipo.StartsWith(p, StringComparison.Ordinal))) ?? General;

    /// <summary>true si el aviso debe salir por correo según las preferencias de la persona.</summary>
    public static bool VaPorCorreo(string tipo, bool notificarPorCorreo, IReadOnlyCollection<string> desactivadas)
    {
        var c = De(tipo);
        if (c.Obligatoria) return true;
        return notificarPorCorreo && !desactivadas.Contains(c.Codigo);
    }
}
