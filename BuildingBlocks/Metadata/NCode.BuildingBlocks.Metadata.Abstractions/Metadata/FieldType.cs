namespace NCode.Metadata.Abstractions.Metadata;

/// <summary>
/// The logical field types the metadata system understands. The compiler maps each
/// value to a concrete CLR type (see <c>MetadataCompiler.ResolveClrType</c>); combined
/// with <see cref="FieldMetadata.Nullable"/> it determines the final type (e.g.
/// <see cref="Int"/> + nullable → <c>int?</c>).
/// </summary>
public enum FieldType
{
    /// <summary>Maps to <see cref="System.String"/>.</summary>
    String,

    /// <summary>Maps to <see cref="System.Int32"/> (or <c>int?</c> when nullable).</summary>
    Int,

    /// <summary>Maps to <see cref="System.Int64"/> (or <c>long?</c> when nullable).</summary>
    Long,

    /// <summary>Maps to <see cref="System.Decimal"/> (or <c>decimal?</c> when nullable).</summary>
    Decimal,

    /// <summary>Maps to <see cref="System.Boolean"/> (or <c>bool?</c> when nullable).</summary>
    Bool,

    /// <summary>Maps to <see cref="System.DateTime"/> (or <c>DateTime?</c> when nullable).</summary>
    DateTime
}
