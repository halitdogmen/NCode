namespace NCode.Metadata.Abstractions.Ir;

/// <summary>
/// An entity in the Intermediate Representation (Stage 3) — the resolved counterpart of
/// <see cref="ObjectMetadata"/>, holding fully typed fields (<see cref="IrField"/>) and
/// validated relations (<see cref="IrRelation"/>).
/// </summary>
public sealed record IrEntity
{
    /// <summary>Entity key (same value as the source <see cref="ObjectMetadata.Key"/>).</summary>
    public string Name { get; init; } = "";

    /// <summary>Database table name this entity maps to.</summary>
    public string Table { get; init; } = "";

    /// <summary>Resolved fields, in declaration order.</summary>
    public IReadOnlyList<IrField> Fields { get; init; } = [];

    /// <summary>Resolved relations, in declaration order.</summary>
    public IReadOnlyList<IrRelation> Relations { get; init; } = [];

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public IrEntity() { }

    /// <summary>Creates a fully populated IR entity.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> or <paramref name="table"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fields"/> or <paramref name="relations"/> is null.</exception>
    public IrEntity(string name, string table, IReadOnlyList<IrField> fields, IReadOnlyList<IrRelation> relations)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name cannot be null or whitespace.", nameof(name));
        if (string.IsNullOrWhiteSpace(table))
            throw new ArgumentException("Table cannot be null or whitespace.", nameof(table));
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(relations);

        Name      = name;
        Table     = table;
        Fields    = fields;
        Relations = relations;
    }

    /// <summary>Looks up a field by exact (ordinal) name; returns <c>null</c> when no such field exists.</summary>
    public IrField? TryGetField(string fieldName)
        => Fields.FirstOrDefault(f => string.Equals(f.Name, fieldName, StringComparison.Ordinal));
}
