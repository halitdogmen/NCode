using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Filtering;

namespace NCode.Metadata.Abstractions.Runtime;

/// <summary>
/// Stage 5 — the immutable, version-keyed output of the compiler.
/// Everything below this line is read-only after construction. The whole point
/// of the pattern is that you can hand a RuntimePackage to thousands of in-flight
/// requests and never worry about a metadata change racing with them: a metadata
/// change builds a NEW package; the old one is replaced atomically by PackageHost.
/// </summary>
public sealed class RuntimePackage
{
    public int Version { get; }
    public IrModel Ir { get; }
    public IReadOnlyDictionary<string, FilterFactory> FilterCompilers { get; }

    public RuntimePackage(
        int version,
        IrModel ir,
        IReadOnlyDictionary<string, FilterFactory> filterCompilers)
    {
        ArgumentNullException.ThrowIfNull(ir);
        ArgumentNullException.ThrowIfNull(filterCompilers);

        if (version < 0)
            throw new ArgumentOutOfRangeException(nameof(version), "Version cannot be negative.");

        Version         = version;
        Ir              = ir;
        FilterCompilers = filterCompilers;
    }
}