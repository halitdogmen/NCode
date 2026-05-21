using Microsoft.Extensions.DependencyInjection.Extensions;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.PostgreSql.Migration;
using NCode.Metadata.PostgreSql.Modules;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>DI registration for the PostgreSQL provider.</summary>
public static class PostgreSqlMetadataServiceCollectionExtensions
{
    /// <summary>
    /// Registers the PostgreSQL <see cref="IMetadataStore"/> and <see cref="ISchemaMigrator"/>
    /// against <paramref name="connectionString"/>.
    /// </summary>
    public static IServiceCollection AddPostgreSqlMetadata(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton<IMetadataStore>(_ => new PostgreSqlMetadataStore(connectionString));
        services.TryAddSingleton<ISchemaMigrator>(_ => new PostgreSqlSchemaMigrator(connectionString));
        return services;
    }
}
