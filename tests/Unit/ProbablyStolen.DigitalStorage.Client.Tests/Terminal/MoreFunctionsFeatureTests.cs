using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.KeepOpen;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.MoreFunctions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.TerminalStyle;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class MoreFunctionsFeatureTests
{
    private static readonly string GroupId = UiActionGroupDefinition.MoreFunctionsId.ToString();
    private TerminalHost _host = null!;
    private UiDockModel _rail = null!;
    private bool _keepOpen;
    private ExtractionPreference _preference;

    [SetUp]
    public void OpenStorage()
    {
        _keepOpen = false;
        _preference = ExtractionPreference.WarehouseFirst;
        var registry = new TerminalRegistry(new MemoryConfig(), _ => { });
        StorageTerminalFeature.Register(registry, _ => new object());
        ModulesFeature.Register(registry, context => context.Commands.PushScreen(new TestScreen(ModulesFeature.ScreenId)));
        TerminalStyleFeature.Register(registry);
        MoreFunctionsFeature.RegisterActions(registry, _ => new TestScreen(DisplaySettingsFeature.ScreenId),
            () => _preference, value => _preference = value, () => _keepOpen, value => _keepOpen = value);
        UiActionProjection.AddGroup(registry, UiActionGroupDefinition.MoreFunctionsId, MoreFunctionsFeature.Definition,
            _ => true, MoreFunctionsFeature.Appearance);
        registry.AddAction(Action(StackingFeature.ActionId, 20, scope: UiActionScope.View(TerminalRegistry.StorageTerminalName)));
        registry.AddTerminal(View("diagnostics", 1));
        registry.AddTerminal(Derived("category", TerminalRegistry.StorageTerminalName, 2));
        registry.Freeze();

        var handler = new UniversalTerminalHandler(registry, new MemoryStore(), _ => { });
        var docks = new UiDockModel(registry, handler, _ => { });
        _host = new TerminalHost(registry, handler, docks, new RecordingHostView(), () => Array.Empty<string>(),
            () => true, _ => { }, Window);
        _rail = docks;
        _host.Open();
    }

    [Test]
    public void StorageRail_ShowsMoreFunctionsAfterSortAndBeforeStacking()
    {
        var buttons = Rail(_rail, _host.Context, TerminalRailSide.Left).Entries;

        Assert.That(buttons.Take(6).Select(button => button.Id), Is.EqualTo(new[]
        {
            ModulesFeature.ActionId, TerminalStyleFeature.SettingName, StorageTerminalFeature.SortByName,
            StorageTerminalFeature.SortDirectionName, GroupId, StackingFeature.ActionId
        }));
        Assert.That(buttons[4].Appearance.IconKey, Is.EqualTo("button_functions"));

        _rail.Press(TerminalRailSide.Left, _host.Context, GroupId, false);
        Assert.That(Rail(_rail, _host.Context, TerminalRailSide.Left).Flyout!.Layout, Is.EqualTo(UiActionGroupLayout.Default));
        Assert.That(FlyoutEntries(_rail, _host.Context, TerminalRailSide.Left).Select(button => button.Id), Is.EqualTo(new[]
        {
            DisplaySettingsFeature.ActionId, ExtractDestinationFeature.ActionId, KeepOpenFeature.ActionId
        }));
    }

    [Test]
    public void ToggleMembers_UpdateAppearanceWhileGroupStaysOpen()
    {
        _rail.Press(TerminalRailSide.Left, _host.Context, GroupId, false);

        SelectOpen(_rail, _host.Context, ExtractDestinationFeature.ActionId);
        SelectOpen(_rail, _host.Context, KeepOpenFeature.ActionId);

        Assert.That(_keepOpen, Is.True);
        Assert.That(_preference, Is.EqualTo(ExtractionPreference.CounterFirst));
        Assert.That(_rail.OpenFlyout?.TriggerId, Is.EqualTo(GroupId));
        var appearances = FlyoutEntries(_rail, _host.Context, TerminalRailSide.Left).Select(button => button.Appearance).ToArray();
        Assert.That((appearances[1].IconKey, appearances[1].TooltipArgKey),
            Is.EqualTo(("button_extract_counter", "terminal_extract_counter_first")));
        Assert.That((appearances[2].IconKey, appearances[2].TooltipArgKey),
            Is.EqualTo(("button_keep_open_on", "terminal_keep_open_enabled")));

        _rail.Press(TerminalRailSide.Left, _host.Context, GroupId, false);
        Assert.That(_rail.OpenFlyout, Is.Null);
    }

    [Test]
    public void DisplaySettings_ClosesGroupBeforeOpeningPageAndStaysClosedOnReturn()
    {
        _rail.Press(TerminalRailSide.Left, _host.Context, GroupId, false);
        SelectOpen(_rail, _host.Context, DisplaySettingsFeature.ActionId);

        Assert.That(_host.Context.ScreenId, Is.EqualTo(DisplaySettingsFeature.ScreenId));
        Assert.That(_rail.OpenFlyout, Is.Null);
        _host.PopScreen();
        Assert.That(_rail.OpenFlyout, Is.Null);
        Assert.That(Rail(_rail, _host.Context, TerminalRailSide.Left).Entries.Single(button => button.Id == GroupId).Selected, Is.False);
    }

    [Test]
    public void DerivedView_InheritsTheGroupWithoutRailCopies()
    {
        _host.Switch("category");

        var ids = Rail(_rail, _host.Context, TerminalRailSide.Left).Entries.Select(button => button.Id).ToArray();
        Assert.That(ids, Does.Contain(GroupId));
        Assert.That(ids, Has.None.EqualTo(DisplaySettingsFeature.ActionId + ".rail")
            .And.None.EqualTo(KeepOpenFeature.ActionId + ".rail"));
        _rail.Press(TerminalRailSide.Left, _host.Context, GroupId, false);
        Assert.That(FlyoutEntries(_rail, _host.Context, TerminalRailSide.Left).Select(button => button.Id), Is.EqualTo(new[]
        {
            DisplaySettingsFeature.ActionId, ExtractDestinationFeature.ActionId, KeepOpenFeature.ActionId
        }));
    }

    [Test]
    public void Diagnostics_KeepsDisplayAndKeepOpenOnRail()
    {
        _rail.Press(TerminalRailSide.Left, _host.Context, GroupId, false);
        _host.Switch("diagnostics");

        Assert.That(_rail.OpenFlyout, Is.Null);
        var icons = Rail(_rail, _host.Context, TerminalRailSide.Left).Entries.Select(button => button.Appearance.IconKey).ToArray();
        Assert.That(icons, Does.Contain("button_display_settings").And.Contain("button_keep_open_off"));
        Assert.That(icons, Does.Not.Contain("button_functions").And.Not.Contain("button_extract_warehouse"));
    }
}
