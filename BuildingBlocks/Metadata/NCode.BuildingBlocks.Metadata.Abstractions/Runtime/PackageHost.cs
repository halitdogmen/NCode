namespace NCode.Metadata.Abstractions.Runtime;

/// <summary>
/// Holds the CURRENT RuntimePackage and provides atomic swap.
/// Thread-safe: readers see either the old or the new package, never a partial state.
/// </summary>
public sealed class PackageHost
{
    private RuntimePackage _current;

    public PackageHost(RuntimePackage initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        _current = initial;
    }

    /// <summary>Gets the current RuntimePackage atomically.</summary>
    public RuntimePackage Current
    {
        get
        {
            var pkg = Volatile.Read(ref _current);
            return pkg ?? throw new InvalidOperationException("PackageHost has no current package.");
        }
    }

    /// <summary>
    /// Atomically swaps to a new package. Old package becomes eligible for GC.
    /// </summary>
    /// <param name="next">The new package to install.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="next"/> is null.</exception>
    public void Swap(RuntimePackage next)
    {
        ArgumentNullException.ThrowIfNull(next);
        Interlocked.Exchange(ref _current, next);
    }

    /// <summary>
    /// Gets the current package without null check. Returns null if no package has been set.
    /// Use <see cref="Current"/> for guaranteed non-null access.
    /// </summary>
    public RuntimePackage? TryCurrent => Volatile.Read(ref _current);
}