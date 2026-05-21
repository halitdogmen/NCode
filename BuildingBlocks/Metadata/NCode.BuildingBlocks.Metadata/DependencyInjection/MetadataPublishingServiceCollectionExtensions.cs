using Microsoft.Extensions.DependencyInjection.Extensions;
using NCode.Metadata.Publishing;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>DI registration for the provider-agnostic publishing core.</summary>
public static class MetadataPublishingServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="MetadataPublisher"/>. Requires an <c>IMetadataStore</c>,
    /// <c>ISchemaMigrator</c>, and <c>IFilterCompiler</c> to also be registered (e.g. via
    /// <c>AddEntityFrameworkMetadata()</c> and a provider's <c>Add…Metadata(...)</c>).
    /// </summary>
    public static IServiceCollection AddMetadataPublishing(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<MetadataPublisher>();
        return services;
    }
}
