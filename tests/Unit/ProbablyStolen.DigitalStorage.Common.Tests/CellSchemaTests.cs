using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class CellSchemaTests
{
    [Test]
    public void Classify_UsesTheCurrentSchemaOfThisBuild()
    {
        Assert.That(CellSchema.Current, Is.EqualTo(2));
        Assert.That(CellSchema.Classify(2), Is.EqualTo(SchemaGate.Current));
        Assert.That(CellSchema.Classify(CellSchema.Untagged), Is.EqualTo(SchemaGate.TooOld));
        Assert.That(CellSchema.Classify(3), Is.EqualTo(SchemaGate.TooNew));
    }

    [TestCase(5, 5, SchemaGate.Current)]
    [TestCase(4, 5, SchemaGate.TooOld)]
    [TestCase(3, 5, SchemaGate.TooOld)]
    [TestCase(1, 5, SchemaGate.TooOld)]
    [TestCase(6, 5, SchemaGate.TooNew)]
    [TestCase(int.MaxValue, 5, SchemaGate.TooNew)]
    [TestCase(0, 5, SchemaGate.Invalid)]
    [TestCase(-1, 5, SchemaGate.Invalid)]
    [TestCase(int.MinValue, 5, SchemaGate.Invalid)]
    public void Classify_SortsSchemasWithNoRegisteredMigration(int schema, int current, SchemaGate expected)
    {
        Assert.That(CellSchema.Classify(schema, current, hasRegisteredMigration: false), Is.EqualTo(expected));
    }

    [TestCase(1, SchemaGate.Migrate)]
    [TestCase(2, SchemaGate.Migrate)]
    [TestCase(3, SchemaGate.Current)]
    [TestCase(4, SchemaGate.TooNew)]
    [TestCase(0, SchemaGate.Invalid)]
    public void Classify_OnlyOlderKnownVersionsCanUseARegisteredMigration(int schema, SchemaGate expected)
    {
        Assert.That(CellSchema.Classify(schema, 3, hasRegisteredMigration: true), Is.EqualTo(expected));
    }

    [Test]
    public void Classify_RejectsANonPositiveCurrentSchema()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => CellSchema.Classify(1, 0, hasRegisteredMigration: false)));
    }

    [Test]
    public void UpgradePath_V1PointsToTheHistoricalMigrationRelease()
    {
        Assert.That(CellSchema.UpgradePath[1], Is.EqualTo("0.4.0"));

        Assert.That(CellSchema.UpgradePath.ContainsKey(CellSchema.Current), Is.False);
    }
}
