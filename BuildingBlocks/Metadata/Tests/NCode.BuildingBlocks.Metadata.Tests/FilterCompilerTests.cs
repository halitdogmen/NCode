using System.Linq.Expressions;
using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class FilterCompilerTests
{
    static readonly IrEntity Person = new("Person", "People",
    [
        IrField.Create("Name",   typeof(string), false, isFilterable: true,  false, null),
        IrField.Create("Age",    typeof(int),    false, isFilterable: true,  false, null),
        IrField.Create("Nick",   typeof(string), true,  isFilterable: true,  false, null),
        IrField.Create("Secret", typeof(string), false, isFilterable: false, false, null)
    ], []);

    static readonly EfFilterCompiler Compiler = new();

    [Theory]
    [InlineData(FilterOperator.Equal)]
    [InlineData(FilterOperator.NotEqual)]
    [InlineData(FilterOperator.GreaterThan)]
    [InlineData(FilterOperator.LessThan)]
    [InlineData(FilterOperator.GreaterOrEqual)]
    [InlineData(FilterOperator.LessOrEqual)]
    public void Build_handles_comparison_operators(FilterOperator op)
    {
        var lambda = Compiler.Build(Person, "Age", op, 18);
        Assert.IsAssignableFrom<Expression<Func<Dictionary<string, object>, bool>>>(lambda);
        Assert.Single(lambda.Parameters);
    }

    [Theory]
    [InlineData(FilterOperator.Contains)]
    [InlineData(FilterOperator.StartsWith)]
    [InlineData(FilterOperator.EndsWith)]
    public void Build_handles_string_operators(FilterOperator op)
    {
        var lambda = Compiler.Build(Person, "Name", op, "a");
        Assert.NotNull(lambda);
    }

    [Fact]
    public void Build_allows_null_on_nullable_field() =>
        Assert.NotNull(Compiler.Build(Person, "Nick", FilterOperator.Equal, null));

    [Fact]
    public void Build_rejects_null_entity() =>
        Assert.Throws<ArgumentNullException>(() => Compiler.Build(null!, "Age", FilterOperator.Equal, 1));

    [Fact]
    public void Build_rejects_blank_field() =>
        Assert.Throws<ArgumentException>(() => Compiler.Build(Person, " ", FilterOperator.Equal, 1));

    [Fact]
    public void Build_rejects_unknown_field() =>
        Assert.Throws<InvalidOperationException>(() => Compiler.Build(Person, "Ghost", FilterOperator.Equal, 1));

    [Fact]
    public void Build_rejects_non_filterable_field() =>
        Assert.Throws<InvalidOperationException>(() => Compiler.Build(Person, "Secret", FilterOperator.Equal, "x"));

    [Fact]
    public void Build_rejects_null_on_non_nullable_field() =>
        Assert.Throws<InvalidOperationException>(() => Compiler.Build(Person, "Age", FilterOperator.Equal, null));

    [Fact]
    public void Build_rejects_undefined_operator() =>
        Assert.Throws<NotSupportedException>(() => Compiler.Build(Person, "Age", (FilterOperator)999, 1));
}
