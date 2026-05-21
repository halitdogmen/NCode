namespace NCode.Metadata.Abstractions.Ir;

/// <summary>
/// A field in the Intermediate Representation (Stage 3) — the resolved counterpart of
/// <see cref="FieldMetadata"/>. The key difference is that the logical type string has
/// been turned into a concrete <see cref="ClrType"/>, so downstream emitters never have
/// to parse type names again.
/// </summary>
public sealed record IrField
{
    /// <summary>Field name, carried over verbatim from the source metadata.</summary>
    public string Name { get; init; } = "";

    /// <summary>The resolved CLR type (e.g. <c>typeof(int)</c> or <c>typeof(int?)</c> for a nullable int).</summary>
    public Type ClrType { get; init; } = typeof(object);

    /// <summary>Whether the field accepts <c>null</c>.</summary>
    public bool Nullable { get; init; }

    /// <summary>Whether the field may appear in filter expressions.</summary>
    public bool IsFilterable { get; init; }

    /// <summary>Whether the field may be used in sort expressions.</summary>
    public bool IsSortable { get; init; }

    /// <summary>Optional SQL storage-type override; <c>null</c> means provider default.</summary>
    public string? StorageType { get; init; }

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public IrField() { }

    /// <summary>Creates an IR field with an already-resolved CLR type.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="clrType"/> is null.</exception>
    public IrField(string name, Type clrType, bool nullable, bool isFilterable, bool isSortable, string? storageType)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name cannot be null or whitespace.", nameof(name));
        ArgumentNullException.ThrowIfNull(clrType);

        Name         = name;
        ClrType      = clrType;
        Nullable     = nullable;
        IsFilterable = isFilterable;
        IsSortable   = isSortable;
        StorageType  = storageType;
    }

    /// <summary>Convenience factory equivalent to the parameterized constructor.</summary>
    public static IrField Create(string name, Type clrType, bool nullable, bool isFilterable, bool isSortable, string? storageType)
        => new(name, clrType, nullable, isFilterable, isSortable, storageType);
}
