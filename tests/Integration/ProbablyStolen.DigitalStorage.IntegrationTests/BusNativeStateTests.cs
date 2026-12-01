using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class BusNativeStateTests
{
    [Test]
    public void Decode_NoTags_ReturnsUnconfiguredUsableBus()
    {
        var result = ImportBusTagFormat.Instance.Decode(default);

        Assert.That(result.State, Is.EqualTo(BusConfigState.Unconfigured));
        Assert.That(result.Usable, Is.True);
        Assert.That(result.Config.Count, Is.Zero);
    }

    [TestCase(false, false, null)]
    [TestCase(true, false, 1)]
    [TestCase(true, true, 99)]
    public void Decode_CurrentFormat_IgnoresLeftoverSchema(bool present, bool enabled, int? schema)
    {
        var config = NewConfig();
        var text = BusNativeState.EncodeVerified(ImportBusTagFormat.Instance, config);

        var result = ImportBusTagFormat.Instance.Decode(new BusTags(present, enabled, schema, true, true, text));

        Assert.That(result.State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(ImportBusConfigCodec.SameAs(result.Config, config), Is.True);
    }

    [TestCase(1, "v1\n0\titem:42:2\topaque old settings")]
    [TestCase(2, "v2\ncorrupt body is ignored")]
    public void Read_MatchingLegacyTags_ExposesEmptyDraftWithoutRewriting(int schema, string data)
    {
        var bus = LegacyBus(schema, data);
        var cache = new BusConfigCache(ImportBusTagFormat.Instance, IOBusKind.Import);
        SaveManager.IsDecoding = true;
        try { Assert.That(cache.Read(bus).State, Is.EqualTo(BusConfigState.LegacyReset)); }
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
        var cache = new BusConfigCache(ImportBusTagFormat.Instance, IOBusKind.Import);
        cache.Read(bus, out var raw);
        var config = NewConfig();

        Assert.That(BusNativeState.TryWrite(bus, ImportBusTagFormat.Instance, raw, config), Is.True);

        var result = cache.Read(bus, out var written);
        Assert.That(bus.TagWrites, Is.EqualTo(1));
        Assert.That(written.Schema, Is.EqualTo(1));
        Assert.That(result.State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(ImportBusConfigCodec.SameAs(result.Config, config), Is.True);
    }

    [Test]
    public void TryWrite_LegacyBodyChangedSinceOpeningDraft_PreservesNewRawText()
    {
        var bus = LegacyBus(2, "v2");
        var cache = new BusConfigCache(ImportBusTagFormat.Instance, IOBusKind.Import);
        cache.Read(bus, out var raw);
        bus.state.GetTag(ImportBusTagFormat.Instance.DataTag).SetString("v2\nchanged elsewhere");

        Assert.That(BusNativeState.TryWrite(bus, ImportBusTagFormat.Instance, raw, NewConfig()), Is.False);
        Assert.That(BusNativeState.ReadTags(bus, ImportBusTagFormat.Instance).Data, Is.EqualTo("v2\nchanged elsewhere"));
        Assert.That(bus.TagWrites, Is.Zero);
    }

    [Test]
    public void TryWrite_Decoding_PreservesMatchingLegacyTags()
    {
        var bus = LegacyBus(2, "v2");
        var raw = BusNativeState.ReadTags(bus, ImportBusTagFormat.Instance);
        SaveManager.IsDecoding = true;
        try { Assert.That(BusNativeState.TryWrite(bus, ImportBusTagFormat.Instance, raw, NewConfig()), Is.False); }
        finally { SaveManager.IsDecoding = false; }
        Assert.That(bus.TagWrites, Is.Zero);
        Assert.That(BusNativeState.ReadTags(bus, ImportBusTagFormat.Instance), Is.EqualTo(raw));
    }

    [TestCase(2, false, true, "v2", BusConfigFailure.MissingTag)]
    [TestCase(2, true, false, "v2", BusConfigFailure.MissingTag)]
    [TestCase(7, true, true, "v2", BusConfigFailure.UnknownSchema)]
    [TestCase(2, true, true, "v1", BusConfigFailure.UnknownVersion)]
    [TestCase(1, true, true, "v9", BusConfigFailure.UnknownVersion)]
    [TestCase(2, true, true, "v3\nbroken", BusConfigFailure.MalformedLine)]
    public void TryWrite_BlockedRecord_RefusesReplacementAndPreservesTags(int schema, bool schemaEnabled, bool dataEnabled,
        string data, BusConfigFailure failure)
    {
        var bus = LegacyBus(schema, data);
        bus.state.GetTag(ImportBusTagFormat.Instance.SchemaTag!).valueEnabled = schemaEnabled;
        bus.state.GetTag(ImportBusTagFormat.Instance.DataTag).valueEnabled = dataEnabled;
        var raw = BusNativeState.ReadTags(bus, ImportBusTagFormat.Instance);
        var result = ImportBusTagFormat.Instance.Decode(raw);

        Assert.That(result.State, Is.EqualTo(BusConfigState.Unreadable));
        Assert.That(result.Failure, Is.EqualTo(failure));
        Assert.That(result.Usable, Is.False);
        Assert.That(BusNativeState.TryWrite(bus, ImportBusTagFormat.Instance, raw, NewConfig()), Is.False);
        Assert.That(bus.TagWrites, Is.Zero);
        Assert.That(BusNativeState.ReadTags(bus, ImportBusTagFormat.Instance), Is.EqualTo(raw));
    }

    [Test]
    public void ExportBus_WithoutData_IsUnconfigured()
    {
        var result = ExportBusTagFormat.Instance.Decode(BusNativeState.ReadTags(new GameItem("bus"), ExportBusTagFormat.Instance));

        Assert.That(result.State, Is.EqualTo(BusConfigState.Unconfigured));
        Assert.That(result.Usable, Is.True);
    }

    [Test]
    public void ExportBus_WritesAndReadsE1Text()
    {
        var bus = new GameItem("bus");
        var cache = new BusConfigCache(ExportBusTagFormat.Instance, IOBusKind.Export);
        cache.Read(bus, out var raw);
        var config = NewConfig().With(BusSchedulingMode.RoundRobin);

        Assert.That(BusNativeState.TryWrite(bus, ExportBusTagFormat.Instance, raw, config), Is.True);

        var result = cache.Read(bus, out var written);
        Assert.That(written.Data, Does.StartWith("e1\nS\tR\n"));
        Assert.That(written.HasSchema, Is.False);
        Assert.That(result.State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(result.Config.Scheduling, Is.EqualTo(BusSchedulingMode.RoundRobin));
        Assert.That(BusNativeState.ReadTags(bus, ImportBusTagFormat.Instance).HasData, Is.False, "The import record is untouched.");
    }

    [Test]
    public void ExportBus_ChangedSinceOpeningDraft_IsNotOverwritten()
    {
        var bus = new GameItem("bus");
        var cache = new BusConfigCache(ExportBusTagFormat.Instance, IOBusKind.Export);
        cache.Read(bus, out var raw);
        bus.state.GetTag(ExportBusTagFormat.Instance.DataTag).SetString("e1\nS\tD").Enable();

        Assert.That(BusNativeState.TryWrite(bus, ExportBusTagFormat.Instance, raw, NewConfig()), Is.False);
        Assert.That(BusNativeState.ReadTags(bus, ExportBusTagFormat.Instance).Data, Is.EqualTo("e1\nS\tD"));
    }

    [TestCase("e9\nS\tD", BusConfigFailure.UnknownVersion)]
    [TestCase("e1", BusConfigFailure.MalformedLine)]
    [TestCase("e1\nS\tD\n0\t-\t-\tB\t0\t4FA3E0\t-\t-\tdjE=\tdjE=", BusConfigFailure.MalformedLine)]
    public void ExportBus_UnreadableText_IsKept(string data, BusConfigFailure failure)
    {
        var bus = new GameItem("bus");
        bus.state.GetTag(ExportBusTagFormat.Instance.DataTag).SetString(data).Enable();
        var raw = BusNativeState.ReadTags(bus, ExportBusTagFormat.Instance);
        var result = ExportBusTagFormat.Instance.Decode(raw);

        Assert.That(result.State, Is.EqualTo(BusConfigState.Unreadable));
        Assert.That(result.Failure, Is.EqualTo(failure));
        Assert.That(BusNativeState.TryWrite(bus, ExportBusTagFormat.Instance, raw, NewConfig()), Is.False);
        Assert.That(BusNativeState.ReadTags(bus, ExportBusTagFormat.Instance), Is.EqualTo(raw));
    }

    private static GameItem LegacyBus(int schema, string data)
    {
        var bus = new GameItem("bus");
        bus.state.GetTag(ImportBusTagFormat.Instance.SchemaTag!).SetInt(schema).Enable();
        bus.state.GetTag(ImportBusTagFormat.Instance.DataTag).SetString(data).Enable();
        return bus;
    }

    private static BusConfig NewConfig() => BusConfig.Of(new[]
    {
        BusSlotConfig.New(3).With(target: BusTargetKey.Store(StoreGrid.Main))
    });
}
