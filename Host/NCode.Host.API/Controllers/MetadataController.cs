using Microsoft.AspNetCore.Mvc;
using NCode.Metadata.Abstractions.Modules;

namespace NCode.Host.API.Controllers;

/// <summary>
/// Read-only endpoints over the configured metadata store. Verifies the end-to-end
/// integration (config → DI → provider store → database).
/// </summary>
[ApiController]
[Route("api/[controller]")]
public sealed class MetadataController : ControllerBase
{
    private readonly IMetadataStore _store;
    private readonly IConfiguration _configuration;

    public MetadataController(IMetadataStore store, IConfiguration configuration)
    {
        _store = store;
        _configuration = configuration;
    }

    /// <summary>Returns the active provider configured in the <c>Metadata</c> section.</summary>
    [HttpGet]
    public object GetInfo() => new { provider = _configuration["Metadata:Provider"] };

    /// <summary>Lists all known module names.</summary>
    [HttpGet("modules")]
    public async Task<IReadOnlyList<string>> GetModules(CancellationToken cancellationToken) =>
        await _store.ListModuleNamesAsync(cancellationToken);

    /// <summary>Lists the published versions of a module, newest first.</summary>
    [HttpGet("modules/{name}/versions")]
    public async Task<IEnumerable<object>> GetVersions(string name, CancellationToken cancellationToken)
    {
        var versions = await _store.ListPublishedAsync(name, cancellationToken);
        return versions.Select(v => new
        {
            module = v.ModuleName,
            version = v.Version.ToString(),
            publishedAt = v.PublishedAt
        });
    }
}
