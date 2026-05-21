using NCode.Metadata;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using NCode.Metadata.SqlServer.Migration;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class SqlServerSchemaMigratorTests
{
    [Theory]
    [InlineData(1205, true)] // deadlock victim
    [InlineData(1222, true)] // lock request timeout
    [InlineData(-2, true)]   // command timeout
    [InlineData(0, false)]
    [InlineData(50000, false)]
    public void IsTransientError_classifies_numbers(int number, bool expected) =>
        Assert.Equal(expected, SqlServerSchemaMigrator.IsTransientError(number));

    [Fact]
    public void ComputeHash_is_deterministic_and_sensitive()
    {
        var a = MetadataCompiler.Compile(
            [new ObjectMetadata("Thing", "Things", [new FieldMetadata("Id", FieldType.Long)], Array.Empty<RelationMetadata>())],
            1, new EfFilterCompiler()).Ir;
        var b = MetadataCompiler.Compile(
            [new ObjectMetadata("Other", "Other", [new FieldMetadata("Id", FieldType.Long)], Array.Empty<RelationMetadata>())],
            1, new EfFilterCompiler()).Ir;

        Assert.Equal(SqlServerSchemaMigrator.ComputeHash(a), SqlServerSchemaMigrator.ComputeHash(a));
        Assert.NotEqual(SqlServerSchemaMigrator.ComputeHash(a), SqlServerSchemaMigrator.ComputeHash(b));
    }
}
