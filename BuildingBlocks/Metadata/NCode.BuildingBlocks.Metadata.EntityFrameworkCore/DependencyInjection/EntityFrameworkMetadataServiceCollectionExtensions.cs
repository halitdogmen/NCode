using Microsoft.Extensions.DependencyInjection.Extensions;
using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.EntityFrameworkCore.Filtering;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>DI registration for the EF Core integration.</summary>
public static class EntityFrameworkMetadataServiceCollectionExtensions
{
    /// <summary>Registers the EF Core <see cref="IFilterCompiler"/> (<see cref="EfFilterCompiler"/>).</summary>
    public static IServiceCollection AddEntityFrameworkMetadata(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IFilterCompiler, EfFilterCompiler>();
        return services;
    }
}
