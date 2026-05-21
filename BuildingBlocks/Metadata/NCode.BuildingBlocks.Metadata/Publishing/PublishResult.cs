using NCode.Metadata.Abstractions.Migration;
using Semver;

namespace NCode.Metadata.Publishing;

/// <summary>The outcome of a successful publish.</summary>
/// <param name="ModuleName">The module that was published.</param>
/// <param name="Version">The version that is now the latest published.</param>
/// <param name="Migration">What the data-schema migration applied (if anything).</param>
public sealed record PublishResult(string ModuleName, SemVersion Version, MigrationResult Migration);
