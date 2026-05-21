using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using NCode.Metadata.Publishing;
using NCode.Metadata.Sqlite.Migration;
using NCode.Metadata.Sqlite.Modules;
using Semver;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class MetadataStoreTests : IDisposable
{
    private readonly string _path;
    private readonly SqliteMetadataStore _store;
    private readonly MetadataPublisher _publisher;

    public MetadataStoreTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"ncode_store_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={_path};Pooling=False";
        _store = new SqliteMetadataStore(connectionString);
        _publisher = new MetadataPublisher(_store, new SqliteSchemaMigrator(connectionString), new EfFilterCompiler());
    }

    public void Dispose()
    {
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch { /* best-effort */ }
        }
    }

    static SemVersion V(string s) => SemVersion.Parse(s, SemVersionStyles.Strict);

    static ModuleMetadata Sales(SemVersion version) =>
        new("Sales", version, [new ObjectMetadata("Customer", "Customers", [new FieldMetadata("Id", FieldType.Long)], Array.Empty<RelationMetadata>())]);

    [Fact]
    public async Task GetPublishedAsync_returns_specific_version()
    {
        await _store.EnsureStoreSchemaAsync();
        await _publisher.SaveDraftAsync(Sales(V("1.0.0")));
        await _publisher.PublishAsync("Sales");
        await _publisher.SaveDraftAsync(Sales(V("2.0.0")));
        await _publisher.PublishAsync("Sales");

        var v1 = await _store.GetPublishedAsync("Sales", V("1.0.0"));
        var missing = await _store.GetPublishedAsync("Sales", V("9.9.9"));

        Assert.NotNull(v1);
        Assert.Equal(V("1.0.0"), v1!.Version);
        Assert.Null(missing);
    }

    [Fact]
    public async Task GetLatestPublishedAsync_returns_null_when_none()
    {
        await _store.EnsureStoreSchemaAsync();
        Assert.Null(await _store.GetLatestPublishedAsync("Nope"));
    }

    [Fact]
    public async Task ListModuleNamesAsync_returns_known_modules()
    {
        await _store.EnsureStoreSchemaAsync();
        await _publisher.SaveDraftAsync(Sales(V("1.0.0")));

        Assert.Contains("Sales", await _store.ListModuleNamesAsync());
    }
}
