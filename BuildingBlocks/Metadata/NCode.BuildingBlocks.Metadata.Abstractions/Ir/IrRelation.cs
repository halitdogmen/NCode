using NCode.Metadata.Abstractions.Metadata;

namespace NCode.Metadata.Abstractions.Ir;

/// <summary>
/// A relationship in the Intermediate Representation (Stage 3) — the resolved
/// counterpart of <see cref="RelationMetadata"/>. By the time a relation reaches the
/// IR its endpoints have been validated to point at entities that actually exist.
/// </summary>
public sealed record IrRelation
{
    /// <summary>Key of the source entity.</summary>
    public string FromEntity { get; init; } = "";

    /// <summary>Key of the target entity.</summary>
    public string ToEntity { get; init; } = "";

    /// <summary>Cardinality of the relationship.</summary>
    public RelationKind Kind { get; init; }

    /// <summary>Foreign-key field name on the source entity.</summary>
    public string ForeignKey { get; init; } = "";

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public IrRelation() { }

    /// <summary>Creates an IR relation.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="fromEntity"/>, <paramref name="toEntity"/>, or <paramref name="foreignKey"/> is null or whitespace.</exception>
    public IrRelation(string fromEntity, string toEntity, RelationKind kind, string foreignKey)
    {
        if (string.IsNullOrWhiteSpace(fromEntity))
            throw new ArgumentException("FromEntity cannot be null or whitespace.", nameof(fromEntity));
        if (string.IsNullOrWhiteSpace(toEntity))
            throw new ArgumentException("ToEntity cannot be null or whitespace.", nameof(toEntity));
        if (string.IsNullOrWhiteSpace(foreignKey))
            throw new ArgumentException("ForeignKey cannot be null or whitespace.", nameof(foreignKey));

        FromEntity = fromEntity;
        ToEntity   = toEntity;
        Kind       = kind;
        ForeignKey = foreignKey;
    }
}
