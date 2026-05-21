using Microsoft.Data.Sqlite;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using NCode.Metadata.Publishing;
using NCode.Metadata.Sqlite.Migration;
using NCode.Metadata.Sqlite.Modules;
using Semver;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

/// <summary>
/// End-to-end coverage of the draft → publish lifecycle against a real (temp-file) SQLite
/// database: metadata persistence, data-schema migration, and version validation.
/// </summary>
public sealed class DraftPublishTests : IDisposable
{
    private readonly string _path;
    private readonly string _connectionString;
    private readonly SqliteMetadataStore _store;
    private readonly MetadataPublisher _publisher;

    public DraftPublishTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"ncode_test_{Guid.NewGuid():N}.db");
        // Pooling=False so the file is not kept open after each connection, allowing cleanup.
        _connectionString = $"Data Source={_path};Pooling=False";
        _store = new SqliteMetadataStore(_connectionString);
        _publisher = new MetadataPublisher(_store, new SqliteSchemaMigrator(_connectionString), new EfFilterCompiler());
    }

    public void Dispose()
    {
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch { /* best-effort temp cleanup */ }
        }
    }

    [Fact]
    public async Task Publish_creates_data_table_and_records_version()
    {
        await _store.EnsureStoreSchemaAsync();
        await _publisher.SaveDraftAsync(SalesModule(V("1.0.0"), BaseFields()));

        var result = await _publisher.PublishAsync("Sales");

        Assert.Equal(V("1.0.0"), result.Version);
        Assert.True(result.Migration.Changed);
        Assert.True(await TableExistsAsync("Customers"));

        var latest = await _store.GetLatestPublishedAsync("Sales");
        Assert.NotNull(latest);
        Assert.Equal(V("1.0.0"), latest!.Version);
    }

    [Fact]
    public async Task Publish_new_version_alters_data_table()
    {
        await _store.EnsureStoreSchemaAsync();
        await _publisher.SaveDraftAsync(SalesModule(V("1.0.0"), BaseFields()));
        await _publisher.PublishAsync("Sales");

        var withEmail = BaseFields().Append(new FieldMetadata("Email", FieldType.String, nullable: true)).ToArray();
        await _publisher.SaveDraftAsync(SalesModule(V("1.1.0"), withEmail));
        var result = await _publisher.PublishAsync("Sales");

        Assert.Equal(V("1.1.0"), result.Version);
        Assert.True(result.Migration.Changed);
        Assert.True(await ColumnExistsAsync("Customers", "Email"));

        var published = await _store.ListPublishedAsync("Sales");
        Assert.Equal(2, published.Count);
        Assert.Equal(V("1.1.0"), published[0].Version); // newest first
    }

    [Fact]
    public async Task Publish_rejects_version_not_greater_than_latest()
    {
        await _store.EnsureStoreSchemaAsync();
        await _publisher.SaveDraftAsync(SalesModule(V("2.0.0"), BaseFields()));
        await _publisher.PublishAsync("Sales");

        await _publisher.SaveDraftAsync(SalesModule(V("1.5.0"), BaseFields()));
        await Assert.ThrowsAsync<MetadataPublishException>(() => _publisher.PublishAsync("Sales"));
    }

    [Fact]
    public async Task Draft_round_trips_through_store()
    {
        await _store.EnsureStoreSchemaAsync();
        await _publisher.SaveDraftAsync(SalesModule(V("0.1.0"), BaseFields()));

        var draft = await _store.GetDraftAsync("Sales");

        Assert.NotNull(draft);
        Assert.Equal(V("0.1.0"), draft!.Version);
        var obj = Assert.Single(draft.Objects);
        Assert.Equal("Customer", obj.Key);
        Assert.Equal(2, obj.Fields.Count);
        Assert.Equal(FieldType.Long, obj.Fields[0].Type);
        Assert.True(obj.Fields[1].IsFilterable);
    }

    [Fact]
    public async Task SaveDraft_replaces_previous_draft()
    {
        await _store.EnsureStoreSchemaAsync();
        await _publisher.SaveDraftAsync(SalesModule(V("0.1.0"), BaseFields()));
        await _publisher.SaveDraftAsync(SalesModule(V("0.2.0"), BaseFields()));

        var draft = await _store.GetDraftAsync("Sales");
        Assert.Equal(V("0.2.0"), draft!.Version);
    }

    [Fact]
    public async Task Publish_without_draft_throws()
    {
        await _store.EnsureStoreSchemaAsync();
        await Assert.ThrowsAsync<MetadataPublishException>(() => _publisher.PublishAsync("Ghost"));
    }

    // ─── helpers ──────────────────────────────────────────────────────────────

    static SemVersion V(string s) => SemVersion.Parse(s, SemVersionStyles.Strict);

    static FieldMetadata[] BaseFields() =>
    [
        new FieldMetadata("Id", FieldType.Long),
        new FieldMetadata("Name", FieldType.String, isFilterable: true)
    ];

    static ModuleMetadata SalesModule(SemVersion version, FieldMetadata[] customerFields) =>
        new("Sales", version,
        [
            new ObjectMetadata("Customer", "Customers", customerFields, Array.Empty<RelationMetadata>())
        ]);

    async Task<bool> TableExistsAsync(string table)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$t;";
        cmd.Parameters.AddWithValue("$t", table);
        return await cmd.ExecuteScalarAsync() is not null;
    }

    async Task<bool> ColumnExistsAsync(string table, string column)
    {
        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
        await using var rdr = await cmd.ExecuteReaderAsync();
        while (await rdr.ReadAsync())
            if (string.Equals(rdr.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
