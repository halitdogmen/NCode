using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.SqlServer.Sql;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class SqlServerSqlTests
{
    [Theory]
    [InlineData(typeof(int), "INT")]
    [InlineData(typeof(int?), "INT")]
    [InlineData(typeof(long), "BIGINT")]
    [InlineData(typeof(bool), "BIT")]
    [InlineData(typeof(decimal), "DECIMAL(18,2)")]
    [InlineData(typeof(DateTime), "DATETIME2")]
    [InlineData(typeof(string), "NVARCHAR(MAX)")]
    public void MapSqlType_maps_clr_types(Type clrType, string expected) =>
        Assert.Equal(expected, SqlServerSql.MapSqlType(clrType));

    [Fact]
    public void Quote_brackets_and_escapes()
    {
        Assert.Equal("[Name]", SqlServerSql.Quote("Name"));
        Assert.Equal("[a]]b]", SqlServerSql.Quote("a]b"));
    }

    [Fact]
    public void BuildColumnDef_renders_nullability_and_storage_override()
    {
        Assert.Equal("[Age] INT NOT NULL", SqlServerSql.BuildColumnDef(IrField.Create("Age", typeof(int), false, false, false, null)));
        Assert.Equal("[Age] INT NULL", SqlServerSql.BuildColumnDef(IrField.Create("Age", typeof(int), true, false, false, null)));
        Assert.Equal("[Amount] DECIMAL(10,4) NOT NULL", SqlServerSql.BuildColumnDef(IrField.Create("Amount", typeof(decimal), false, false, false, "DECIMAL(10,4)")));
    }

    [Fact]
    public void BuildCreateTable_synthesizes_identity_key_when_absent()
    {
        var entity = new IrEntity("Tag", "Tags", [IrField.Create("Label", typeof(string), false, false, false, null)], []);

        var sql = SqlServerSql.BuildCreateTable(entity);

        Assert.Contains("[Id] BIGINT IDENTITY(1,1) PRIMARY KEY", sql);
        Assert.Contains("[Label] NVARCHAR(MAX) NOT NULL", sql);
    }

    [Fact]
    public void BuildCreateTable_uses_declared_id_without_duplicating()
    {
        var entity = new IrEntity("Person", "People",
        [
            IrField.Create("Id", typeof(long), false, false, false, null),
            IrField.Create("Name", typeof(string), false, false, false, null)
        ], []);

        var sql = SqlServerSql.BuildCreateTable(entity);

        Assert.Contains("[Id] BIGINT IDENTITY(1,1) PRIMARY KEY", sql);
        Assert.Equal(1, sql.Split("[Id]").Length - 1); // exactly one Id column
    }

    [Fact]
    public void BuildAddColumn_renders_alter()
    {
        var sql = SqlServerSql.BuildAddColumn("People", IrField.Create("Email", typeof(string), true, false, false, null));
        Assert.Equal("ALTER TABLE [People] ADD [Email] NVARCHAR(MAX) NULL", sql);
    }

    [Fact]
    public void StoreSchemaStatements_cover_tables_and_filtered_indexes()
    {
        var statements = SqlServerSql.StoreSchemaStatements();

        Assert.Equal(10, statements.Count); // 8 tables + 2 filtered indexes
        Assert.Contains(statements, s => s.Contains("[__Meta_Modules]") && s.Contains("IDENTITY(1,1)"));
        Assert.Contains(statements, s => s.Contains("WHERE [State] = 'Draft'"));
        Assert.Contains(statements, s => s.Contains("[__Meta_Fields]") && s.Contains("[Nullable] BIT NOT NULL"));
        Assert.All(statements, s => Assert.StartsWith("IF ", s)); // every statement is guarded
    }
}
