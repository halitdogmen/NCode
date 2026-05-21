using NCode.Metadata.Abstractions.Metadata;
using Semver;

namespace NCode.Metadata.Abstractions.Modules;

/// <summary>
/// A versioned group of entity definitions. A module is the unit of authoring,
/// versioning, and publishing: its <see cref="Objects"/> are compiled and migrated
/// together, and its <see cref="Version"/> advances every time it is published.
/// </summary>
public sealed record ModuleMetadata
{
    /// <summary>Stable, unique module name (e.g. "Sales"). Case-insensitive.</summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// Semantic version chosen by the author. On publish it must be strictly greater
    /// (by SemVer precedence) than the module's latest published version.
    /// </summary>
    public SemVersion Version { get; init; } = new(0, 0, 0);

    /// <summary>The entity definitions that belong to this module.</summary>
    public IReadOnlyList<ObjectMetadata> Objects { get; init; } = [];

    /// <summary>
    /// Contributions this module makes to objects owned by other modules. Each is merged
    /// into its target during publish (see <see cref="ObjectExtensionMetadata"/>).
    /// </summary>
    public IReadOnlyList<ObjectExtensionMetadata> Extensions { get; init; } = [];

    /// <summary>Creates an empty instance; populate it with an object initializer.</summary>
    public ModuleMetadata() { }

    /// <summary>Creates a module definition.</summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is null or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="version"/> or <paramref name="objects"/> is null.</exception>
    public ModuleMetadata(
        string name,
        SemVersion version,
        IReadOnlyList<ObjectMetadata> objects,
        IReadOnlyList<ObjectExtensionMetadata>? extensions = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Module name cannot be null or whitespace.", nameof(name));
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(objects);

        Name       = name.Trim();
        Version    = version;
        Objects    = objects;
        Extensions = extensions ?? [];
    }
}
