using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.Publishing;
using Semver;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class ModuleResolverTests
{
    static readonly SemVersion One = new(1);

    static ObjectMetadata Accounts() =>
        new("Accounts", "Accounts",
            [new FieldMetadata("Id", FieldType.Long), new FieldMetadata("Name", FieldType.String)],
            Array.Empty<RelationMetadata>());

    static ObjectExtensionMetadata CreditScoreExt(string targetModule = "Organization") =>
        new(targetModule, "Accounts", [new FieldMetadata("CreditScore", FieldType.Int, nullable: true)]);

    [Fact]
    public void Merges_extension_fields_into_target()
    {
        var org = new ModuleMetadata("Organization", One, [Accounts()]);
        var crm = new ModuleMetadata("Crm", One, [], [CreditScoreExt()]);

        var effective = ModuleResolver.ResolveEffectiveObjects([org, crm]);

        var accounts = Assert.Single(effective);
        Assert.Equal(3, accounts.Fields.Count);
        Assert.Contains(accounts.Fields, f => f.Name == "CreditScore");
    }

    [Fact]
    public void Matches_target_module_case_insensitively()
    {
        var org = new ModuleMetadata("Organization", One, [Accounts()]);
        var crm = new ModuleMetadata("Crm", One, [], [CreditScoreExt("ORGANIZATION")]);

        var accounts = Assert.Single(ModuleResolver.ResolveEffectiveObjects([org, crm]));
        Assert.Equal(3, accounts.Fields.Count);
    }

    [Fact]
    public void Throws_when_extension_target_missing()
    {
        var crm = new ModuleMetadata("Crm", One, [], [CreditScoreExt()]);
        Assert.Throws<MetadataPublishException>(() => ModuleResolver.ResolveEffectiveObjects([crm]));
    }

    [Fact]
    public void Throws_on_duplicate_object_key_within_module()
    {
        var module = new ModuleMetadata("M", One,
        [
            new ObjectMetadata("Dup", "T1"),
            new ObjectMetadata("Dup", "T2")
        ]);
        Assert.Throws<MetadataPublishException>(() => ModuleResolver.ResolveEffectiveObjects([module]));
    }

    [Fact]
    public void Rejects_null_modules() =>
        Assert.Throws<ArgumentNullException>(() => ModuleResolver.ResolveEffectiveObjects(null!));
}
