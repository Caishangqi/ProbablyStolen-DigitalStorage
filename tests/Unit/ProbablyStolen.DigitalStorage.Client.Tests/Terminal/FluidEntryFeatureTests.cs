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
    public void DrainButton_OpensTheConfirmPageWithEverySelectedBucket()
    {
        var platform = new FakePlatform();
        var docks = DockModel(Registered(platform));
        var commands = new RecordingCommands();

        docks.Press(TerminalRailSide.Right, SelectionContext(commands, Acid, Oil, Acid), FluidDrainAction.ActionId, backwards: false);

        Assert.That(commands.Calls, Is.EqualTo(new[] { "screen:" + FluidEntryFeature.DrainScreenId }));
        Assert.That(platform.Drained, Is.EqualTo(new[] { new FluidBucketKey(4, 0), new FluidBucketKey(4, 2) }));
    }

    [Test]
    public void Register_AddsTheBackButtonAndRejectsMissingArguments()
    {
        var registry = Registered(new FakePlatform());

        Assert.That(ScreenBackButton.IsRegistered(registry, FluidEntryFeature.DrainScreenId), Is.True);
        Assert.Throws<ArgumentNullException>(new Action(() => FluidEntryFeature.Register(null!, 0, new FakePlatform())));
        Assert.Throws<ArgumentNullException>(new Action(() => FluidEntryFeature.Register(Registry(), 0, null!)));
    }

    [Test]
    public void Tooltip_ListsWhereTheBucketSits()
    {
        var sink = new EntryTooltipSink();

        new FluidEntryTooltip(new FakePlatform()).Contribute(Oil, Context(), EntryAttributes.Empty, sink);

        Assert.That(sink.Lines.Select(line => (line.Role, line.TextKey, string.Join(",", line.Args))), Is.EqualTo(new[]
        {
            (TooltipRole.Label, FluidEntryTooltip.PlaceKey, ""),
            (TooltipRole.Body, FluidEntryTooltip.DriveKey, "Drive A"),
            (TooltipRole.Body, FluidEntryTooltip.BayKey, "3"),
            (TooltipRole.Body, FluidEntryTooltip.SlotKey, "3"),
        }));
        Assert.That(sink.Lines.Select(line => line.PanelId).Distinct(), Is.EqualTo(new[] { FluidEntryTooltip.PanelId }));
    }

    [Test]
    public void Tooltip_SkipsItemsAndUnmountedCells()
    {
        var sink = new EntryTooltipSink();
        var tooltip = new FluidEntryTooltip(new FakePlatform { Mounted = false });

        tooltip.Contribute(Acid, Context(), EntryAttributes.Empty, sink);
        new FluidEntryTooltip(new FakePlatform()).Contribute(Apple, Context(), EntryAttributes.Empty, sink);

        Assert.That(sink.Lines, Is.Empty);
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

    private sealed class FakePlatform : IFluidEntryPlatform
    {
        public bool Mounted { get; set; } = true;

        public List<FluidBucketKey> Drained { get; } = new();

        public FluidBucketPlace? Describe(FluidBucketKey key) => Mounted ? new FluidBucketPlace("Drive A", 3) : null;

        public ITerminalScreen CreateDrainScreen(object window, IReadOnlyList<FluidBucketKey> buckets)
        {
            Drained.AddRange(buckets);
            return new TestScreen(FluidEntryFeature.DrainScreenId);
        }
    }
}
