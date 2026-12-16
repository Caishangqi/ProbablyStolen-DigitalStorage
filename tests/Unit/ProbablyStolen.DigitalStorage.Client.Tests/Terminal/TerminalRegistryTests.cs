using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class TerminalRegistryTests
{
    private readonly List<string> _log = new();

    [SetUp]
    public void Clear() => _log.Clear();

    [Test]
    public void Terminals_SortByOrderThenName()
    {
        var registry = New();
        registry.AddTerminal(View("zeta", 5));
        registry.AddTerminal(View("alpha", 5));
        registry.AddTerminal(Storage());

        Assert.That(registry.Terminals.Select(terminal => terminal.TerminalName),
            Is.EqualTo(new[] { "storage", "alpha", "zeta" }));
    }

    [Test]
    public void DuplicateNamesAndIds_AreRefusedAndLogged()
    {
        var registry = New();

        Assert.That(registry.AddTerminal(View("a")), Is.True);
        Assert.That(registry.AddTerminal(View("a")), Is.False);
        Assert.That(registry.AddAction(Action("x")), Is.True);
        Assert.That(registry.AddAction(Action("x")), Is.False);
        Assert.That(registry.AddSetting(ShadeSetting("x"), 0, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews), Is.False);

        Assert.That(registry.Terminals, Has.Count.EqualTo(1));
        Assert.That(registry.Actions, Has.Count.EqualTo(1));
        Assert.That(_log, Has.Count.EqualTo(3));
        Assert.That(_log, Has.All.Contains("duplicate"));
    }

    [Test]
    public void FinalBackGuards_DefaultAllowRejectDuplicatesAndApplyDenials()
    {
        var registry = New();
        registry.AddTerminal(Storage());
        Assert.That(registry.AddFinalBackGuard("keep", () => false), Is.True);
        Assert.That(registry.AddFinalBackGuard("keep", () => true), Is.False);
        registry.Freeze();

        Assert.That(registry.AllowsFinalBackClose(), Is.False);
        Assert.That(_log, Has.Some.Contains("duplicate"));
    }

    [Test]
    public void FinalBackGuardFailureLogsAndAllowsOtherGuardsToRun()
    {
        var registry = New();
        registry.AddTerminal(Storage());
        registry.AddFinalBackGuard("broken", () => throw new InvalidOperationException());
        registry.AddFinalBackGuard("deny", () => false);
        registry.Freeze();

        Assert.That(registry.AllowsFinalBackClose(), Is.False);
        Assert.That(_log, Has.Some.Contains("back_guard_failed"));
    }

    [Test]
    public void Freeze_RequiresTheStorageTerminalAndClosesRegistration()
    {
        var registry = New();
        Assert.Throws<InvalidOperationException>(new Action(registry.Freeze));

        registry.AddTerminal(Storage());
        registry.Freeze();

        Assert.Throws<InvalidOperationException>(new Action(() => { _ = registry.AddTerminal(View("late")); }));
        Assert.Throws<InvalidOperationException>(new Action(() => { _ = registry.AddAction(Action("late")); }));
        Assert.That(registry.StorageTerminal.TerminalName, Is.EqualTo(TerminalRegistry.StorageTerminalName));
    }

    [Test]
    public void Freeze_RequiresConfiguredDefaultAndClosesRegistration()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add, "partition");
        registry.AddDock(TerminalRailSide.Left, "left_title");
        registry.AddTerminal(Storage());
        Assert.Throws<InvalidOperationException>(new Action(registry.Freeze));
        registry.AddTerminal(View("partition"));
        registry.Freeze();

        Assert.That(registry.DefaultTerminal.TerminalName, Is.EqualTo("partition"));
        Assert.Throws<InvalidOperationException>(new Action(() => { _ = registry.AddTerminal(View("late")); }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ActionAndGroup_ShareIdsWithinTheDockRegistry(bool groupFirst)
    {
        var registry = New();
        var group = Group("tools");
        var action = Action(group.Id);

        Assert.That(registry.AddAction(groupFirst ? group : action), Is.True);
        Assert.That(registry.AddAction(groupFirst ? action : group), Is.False);
        Assert.That(registry.Actions, Has.Count.EqualTo(1));
        Assert.That(_log.Single(), Does.Contain("duplicate"));
    }

    [Test]
    public void Freeze_RejectsGroupPlacementWhenTheTargetIsACommand()
    {
        var registry = New();
        registry.AddTerminal(Storage());
        registry.AddAction(Action("test:group"));
        registry.AddAction(Action("member", target: InGroup("group")));

        Assert.Throws<InvalidOperationException>(new Action(registry.Freeze));
    }

    [Test]
    public void AddSetting_RegistersAnActionWithTheSettingNameAsId()
    {
        var registry = New();
        registry.AddSetting(ShadeSetting(), 3, UiActionPlacement.Rail(TerminalRailSide.Right), UiActionScope.View("storage"));
        var entry = registry.Actions.Single();

        Assert.That(entry.GroupLayout, Is.Null);
        Assert.That(entry.Id, Is.EqualTo("shade"));
        Assert.That(entry.Order, Is.EqualTo(3));
        Assert.That(entry.Target.Side, Is.EqualTo(TerminalRailSide.Right));
        Assert.That(entry.Scope, Is.EqualTo(UiActionScope.View("storage")));
    }

    [Test]
    public void ArbitraryNamesRemainDistinctAndButtonsKeepRegistrationOrder()
    {
        var registry = New();
        registry.AddTerminal(Storage());
        Assert.That(registry.AddTerminal(View("a.b")), Is.True);
        Assert.That(registry.AddTerminal(View("a_b")), Is.True);
        Assert.That(registry.AddTerminal(View("A:b")), Is.True);
        registry.AddAction(Action("a.b"));
        registry.AddAction(Action("a_b"));
        registry.Freeze();
        Assert.That(registry.Find("a.b")!.TerminalName, Is.EqualTo("a.b"));
        Assert.That(registry.Find("a_b")!.TerminalName, Is.EqualTo("a_b"));
        Assert.That(registry.Find("A:b")!.TerminalName, Is.EqualTo("A:b"));
        Assert.That(registry.Actions.Select(entry => entry.Id), Is.EqualTo(new[] { "a.b", "a_b" }));
    }

    [Test]
    public void Docks_OnePerSideWithTitles()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add);

        Assert.That(registry.AddDock(TerminalRailSide.Right, "actions"), Is.True);
        Assert.That(registry.AddDock(TerminalRailSide.Left, "functions"), Is.True);
        Assert.That(registry.AddDock(TerminalRailSide.Right, "again"), Is.False);

        Assert.That(registry.Docks.Select(dock => (dock.Side, dock.TitleKey)),
            Is.EqualTo(new[] { (TerminalRailSide.Left, "functions"), (TerminalRailSide.Right, "actions") }));
        Assert.That(_log.Single(), Does.Contain("refused=dock"));
    }

    [Test]
    public void DockTitles_OverrideTheDockTitleWhileTheirScopeApplies()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add);
        registry.AddDock(TerminalRailSide.Left, "functions");
        Assert.That(registry.AddDockTitle(TerminalRailSide.Left, UiActionScope.Screen("editor"), "actions"), Is.True);
        Assert.That(registry.AddDockTitle(TerminalRailSide.Left, UiActionScope.Screen("editor"), "again"), Is.False);
        var left = registry.FindDock(TerminalRailSide.Left)!;

        Assert.That(registry.DockTitleKey(left, Context()), Is.EqualTo("functions"));
        Assert.That(registry.DockTitleKey(left, ScreenContext("editor")), Is.EqualTo("actions"));
        Assert.That(registry.DockTitleKey(left, ScreenContext("other")), Is.EqualTo("functions"));
        Assert.That(_log.Single(), Does.Contain("refused=dock_title"));
    }

    [Test]
    public void InScope_ViewScopeCoversDerivedViewsOnly()
    {
        var registry = New();
        registry.AddTerminal(Storage());
        registry.AddTerminal(Derived("category", TerminalRegistry.StorageTerminalName));
        registry.AddTerminal(Derived("nested", "category"));
        registry.Freeze();

        Assert.That(registry.InScope(UiActionScope.View("storage"), Context("category")), Is.True);
        Assert.That(registry.InScope(UiActionScope.View("storage"), Context("nested")), Is.True);
        Assert.That(registry.InScope(UiActionScope.View("category"), Context("nested")), Is.True);
        Assert.That(registry.InScope(UiActionScope.View("category"), Context()), Is.False);
        Assert.That(registry.InScope(UiActionScope.View("storage"), ScreenContext("editor")), Is.False);
        Assert.That(registry.InScope(UiActionScope.AllViews, Context("category")), Is.True);
        Assert.That(registry.InScope(UiActionScope.Screen("editor"), Context("category")), Is.False);
    }

    [Test]
    public void Freeze_RejectsAnUnknownBaseTerminal()
    {
        var registry = New();
        registry.AddTerminal(Storage());
        registry.AddTerminal(Derived("category", "missing"));

        Assert.Throws<InvalidOperationException>(new Action(registry.Freeze));
    }

    [Test]
    public void Freeze_RejectsAnInheritanceCycle()
    {
        var registry = New();
        registry.AddTerminal(Storage());
        registry.AddTerminal(Derived("a", "b"));
        registry.AddTerminal(Derived("b", "a"));

        Assert.Throws<InvalidOperationException>(new Action(registry.Freeze));
    }

    [Test]
    public void DockTitles_OfADerivedViewOverrideInheritedOnes()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add);
        registry.AddDock(TerminalRailSide.Left, "functions");
        registry.AddTerminal(Storage());
        registry.AddTerminal(Derived("category", TerminalRegistry.StorageTerminalName));
        registry.AddDockTitle(TerminalRailSide.Left, UiActionScope.View("category"), "category_title");
        registry.AddDockTitle(TerminalRailSide.Left, UiActionScope.View("storage"), "storage_title");
        registry.Freeze();
        var left = registry.FindDock(TerminalRailSide.Left)!;

        Assert.That(registry.DockTitleKey(left, Context()), Is.EqualTo("storage_title"));
        Assert.That(registry.DockTitleKey(left, Context("category")), Is.EqualTo("category_title"));
    }

    [Test]
    public void Freeze_RequiresADockForEveryTitleSide()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add);
        registry.AddDock(TerminalRailSide.Left, "functions");
        registry.AddTerminal(Storage());
        registry.AddDockTitle(TerminalRailSide.Right, UiActionScope.AllViews, "actions");

        Assert.Throws<InvalidOperationException>(new Action(registry.Freeze));
    }

    [Test]
    public void Freeze_RequiresADockForEveryButtonSide()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add);
        registry.AddDock(TerminalRailSide.Left, "functions");
        registry.AddTerminal(Storage());
        registry.AddAction(Action("orphan", side: TerminalRailSide.Right));

        Assert.Throws<InvalidOperationException>(new Action(registry.Freeze));
    }

    [Test]
    public void InScope_MatchesViewsAndScreens()
    {
        var registry = New();
        var overStorage = Context();
        var overTest = Context("test");
        var onEditor = ScreenContext("editor");

        Assert.That(registry.InScope(UiActionScope.AllViews, overStorage), Is.True);
        Assert.That(registry.InScope(UiActionScope.AllViews, onEditor), Is.False);
        Assert.That(registry.InScope(UiActionScope.View("storage"), overStorage), Is.True);
        Assert.That(registry.InScope(UiActionScope.View("storage"), overTest), Is.False);
        Assert.That(registry.InScope(UiActionScope.View("storage"), onEditor), Is.False);
        Assert.That(registry.InScope(UiActionScope.Screen("editor"), onEditor), Is.True);
        Assert.That(registry.InScope(UiActionScope.Screen("editor"), overStorage), Is.False);
        Assert.That(registry.InScope(UiActionScope.Screen("list"), onEditor), Is.False);
    }

    [Test]
    public void KeyTypeControls_AreKeptPerKeyType()
    {
        var registry = New();

        Assert.That(registry.AddKeyTypeControls(KeyType.Items(), new[] { "left", "right" }), Is.True);
        Assert.That(registry.KeyTypeControls(KeyType.Items()), Is.EqualTo(new[] { "left", "right" }));
        Assert.That(registry.KeyTypeControls(KeyType.Fluids()), Is.Empty);
    }

    [Test]
    public void KeyTypeControls_RefuseASecondSetForTheSameType()
    {
        var registry = New();

        registry.AddKeyTypeControls(KeyType.Items(), new[] { "left" });
        Assert.That(registry.AddKeyTypeControls(KeyType.Items(), new[] { "other" }), Is.False);
        Assert.That(registry.KeyTypeControls(KeyType.Items()), Is.EqualTo(new[] { "left" }));
        Assert.That(_log, Is.EqualTo(new[] { "terminal_registry refused=key_type_controls type=items reason=duplicate" }));
    }

    [Test]
    public void KeyTypeControls_KeepTheirOwnCopy()
    {
        var registry = New();
        var keys = new[] { "left" };

        registry.AddKeyTypeControls(KeyType.Items(), keys);
        keys[0] = "changed";
        Assert.That(registry.KeyTypeControls(KeyType.Items()), Is.EqualTo(new[] { "left" }));
    }

    [Test]
    public void KeyTypeControls_RejectEmptyOrBlankKeysAndLateRegistration()
    {
        var registry = New();

        Assert.Throws<ArgumentException>(new Action(() => registry.AddKeyTypeControls(KeyType.Items(), Array.Empty<string>())));
        Assert.Throws<ArgumentException>(new Action(() => registry.AddKeyTypeControls(KeyType.Items(), new[] { " " })));
        registry.AddTerminal(Storage());
        registry.Freeze();
        Assert.Throws<InvalidOperationException>(new Action(() => registry.AddKeyTypeControls(KeyType.Items(), new[] { "left" })));
    }

    [Test]
    public void StorageFeature_AddsTheItemOperationHints()
    {
        var registry = New();

        StorageTerminalFeature.Register(registry, _ => new object());
        Assert.That(registry.KeyTypeControls(KeyType.Items()), Is.EqualTo(new[]
        {
            "terminal_hint_left", "terminal_hint_right", "terminal_hint_shift", "terminal_hint_drag", "terminal_hint_drag_amount",
        }));
    }

    private TerminalRegistry New() => Registry(log: _log.Add);
}
