using NCode.Metadata.Abstractions.Filtering;
using NCode.Metadata.Abstractions.Ir;
using NCode.Metadata.Abstractions.Metadata;
using NCode.Metadata.Abstractions.Migration;
using NCode.Metadata.Abstractions.Modules;
using NCode.Metadata.Abstractions.Runtime;
using Semver;
using Xunit;

namespace NCode.BuildingBlocks.Metadata.Tests;

public sealed class RecordValidationTests
{
    [Fact]
    public void FieldMetadata_trims_name_and_rejects_blank()
    {
        Assert.Equal("Age", new FieldMetadata("  Age  ", FieldType.Int).Name);
        Assert.Throws<ArgumentException>(() => new FieldMetadata(" ", FieldType.Int));
    }

    [Fact]
    public void RelationMetadata_rejects_blank_arguments()
    {
        Assert.Throws<ArgumentException>(() => new RelationMetadata(" ", "B", RelationKind.OneToMany, "fk"));
        Assert.Throws<ArgumentException>(() => new RelationMetadata("A", " ", RelationKind.OneToMany, "fk"));
        Assert.Throws<ArgumentException>(() => new RelationMetadata("A", "B", RelationKind.OneToMany, " "));
    }

    [Fact]
    public void ObjectMetadata_validates_key_and_table()
    {
        Assert.Throws<ArgumentException>(() => new ObjectMetadata(" ", "T"));
        Assert.Throws<ArgumentException>(() => new ObjectMetadata("K", " "));
        var obj = new ObjectMetadata("K", "T");
        Assert.Empty(obj.Fields);
        Assert.Empty(obj.Relations);
    }

    [Fact]
    public void IrField_validates_and_creates()
    {
        Assert.Throws<ArgumentException>(() => new IrField(" ", typeof(int), false, false, false, null));
        Assert.Throws<ArgumentNullException>(() => new IrField("N", null!, false, false, false, null));
        var f = IrField.Create("N", typeof(int), true, true, true, "int");
        Assert.Equal(typeof(int), f.ClrType);
    }

    [Fact]
    public void IrEntity_validates_and_looks_up_fields()
    {
        var fields = new[] { new IrField("Id", typeof(long), false, false, false, null) };
        Assert.Throws<ArgumentException>(() => new IrEntity(" ", "T", fields, []));
        Assert.Throws<ArgumentException>(() => new IrEntity("E", " ", fields, []));
        Assert.Throws<ArgumentNullException>(() => new IrEntity("E", "T", null!, []));
        Assert.Throws<ArgumentNullException>(() => new IrEntity("E", "T", fields, null!));

        var entity = new IrEntity("E", "T", fields, []);
        Assert.NotNull(entity.TryGetField("Id"));
        Assert.Null(entity.TryGetField("Missing"));
    }

    [Fact]
    public void IrModel_validates_and_looks_up_entities()
    {
        Assert.Throws<ArgumentNullException>(() => new IrModel(null!));

        var entity = new IrEntity("E", "T", [], []);
        var model = new IrModel(new Dictionary<string, IrEntity> { ["E"] = entity });
        Assert.Same(entity, model.TryGetEntity("E"));
        Assert.Null(model.TryGetEntity("Missing"));
    }

    [Fact]
    public void IrRelation_rejects_blank_arguments()
    {
        Assert.Throws<ArgumentException>(() => new IrRelation(" ", "B", RelationKind.OneToOne, "fk"));
        Assert.Throws<ArgumentException>(() => new IrRelation("A", "B", RelationKind.OneToOne, " "));
    }

    [Fact]
    public void ModuleMetadata_validates_arguments()
    {
        Assert.Throws<ArgumentException>(() => new ModuleMetadata(" ", new SemVersion(1), []));
        Assert.Throws<ArgumentNullException>(() => new ModuleMetadata("M", null!, []));
        Assert.Throws<ArgumentNullException>(() => new ModuleMetadata("M", new SemVersion(1), null!));

        var m = new ModuleMetadata("M", new SemVersion(1), []);
        Assert.Empty(m.Extensions);
    }

    [Fact]
    public void ObjectExtensionMetadata_validates_target()
    {
        Assert.Throws<ArgumentException>(() => new ObjectExtensionMetadata(" ", "O"));
        Assert.Throws<ArgumentException>(() => new ObjectExtensionMetadata("M", " "));

        var ext = new ObjectExtensionMetadata("M", "O");
        Assert.Empty(ext.Fields);
        Assert.Empty(ext.Relations);
    }

    [Fact]
    public void RuntimePackage_validates_arguments()
    {
        var ir = new IrModel();
        var compilers = new Dictionary<string, FilterFactory>();
        Assert.Throws<ArgumentNullException>(() => new RuntimePackage(1, null!, compilers));
        Assert.Throws<ArgumentNullException>(() => new RuntimePackage(1, ir, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RuntimePackage(-1, ir, compilers));
    }

    [Fact]
    public void MigrationResult_defaults_operations_to_empty()
    {
        Assert.Empty(new MigrationResult(false, 0, "hash").Operations);
        Assert.Single(new MigrationResult(true, 1, "hash", ["op"]).Operations);
    }
}
