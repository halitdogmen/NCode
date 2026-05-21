using Microsoft.Extensions.DependencyInjection;
using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.EntityFrameworkCore.Filtering;
using NCode.Metadata.Publishing;
using NCode.Metadata.PostgreSql.Modules;
using NCode.Metadata.Sqlite.Modules;
using NCode.Metadata.SqlServer.Modules;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class ServiceRegistrationTests
{
    [Fact]
    public void Sqlite_composition_resolves_full_graph()
    {
        using var provider = new ServiceCollection()
            .AddMetadataPublishing()
            .AddEntityFrameworkMetadata()
            .AddSqliteMetadata("Data Source=:memory:")
            .BuildServiceProvider();

        Assert.NotNull(provider.GetService<MetadataPublisher>());
        Assert.IsType<SqliteMetadataStore>(provider.GetRequiredService<IMetadataStore>());
        Assert.IsType<EfFilterCompiler>(provider.GetRequiredService<IFilterCompiler>());
        Assert.NotNull(provider.GetRequiredService<ISchemaMigrator>());
    }

    [Fact]
    public void SqlServer_composition_resolves_full_graph()
    {
        using var provider = new ServiceCollection()
            .AddMetadataPublishing()
            .AddEntityFrameworkMetadata()
            .AddSqlServerMetadata("Server=.;Database=x;Trusted_Connection=True;")
            .BuildServiceProvider();

        Assert.NotNull(provider.GetService<MetadataPublisher>());
        Assert.IsType<SqlServerMetadataStore>(provider.GetRequiredService<IMetadataStore>());
    }

    [Fact]
    public void PostgreSql_composition_resolves_full_graph()
    {
        using var provider = new ServiceCollection()
            .AddMetadataPublishing()
            .AddEntityFrameworkMetadata()
            .AddPostgreSqlMetadata("Host=localhost;Database=x;Username=u;Password=p")
            .BuildServiceProvider();

        Assert.NotNull(provider.GetService<MetadataPublisher>());
        Assert.IsType<PostgreSqlMetadataStore>(provider.GetRequiredService<IMetadataStore>());
    }

    [Fact]
    public void AddPostgreSqlMetadata_validates_connection_string() =>
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddPostgreSqlMetadata(" "));

    [Fact]
    public void Provider_registration_is_idempotent_first_wins()
    {
        using var provider = new ServiceCollection()
            .AddSqliteMetadata("Data Source=:memory:")
            .AddSqlServerMetadata("Server=.;Database=x;Trusted_Connection=True;")
            .BuildServiceProvider();

        // TryAdd keeps the first registration (SQLite).
        Assert.IsType<SqliteMetadataStore>(provider.GetRequiredService<IMetadataStore>());
    }

    [Fact]
    public void AddSqliteMetadata_validates_connection_string() =>
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddSqliteMetadata(" "));

    [Fact]
    public void AddSqlServerMetadata_validates_connection_string() =>
        Assert.Throws<ArgumentException>(() => new ServiceCollection().AddSqlServerMetadata(" "));
}
