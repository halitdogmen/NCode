using Semver;

namespace NCode.Metadata.Abstractions.Modules;

/// <summary>
/// Persistence for module metadata. Keeps a single mutable <see cref="ModuleState.Draft"/>
/// per module plus an immutable history of <see cref="ModuleState.Published"/> versions.
/// Implementations store this separately from the dynamic entity/data tables.
/// </summary>
public interface IMetadataStore
{
    /// <summary>Creates the metadata tables if they do not yet exist. Safe to call repeatedly.</summary>
    Task EnsureStoreSchemaAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the names of all known modules (those with a draft and/or any published version).</summary>
    Task<IReadOnlyList<string>> ListModuleNamesAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns the module's current draft, or <c>null</c> if it has none.</summary>
    Task<ModuleMetadata?> GetDraftAsync(string moduleName, CancellationToken cancellationToken = default);

    /// <summary>Creates or replaces the module's single draft with <paramref name="draft"/>.</summary>
    Task SaveDraftAsync(ModuleMetadata draft, CancellationToken cancellationToken = default);

    /// <summary>Returns the module's most recently published version, or <c>null</c> if none has been published.</summary>
    Task<ModuleMetadata?> GetLatestPublishedAsync(string moduleName, CancellationToken cancellationToken = default);

    /// <summary>Returns the module's published versions, newest first.</summary>
    Task<IReadOnlyList<PublishedModuleInfo>> ListPublishedAsync(string moduleName, CancellationToken cancellationToken = default);

    /// <summary>Returns a specific published version, or <c>null</c> if not found.</summary>
    Task<ModuleMetadata?> GetPublishedAsync(string moduleName, SemVersion version, CancellationToken cancellationToken = default);

    /// <summary>Records <paramref name="published"/> as a new immutable published version.</summary>
    Task AddPublishedAsync(ModuleMetadata published, DateTimeOffset publishedAt, CancellationToken cancellationToken = default);
}
