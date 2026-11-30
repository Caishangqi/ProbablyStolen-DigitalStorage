using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class ImportBusNativeStateTests
{
    [Test]
    public void Decode_NoTags_ReturnsUnconfiguredUsableBus()
    {
        var result = ImportBusNativeState.Decode(default);

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Unconfigured));
        Assert.That(result.Usable, Is.True);
        Assert.That(result.Config.Count, Is.Zero);
    }

    [TestCase(false, false, null)]
    [TestCase(true, false, 1)]
    [TestCase(true, true, 99)]
    public void Decode_CurrentFormat_IgnoresLeftoverSchema(bool present, bool enabled, int? schema)
    {
        var config = NewConfig();
        var text = ImportBusNativeState.EncodeVerified(config);

        var result = ImportBusNativeState.Decode(new ImportBusTags(present, enabled, schema, true, true, text));

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Readable));
        Assert.That(ImportBusConfigCodec.SameAs(result.Config, config), Is.True);
    }

    [TestCase(1, "v1\n0\titem:42:2\topaque old settings")]
    [TestCase(2, "v2\ncorrupt body is ignored")]
    public void Read_MatchingLegacyTags_ExposesEmptyDraftWithoutRewriting(int schema, string data)
    {
        var bus = LegacyBus(schema, data);
        var cache = new ImportBusConfigCache();
        SaveManager.IsDecoding = true;
        try { Assert.That(cache.Read(bus).State, Is.EqualTo(ImportBusConfigState.LegacyReset)); }
        finally { SaveManager.IsDecoding = false; }

        var result = cache.Read(bus, out var raw);

        Assert.That(result.Usable, Is.True);
        Assert.That(result.Config.Count, Is.Zero);
        Assert.That(raw.Data, Is.EqualTo(data));
        Assert.That(bus.TagWrites, Is.Zero);
    }

    [Test]
    public void TryWrite_ExplicitEditOnMatchingLegacyTags_WritesOnlyCurrentData()
    {
        var bus = LegacyBus(1, "v1");
        var cache = new ImportBusConfigCache();
        cache.Read(bus, out var raw);
        var config = NewConfig();

        Assert.That(ImportBusNativeState.TryWrite(bus, raw, config), Is.True);

        var result = cache.Read(bus, out var written);
        Assert.That(bus.TagWrites, Is.EqualTo(1));
        Assert.That(written.Schema, Is.EqualTo(1));
        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Readable));
        Assert.That(ImportBusConfigCodec.SameAs(result.Config, config), Is.True);
    }

    [Test]
    public void TryWrite_LegacyBodyChangedSinceOpeningDraft_PreservesNewRawText()
    {
        var bus = LegacyBus(2, "v2");
        var cache = new ImportBusConfigCache();
        cache.Read(bus, out var raw);
        bus.state.GetTag(ImportBusNativeState.DataTag).SetString("v2\nchanged elsewhere");

        Assert.That(ImportBusNativeState.TryWrite(bus, raw, NewConfig()), Is.False);
        Assert.That(ImportBusNativeState.ReadTags(bus).Data, Is.EqualTo("v2\nchanged elsewhere"));
        Assert.That(bus.TagWrites, Is.Zero);
    }

    [Test]
    public void TryWrite_Decoding_PreservesMatchingLegacyTags()
    {
        var bus = LegacyBus(2, "v2");
        var raw = ImportBusNativeState.ReadTags(bus);
        SaveManager.IsDecoding = true;
        try { Assert.That(ImportBusNativeState.TryWrite(bus, raw, NewConfig()), Is.False); }
        finally { SaveManager.IsDecoding = false; }
        Assert.That(bus.TagWrites, Is.Zero);
        Assert.That(ImportBusNativeState.ReadTags(bus), Is.EqualTo(raw));
    }

    [TestCase(2, false, true, "v2", ImportBusConfigFailure.MissingTag)]
    [TestCase(2, true, false, "v2", ImportBusConfigFailure.MissingTag)]
    [TestCase(7, true, true, "v2", ImportBusConfigFailure.UnknownSchema)]
    [TestCase(2, true, true, "v1", ImportBusConfigFailure.UnknownVersion)]
    [TestCase(1, true, true, "v9", ImportBusConfigFailure.UnknownVersion)]
    [TestCase(2, true, true, "v3\nbroken", ImportBusConfigFailure.MalformedLine)]
    public void TryWrite_BlockedRecord_RefusesReplacementAndPreservesTags(int schema, bool schemaEnabled, bool dataEnabled,
        string data, ImportBusConfigFailure failure)
    {
        var bus = LegacyBus(schema, data);
        bus.state.GetTag(ImportBusNativeState.SchemaTag).valueEnabled = schemaEnabled;
        bus.state.GetTag(ImportBusNativeState.DataTag).valueEnabled = dataEnabled;
        var raw = ImportBusNativeState.ReadTags(bus);
        var result = ImportBusNativeState.Decode(raw);

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Unreadable));
        Assert.That(result.Failure, Is.EqualTo(failure));
        Assert.That(result.Usable, Is.False);
        Assert.That(ImportBusNativeState.TryWrite(bus, raw, NewConfig()), Is.False);
        Assert.That(bus.TagWrites, Is.Zero);
        Assert.That(ImportBusNativeState.ReadTags(bus), Is.EqualTo(raw));
    }

    private static GameItem LegacyBus(int schema, string data)
    {
        var bus = new GameItem("bus");
        bus.state.GetTag(ImportBusNativeState.SchemaTag).SetInt(schema).Enable();
        bus.state.GetTag(ImportBusNativeState.DataTag).SetString(data).Enable();
        return bus;
    }

    private static ImportBusConfig NewConfig() => ImportBusConfig.Of(new[]
    {
        ImportBusSlotConfig.New(3).With(target: BusTargetKey.Store(StoreGrid.Main))
    });
}
