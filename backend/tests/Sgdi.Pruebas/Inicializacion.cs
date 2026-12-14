using System.Runtime.CompilerServices;

namespace Sgdi.Pruebas;

/// <summary>
/// Ajustes globales antes de cualquier prueba. La licencia de QuestPDF la fija la aplicación al arrancar; en las pruebas
/// dependía de qué clase corriera primero, y una prueba de PDF fallaba de forma intermitente (según el orden en la CI).
/// </summary>
internal static class Inicializacion
{
    [ModuleInitializer]
    internal static void Iniciar() => QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
}
