using System.Linq.Expressions;

namespace NCode.Metadata.Abstractions.Filtering;

/// <summary>
/// A pre-built filter factory stored inside a <see cref="RuntimePackage"/>, one per
/// entity. It is created once at compile time by an <see cref="IFilterCompiler"/> and
/// reused for every request: given a field, operator, and value it returns the
/// predicate lambda <c>Func&lt;Dictionary&lt;string,object&gt;, bool&gt;</c>. Because the
/// expression shape is fixed up front, the request path only has to bind the constant
/// value — it never builds expression trees or uses reflection.
/// </summary>
/// <param name="field">Name of the field to filter on.</param>
/// <param name="op">The comparison operator (see <see cref="FilterOperator"/>).</param>
/// <param name="value">The value to compare against; may be <c>null</c> for nullable fields.</param>
public delegate LambdaExpression FilterFactory(string field, FilterOperator op, object? value);
