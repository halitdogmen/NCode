namespace NCode.Metadata.Abstractions.Metadata;

/// <summary>
/// Raw, author-supplied definition of a relationship between two entities (Stage 0
/// input). Both endpoints reference entities by their <see cref="ObjectMetadata.Key"/>;
/// the compiler verifies that those keys actually exist before building the IR.
/// </summary>
public sealed record RelationMetadata
{
    /// <summary>Key of the entity the relationship originates from. Must reference a known entity.</summary>
    public string FromEntity { get; init; } = "";

    /// <summary>Key of the entity the relationship points to. Must reference a known entity.</summary>
    public string ToEntity { get; init; } = "";

    /// <summary>Cardinality of the relationship.</summary>
    public RelationKind Kind { get; init; }

    /// <summary>Name of the foreign-key field on the source entity that holds the relationship.</summary>
    public string ForeignKey { get; init; } = "";

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public RelationMetadata() { }

    /// <summary>Creates a validated relationship definition.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="fromEntity"/>, <paramref name="toEntity"/>, or <paramref name="foreignKey"/> is null or whitespace.</exception>
    public RelationMetadata(string fromEntity, string toEntity, RelationKind kind, string foreignKey)
    {
        if (string.IsNullOrWhiteSpace(fromEntity))
            throw new ArgumentException("FromEntity cannot be null or whitespace.", nameof(fromEntity));
        if (string.IsNullOrWhiteSpace(toEntity))
            throw new ArgumentException("ToEntity cannot be null or whitespace.", nameof(toEntity));
        if (string.IsNullOrWhiteSpace(foreignKey))
            throw new ArgumentException("ForeignKey cannot be null or whitespace.", nameof(foreignKey));

        FromEntity = fromEntity.Trim();
        ToEntity   = toEntity.Trim();
        Kind       = kind;
        ForeignKey = foreignKey;
    }
}
