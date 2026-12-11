using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

public sealed class ExtractDestinationFeatureTests
{
    [Test]
    public void For_PutsThePreferredDestinationFirstAndKeepsTheOther()
    {
        Assert.That(ExtractionOrder.For(ExtractionPreference.WarehouseFirst),
            Is.EqualTo(new[] { ExtractionDestination.Warehouse, ExtractionDestination.Counter }));
        Assert.That(ExtractionOrder.For(ExtractionPreference.CounterFirst),
            Is.EqualTo(new[] { ExtractionDestination.Counter, ExtractionDestination.Warehouse }));
        Assert.That(ExtractionOrder.For((ExtractionPreference)42),
            Is.EqualTo(new[] { ExtractionDestination.Warehouse, ExtractionDestination.Counter }));
    }

    [Test]
    public void Next_SwitchesBetweenBothPreferences()
    {
        Assert.That(ExtractionOrder.Next(ExtractionPreference.WarehouseFirst), Is.EqualTo(ExtractionPreference.CounterFirst));
        Assert.That(ExtractionOrder.Next(ExtractionPreference.CounterFirst), Is.EqualTo(ExtractionPreference.WarehouseFirst));
    }

    [Test]
    public void Register_AddsAStorageRailButtonThatSwitchesTheSharedPreference()
    {
        var registry = Registry();
        registry.AddTerminal(Storage());
        var preference = ExtractionPreference.WarehouseFirst;
        ExtractDestinationFeature.Register(registry, () => preference, value => preference = value);
        registry.Freeze();
        var docks = DockModel(registry);

        var button = registry.Actions.Single(entry => entry.Id == ExtractDestinationFeature.ActionId);
        Assert.That(button.Scope, Is.EqualTo(UiActionScope.View(TerminalRegistry.StorageTerminalName)));
        Assert.That(button.Target.GroupId, Is.Null);
        var appearance = Rail(docks, Context(), TerminalRailSide.Left).Entries.Single(item => item.Id == button.Id).Appearance;
        Assert.That((appearance.IconKey, appearance.TooltipKey, appearance.TooltipArgKey),
            Is.EqualTo(("button_extract_warehouse", ExtractDestinationFeature.TooltipKey, "terminal_extract_warehouse_first")));

        docks.Press(TerminalRailSide.Left, Context(), button.Id, backwards: false);
        Assert.That(preference, Is.EqualTo(ExtractionPreference.CounterFirst));
        Assert.That(Rail(docks, Context(), TerminalRailSide.Left).Entries.Single(item => item.Id == button.Id).Appearance.IconKey, Is.EqualTo("button_extract_counter"));

        docks.Press(TerminalRailSide.Left, Context(), button.Id, backwards: true);
        Assert.That(preference, Is.EqualTo(ExtractionPreference.WarehouseFirst));
    }

    [Test]
    public void Register_RejectsInvalidDependencies()
    {
        var registry = Registry();
        Assert.Throws<ArgumentNullException>(new Action(() =>
            ExtractDestinationFeature.Register(null!, () => ExtractionPreference.WarehouseFirst, _ => { })));
        Assert.Throws<ArgumentNullException>(new Action(() => ExtractDestinationFeature.Register(registry, null!, _ => { })));
        Assert.Throws<ArgumentNullException>(new Action(() =>
            ExtractDestinationFeature.Register(registry, () => ExtractionPreference.WarehouseFirst, null!)));
    }
}
