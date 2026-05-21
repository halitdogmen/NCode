namespace NCode.Metadata.Abstractions.Filtering;

/// <summary>
/// The comparison operators a filter can use. An <see cref="IFilterCompiler"/> turns each
/// value into the matching predicate; <see cref="Contains"/>, <see cref="StartsWith"/>,
/// and <see cref="EndsWith"/> apply to string fields only.
/// </summary>
public enum FilterOperator
{
    /// <summary>Equality (<c>=</c>).</summary>
    Equal,

    /// <summary>Inequality (<c>&lt;&gt;</c>).</summary>
    NotEqual,

    /// <summary>Greater than (<c>&gt;</c>).</summary>
    GreaterThan,

    /// <summary>Less than (<c>&lt;</c>).</summary>
    LessThan,

    /// <summary>Greater than or equal (<c>&gt;=</c>).</summary>
    GreaterOrEqual,

    /// <summary>Less than or equal (<c>&lt;=</c>).</summary>
    LessOrEqual,

    /// <summary>Substring match (string fields only).</summary>
    Contains,

    /// <summary>Prefix match (string fields only).</summary>
    StartsWith,

    /// <summary>Suffix match (string fields only).</summary>
    EndsWith
}
