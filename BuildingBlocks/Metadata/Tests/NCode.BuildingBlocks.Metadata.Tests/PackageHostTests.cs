using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Runtime;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class PackageHostTests
{
    static RuntimePackage Package(int version) =>
        new(version, new IrModel(), new Dictionary<string, FilterFactory>());

    [Fact]
    public void Current_returns_initial_package()
    {
        var initial = Package(1);
        var host = new PackageHost(initial);

        Assert.Same(initial, host.Current);
        Assert.Same(initial, host.TryCurrent);
    }

    [Fact]
    public void Swap_atomically_replaces_current()
    {
        var host = new PackageHost(Package(1));
        var next = Package(2);

        host.Swap(next);

        Assert.Same(next, host.Current);
        Assert.Equal(2, host.Current.Version);
    }

    [Fact]
    public void Ctor_rejects_null_initial() =>
        Assert.Throws<ArgumentNullException>(() => new PackageHost(null!));

    [Fact]
    public void Swap_rejects_null()
    {
        var host = new PackageHost(Package(1));
        Assert.Throws<ArgumentNullException>(() => host.Swap(null!));
    }
}
