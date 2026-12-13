using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.VisibleKeyTypes;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

public sealed class KeyTypeSelectionFeatureTests
{
    [Test]
    public void Press_OpensThePageForTheWindow()
    {
        var (docks, window) = Setup(_ => true);
        var commands = new RecordingCommands();

        docks.Press(TerminalRailSide.Left, ContextFor(window, commands), KeyTypeSelectionButton.ActionId, backwards: false);

        Assert.That(commands.Calls, Is.EqualTo(new[] { "screen:" + KeyTypeSelectionFeature.ScreenId }));
        Assert.That(window.Selection.EnabledSet(), Has.Count.EqualTo(2));
    }

    [Test]
    public void AlternatePress_CyclesWithoutOpeningThePage()
    {
        var (docks, window) = Setup(_ => true);
        var commands = new RecordingCommands();

        docks.Press(TerminalRailSide.Left, ContextFor(window, commands), KeyTypeSelectionButton.ActionId, backwards: true);

        Assert.That(commands.Calls, Is.Empty);
        Assert.That(window.Selection.EnabledSet(), Is.EqualTo(new[] { KeyType.Items() }));
    }

    [Test]
    public void Button_ListsTheShownTypesInItsTooltip()
    {
        var (docks, window) = Setup(_ => true);
        window.Selection.SetEnabled(KeyType.Items(), false);

        var entry = Rail(docks, ContextFor(window), TerminalRailSide.Left).Entries.Single(item => item.Id == KeyTypeSelectionButton.ActionId);

        Assert.That((entry.Appearance.TooltipKey, entry.Appearance.TooltipArgKey),
            Is.EqualTo((KeyTypeSelectionButton.TooltipKey, "key_types_fluids")));
    }

    [Test]
    public void Button_IsHiddenWithOneAllowedTypeOrWithoutASelection()
    {
        var (docks, window) = Setup(type => type == KeyType.Items());

        Assert.That(Rail(docks, ContextFor(window), TerminalRailSide.Left).Entries.Select(item => item.Id),
            Has.No.Member(KeyTypeSelectionButton.ActionId));
        Assert.That(Rail(docks, Context(), TerminalRailSide.Left).Entries.Select(item => item.Id),
            Has.No.Member(KeyTypeSelectionButton.ActionId));
    }

    [Test]
    public void Register_PutsThePageBackButtonOnTheLeftDock()
    {
        var registry = Registry();
        registry.AddTerminal(Storage());
        KeyTypeSelectionFeature.Register(registry, 13, _ => new TestScreen(KeyTypeSelectionFeature.ScreenId));
        registry.Freeze();

        Assert.That(ScreenBackButton.IsRegistered(registry, KeyTypeSelectionFeature.ScreenId), Is.True);
        Assert.Throws<ArgumentNullException>(new Action(() => KeyTypeSelectionFeature.Register(null!, 0, _ => new TestScreen("x"))));
        Assert.Throws<ArgumentNullException>(new Action(() => KeyTypeSelectionFeature.Register(Registry(), 0, null!)));
    }

    [Test]
    public void Menu_LocksTheLastShownSwitch()
    {
        var selection = new KeyTypeSelection(_ => { }, _ => true);
        var menu = new KeyTypeSelectionMenu(selection, () => true);

        menu.Toggle(KeyType.Fluids());
        var toggles = menu.Toggles();
        menu.Toggle(KeyType.Items());

        Assert.That(toggles.Select(toggle => (toggle.LabelKey, toggle.On, toggle.CanSwitch)), Is.EqualTo(new[]
        {
            ("key_type_items", true, false),
            ("key_type_fluids", false, true),
        }));
        Assert.That(selection.EnabledSet(), Is.EqualTo(new[] { KeyType.Items() }));
    }

    [Test]
    public void Menu_AsksForAFluidCellOnlyWhenFluidsAreAllowedAndNoneIsMounted()
    {
        var mounted = false;
        var menu = new KeyTypeSelectionMenu(new KeyTypeSelection(_ => { }, _ => true), () => mounted);
        var itemsOnly = new KeyTypeSelectionMenu(new KeyTypeSelection(_ => { }, type => type == KeyType.Items()), () => false);

        Assert.That(menu.StatusKey(), Is.EqualTo(KeyTypeSelectionMenu.InstallFluidCellKey));
        mounted = true;
        Assert.That(menu.StatusKey(), Is.Null);
        Assert.That(itemsOnly.StatusKey(), Is.Null);
        Assert.That(itemsOnly.Toggles().Select(toggle => toggle.Type), Is.EqualTo(new[] { KeyType.Items() }));
    }

    private static (UiDockModel Docks, SelectionWindow Window) Setup(Predicate<KeyType> allow)
    {
        var registry = Registry();
        registry.AddTerminal(Storage());
        KeyTypeSelectionFeature.Register(registry, 13, _ => new TestScreen(KeyTypeSelectionFeature.ScreenId));
        registry.Freeze();
        return (DockModel(registry), new SelectionWindow(allow));
    }

    private static TerminalContext ContextFor(object window, RecordingCommands? commands = null) =>
        new(Array.Empty<string>(), false, TerminalRegistry.StorageTerminalName, commands ?? new RecordingCommands(), window);

    private sealed class SelectionWindow : IKeyTypeSelectionHost
    {
        public SelectionWindow(Predicate<KeyType> allow) => Selection = new KeyTypeSelection(_ => { }, allow);

        public KeyTypeSelection Selection { get; }

        public KeyTypeSelection GetKeyTypeSelection() => Selection;
    }
}
