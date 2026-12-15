using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;

namespace Sgdi.Infraestructura.Datos;

/// <summary>
/// Registra en la bitácora, dentro de la misma transacción, cada alta, cambio o baja de una entidad
/// <see cref="IAuditable"/>: si el cambio se guarda, su evento también; si falla, ninguno.
/// Solo guarda los campos modificados y enmascara los marcados con <see cref="SensibleAttribute"/>.
/// </summary>
public sealed class InterceptorAuditoria(IContextoUsuario contexto, TimeProvider reloj) : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private const string Mascara = "••••••";

    public override InterceptionResult<int> SavingChanges(DbContextEventData datos, InterceptionResult<int> resultado)
    {
        Registrar(datos.Context);
        return resultado;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData datos, InterceptionResult<int> resultado, CancellationToken ct = default)
    {
        Registrar(datos.Context);
        return ValueTask.FromResult(resultado);
    }

    private void Registrar(DbContext? db)
    {
        if (db is null) return;
        db.ChangeTracker.DetectChanges();
        var ahora = Bitacora.RegistroBitacora.Truncar(reloj.GetUtcNow());

        var eventos = new List<EventoBitacora>();
        foreach (var e in db.ChangeTracker.Entries().ToList())
        {
            if (e.Entity is IConCreacion c && e.State == EntityState.Added) c.CreadoEn = ahora;
            // Todo documento queda con sus datos obligatorios evaluados (y con los valores por omisión al crearse).
            if (e.Entity is Sgdi.Dominio.Documentos.Documento doc && e.State is EntityState.Added or EntityState.Modified)
            {
                if (e.State == EntityState.Added) Sgdi.Dominio.Documentos.ReglasDocumento.CompletarAlCrear(doc);
                Sgdi.Dominio.Documentos.ReglasDocumento.Recalcular(doc);
                e.DetectChanges();
            }
            if (e.Entity is IConFechas f)
            {
                if (e.State == EntityState.Modified) f.ModificadoEn = ahora;
            }

            if (e.Entity is not IAuditable) continue;
            if (e.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;

            var (antes, despues) = Diferencias(e);
            if (e.State == EntityState.Modified && despues.Count == 0) continue;

            var tipo = e.Metadata.ClrType.Name;
            var accion = e.State switch
            {
                EntityState.Added => "crear",
                EntityState.Modified => "modificar",
                _ => "eliminar",
            };

            eventos.Add(new EventoBitacora
            {
                Fecha = ahora,
                Categoria = CategoriasBitacora.Datos,
                Accion = $"{tipo.ToLowerInvariant()}.{accion}",
                Resultado = ResultadoEvento.Exito,
                Severidad = e.State == EntityState.Deleted ? SeveridadEvento.Media : SeveridadEvento.Info,
                UsuarioId = contexto.UsuarioId,
                Usuario = contexto.NombreUsuario,
                Ip = contexto.Ip,
                Agente = contexto.Agente,
                Correlacion = contexto.Correlacion,
                SesionId = contexto.SesionId,
                EntidadTipo = tipo,
                EntidadId = Clave(e),
                Antes = antes.Count > 0 ? JsonSerializer.Serialize(antes, Json) : null,
                Despues = despues.Count > 0 ? JsonSerializer.Serialize(despues, Json) : null,
            });
        }

        if (eventos.Count > 0) db.Set<EventoBitacora>().AddRange(eventos);
    }

    private static string Clave(EntityEntry e)
    {
        var pk = e.Metadata.FindPrimaryKey();
        if (pk is null) return "";
        return string.Join("/", pk.Properties.Select(p => Convert.ToString(e.Property(p.Name).CurrentValue, System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static (Dictionary<string, object?> antes, Dictionary<string, object?> despues) Diferencias(EntityEntry e)
    {
        var antes = new Dictionary<string, object?>();
        var despues = new Dictionary<string, object?>();
        foreach (var p in e.Properties)
        {
            if (p.Metadata.IsShadowProperty() && !p.Metadata.IsForeignKey()) continue;
            if (p.Metadata.PropertyInfo?.GetCustomAttribute<SinAuditoriaAttribute>() is not null) continue;
            var sensible = p.Metadata.PropertyInfo?.GetCustomAttribute<SensibleAttribute>() is not null;
            object? Valor(object? v) => sensible ? (v is null ? null : Mascara) : v;

            switch (e.State)
            {
                case EntityState.Added:
                    if (p.CurrentValue is not null) despues[p.Metadata.Name] = Valor(p.CurrentValue);
                    break;
                case EntityState.Deleted:
                    antes[p.Metadata.Name] = Valor(p.OriginalValue);
                    break;
                case EntityState.Modified when p.IsModified && !Equals(p.OriginalValue, p.CurrentValue):
                    antes[p.Metadata.Name] = Valor(p.OriginalValue);
                    despues[p.Metadata.Name] = Valor(p.CurrentValue);
                    break;
            }
        }
        // Los campos de fechas automáticas no aportan al cambio.
        despues.Remove(nameof(IConFechas.ModificadoEn));
        antes.Remove(nameof(IConFechas.ModificadoEn));
        return (antes, despues);
    }
}
