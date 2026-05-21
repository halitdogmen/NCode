using NCode.Metadata;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using NCode.Metadata.PostgreSql.Migration;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class PostgreSqlSchemaMigratorTests
{
    [Theory]
    [InlineData("40001", true)]  // serialization failure
    [InlineData("40P01", true)]  // deadlock detected
    [InlineData("55P03", true)]  // lock not available
    [InlineData("23505", false)] // unique violation
    [InlineData("XX000", false)]
    [InlineData(null, false)]
    public void IsTransientError_classifies_sqlstates(string? sqlState, bool expected) =>
        Assert.Equal(expected, PostgreSqlSchemaMigrator.IsTransientError(sqlState));

    [Fact]
    public void ComputeHash_is_deterministic_and_sensitive()
    {
        var a = MetadataCompiler.Compile(
            [new ObjectMetadata("Thing", "Things", [new FieldMetadata("Id", FieldType.Long)], Array.Empty<RelationMetadata>())],
            1, new EfFilterCompiler()).Ir;
        var b = MetadataCompiler.Compile(
            [new ObjectMetadata("Other", "Other", [new FieldMetadata("Id", FieldType.Long)], Array.Empty<RelationMetadata>())],
            1, new EfFilterCompiler()).Ir;

        Assert.Equal(PostgreSqlSchemaMigrator.ComputeHash(a), PostgreSqlSchemaMigrator.ComputeHash(a));
        Assert.NotEqual(PostgreSqlSchemaMigrator.ComputeHash(a), PostgreSqlSchemaMigrator.ComputeHash(b));
    }
}
