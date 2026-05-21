using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Filtering;

namespace NCode.Metadata.EntityFrameworkCore.Filtering;

/// <summary>
/// Stage 4 emitter — IR + filter input → Expression&lt;Func&lt;Dictionary&lt;string,object&gt;, bool&gt;&gt;.
/// EF Core implementation of <see cref="IFilterCompiler"/>: property access goes through
/// <c>EF.Property</c> so the expression composes into an EF query.
/// This is where the "no reflection per request" rule pays off: the compiler calls
/// Build(...) once per (entity, op) pair, .Compile() the resulting lambda, and stores
/// the delegate inside RuntimePackage. The request path only binds constants — never
/// builds expressions at runtime.
/// </summary>
public sealed class EfFilterCompiler : IFilterCompiler
{
    private static readonly Dictionary<FilterOperator, Func<Expression, Expression, Expression>> _binaryOperators =
        new()
        {
            [FilterOperator.Equal]          = Expression.Equal,
            [FilterOperator.NotEqual]        = Expression.NotEqual,
            [FilterOperator.GreaterThan]     = Expression.GreaterThan,
            [FilterOperator.LessThan]        = Expression.LessThan,
            [FilterOperator.GreaterOrEqual] = Expression.GreaterThanOrEqual,
            [FilterOperator.LessOrEqual]     = Expression.LessThanOrEqual,
        };

    public LambdaExpression Build(IrEntity entity, string field, FilterOperator op, object? value)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (string.IsNullOrWhiteSpace(field))
            throw new ArgumentException("Field name cannot be null or whitespace.", nameof(field));

        var meta = entity.TryGetField(field)
            ?? throw new InvalidOperationException($"Unknown field '{field}' on entity '{entity.Name}'.");

        if (!meta.IsFilterable)
            throw new InvalidOperationException($"Field '{field}' on entity '{entity.Name}' is not filterable.");

        var x = Expression.Parameter(typeof(Dictionary<string, object>), "x");

        var efProperty = typeof(EF).GetMethod(nameof(EF.Property))!
            .MakeGenericMethod(meta.ClrType);
        var propAccess = Expression.Call(efProperty, x, Expression.Constant(field));

        var underlying = Nullable.GetUnderlyingType(meta.ClrType) ?? meta.ClrType;

        if (value is null && !meta.Nullable)
            throw new InvalidOperationException($"Field '{field}' is not nullable but received null value.");

        var coerced = value is not null
            ? Convert.ChangeType(value, underlying, CultureInfo.InvariantCulture)
            : null;
        var constExpr = coerced is not null
            ? Expression.Constant(coerced, meta.ClrType)
            : Expression.Constant(null, meta.ClrType);

        Expression body;
        if (_binaryOperators.TryGetValue(op, out var opFunc))
        {
            body = opFunc(propAccess, constExpr);
        }
        else
        {
            body = op switch
            {
                FilterOperator.Contains   => BuildStringContains(propAccess, constExpr),
                FilterOperator.StartsWith  => BuildStringMethodCall("StartsWith", propAccess, constExpr),
                FilterOperator.EndsWith    => BuildStringMethodCall("EndsWith", propAccess, constExpr),
                _ => throw new NotSupportedException($"Operator '{op}' is not supported.")
            };
        }

        var delegateType = typeof(Func<,>).MakeGenericType(typeof(Dictionary<string, object>), typeof(bool));
        return Expression.Lambda(delegateType, body, x);
    }

    private static Expression BuildStringContains(Expression propertyAccess, Expression constant)
    {
        var containsMethod = typeof(string).GetMethod("Contains", new[] { typeof(string) })
            ?? throw new InvalidOperationException("String.Contains method not found.");
        return Expression.Call(propertyAccess, containsMethod, constant);
    }

    private static Expression BuildStringMethodCall(string methodName, Expression propertyAccess, Expression constant)
    {
        var method = typeof(string).GetMethod(methodName, new[] { typeof(string) })
            ?? throw new InvalidOperationException($"String.{methodName} method not found.");
        return Expression.Call(propertyAccess, method, constant);
    }
}
