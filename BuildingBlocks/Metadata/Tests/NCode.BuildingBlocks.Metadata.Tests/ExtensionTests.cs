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
/// Coverage for cross-module object extensions: a module (Crm) adding fields/relations to
/// an object (Accounts) owned by another module (Organization).
/// </summary>
public sealed class ExtensionTests : IDisposable
{
    private readonly string _path;
    private readonly string _connectionString;
    private readonly SqliteMetadataStore _store;
    private readonly MetadataPublisher _publisher;

    public ExtensionTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"ncode_ext_{Guid.NewGuid():N}.db");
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
    public async Task Crm_extension_adds_column_to_Organization_Accounts()
    {
        await _store.EnsureStoreSchemaAsync();
        await PublishOrganizationAsync(V("1.0.0"));

        // Crm contributes a CreditScore column to Organization's Accounts.
        await _publisher.SaveDraftAsync(new ModuleMetadata("Crm", V("1.0.0"), [],
        [
            new ObjectExtensionMetadata("Organization", "Accounts",
                [new FieldMetadata("CreditScore", FieldType.Int, nullable: true)])
        ]));

        var result = await _publisher.PublishAsync("Crm");

        Assert.True(result.Migration.Changed);
        Assert.True(await ColumnExistsAsync("Accounts", "CreditScore"));
        Assert.NotNull(await _store.GetLatestPublishedAsync("Crm"));
    }

    [Fact]
    public async Task Extension_with_relation_round_trips()
    {
        await _store.EnsureStoreSchemaAsync();
        await PublishOrganizationAsync(V("1.0.0"));

        await _publisher.SaveDraftAsync(new ModuleMetadata("Crm", V("1.0.0"), [],
        [
            new ObjectExtensionMetadata("Organization", "Accounts",
                [new FieldMetadata("ManagerId", FieldType.Long, nullable: true)],
                [new RelationMetadata("Accounts", "Accounts", RelationKind.ManyToOne, "ManagerId")])
        ]));
        await _publisher.PublishAsync("Crm");

        var crm = await _store.GetLatestPublishedAsync("Crm");
        Assert.NotNull(crm);
        var ext = Assert.Single(crm!.Extensions);
        Assert.Equal("Organization", ext.TargetModule);
        Assert.Equal("Accounts", ext.TargetObject);
        Assert.Equal("ManagerId", Assert.Single(ext.Fields).Name);
        Assert.Equal(RelationKind.ManyToOne, Assert.Single(ext.Relations).Kind);
    }

    [Fact]
    public async Task Extension_field_name_conflict_is_rejected()
    {
        await _store.EnsureStoreSchemaAsync();
        await PublishOrganizationAsync(V("1.0.0"));

        // "Name" already exists on the base Accounts object.
        await _publisher.SaveDraftAsync(new ModuleMetadata("Crm", V("1.0.0"), [],
        [
            new ObjectExtensionMetadata("Organization", "Accounts",
                [new FieldMetadata("Name", FieldType.String)])
        ]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => _publisher.PublishAsync("Crm"));
    }

    [Fact]
    public async Task Extension_with_unpublished_target_is_rejected()
    {
        await _store.EnsureStoreSchemaAsync();
        // Organization is never published.

        await _publisher.SaveDraftAsync(new ModuleMetadata("Crm", V("1.0.0"), [],
        [
            new ObjectExtensionMetadata("Organization", "Accounts",
                [new FieldMetadata("CreditScore", FieldType.Int, nullable: true)])
        ]));

        await Assert.ThrowsAsync<MetadataPublishException>(() => _publisher.PublishAsync("Crm"));
    }

    // ─── helpers ──────────────────────────────────────────────────────────────

    static SemVersion V(string s) => SemVersion.Parse(s, SemVersionStyles.Strict);

    async Task PublishOrganizationAsync(SemVersion version)
    {
        await _publisher.SaveDraftAsync(new ModuleMetadata("Organization", version,
        [
            new ObjectMetadata("Accounts", "Accounts",
                [
                    new FieldMetadata("Id", FieldType.Long),
                    new FieldMetadata("Name", FieldType.String, isFilterable: true)
                ],
                Array.Empty<RelationMetadata>())
        ]));
        await _publisher.PublishAsync("Organization");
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
