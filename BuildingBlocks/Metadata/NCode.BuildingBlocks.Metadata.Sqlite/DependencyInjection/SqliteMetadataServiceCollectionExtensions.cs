using Microsoft.Extensions.DependencyInjection.Extensions;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.Sqlite.Migration;
using NCode.Metadata.Sqlite.Modules;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>DI registration for the SQLite provider.</summary>
public static class SqliteMetadataServiceCollectionExtensions
{
    /// <summary>
    /// Registers the SQLite <see cref="IMetadataStore"/> and <see cref="ISchemaMigrator"/>
    /// against <paramref name="connectionString"/>.
    /// </summary>
    public static IServiceCollection AddSqliteMetadata(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton<IMetadataStore>(_ => new SqliteMetadataStore(connectionString));
        services.TryAddSingleton<ISchemaMigrator>(_ => new SqliteSchemaMigrator(connectionString));
        return services;
    }
}
