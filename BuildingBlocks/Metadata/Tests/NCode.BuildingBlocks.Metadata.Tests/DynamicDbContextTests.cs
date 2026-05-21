using System.Linq.Expressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NCode.Metadata;
using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using NCode.Metadata.EntityFrameworkCore.Storage;
using NCode.Metadata.Sqlite.Migration;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

/// <summary>
/// Exercises <see cref="DynamicDbContext"/> end-to-end (model build, querying, raw SQL)
/// and the EF Core filter compiler's operator translation against a real SQLite database.
/// </summary>
public sealed class DynamicDbContextTests : IAsyncLifetime
{
    private string _path = "";
    private string _connectionString = "";
    private IrModel _ir = new();
    private DynamicDbContext _ctx = null!;

    public async Task InitializeAsync()
    {
        _path = Path.Combine(Path.GetTempPath(), $"ncode_ctx_{Guid.NewGuid():N}.db");
        _connectionString = $"Data Source={_path};Pooling=False";

        _ir = MetadataCompiler.Compile(
        [
            new ObjectMetadata("Person", "People",
            [
                new FieldMetadata("Id", FieldType.Long),
                new FieldMetadata("Name", FieldType.String, isFilterable: true),
                new FieldMetadata("Age", FieldType.Int, isFilterable: true)
            ], Array.Empty<RelationMetadata>())
        ], 1, new EfFilterCompiler()).Ir;

        SchemaMigrator.EnsureSchema(_ir, _connectionString);

        await using (var conn = new SqliteConnection(_connectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO People (Name, Age) VALUES ('Alice', 30), ('Bob', 17), ('Carol', 40);";
            await cmd.ExecuteNonQueryAsync();
        }

        _ctx = new DynamicDbContext(
            new DbContextOptionsBuilder<DynamicDbContext>().UseSqlite(_connectionString).Options, _ir);
    }

    public async Task DisposeAsync()
    {
        await _ctx.DisposeAsync();
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch { /* best-effort */ }
        }
    }

    Expression<Func<Dictionary<string, object>, bool>> Filter(string field, FilterOperator op, object? value) =>
        (Expression<Func<Dictionary<string, object>, bool>>)new EfFilterCompiler().Build(_ir.TryGetEntity("Person")!, field, op, value);

    [Fact]
    public async Task Query_applies_comparison_filter_via_sql()
    {
        var rows = await _ctx.Query("Person").Where(Filter("Age", FilterOperator.GreaterThan, 18)).ToListAsync();

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.True(Convert.ToInt32(r["Age"]) > 18));
    }

    [Fact]
    public async Task Query_applies_string_filter_via_sql()
    {
        var rows = await _ctx.Query("Person").Where(Filter("Name", FilterOperator.StartsWith, "A")).ToListAsync();

        Assert.Equal("Alice", Assert.Single(rows)["Name"]);
    }

    [Fact]
    public async Task ExecuteQueryAsync_runs_parameterized_sql()
    {
        var rows = await _ctx.ExecuteQueryAsync(
            "Person",
            "SELECT * FROM People WHERE Age >= $min ORDER BY Age;",
            new Dictionary<string, object?> { ["$min"] = 30 });

        Assert.Equal(2, rows.Count);
        Assert.Equal("Alice", rows[0]["Name"]);
    }

    [Fact]
    public async Task ExecuteQueryAsync_validates_arguments()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _ctx.ExecuteQueryAsync(" ", "SELECT 1;"));
        await Assert.ThrowsAsync<ArgumentException>(() => _ctx.ExecuteQueryAsync("Person", " "));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _ctx.ExecuteQueryAsync("Ghost", "SELECT 1;"));
    }

    [Fact]
    public void Query_unknown_entity_throws_and_TryQuery_returns_null()
    {
        Assert.Throws<InvalidOperationException>(() => _ctx.Query("Ghost"));
        Assert.Null(_ctx.TryQuery("Ghost"));
        Assert.NotNull(_ctx.TryQuery("Person"));
    }

    [Fact]
    public void Ctor_rejects_null_ir()
    {
        var options = new DbContextOptionsBuilder<DynamicDbContext>().UseSqlite(_connectionString).Options;
        Assert.Throws<ArgumentNullException>(() => new DynamicDbContext(options, null!));
    }

    [Fact]
    public async Task Synthesizes_key_when_metadata_has_no_id()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ncode_ctx_nokey_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={path};Pooling=False";
        try
        {
            var ir = MetadataCompiler.Compile(
                [new ObjectMetadata("Tag", "Tags", [new FieldMetadata("Label", FieldType.String)], Array.Empty<RelationMetadata>())],
                1, new EfFilterCompiler()).Ir;
            SchemaMigrator.EnsureSchema(ir, connectionString);

            await using (var conn = new SqliteConnection(connectionString))
            {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO Tags (Label) VALUES ('x');";
                await cmd.ExecuteNonQueryAsync();
            }

            await using var ctx = new DynamicDbContext(
                new DbContextOptionsBuilder<DynamicDbContext>().UseSqlite(connectionString).Options, ir);

            var rows = await ctx.Query("Tag").ToListAsync();
            Assert.Single(rows);
            Assert.True(Convert.ToInt64(rows[0]["Id"]) > 0); // synthesized key populated
        }
        finally
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
            {
                try { if (File.Exists(file)) File.Delete(file); }
                catch { /* best-effort */ }
            }
        }
    }
}
