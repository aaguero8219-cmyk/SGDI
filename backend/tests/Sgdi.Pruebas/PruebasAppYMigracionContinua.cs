using System.Text.Json;
using System.Text.Json.Nodes;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Documentos;
using Xunit;

namespace Sgdi.Pruebas;

/// <summary>Migración continua (programación nocturna), sugerencia con IA, acta de migración y «Compartir › Portal».</summary>
public sealed class PruebasAppYMigracionContinua
{
    private static readonly TimeSpan Cr = TimeSpan.FromHours(-6);
    private static DateTimeOffset HoraCr(int dia, int hora) => new(2026, 12, dia, hora, 0, 0, Cr);

    [Fact]
    public void Corre_una_vez_al_dia_desde_su_hora_de_Costa_Rica()
    {
        var p = new MigracionProgramada { Origen = "carpeta", Descripcion = "x", Mapeo = "{}", Hora = 2, Activa = true };
        Assert.Empty(MigracionSharePoint.Pendientes([p], HoraCr(10, 1)));          // antes de la hora
        Assert.Single(MigracionSharePoint.Pendientes([p], HoraCr(10, 2)));         // a la hora
        p.UltimaCorrida = HoraCr(10, 2).ToUniversalTime();
        Assert.Empty(MigracionSharePoint.Pendientes([p], HoraCr(10, 23)));         // ya corrió hoy
        Assert.Single(MigracionSharePoint.Pendientes([p], HoraCr(11, 3)));         // al día siguiente
        p.Activa = false;
        Assert.Empty(MigracionSharePoint.Pendientes([p], HoraCr(12, 3)));          // pausada
    }

    [Fact]
    public void El_dia_se_cuenta_en_hora_de_Costa_Rica_no_en_UTC()
    {
        // 20:00 en Costa Rica ya es el día siguiente en UTC: no debe contar como «otro día».
        var p = new MigracionProgramada { Origen = "carpeta", Descripcion = "x", Mapeo = "{}", Hora = 2, Activa = true, UltimaCorrida = HoraCr(10, 2).ToUniversalTime() };
        Assert.Empty(MigracionSharePoint.Pendientes([p], HoraCr(10, 20)));
    }

    [Fact]
    public void La_sugerencia_de_la_IA_descarta_lo_que_no_existe()
    {
        var j = JsonNode.Parse("""
            {"carpetas":[
              {"id":"a","serie":"ser-01","confianza":0.9,"motivo":"Actas del concejo"},
              {"id":"b","serie":"INVENTADA","confianza":0.8},
              {"id":"zzz","serie":"SER-01","confianza":0.7},
              {"id":"a","serie":"SER-02","confianza":0.6},
              {"id":"c","serie":"SER-02","confianza":7}
            ],"tipo":"ofi","motivoTipo":"Casi todos son oficios"}
            """)!.AsObject();
        var r = MigracionSharePoint.Interpretar(j, new HashSet<string> { "a", "b", "c" },
            new HashSet<string>(["SER-01", "SER-02"], StringComparer.OrdinalIgnoreCase), new HashSet<string>(["OFI"], StringComparer.OrdinalIgnoreCase));
        Assert.Equal(2, r.Carpetas.Count);
        Assert.Equal(("a", "SER-01"), (r.Carpetas[0].Id, r.Carpetas[0].Serie));   // código del catálogo, no el que escribió la IA
        Assert.Equal(1, r.Carpetas[1].Confianza);                                   // se acota a 0..1
        Assert.Equal("OFI", r.Tipo);
    }

    [Fact]
    public void Sin_tipo_valido_no_hay_motivo_de_tipo()
    {
        var r = MigracionSharePoint.Interpretar(JsonNode.Parse("""{"tipo":"XYZ","motivoTipo":"algo"}""")!.AsObject(),
            new HashSet<string>(), new HashSet<string>(), new HashSet<string> { "OFI" });
        Assert.Null(r.Tipo);
        Assert.Null(r.MotivoTipo);
        Assert.Empty(r.Carpetas);
    }

    [Fact]
    public void El_acta_es_un_PDF_con_todas_sus_paginas()
    {
        var docs = Enumerable.Range(1, 120).Select(i => new ActaMigracion.FilaDocumento($"DOC-2026-{i:00000}", $"Oficio {i}", "EXP-2026-00001", i,
            $"oficio-{i}.pdf", 1000 + i, new string('a', 64), $"sp:{i}")).ToList();
        var pdf = ActaMigracion.Pdf(new ActaMigracion.Contenido("Municipalidad de Ejemplo", "#1d2958",
            [new ActaMigracion.Lote(Guid.NewGuid(), "SharePoint: Expedientes", "Importada", DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow, "Ana Rojas", 1, 120, 3, ["x.pdf · rechazado por el antivirus"])],
            [new ActaMigracion.FilaExpediente("EXP-2026-00001", "Contratos 2024", "SER-01", "sp:carpeta")], docs, DateTimeOffset.UtcNow));
        Assert.True(pdf.Length > 2000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void El_manifiesto_del_portal_recibe_archivos_compartidos()
    {
        var m = Publico.ManifiestoPortal("Municipalidad", "#123456");
        var st = JsonSerializer.SerializeToElement(m["share_target"]);
        Assert.Equal("/portal/compartir", st.GetProperty("action").GetString());
        Assert.Equal("POST", st.GetProperty("method").GetString());
        Assert.Equal("multipart/form-data", st.GetProperty("enctype").GetString());
        var archivos = st.GetProperty("params").GetProperty("files")[0];
        Assert.Equal("archivos", archivos.GetProperty("name").GetString());
    }
}
