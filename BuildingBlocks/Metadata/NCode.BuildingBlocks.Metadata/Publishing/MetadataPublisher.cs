using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.Abstractions.Modules;

namespace NCode.Metadata.Publishing;

/// <summary>
/// Orchestrates the draft → publish lifecycle. Persistence-agnostic: it works through the
/// <see cref="IMetadataStore"/>, <see cref="ISchemaMigrator"/>, and
/// <see cref="IFilterCompiler"/> abstractions, so it carries no database dependency.
/// </summary>
public sealed class MetadataPublisher
{
    private readonly IMetadataStore _store;
    private readonly ISchemaMigrator _schemaMigrator;
    private readonly IFilterCompiler _filterCompiler;

    public MetadataPublisher(IMetadataStore store, ISchemaMigrator schemaMigrator, IFilterCompiler filterCompiler)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(schemaMigrator);
        ArgumentNullException.ThrowIfNull(filterCompiler);

        _store = store;
        _schemaMigrator = schemaMigrator;
        _filterCompiler = filterCompiler;
    }

    /// <summary>
    /// Validates the draft's structure (when it has objects) and stores it as the module's
    /// single draft, replacing any existing one. No data-schema change happens here.
    /// </summary>
    public async Task SaveDraftAsync(ModuleMetadata draft, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(draft);

        // Compile to surface structural errors (duplicate keys/fields, unknown relation
        // endpoints) early. An empty draft is allowed as a starting skeleton.
        if (draft.Objects.Count > 0)
            _ = MetadataCompiler.Compile(draft.Objects, version: 0, _filterCompiler);

        await _store.SaveDraftAsync(draft, cancellationToken);
    }

    /// <summary>
    /// Publishes the module's current draft: validates the version, migrates the data
    /// schema to match, then records the draft as a new immutable published version.
    /// </summary>
    /// <exception cref="MetadataPublishException">
    /// Thrown when the module has no draft, or the draft version is not strictly greater
    /// than the latest published version.
    /// </exception>
    public async Task<PublishResult> PublishAsync(string moduleName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);

        var draft = await _store.GetDraftAsync(moduleName, cancellationToken)
            ?? throw new MetadataPublishException($"Module '{moduleName}' has no draft to publish.");

        var latest = await _store.GetLatestPublishedAsync(moduleName, cancellationToken);
        if (latest is not null && draft.Version.ComparePrecedenceTo(latest.Version) <= 0)
            throw new MetadataPublishException(
                $"Cannot publish version {draft.Version} of '{moduleName}': it must be greater than the latest published version {latest.Version}.");

        // Resolve the effective model (this draft + every other module's latest published),
        // merging cross-module extensions, then compile (validates structure & conflicts)
        // and migrate the data schema to it.
        var effective = ModuleResolver.ResolveEffectiveObjects(await GatherModulesAsync(moduleName, draft, cancellationToken));
        var ir = MetadataCompiler.Compile(effective, version: 0, _filterCompiler).Ir;
        var migration = await _schemaMigrator.EnsureSchemaAsync(ir, cancellationToken);

        // Record the immutable published version (this module's own contribution only).
        // The draft remains for further editing.
        await _store.AddPublishedAsync(draft, DateTimeOffset.UtcNow, cancellationToken);

        return new PublishResult(moduleName, draft.Version, migration);
    }

    // Collects the modules that make up the effective model when publishing
    // <paramref name="moduleName"/>: its own draft plus every other module's latest
    // published version. Drafts of other modules are intentionally excluded.
    private async Task<List<ModuleMetadata>> GatherModulesAsync(string moduleName, ModuleMetadata draft, CancellationToken cancellationToken)
    {
        var modules = new List<ModuleMetadata> { draft };

        foreach (var name in await _store.ListModuleNamesAsync(cancellationToken))
        {
            if (string.Equals(name, moduleName, StringComparison.OrdinalIgnoreCase))
                continue;

            var published = await _store.GetLatestPublishedAsync(name, cancellationToken);
            if (published is not null)
                modules.Add(published);
        }

        return modules;
    }
}
