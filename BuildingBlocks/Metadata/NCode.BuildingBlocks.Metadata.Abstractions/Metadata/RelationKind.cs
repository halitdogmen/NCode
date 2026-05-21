namespace NCode.Metadata.Abstractions.Metadata;

/// <summary>
/// Cardinality of a relationship between two entities. Authored on
/// <see cref="RelationMetadata"/> and carried through unchanged to the IR
/// (<c>IrRelation</c>).
/// </summary>
public enum RelationKind
{
    /// <summary>One source row relates to many target rows.</summary>
    OneToMany,

    /// <summary>Many source rows relate to one target row.</summary>
    ManyToOne,

    /// <summary>One source row relates to exactly one target row.</summary>
    OneToOne,

    /// <summary>Many source rows relate to many target rows (typically via a join table).</summary>
    ManyToMany
}
