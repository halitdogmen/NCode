using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.Abstractions.Runtime;

namespace NCode.Metadata;

/// <summary>
/// Compiles raw metadata (Stage 0) into an immutable RuntimePackage (Stage 5).
/// Runs on metadata version bump — NEVER on the request path.
/// Thread-safe: the resulting RuntimePackage is immutable and safe for
/// concurrent access by multiple threads.
/// </summary>
public static class MetadataCompiler
{
    /// <summary>Compiles metadata into a RuntimePackage.</summary>
    /// <param name="metadata">Raw object metadata to compile.</param>
    /// <param name="version">Version number for the resulting package. Must be non-negative.</param>
    /// <param name="filterCompiler">Persistence-specific filter emitter used to build the per-entity filter factories.</param>
    /// <returns>A new RuntimePackage ready for use.</returns>
    /// <exception cref="ArgumentNullException">Thrown when metadata or filterCompiler is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when version is negative.</exception>
    /// <exception cref="InvalidOperationException">Thrown when metadata contains validation errors.</exception>
    public static RuntimePackage Compile(IReadOnlyList<ObjectMetadata> metadata, int version, IFilterCompiler filterCompiler)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(filterCompiler);
        if (version < 0)
            throw new ArgumentOutOfRangeException(nameof(version), "Version cannot be negative.");

        var normalized = Normalize(metadata);
        var ir         = BuildIr(normalized);
        var filterCompilers = BuildFilterCompilers(ir, filterCompiler);

        return new RuntimePackage(version, ir, filterCompilers);
    }

    /// <summary>Compiles metadata asynchronously.</summary>
    public static Task<RuntimePackage> CompileAsync(
        IReadOnlyList<ObjectMetadata> metadata,
        int version,
        IFilterCompiler filterCompiler,
        CancellationToken cancellationToken = default)
    {
        // The compilation process is CPU-bound, but we provide async surface
        // for scenarios where this is called from async call chains.
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<RuntimePackage>(cancellationToken);

        var result = Compile(metadata, version, filterCompiler);
        return Task.FromResult(result);
    }

    static IReadOnlyList<ObjectMetadata> Normalize(IReadOnlyList<ObjectMetadata> meta)
    {
        if (meta.Count == 0)
            throw new InvalidOperationException("Metadata list cannot be empty.");

        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Check for duplicate keys
        foreach (var m in meta)
        {
            if (!seen.Add(m.Key))
                throw new InvalidOperationException($"Duplicate object key: '{m.Key}'");
        }

        // Validate field names are unique within each object
        foreach (var m in meta)
        {
            var fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in m.Fields)
            {
                if (!fieldNames.Add(f.Name))
                    throw new InvalidOperationException(
                        $"Duplicate field name '{f.Name}' in object '{m.Key}'.");
            }
        }

        // Validate relations reference known entities on both ends
        foreach (var m in meta)
        {
            foreach (var r in m.Relations)
            {
                if (!seen.Contains(r.FromEntity))
                    throw new InvalidOperationException(
                        $"Relation in object '{m.Key}' has FromEntity '{r.FromEntity}' which is not a known entity.");

                if (!seen.Contains(r.ToEntity))
                    throw new InvalidOperationException(
                        $"Relation '{m.Key}' → '{r.ToEntity}' points to unknown entity.");
            }
        }

        // Field types and relation kinds are enums (FieldType / RelationKind), so they
        // are valid by construction — no string validation is needed here.
        return meta;
    }

    static IrModel BuildIr(IReadOnlyList<ObjectMetadata> meta)
    {
        var entities = new Dictionary<string, IrEntity>(StringComparer.Ordinal);

        foreach (var m in meta)
        {
            var irFields = m.Fields.Select(f => new IrField(
                f.Name,
                ResolveClrType(f.Type, f.Nullable),
                f.Nullable,
                f.IsFilterable,
                f.IsSortable,
                f.StorageType)).ToList();

            var irRelations = m.Relations.Select(r => new IrRelation(
                r.FromEntity,
                r.ToEntity,
                r.Kind,
                r.ForeignKey)).ToList();

            entities[m.Key] = new IrEntity(m.Key, m.Table, irFields, irRelations);
        }

        return new IrModel(entities);
    }

    static IReadOnlyDictionary<string, FilterFactory> BuildFilterCompilers(IrModel ir, IFilterCompiler filterCompiler)
    {
        var compilers = new Dictionary<string, FilterFactory>(StringComparer.Ordinal);

        foreach (var kv in ir.Entities)
        {
            var entityKey = kv.Key;
            var entity = kv.Value;

            compilers[entityKey] = (field, op, value) =>
                filterCompiler.Build(entity, field, op, value);
        }

        return compilers;
    }

    /// <summary>
    /// Maps a <see cref="FieldType"/> to its CLR <see cref="Type"/>. When
    /// <paramref name="nullable"/> is true, value types are returned as their nullable
    /// form (e.g. <c>int?</c>); <see cref="FieldType.String"/> is a reference type and is
    /// unaffected by nullability.
    /// </summary>
    public static Type ResolveClrType(FieldType type, bool nullable)
        => type switch
        {
            FieldType.Int      => nullable ? typeof(int?)      : typeof(int),
            FieldType.Long     => nullable ? typeof(long?)     : typeof(long),
            FieldType.Decimal  => nullable ? typeof(decimal?)  : typeof(decimal),
            FieldType.Bool     => nullable ? typeof(bool?)     : typeof(bool),
            FieldType.DateTime => nullable ? typeof(DateTime?) : typeof(DateTime),
            FieldType.String   => typeof(string),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unhandled field type.")
        };
}