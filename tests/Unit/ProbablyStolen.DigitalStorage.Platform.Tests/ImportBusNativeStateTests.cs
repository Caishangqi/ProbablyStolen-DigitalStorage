using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
public sealed class ImportBusNativeStateTests
{
    [Test]
    public void NoTags_IsAnUnconfiguredUsableBus()
    {
        var result = ImportBusNativeState.Decode(default);

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Unconfigured));
        Assert.That(result.Usable, Is.True);
        Assert.That(result.Config.Count, Is.Zero);
    }

    [TestCase(false, false, null)]
    [TestCase(true, false, 1)]
    [TestCase(true, true, 99)]
    public void ActiveFormat_IgnoresLegacySchema(bool present, bool enabled, int? schema)
    {
        var config = ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(3).With(target: BusTargetKey.Store(StoreGrid.Main)) });
        var text = ImportBusNativeState.EncodeVerified(config);

        var result = ImportBusNativeState.Decode(new ImportBusTags(present, enabled, schema, true, true, text));

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Readable));
        Assert.That(result.NeedsUpgrade, Is.False);
        Assert.That(ImportBusConfigCodec.SameAs(result.Config, config), Is.True);
    }

    [TestCase(1)]
    [TestCase(2)]
    public void LegacyFormat_ProjectsSettingsAndMakesCanonicalUpgradeIdempotent(int schema)
    {
        var config = ImportBusConfig.Of(new[]
        {
            ImportBusSlotConfig.New(3).With(target: BusTargetKey.Item(42, 2), lastPath: "room", mode: PartitionMode.Blacklist,
                keep: 5, name: "test")
        });
        var current = ImportBusConfigCodec.Encode(config);
        var legacy = $"v{schema}" + current.Substring(2).Replace("\t4FA3E0\t-\t", "\t4FA3E0\tYXBwbGU=\t");
        var projected = ImportBusNativeState.Decode(new ImportBusTags(true, true, schema, true, true, legacy));

        Assert.That(projected.Usable && projected.NeedsUpgrade, Is.True);
        var upgraded = ImportBusNativeState.EncodeVerified(projected.Config);
        Assert.That(upgraded, Is.EqualTo(current));
        var after = ImportBusNativeState.Decode(new ImportBusTags(true, true, schema, true, true, upgraded));
        Assert.That(after.NeedsUpgrade, Is.False);
        Assert.That(ImportBusNativeState.EncodeVerified(after.Config), Is.EqualTo(current));
    }

    [Test]
    public void LegacyProjection_StaysUsableWhileAttemptsAreDeferredAndAfterRetryLimit()
    {
        var tags = new ImportBusTags(true, true, 2, true, true, "v2");
        var entry = new ImportBusConfigCache.Entry(tags, ImportBusNativeState.Decode(tags));

        Assert.That(entry.TryBeginUpgrade(isDecoding: true), Is.False);
        Assert.That(entry.TryBeginUpgrade(isDecoding: false), Is.True);
        Assert.That(entry.IsFirstUpgradeAttempt, Is.True);
        Assert.That(entry.TryBeginUpgrade(isDecoding: false), Is.True);
        Assert.That(entry.IsFirstUpgradeAttempt, Is.False);
        Assert.That(entry.TryBeginUpgrade(isDecoding: false), Is.False);
        Assert.That(entry.Read.Usable && entry.Read.NeedsUpgrade, Is.True);
        Assert.That(entry.Tags, Is.EqualTo(tags));
    }

    [Test]
    public void Tags_CompareExactRawValues()
    {
        var tags = new ImportBusTags(true, true, 2, true, true, "v2");

        Assert.That(tags.Equals(new ImportBusTags(true, true, 2, true, true, new string(new[] { 'v', '2' }))), Is.True);
        Assert.That(tags.Equals(new ImportBusTags(true, true, 2, true, true, "v2 ")), Is.False);
        Assert.That(tags.Equals(new ImportBusTags(true, true, 1, true, true, "v2")), Is.False);
        Assert.That(tags.Equals(new ImportBusTags(true, false, 2, true, true, "v2")), Is.False);
        Assert.That(tags.Equals(new ImportBusTags(true, true, 2, true, false, "v2")), Is.False);
    }

    [TestCase(false, false, null, true, true, "v2", ImportBusConfigFailure.MissingTag)]
    [TestCase(true, true, 2, false, false, null, ImportBusConfigFailure.MissingTag)]
    [TestCase(true, false, 2, true, true, "v2", ImportBusConfigFailure.MissingTag)]
    [TestCase(true, true, 2, true, false, "v3", ImportBusConfigFailure.MissingTag)]
    [TestCase(true, true, 7, true, true, "v2", ImportBusConfigFailure.UnknownSchema)]
    [TestCase(true, true, 2, true, true, "v1", ImportBusConfigFailure.UnknownVersion)]
    [TestCase(false, false, null, true, true, "v9", ImportBusConfigFailure.UnknownVersion)]
    [TestCase(false, false, null, true, true, "v3\n0\t-\t-\tW\t99\tFFFFFF\t-\t-\t\t", ImportBusConfigFailure.ValueOutOfRange)]
    public void BrokenCoreRecord_CannotBeEditedOrRun(bool hasSchema, bool schemaEnabled, int? schema, bool hasData,
        bool dataEnabled, string? text, ImportBusConfigFailure failure)
    {
        var result = ImportBusNativeState.Decode(new ImportBusTags(hasSchema, schemaEnabled, schema, hasData, dataEnabled, text));

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Unreadable));
        Assert.That(result.Failure, Is.EqualTo(failure));
        Assert.That(result.Usable, Is.False);
        Assert.That(result.NeedsUpgrade, Is.False);
        Assert.That(result.Config.Count, Is.Zero);
    }
}
