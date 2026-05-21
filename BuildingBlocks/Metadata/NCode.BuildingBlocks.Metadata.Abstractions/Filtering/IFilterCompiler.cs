using System.Linq.Expressions;
using NCode.Metadata.Abstractions.Ir;

namespace NCode.Metadata.Abstractions.Filtering;

/// <summary>
/// Builds a filter predicate for a single (entity, field, operator, value) tuple.
/// <para>
/// This is the seam that keeps the compilation core persistence-agnostic. Producing a
/// predicate requires provider-specific knowledge — the EF Core implementation, for
/// example, accesses columns through <c>EF.Property</c> so the lambda composes into a
/// translatable query — so the compiler depends on this abstraction instead of any
/// concrete emitter. Implementations must be thread-safe and are expected to be
/// stateless.
/// </para>
/// </summary>
public interface IFilterCompiler
{
    /// <summary>
    /// Builds the predicate lambda <c>Func&lt;Dictionary&lt;string,object&gt;, bool&gt;</c> for the
    /// given field/operator/value against <paramref name="entity"/>.
    /// </summary>
    /// <param name="entity">The IR entity that owns the field being filtered.</param>
    /// <param name="field">Name of the field to filter on; must exist on the entity and be filterable.</param>
    /// <param name="op">The comparison operator (see <see cref="FilterOperator"/>).</param>
    /// <param name="value">Value to compare against; may be <c>null</c> only for nullable fields.</param>
    LambdaExpression Build(IrEntity entity, string field, FilterOperator op, object? value);
}
