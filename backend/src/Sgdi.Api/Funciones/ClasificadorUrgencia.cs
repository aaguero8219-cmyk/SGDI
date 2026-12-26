using System.Globalization;
using System.Text;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Clasificación de urgencia al ingreso, sin IA externa: reconoce los asuntos que tienen plazos perentorios (recursos de
/// amparo y hábeas corpus, notificaciones judiciales, requerimientos de la Contraloría, la Defensoría o la PRODHAB,
/// emplazamientos) o que la persona marca como urgentes. Devuelve el motivo para mostrarlo a quien lo atiende.
/// </summary>
public static class ClasificadorUrgencia
{
    private static readonly (string Patron, string Motivo)[] Reglas =
    [
        ("recurso de amparo", "Recurso de amparo (plazo perentorio de la Sala Constitucional)"),
        ("habeas corpus", "Hábeas corpus"),
        ("sala constitucional", "Asunto de la Sala Constitucional"),
        ("notificacion judicial", "Notificación judicial"),
        ("juzgado", "Asunto judicial"),
        ("tribunal contencioso", "Asunto del Tribunal Contencioso Administrativo"),
        ("emplazamiento", "Emplazamiento"),
        ("contraloria general", "Requerimiento de la Contraloría General de la República"),
        ("defensoria de los habitantes", "Requerimiento de la Defensoría de los Habitantes"),
        ("prodhab", "Asunto de la Agencia de Protección de Datos"),
        ("plazo de 24 horas", "Plazo de 24 horas"),
        ("plazo de 48 horas", "Plazo de 48 horas"),
        ("urgente", "Marcado como urgente"),
        ("urgencia", "Marcado como urgente"),
    ];

    public static (bool Urgente, string? Motivo) Evaluar(string? asunto, string? texto)
    {
        var a = Normalizar(asunto);
        var t = Normalizar(texto is { Length: > 6000 } ? texto[..6000] : texto);
        foreach (var (patron, motivo) in Reglas)
            if (a.Contains(patron) || (patron is not ("urgente" or "urgencia" or "juzgado") && t.Contains(patron))) return (true, motivo);
        return (false, null);
    }

    private static string Normalizar(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }
}
