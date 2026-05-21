namespace NCode.Metadata.Abstractions.Metadata;

/// <summary>
/// Raw, author-supplied definition of a single field on an entity. This is the
/// unvalidated <em>input</em> to the pipeline (Stage 0): the field carries a logical
/// <see cref="FieldType"/> here, which the compiler resolves to a real CLR type when it
/// produces the <see cref="IrField"/>. The record is immutable, so a metadata snapshot
/// can be shared across threads without defensive copying.
/// </summary>
public sealed record FieldMetadata
{
    /// <summary>Field name. Must be non-empty and unique (case-insensitive) within its owning entity.</summary>
    public string Name { get; init; } = "";

    /// <summary>Logical field type; the compiler maps it (together with <see cref="Nullable"/>) to a CLR <see cref="System.Type"/>.</summary>
    public FieldType Type { get; init; }

    /// <summary>Whether the field accepts <c>null</c>. Drives both nullability of the CLR type and the column's NULL/NOT NULL clause.</summary>
    public bool Nullable { get; init; }

    /// <summary>Whether the field may appear in filter expressions. The filter compiler rejects filters on fields where this is <c>false</c>.</summary>
    public bool IsFilterable { get; init; }

    /// <summary>Whether the field may be used in sort (order-by) expressions.</summary>
    public bool IsSortable { get; init; }

    /// <summary>Optional SQL storage-type override, e.g. <c>decimal(18,2)</c>. When <c>null</c>, the provider chooses a default column type.</summary>
    public string? StorageType { get; init; }

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public FieldMetadata() { }

    /// <summary>Creates a validated field definition.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or whitespace.</exception>
    public FieldMetadata(string name, FieldType type, bool nullable = false, bool isFilterable = false, bool isSortable = false, string? storageType = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Field name cannot be null or whitespace.", nameof(name));

        Name         = name.Trim();
        Type         = type;
        Nullable     = nullable;
        IsFilterable = isFilterable;
        IsSortable   = isSortable;
        StorageType  = storageType;
    }
}
