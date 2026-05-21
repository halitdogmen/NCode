using Microsoft.Extensions.DependencyInjection.Extensions;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.SqlServer.Migration;
using NCode.Metadata.SqlServer.Modules;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>DI registration for the SQL Server provider.</summary>
public static class SqlServerMetadataServiceCollectionExtensions
{
    /// <summary>
    /// Registers the SQL Server <see cref="IMetadataStore"/> and <see cref="ISchemaMigrator"/>
    /// against <paramref name="connectionString"/>.
    /// </summary>
    public static IServiceCollection AddSqlServerMetadata(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton<IMetadataStore>(_ => new SqlServerMetadataStore(connectionString));
        services.TryAddSingleton<ISchemaMigrator>(_ => new SqlServerSchemaMigrator(connectionString));
        return services;
    }
}
