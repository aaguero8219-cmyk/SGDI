using Sgdi.Dominio.Archivo;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>Avisos de la bandeja con las variables de su plantilla (título y mensaje armados quedan de respaldo).</summary>
public static class AvisosBandeja
{
    private static string Fecha(DateOnly d) => d.ToString("dd/MM/yyyy");

    public static Aviso Recibida(string documento, TipoDistribucion tipo, string? instruccion, DateOnly? limite, string? enviadoPor)
    {
        var tipoEnvio = tipo == TipoDistribucion.Tramite ? "Para trámite" : "Copia para su información";
        var indicacion = instruccion ?? (limite is { } fl ? $"Atender antes del {Fecha(fl)}." : "Revíselo en su bandeja.");
        return new Aviso("distribucion.recibida", $"{tipoEnvio}: {documento}", indicacion, "/bandeja", Datos: new Dictionary<string, string?>
        {
            ["documento"] = documento, ["tipo_envio"] = tipoEnvio, ["indicacion"] = indicacion,
            ["fecha_limite"] = limite is { } l ? Fecha(l) : null, ["enviado_por"] = enviadoPor,
        });
    }

    public static Aviso Asignada(string documento, string indicacion, DateOnly limite, DateOnly hoy, string asignador)
    {
        var dias = limite.DayNumber - hoy.DayNumber;
        var plazo = dias == 0 ? "hoy" : dias == 1 ? "mañana" : $"en {dias} días";
        return new Aviso("distribucion.asignada", $"Se le asignó {documento}",
            $"{asignador} le asignó este documento. Indicación: {indicacion} Plazo: del {Fecha(hoy)} al {Fecha(limite)} (vence {plazo}).",
            "/bandeja", ForzarCorreo: true, Datos: new Dictionary<string, string?>
            {
                ["documento"] = documento, ["asignado_por"] = asignador, ["indicacion"] = indicacion,
                ["fecha_inicio"] = Fecha(hoy), ["fecha_limite"] = Fecha(limite), ["plazo"] = plazo,
            });
    }

    public static Aviso Recordatorio(string documento, int dias, DateOnly limite, string? indicacion)
    {
        var cuando = dias > 0 ? $"vence en {dias} días" : dias == 0 ? "vence hoy" : $"venció hace {-dias} día(s)";
        return new Aviso("distribucion.recordatorio", $"Recordatorio: {documento} {cuando}",
            $"Tiene asignado este documento con fecha límite {Fecha(limite)}. Indicación: {indicacion}", "/bandeja", ForzarCorreo: true,
            Datos: new Dictionary<string, string?> { ["documento"] = documento, ["cuando"] = cuando, ["fecha_limite"] = Fecha(limite), ["indicacion"] = indicacion });
    }

    public static Aviso Vencida(string codigo, string? funcionario, DateOnly limite, string enlace)
        => new("distribucion.vencida", $"Venció la asignación de {codigo}", $"{funcionario} no la ha atendido; la fecha límite era el {Fecha(limite)}.", enlace,
            Datos: new Dictionary<string, string?> { ["documento"] = codigo, ["funcionario"] = funcionario, ["fecha_limite"] = Fecha(limite) });

    /// <summary>Escalamiento de un trámite vencido a la jefatura de la unidad (o a la superior).</summary>
    public static Aviso Escalada(string codigo, string responsable, int dias, DateOnly limite, bool superior, string enlace)
        => new("distribucion.escalada", $"Escalamiento: {codigo} lleva {dias} día(s) vencido",
            $"Está a cargo de {responsable}; la fecha límite era el {Fecha(limite)}. Se le avisa como jefatura{(superior ? " superior" : " de la unidad")}.", enlace,
            Datos: new Dictionary<string, string?> { ["documento"] = codigo, ["responsable"] = responsable, ["dias"] = dias.ToString(), ["fecha_limite"] = Fecha(limite),
                ["nivel"] = superior ? "jefatura superior" : "jefatura de la unidad" });

    public static Aviso Acuse(string codigo, string? unidad, string enlace)
        => new("distribucion.acuse", $"{unidad} acusó recibo de {codigo}", null, enlace,
            Datos: new Dictionary<string, string?> { ["documento"] = codigo, ["unidad"] = unidad });

    public static Aviso Atendida(string codigo, string respuesta, string? atendidoPor, string enlace)
        => new("distribucion.atendida", $"{codigo} fue atendido", Recortar(respuesta, 300), enlace,
            Datos: new Dictionary<string, string?> { ["documento"] = codigo, ["respuesta"] = Recortar(respuesta, 600), ["atendido_por"] = atendidoPor });

    public static Aviso Devuelta(string codigo, string motivo, string? devueltoPor, string enlace)
        => new("distribucion.devuelta", $"{codigo} le fue devuelto", Recortar(motivo, 300), enlace,
            Datos: new Dictionary<string, string?> { ["documento"] = codigo, ["motivo"] = Recortar(motivo, 600), ["devuelto_por"] = devueltoPor });

    /// <summary>A quien deja trámites reasignados por la jefatura: cuántos, a quién y por qué.</summary>
    public static Aviso Reasignadas(IReadOnlyList<string> codigos, string a, string por, string motivo)
    {
        var lista = codigos.Count <= 5 ? string.Join(", ", codigos) : string.Join(", ", codigos.Take(5)) + $" y {codigos.Count - 5} más";
        var titulo = codigos.Count == 1 ? $"{codigos[0]} pasó a {a}" : $"{codigos.Count} trámites pasaron a {a}";
        return new Aviso("distribucion.reasignada", titulo, $"{por} reasignó: {lista}. Motivo: {Recortar(motivo, 300)}", "/bandeja",
            Datos: new Dictionary<string, string?> { ["documentos"] = lista, ["cantidad"] = codigos.Count.ToString(), ["a"] = a, ["reasignado_por"] = por, ["motivo"] = Recortar(motivo, 500) });
    }

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..n] + "…";
}

/// <summary>Avisos de suplencias, con las variables de su plantilla.</summary>
public static class AvisosSuplencia
{
    private static string F(DateOnly d) => d.ToString("dd/MM/yyyy");

    /// <summary>Al terminar la suplencia, los trámites que se le habían pasado al suplente vuelven a la titular.</summary>
    public static Aviso Devueltos(string titular, string suplente, int tramites, bool aTitular)
        => aTitular
            ? new("suplencia.devueltos", $"Volvieron a su bandeja {tramites} trámite(s)",
                $"Terminó la suplencia de {suplente}: los trámites que se le habían reasignado y siguen sin atender vuelven a usted, con su fecha límite.", "/bandeja",
                Datos: new Dictionary<string, string?> { ["titular"] = titular, ["suplente"] = suplente, ["tramites"] = tramites.ToString() })
            : new("suplencia.devueltos", $"{tramites} trámite(s) volvieron a {titular}",
                $"Terminó su suplencia de {titular}: los trámites que se le habían reasignado y siguen sin atender vuelven a esa persona.", "/bandeja",
                Datos: new Dictionary<string, string?> { ["titular"] = titular, ["suplente"] = suplente, ["tramites"] = tramites.ToString() });

    /// <summary>A la jefatura: alguien de su unidad estará ausente con trámites asignados; puede reasignarlos.</summary>
    public static Aviso Reasignar(string titular, string suplente, DateOnly desde, DateOnly hasta, int tramites, string enlace)
        => new("suplencia.reasignar", $"{titular} tiene {tramites} trámite(s) sin atender y estará ausente",
            $"{suplente} lo suple del {F(desde)} al {F(hasta)} y verá esos trámites en su bandeja. Si prefiere que pasen a otra persona, puede reasignarlos.", enlace,
            Datos: new Dictionary<string, string?> { ["titular"] = titular, ["suplente"] = suplente, ["desde"] = F(desde), ["hasta"] = F(hasta), ["tramites"] = tramites.ToString() });

    public static Aviso Asignada(string titular, DateOnly desde, DateOnly hasta, string? unidadJefatura, string motivo, string registradaPor, bool firma = false)
    {
        var jef = (unidadJefatura is null ? "" : $", con la jefatura de {unidadJefatura}") + (firma ? ", con firma de documentos" : "");
        return new Aviso("delegacion.asignada", $"Atenderá la suplencia de {titular}", $"Del {F(desde)} al {F(hasta)}{jef}. Motivo: {motivo}", "/suplencias",
            ForzarCorreo: true, Datos: new Dictionary<string, string?>
            {
                ["titular"] = titular, ["desde"] = F(desde), ["hasta"] = F(hasta), ["jefatura"] = jef, ["motivo"] = motivo, ["registrada_por"] = registradaPor,
            });
    }

    public static Aviso Registrada(string suplente, DateOnly desde, DateOnly hasta, string? unidadJefatura, string registradaPor, bool firma = false)
    {
        var jef = (unidadJefatura is null ? "" : $", con la jefatura de {unidadJefatura}") + (firma ? ", con firma de documentos" : "");
        return new Aviso("delegacion.registrada", "Se registró su suplencia", $"{suplente} atenderá su bandeja del {F(desde)} al {F(hasta)}{jef}. Registrada por {registradaPor}.",
            "/suplencias", ForzarCorreo: true, Datos: new Dictionary<string, string?>
            {
                ["suplente"] = suplente, ["desde"] = F(desde), ["hasta"] = F(hasta), ["jefatura"] = jef, ["registrada_por"] = registradaPor,
            });
    }

    public static Aviso Revocada(string titular, string suplente, string revocadaPor)
        => new("delegacion.revocada", $"Terminó la suplencia de {titular}", $"{suplente} ya no atiende la bandeja de {titular}. La terminó {revocadaPor}.", "/suplencias",
            Datos: new Dictionary<string, string?> { ["titular"] = titular, ["suplente"] = suplente, ["revocada_por"] = revocadaPor });
}
