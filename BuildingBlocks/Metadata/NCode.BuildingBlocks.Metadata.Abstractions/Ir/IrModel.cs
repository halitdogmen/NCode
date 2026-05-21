namespace NCode.Metadata.Abstractions.Ir;

/// <summary>
/// The root of the Intermediate Representation (Stage 3): the complete, resolved set of
/// entities keyed by their entity key.
/// <para>
/// The IR is the pipeline's single source of truth. Every downstream emitter — the EF
/// model, schema migration, filter compilation, and any future UI/validation layer —
/// consumes the IR rather than the raw <see cref="ObjectMetadata"/>. Because types and
/// capability flags are already settled here, those emitters never re-parse or
/// re-validate metadata.
/// </para>
/// </summary>
public sealed record IrModel
{
    /// <summary>All entities in the model, keyed by entity key (ordinal comparison).</summary>
    public IReadOnlyDictionary<string, IrEntity> Entities { get; init; } = new Dictionary<string, IrEntity>(StringComparer.Ordinal);

    /// <summary>Creates an empty model.</summary>
    public IrModel() { }

    /// <summary>Creates a model over the given entity dictionary.</summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entities"/> is null.</exception>
    public IrModel(IReadOnlyDictionary<string, IrEntity> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        Entities = entities;
    }

    /// <summary>Looks up an entity by key; returns <c>null</c> when no such entity exists.</summary>
    public IrEntity? TryGetEntity(string key)
        => Entities.TryGetValue(key, out var entity) ? entity : null;
}
