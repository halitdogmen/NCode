using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Configuration-driven composition for the metadata system. Reads the database provider
/// and connection string from the <c>Metadata</c> configuration section and registers the
/// publishing core, the EF Core filter compiler, and the selected provider's store/migrator.
/// </summary>
public static class MetadataServiceCollectionExtensions
{
    /// <summary>
    /// Wires the metadata system from the <c>Metadata</c> configuration section:
    /// <c>Provider</c> (Sqlite | SqlServer | PostgreSql) and <c>ConnectionString</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the provider is missing or unknown, or the connection string is missing.</exception>
    public static IServiceCollection AddMetadataFromConfiguration(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection("Metadata");
        var provider = section["Provider"];
        var connectionString = section["ConnectionString"];

        if (string.IsNullOrWhiteSpace(provider))
            throw new InvalidOperationException("Configuration 'Metadata:Provider' is required.");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Configuration 'Metadata:ConnectionString' is required.");

        services.AddMetadataPublishing();
        services.AddEntityFrameworkMetadata();

        switch (provider.Trim().ToLowerInvariant())
        {
            case "sqlite":
                services.AddSqliteMetadata(connectionString);
                break;
            case "sqlserver":
                services.AddSqlServerMetadata(connectionString);
                break;
            case "postgresql":
            case "postgres":
                services.AddPostgreSqlMetadata(connectionString);
                break;
            default:
                throw new InvalidOperationException(
                    $"Unknown 'Metadata:Provider' value '{provider}'. Expected: Sqlite, SqlServer, or PostgreSql.");
        }

        return services;
    }
}
