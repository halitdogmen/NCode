namespace NCode.Metadata.Abstractions.Modules;

/// <summary>Lifecycle state of a stored module version.</summary>
public enum ModuleState
{
    /// <summary>The single mutable working copy of a module. Editing happens here.</summary>
    Draft,

    /// <summary>An immutable, published snapshot. Its data schema has been migrated.</summary>
    Published
}
