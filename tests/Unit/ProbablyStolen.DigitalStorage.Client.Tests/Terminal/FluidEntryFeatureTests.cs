using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

public sealed class FluidEntryFeatureTests
{
    private static readonly DisplayEntry Acid = Card(new FluidBucketKey(4, 0));
    private static readonly DisplayEntry Oil = Card(new FluidBucketKey(4, 2));
    private static readonly DisplayEntry Apple = Card(new ItemKey("apple"));

    [Test]
    public void DrainButton_ShowsOnlyWhenEverySelectedCardIsABucket()
    {
        var docks = DockModel(Registered(new FakePlatform()));

        Assert.That(Shown(docks, Acid, Oil), Is.True);
        Assert.That(Shown(docks, Acid, Apple), Is.False, "A mixed selection never offers to drain.");
        Assert.That(Shown(docks), Is.False);
    }

    [Test]
    public void DrainButton_DrainsEverySelectedBucketAtOnce()
    {
        var platform = new FakePlatform();
        var docks = DockModel(Registered(platform));
        var commands = new RecordingCommands();

        docks.Press(TerminalRailSide.Right, SelectionContext(commands, Acid, Oil, Acid), FluidDrainAction.ActionId, backwards: false);

        Assert.That(commands.Calls, Is.EqualTo(new[] { "clear-selection", "message:fluid_drain_done" }));
        Assert.That(platform.Drained, Is.EqualTo(new[] { new FluidBucketKey(4, 0), new FluidBucketKey(4, 2) }));
    }

    [TestCase(true, 2, 0, 0, "fluid_drain_done")]
    [TestCase(true, 1, 1, 0, "fluid_drain_partial")]
    [TestCase(true, 0, 1, 0, "fluid_drain_partial")]
    [TestCase(true, 1, 1, 1, "fluid_drain_protected")]
    [TestCase(true, 0, 0, 0, "fluid_drain_nothing")]
    [TestCase(false, 0, 0, 0, "fluid_drain_busy")]
    public void DrainMessage_SaysWhetherEveryBucketEmptied(bool ran, int drained, int failed, int uncertain, string key)
    {
        Assert.That(FluidDrainAction.MessageKey(new FluidDrainCount(ran, drained, failed, uncertain)), Is.EqualTo(key));
    }

    [Test]
    public void Register_RejectsMissingArguments()
    {
        Assert.Throws<ArgumentNullException>(new Action(() => FluidEntryFeature.Register(null!, 0, new FakePlatform())));
        Assert.Throws<ArgumentNullException>(new Action(() => FluidEntryFeature.Register(Registry(), 0, null!)));
    }

    [Test]
    public void Tooltip_AddsTheBadgeAndEveryPanelPartInOrder()
    {
        var sink = new EntryTooltipSink();

        new FluidDetailsTooltip(new FakePlatform()).Contribute(Oil, Context(), EntryAttributes.Empty, sink);

        Assert.That(sink.Badges, Is.EqualTo(new[] { FluidDetailsTooltip.Badge.Id }));
        Assert.That(Lines(sink), Is.EqualTo(new[]
        {
            (TooltipRole.Title, FluidDetailsTooltip.TitleKey, ""),
            (TooltipRole.Label, FluidDetailsTooltip.RulesKey, ""),
            (TooltipRole.Body, FluidDetailsTooltip.LineKey, "Water >= 99%"),
            (TooltipRole.Label, FluidDetailsTooltip.WarningsKey, ""),
            (TooltipRole.Caution, FluidDetailsTooltip.LineKey, "Water conflicts"),
            (TooltipRole.Label, FluidDetailsTooltip.PlaceKey, ""),
            (TooltipRole.Body, FluidDetailsTooltip.DriveKey, "Drive A"),
            (TooltipRole.Body, FluidDetailsTooltip.BayKey, "3"),
            (TooltipRole.Body, FluidDetailsTooltip.SlotKey, "3"),
            (TooltipRole.Body, FluidDetailsTooltip.BucketsKey, "2"),
            (TooltipRole.Body, FluidDetailsTooltip.CapacityKey, "2500 L,4000 L"),
        }));
        Assert.That(sink.Lines.Select(line => line.PanelId).Distinct(), Is.EqualTo(new[] { FluidDetailsTooltip.Panel.Id }));
    }

    [Test]
    public void Tooltip_RuleWithoutConditionsTakesEveryLiquidAndOneBucketIsNotCounted()
    {
        var sink = new EntryTooltipSink();
        var platform = new FakePlatform { Conditions = Array.Empty<string>(), Issues = Array.Empty<string>(), Buckets = 1 };

        new FluidDetailsTooltip(platform).Contribute(Oil, Context(), EntryAttributes.Empty, sink);

        var keys = sink.Lines.Select(line => line.TextKey).ToArray();
        Assert.That(keys, Does.Contain(FluidDetailsTooltip.AnyLiquidKey));
        Assert.That(keys, Has.No.Member(FluidDetailsTooltip.WarningsKey));
        Assert.That(keys, Has.No.Member(FluidDetailsTooltip.BucketsKey));
    }

    [Test]
    public void Tooltip_FollowsEachSetting()
    {
        var rulesOnly = new EntryTooltipSink();
        new FluidDetailsTooltip(new FakePlatform { Options = new FluidTooltipOptions(false, true, true, false, false, false) })
            .Contribute(Oil, Context(), EntryAttributes.Empty, rulesOnly);
        Assert.That(rulesOnly.Badges, Is.Empty);
        Assert.That(rulesOnly.Lines.Select(line => line.TextKey), Is.EqualTo(new[]
            { FluidDetailsTooltip.TitleKey, FluidDetailsTooltip.RulesKey, FluidDetailsTooltip.LineKey }));

        var badgeOnly = new EntryTooltipSink();
        var platform = new FakePlatform { Options = new FluidTooltipOptions(true, false, true, true, true, true) };
        new FluidDetailsTooltip(platform).Contribute(Oil, Context(), EntryAttributes.Empty, badgeOnly);
        Assert.That((badgeOnly.Badges.Count, badgeOnly.Lines.Count, platform.Described), Is.EqualTo((1, 0, 0)));

        var nothingInPanel = new EntryTooltipSink();
        new FluidDetailsTooltip(new FakePlatform { Options = new FluidTooltipOptions(false, true, false, false, false, false) })
            .Contribute(Oil, Context(), EntryAttributes.Empty, nothingInPanel);
        Assert.That(nothingInPanel.Lines, Is.Empty, "A panel with every part off is not drawn empty.");
    }

    [Test]
    public void Tooltip_SkipsItemsAndKeepsOnlyTheBadgeForUnmountedCells()
    {
        var item = new EntryTooltipSink();
        new FluidDetailsTooltip(new FakePlatform()).Contribute(Apple, Context(), EntryAttributes.Empty, item);
        Assert.That((item.Lines.Count, item.Badges.Count), Is.EqualTo((0, 0)));

        var gone = new EntryTooltipSink();
        new FluidDetailsTooltip(new FakePlatform { Mounted = false }).Contribute(Acid, Context(), EntryAttributes.Empty, gone);
        Assert.That((gone.Lines.Count, gone.Badges.Count), Is.EqualTo((0, 1)));
    }

    [Test]
    public void Register_AddsTheFluidPanelAndBadge()
    {
        var registry = Registered(new FakePlatform());

        Assert.That(registry.TooltipPanels, Does.Contain(FluidDetailsTooltip.Panel));
        Assert.That(registry.TooltipBadges, Is.EqualTo(new[] { FluidDetailsTooltip.Badge }));
    }

    [Test]
    public void Register_AddsTheBucketCardOperationHints()
    {
        var registry = Registered(new FakePlatform());

        Assert.That(registry.KeyTypeControls(KeyType.Fluids()),
            Is.EqualTo(new[] { "fluid_terminal_hint_fill", "fluid_terminal_hint_amount", "fluid_terminal_hint_sample" }));
        Assert.That(registry.KeyTypeControls(KeyType.Items()), Is.Empty);
    }

    [Test]
    public void CautionTone_IsDistinctFromWarning()
    {
        Assert.That(new PanelText(PanelTone.Caution, "fluid_dilution").Tone, Is.Not.EqualTo(PanelTone.Warning));
    }

    private static TerminalRegistry Registered(FakePlatform platform)
    {
        var registry = Registry();
        registry.AddTerminal(Storage());
        FluidEntryFeature.Register(registry, 40, platform);
        registry.Freeze();
        return registry;
    }

    private static bool Shown(UiDockModel docks, params DisplayEntry[] selection) =>
        Rail(docks, SelectionContext(new RecordingCommands(), selection), TerminalRailSide.Right).Entries
            .Any(entry => entry.Id == FluidDrainAction.ActionId);

    private static TerminalContext SelectionContext(RecordingCommands commands, params DisplayEntry[] selection) =>
        new(Array.Empty<string>(), false, TerminalRegistry.StorageTerminalName, commands, Window, selection: selection);

    private static DisplayEntry Card(Key key) =>
        DisplayEntry.Single(new TerminalEntry(key, 1, key.GetId(), "items|unknown"));

    private static IEnumerable<(TooltipRole, string, string)> Lines(EntryTooltipSink sink) =>
        sink.Lines.Select(line => (line.Role, line.TextKey, string.Join(",", line.Args)));

    private sealed class FakePlatform : IFluidEntryPlatform
    {
        public bool Mounted { get; set; } = true;

        public FluidTooltipOptions Options { get; set; } = FluidTooltipOptions.All;

        public IReadOnlyList<string> Conditions { get; set; } = new[] { "Water >= 99%" };

        public IReadOnlyList<string> Issues { get; set; } = new[] { "Water conflicts" };

        public int Buckets { get; set; } = 2;

        public int Described { get; private set; }

        public List<FluidBucketKey> Drained { get; } = new();

        public FluidTooltipOptions TooltipOptions(object window) => Options;

        public FluidBucketSummary? Describe(object window, FluidBucketKey key)
        {
            Described++;
            return Mounted ? new FluidBucketSummary("Drive A", 3, Buckets, "2500 L", "4000 L", Conditions, Issues) : null;
        }

        public FluidDrainCount Drain(object window, IReadOnlyList<FluidBucketKey> buckets)
        {
            Drained.AddRange(buckets);
            return new FluidDrainCount(true, buckets.Count, 0, 0);
        }
    }
}
