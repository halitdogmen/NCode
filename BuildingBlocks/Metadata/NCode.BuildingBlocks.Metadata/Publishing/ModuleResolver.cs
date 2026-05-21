using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Modules;

namespace NCode.Metadata.Publishing;

/// <summary>
/// Merges a set of modules into their effective object definitions: each module's own
/// objects form the bases, and every <see cref="ObjectExtensionMetadata"/> is folded into
/// its target object (adding fields and relations). The result is the flat object list
/// that the compiler and migrator operate on.
/// </summary>
public static class ModuleResolver
{
    /// <summary>
    /// Resolves the effective objects across <paramref name="modules"/>.
    /// </summary>
    /// <exception cref="MetadataPublishException">
    /// Thrown when an extension targets an object that none of the modules defines.
    /// </exception>
    public static IReadOnlyList<ObjectMetadata> ResolveEffectiveObjects(IReadOnlyCollection<ModuleMetadata> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        // Bases keyed by (owning module, object key). Module names are case-insensitive
        // (matching the store); object keys are matched exactly (matching the compiler).
        var bases = new Dictionary<(string Module, string Key), Accumulator>();

        foreach (var module in modules)
        foreach (var obj in module.Objects)
        {
            var key = (module.Name.ToLowerInvariant(), obj.Key);
            if (!bases.TryAdd(key, new Accumulator(obj)))
                throw new MetadataPublishException(
                    $"Object '{obj.Key}' is defined more than once in module '{module.Name}'.");
        }

        foreach (var module in modules)
        foreach (var ext in module.Extensions)
        {
            var key = (ext.TargetModule.ToLowerInvariant(), ext.TargetObject);
            if (!bases.TryGetValue(key, out var target))
                throw new MetadataPublishException(
                    $"Module '{module.Name}' extends '{ext.TargetModule}.{ext.TargetObject}', " +
                    "which was not found among the published modules.");

            target.Fields.AddRange(ext.Fields);
            target.Relations.AddRange(ext.Relations);
        }

        return bases.Values.Select(a => a.Build()).ToList();
    }

    private sealed class Accumulator
    {
        private readonly string _key;
        private readonly string _table;

        public List<FieldMetadata> Fields { get; }
        public List<RelationMetadata> Relations { get; }

        public Accumulator(ObjectMetadata baseObject)
        {
            _key = baseObject.Key;
            _table = baseObject.Table;
            Fields = [.. baseObject.Fields];
            Relations = [.. baseObject.Relations];
        }

        public ObjectMetadata Build() => new(_key, _table, Fields, Relations);
    }
}
