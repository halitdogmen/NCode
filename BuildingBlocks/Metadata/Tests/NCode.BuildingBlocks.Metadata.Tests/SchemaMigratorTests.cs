using Microsoft.Data.Sqlite;
using NCode.Metadata;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using NCode.Metadata.Sqlite.Migration;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class SchemaMigratorTests : IDisposable
{
    private readonly string _path;
    private readonly string _connectionString;

    public SchemaMigratorTests()
    {
        _path = Path.Combine(Path.GetTempPath(), $"ncode_mig_{Guid.NewGuid():N}.db");
        _connectionString = $"Data Source={_path};Pooling=False";
    }

    public void Dispose()
    {
        foreach (var file in new[] { _path, _path + "-wal", _path + "-shm" })
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch { /* best-effort */ }
        }
    }

    static IrModel Ir() =>
        MetadataCompiler.Compile(
        [
            new ObjectMetadata("Thing", "Things",
            [
                new FieldMetadata("Id", FieldType.Long),
                new FieldMetadata("Title", FieldType.String),
                new FieldMetadata("Price", FieldType.Decimal),
                new FieldMetadata("Active", FieldType.Bool),
                new FieldMetadata("CreatedAt", FieldType.DateTime, nullable: true),
                new FieldMetadata("Code", FieldType.String, storageType: "TEXT")
            ], Array.Empty<RelationMetadata>())
        ], 1, new EfFilterCompiler()).Ir;

    [Fact]
    public void EnsureSchema_creates_then_short_circuits()
    {
        var ir = Ir();

        var first = SchemaMigrator.EnsureSchema(ir, _connectionString);
        var second = SchemaMigrator.EnsureSchema(ir, _connectionString);

        Assert.True(first.Changed);
        Assert.True(first.OperationCount > 0);
        Assert.False(second.Changed);
        Assert.Equal(0, second.OperationCount);
        Assert.Equal(first.Hash, second.Hash);
    }

    [Fact]
    public async Task EnsureSchemaAsync_applies_changes()
    {
        var result = await SchemaMigrator.EnsureSchemaAsync(Ir(), _connectionString);
        Assert.True(result.Changed);
    }

    [Fact]
    public void ComputeHash_is_deterministic_and_sensitive()
    {
        var ir = Ir();
        Assert.Equal(SchemaMigrator.ComputeHash(ir), SchemaMigrator.ComputeHash(ir));

        var other = MetadataCompiler.Compile(
            [new ObjectMetadata("Other", "Other", [new FieldMetadata("Id", FieldType.Long)], Array.Empty<RelationMetadata>())],
            1, new EfFilterCompiler()).Ir;
        Assert.NotEqual(SchemaMigrator.ComputeHash(ir), SchemaMigrator.ComputeHash(other));
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(6, true)]
    [InlineData(1, false)]
    public void IsTransientError_classifies_codes(int code, bool expected) =>
        Assert.Equal(expected, SchemaMigrator.IsTransientError(new SqliteException("x", code)));
}
