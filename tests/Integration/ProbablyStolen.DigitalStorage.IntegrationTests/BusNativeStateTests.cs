using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Tests.Bus;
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
        Assert.That(result.Config.Count, Is.Zero);
    }

    [Test]
    public void Decode_Records_IgnoresWhatEarlierVersionsLeft()
    {
        var config = NewConfig();
        var text = BusNativeState.EncodeVerified(ImportBusTagFormat.Instance, config);

        var result = ImportBusTagFormat.Instance.Decode(new BusTags(true, true, 99, true, true, "v9 broken", true, true, text));

        Assert.That(result.State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(BusConfigCodec.SameAs(result.Config, config, IOBusKind.Import), Is.True);
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void PreviousFormat_IsReadOnceAndKeptWhenRecordsAreWritten(IOBusKind kind)
    {
        IBusTagFormat format = kind == IOBusKind.Import ? ImportBusTagFormat.Instance : ExportBusTagFormat.Instance;
        var previous = kind == IOBusKind.Import ? LegacyBusText.Import(NewConfig()) : LegacyBusText.Export(NewConfig());
        var bus = new GameItem("bus");
        bus.state.GetTag(format.DataTag).SetString(previous).Enable();
        var raw = BusNativeState.ReadTags(bus, format);
        var read = format.Decode(raw);

        Assert.That(read.State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(BusConfigCodec.SameAs(read.Config, NewConfig(), kind), Is.True);
        Assert.That(bus.TagWrites, Is.Zero);
        var edited = read.Config.With(BusSchedulingMode.RoundRobin);
        Assert.That(BusNativeState.TryWrite(bus, format, raw, edited), Is.True);

        var written = BusNativeState.ReadTags(bus, format);
        Assert.That(written.Data, Is.EqualTo(previous), "an earlier version still finds its own settings");
        Assert.That(BusConfigCodec.SameAs(format.Decode(written).Config, edited, kind), Is.True);
    }

    [Test]
    public void DamagedRecord_KeepsTheOtherSlotsAndIsWrittenBack()
    {
        var format = ImportBusTagFormat.Instance;
        var bus = new GameItem("bus");
        var config = BusConfig.Of(new[] { NewSlot(1), NewSlot(2) });
        var lines = format.Encode(config).Split('\n');
        var damaged = Array.FindIndex(lines, line => line.StartsWith("slot:1\tlink", StringComparison.Ordinal));
        Assert.That(damaged, Is.GreaterThan(0));
        lines[damaged] = "slot:1\tlink\t9\tfrom-a-later-version";
        bus.state.GetTag(format.RecordsTag).SetString(string.Join("\n", lines)).Enable();
        var raw = BusNativeState.ReadTags(bus, format);
        var read = format.Decode(raw);

        Assert.That(read.State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(read.Config.UnreadCount, Is.EqualTo(1));
        Assert.That(read.Config.TryGet(2, out var other) && other.Target != null, Is.True);
        Assert.That(BusNativeState.TryWrite(bus, format, raw, read.Config.With(BusSchedulingMode.RoundRobin)), Is.True);
        Assert.That(BusNativeState.ReadTags(bus, format).Records, Does.Contain(lines[damaged]));
    }

    [Test]
    public void TryRecover_StaleSnapshotAndDecoding_DoNotWrite()
    {
        var bus = LegacyBus(2, "v2");
        var format = ImportBusTagFormat.Instance;
        var raw = BusNativeState.ReadTags(bus, format);
        SaveManager.IsDecoding = true;
        try { Assert.That(BusNativeState.TryRecover(bus, format, raw), Is.EqualTo(BusTagWrite.Deferred)); }
        finally { SaveManager.IsDecoding = false; }
        bus.state.GetTag(format.DataTag).SetString("v4");

        Assert.That(BusNativeState.TryRecover(bus, format, raw), Is.EqualTo(BusTagWrite.Superseded));
        Assert.That(bus.TagWrites, Is.Zero);
        Assert.That(BusNativeState.ReadTags(bus, format).Data, Is.EqualTo("v4"));
    }

    [Test]
    public void TryRecover_WhenTheWrittenDataDoesNotReadBack_ReportsFailureWithoutOverwritingAgain()
    {
        var bus = LegacyBus(2, "v2");
        var format = ImportBusTagFormat.Instance;
        var raw = BusNativeState.ReadTags(bus, format);
        bus.AfterTagWrite = key => bus.state.GetTag(key).SetString("other");

        Assert.That(BusNativeState.TryRecover(bus, format, raw), Is.EqualTo(BusTagWrite.Failed));
        Assert.That(bus.TagWrites, Is.EqualTo(1));
        Assert.That(BusNativeState.ReadTags(bus, format).Records, Is.EqualTo("other"));
    }

    [Test]
    public void ExportBus_WithoutData_IsUnconfigured()
    {
        var result = ExportBusTagFormat.Instance.Decode(BusNativeState.ReadTags(new GameItem("bus"), ExportBusTagFormat.Instance));

        Assert.That(result.State, Is.EqualTo(BusConfigState.Unconfigured));
    }

    [Test]
    public void ExportBus_WritesAndReadsRecords()
    {
        var bus = new GameItem("bus");
        var cache = new BusConfigCache(ExportBusTagFormat.Instance, IOBusKind.Export);
        cache.Read(bus, out var raw);
        var config = NewConfig().With(BusSchedulingMode.RoundRobin);

        Assert.That(BusNativeState.TryWrite(bus, ExportBusTagFormat.Instance, raw, config), Is.True);

        var result = cache.Read(bus, out var written);
        Assert.That(written.HasRecords, Is.True);
        Assert.That(written.HasData, Is.False, "the tag of earlier versions is not created");
        Assert.That(written.HasSchema, Is.False);
        Assert.That(result.State, Is.EqualTo(BusConfigState.Readable));
        Assert.That(result.Config.Scheduling, Is.EqualTo(BusSchedulingMode.RoundRobin));
        Assert.That(BusNativeState.ReadTags(bus, ImportBusTagFormat.Instance).HasRecords, Is.False, "The import record is untouched.");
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

        Assert.That(result.State, Is.EqualTo(BusConfigState.RecoveryNeeded));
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

    private static BusConfig NewConfig() => BusConfig.Of(new[] { NewSlot(3) });

    private static BusSlotConfig NewSlot(int ordinal) => BusSlotConfig.New(ordinal).With(target: BusTargetKey.Store(StoreGrid.Main));
}
