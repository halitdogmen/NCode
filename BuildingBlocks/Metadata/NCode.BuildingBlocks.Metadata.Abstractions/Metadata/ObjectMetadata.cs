namespace NCode.Metadata.Abstractions.Metadata;

/// <summary>
/// Raw, author-supplied definition of one entity type together with its fields and
/// relationships (Stage 0 input). A list of these is the entire input to
/// <c>MetadataCompiler.Compile</c>, which validates them and produces the IR.
/// </summary>
public sealed record ObjectMetadata
{
    /// <summary>Stable, unique identifier for this entity. Used as the key other metadata (and relations) refer to.</summary>
    public string Key { get; init; } = "";

    /// <summary>Database table name this entity maps to.</summary>
    public string Table { get; init; } = "";

    /// <summary>Field definitions, in declaration order.</summary>
    public IReadOnlyList<FieldMetadata> Fields { get; init; } = [];

    /// <summary>Relationship definitions, in declaration order.</summary>
    public IReadOnlyList<RelationMetadata> Relations { get; init; } = [];

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public ObjectMetadata() { }

    /// <summary>Creates an entity with no fields or relations yet.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> or <paramref name="table"/> is null or whitespace.</exception>
    public ObjectMetadata(string key, string table)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Object key cannot be null or whitespace.", nameof(key));
        if (string.IsNullOrWhiteSpace(table))
            throw new ArgumentException("Table cannot be null or whitespace.", nameof(table));

        Key       = key.Trim();
        Table     = table.Trim();
        Fields    = Array.Empty<FieldMetadata>();
        Relations = Array.Empty<RelationMetadata>();
    }

    /// <summary>Creates a fully populated entity. Null collections are treated as empty.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> or <paramref name="table"/> is null or whitespace.</exception>
    public ObjectMetadata(string key, string table, IReadOnlyList<FieldMetadata> fields, IReadOnlyList<RelationMetadata> relations)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new ArgumentException("Object key cannot be null or whitespace.", nameof(key));
        if (string.IsNullOrWhiteSpace(table))
            throw new ArgumentException("Table cannot be null or whitespace.", nameof(table));

        Key       = key.Trim();
        Table     = table.Trim();
        Fields    = fields    ?? Array.Empty<FieldMetadata>();
        Relations = relations ?? Array.Empty<RelationMetadata>();
    }
}
