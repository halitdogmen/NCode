using NCode.Metadata;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class MetadataCompilerTests
{
    static readonly EfFilterCompiler Filter = new();

    static ObjectMetadata Obj(string key, params FieldMetadata[] fields) =>
        new(key, key, fields, Array.Empty<RelationMetadata>());

    [Theory]
    [InlineData(FieldType.String, false, typeof(string))]
    [InlineData(FieldType.Int, false, typeof(int))]
    [InlineData(FieldType.Int, true, typeof(int?))]
    [InlineData(FieldType.Long, true, typeof(long?))]
    [InlineData(FieldType.Decimal, true, typeof(decimal?))]
    [InlineData(FieldType.Bool, false, typeof(bool))]
    [InlineData(FieldType.DateTime, true, typeof(DateTime?))]
    public void ResolveClrType_maps_each_type(FieldType type, bool nullable, Type expected) =>
        Assert.Equal(expected, MetadataCompiler.ResolveClrType(type, nullable));

    [Fact]
    public void Compile_builds_ir_and_filter_factory()
    {
        var pkg = MetadataCompiler.Compile([Obj("A", new FieldMetadata("Id", FieldType.Long))], 7, Filter);

        Assert.Equal(7, pkg.Version);
        Assert.True(pkg.Ir.Entities.ContainsKey("A"));
        Assert.True(pkg.FilterCompilers.ContainsKey("A"));
    }

    [Fact]
    public void Compile_rejects_invalid_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => MetadataCompiler.Compile(null!, 1, Filter));
        Assert.Throws<ArgumentNullException>(() => MetadataCompiler.Compile([Obj("A")], 1, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => MetadataCompiler.Compile([Obj("A")], -1, Filter));
    }

    [Fact]
    public void Compile_rejects_empty_list() =>
        Assert.Throws<InvalidOperationException>(() => MetadataCompiler.Compile([], 1, Filter));

    [Fact]
    public void Compile_rejects_duplicate_object_key() =>
        Assert.Throws<InvalidOperationException>(() => MetadataCompiler.Compile([Obj("A"), Obj("A")], 1, Filter));

    [Fact]
    public void Compile_rejects_duplicate_field_name() =>
        Assert.Throws<InvalidOperationException>(() =>
            MetadataCompiler.Compile([Obj("A", new FieldMetadata("X", FieldType.Int), new FieldMetadata("X", FieldType.Int))], 1, Filter));

    [Fact]
    public void Compile_rejects_relation_to_unknown_entity()
    {
        var obj = new ObjectMetadata("A", "A",
            [new FieldMetadata("Id", FieldType.Long)],
            [new RelationMetadata("A", "Ghost", RelationKind.ManyToOne, "GhostId")]);
        Assert.Throws<InvalidOperationException>(() => MetadataCompiler.Compile([obj], 1, Filter));
    }

    [Fact]
    public async Task CompileAsync_returns_package()
    {
        var pkg = await MetadataCompiler.CompileAsync([Obj("A", new FieldMetadata("Id", FieldType.Long))], 1, Filter);
        Assert.Equal(1, pkg.Version);
    }

    [Fact]
    public async Task CompileAsync_honors_cancellation()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => MetadataCompiler.CompileAsync([Obj("A")], 1, Filter, cts.Token));
    }
}
