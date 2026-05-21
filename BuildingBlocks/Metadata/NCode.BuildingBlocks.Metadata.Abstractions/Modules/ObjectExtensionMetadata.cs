using NCode.Metadata.Abstractions.Metadata;

namespace NCode.Metadata.Abstractions.Modules;

/// <summary>
/// A contribution from one module to an object owned by <em>another</em> module: it adds
/// fields and/or relations to the target object without redefining it. The target is
/// referenced explicitly by owning module and object key, and is resolved (and validated)
/// when the contributing module is published.
/// </summary>
public sealed record ObjectExtensionMetadata
{
    /// <summary>Name of the module that owns the object being extended (e.g. "Organization").</summary>
    public string TargetModule { get; init; } = "";

    /// <summary>Key of the object being extended (e.g. "Accounts").</summary>
    public string TargetObject { get; init; } = "";

    /// <summary>Fields added to the target object.</summary>
    public IReadOnlyList<FieldMetadata> Fields { get; init; } = [];

    /// <summary>Relations added to the target object.</summary>
    public IReadOnlyList<RelationMetadata> Relations { get; init; } = [];

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public ObjectExtensionMetadata() { }

    /// <summary>Creates an extension definition.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="targetModule"/> or <paramref name="targetObject"/> is null or whitespace.</exception>
    public ObjectExtensionMetadata(
        string targetModule,
        string targetObject,
        IReadOnlyList<FieldMetadata>? fields = null,
        IReadOnlyList<RelationMetadata>? relations = null)
    {
        if (string.IsNullOrWhiteSpace(targetModule))
            throw new ArgumentException("TargetModule cannot be null or whitespace.", nameof(targetModule));
        if (string.IsNullOrWhiteSpace(targetObject))
            throw new ArgumentException("TargetObject cannot be null or whitespace.", nameof(targetObject));

        TargetModule = targetModule.Trim();
        TargetObject = targetObject.Trim();
        Fields       = fields    ?? [];
        Relations    = relations ?? [];
    }
}
