using System.Linq.Expressions;

namespace Sgdi.Infraestructura.Documentos;

/// <summary>
/// «La lista de unidades del documento contiene alguna de las de la persona», escrito como
/// <c>lista.Contains(u1) || lista.Contains(u2) || …</c> para que lo traduzcan todos los proveedores (PostgreSQL y el de
/// memoria del demo y las pruebas), con cualquier cantidad de unidades.
/// </summary>
public static class AlgunaUnidad
{
    /// <summary>Marcador: solo vale dentro de una expresión pasada por <see cref="Expandir{T}"/>.</summary>
    public static bool De(List<Guid> lista, Guid[] unidades) => lista.Any(unidades.Contains);

    public static Expression<Func<T, bool>> Expandir<T>(Expression<Func<T, bool>> e) => (Expression<Func<T, bool>>)new Visitante().Visit(e);

    private static readonly System.Reflection.MethodInfo Contiene = typeof(List<Guid>).GetMethod(nameof(List<Guid>.Contains))!;

    private sealed class Visitante : ExpressionVisitor
    {
        protected override Expression VisitMethodCall(MethodCallExpression m)
        {
            if (m.Method.DeclaringType != typeof(AlgunaUnidad) || m.Method.Name != nameof(De)) return base.VisitMethodCall(m);
            var lista = Visit(m.Arguments[0]);
            var unidades = Expression.Lambda<Func<Guid[]>>(m.Arguments[1]).Compile()();
            Expression? o = null;
            foreach (var u in unidades.Distinct())
            {
                Expression c = Expression.Call(lista, Contiene, Expression.Constant(u));
                o = o is null ? c : Expression.OrElse(o, c);
            }
            return o ?? Expression.Constant(false);
        }
    }
}
