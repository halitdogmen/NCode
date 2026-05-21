using Semver;

namespace NCode.Metadata.Abstractions.Modules;

/// <summary>
/// Lightweight descriptor of a published module version, used for listing history
/// without loading the full object definitions.
/// </summary>
/// <param name="ModuleName">The module this version belongs to.</param>
/// <param name="Version">The published semantic version.</param>
/// <param name="PublishedAt">When the version was published (UTC).</param>
public sealed record PublishedModuleInfo(string ModuleName, SemVersion Version, DateTimeOffset PublishedAt);
