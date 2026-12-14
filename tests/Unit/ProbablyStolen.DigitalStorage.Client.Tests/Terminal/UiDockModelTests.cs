using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class UiDockModelTests
{
    private readonly List<string> _log = new();
    private TerminalRegistry _registry = null!;
    private MemoryStore _store = null!;
    private UiDockModel _docks = null!;
    private bool _testAvailable;

    [SetUp]
    public void Build()
    {
        _log.Clear();
        _testAvailable = false;
        _store = new MemoryStore();
        _registry = Registry(log: _log.Add);
        _registry.AddTerminal(Storage());
        _registry.AddTerminal(View("test", 1, _ => _testAvailable));
    }

    [Test]
    public void StorageView_ShowsSharedButtonsThenItsOwnByOrderThenId()
    {
        _registry.AddAction(Action("modules", 0));
        _registry.AddSetting(ShadeSetting("size"), 10, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews);
        _registry.AddSetting(ShadeSetting("sort"), 0, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.View("storage"));
        _registry.AddSetting(ShadeSetting("direction"), 10, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.View("storage"));
        _registry.AddAction(Action("test.rail", 0, scope: UiActionScope.View("test")));
        Freeze();

        Assert.That(Ids(Context()), Is.EqualTo(new[] { "modules", "size", "sort", "direction" }));
        Assert.That(Ids(Context("test")), Is.EqualTo(new[] { "modules", "size", "test.rail" }));
    }

    [Test]
    public void SharedRailActions_SitBetweenFixedAndViewButtons()
    {
        _registry.AddAction(Action("b-shared", 5));
        _registry.AddAction(Action("a-shared", 5));
        _registry.AddAction(Action("own", -100, scope: UiActionScope.View("storage")));
        Freeze();

        Assert.That(Ids(Context()), Is.EqualTo(new[] { "a-shared", "b-shared", "own" }));
    }

    [Test]
    public void DerivedView_ShowsSharedThenInheritedThenItsOwnButtons()
    {
        _registry.AddTerminal(Derived("category", "storage", 2));
        _registry.AddAction(Action("own", -100, scope: UiActionScope.View("category")));
        _registry.AddAction(Action("sort", 5, scope: UiActionScope.View("storage")));
        _registry.AddAction(Action("modules", 10));
        Freeze();

        Assert.That(Ids(Context("category")),
            Is.EqualTo(new[] { "modules", "sort", "own", UiDockModel.ViewChooserId }));
        Assert.That(Ids(Context()), Is.EqualTo(new[] { "modules", "sort", UiDockModel.ViewChooserId }));
    }

    [Test]
    public void RailReuse_DependsOnVisibleButtonsAndTitleIndependentlyOfFlyoutMembers()
    {
        var side = TerminalRailSide.Right;
        var group = new UiFlyoutIdentity(side, "group");
        var button = new UiDockEntry("group", new UiActionAppearance("icon", "group.tip"), selected: true);
        var before = new UiFlyoutSnapshot(group, UiActionGroupLayout.Default,
            new() { new UiDockEntry("one", new UiActionAppearance("icon", "one.tip"), selected: false) });
        var after = new UiFlyoutSnapshot(group, UiActionGroupLayout.Default,
            new() { new UiDockEntry("two", new UiActionAppearance("icon", "two.tip"), selected: false) });
        var rail = new UiDockSnapshot(side, "title", new() { button }, before);

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(rail.SameRail(new UiDockSnapshot(side, "title", new() { button }, after)), Is.True);
        Assert.That(rail.SameRail(new UiDockSnapshot(side, "new.title", new() { button }, before)), Is.False);
        Assert.That(rail.SameRail(new UiDockSnapshot(side, "title", new(), before)), Is.False);
        Assert.That(before.SamePresentation(after), Is.False);
        Assert.That(before.SamePresentation(new UiFlyoutSnapshot(group, before.Layout, before.Entries.ToList())), Is.True);
        Assert.That(before.SamePresentation(new UiFlyoutSnapshot(new(side, "group"), before.Layout, before.Entries.ToList())), Is.False);
    }

    [Test]
    public void ActionGroup_AppearsOnlyWithAMemberForTheShownView()
    {
        _registry.AddAction(Group("g"));
        _registry.AddAction(Action("other.member", target: InGroup("g"), scope: UiActionScope.View("test")));
        Freeze();
        Assert.That(Ids(Context()), Does.Not.Contain("test:g"), "A member of another view does not count.");
        Assert.That(Ids(Context("test")), Does.Contain("test:g"));
        _docks.Press(TerminalRailSide.Left, Context("test"), "test:g", false);
        Assert.That(FlyoutEntries(_docks, Context("test"), TerminalRailSide.Left).Single().Id, Is.EqualTo("other.member"));
    }

    [Test]
    public void TerminalSelection_AppearsWithTwoAvailableViewsAndComesLast()
    {
        _registry.AddAction(Group("g", order: 100));
        _registry.AddAction(Action("p", target: InGroup("g")));
        Freeze();
        Assert.That(Ids(Context()), Does.Not.Contain(UiDockModel.ViewChooserId));

        _testAvailable = true;
        Assert.That(Ids(Context()).TakeLast(2), Is.EqualTo(new[] { "test:g", UiDockModel.ViewChooserId }));
    }

    [Test]
    public void FailingButtons_AreSkippedAndLoggedOnce()
    {
        _registry.AddAction(Action("bad", visible: _ => throw new InvalidOperationException()));
        _registry.AddAction(new UiDockAction("ugly", 0, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews, _ => true,
            _ => throw new InvalidOperationException(), _ => { }));
        _registry.AddAction(Action("good"));
        Freeze();

        Assert.That(Ids(Context()), Is.EqualTo(new[] { "good" }));
        Assert.That(Ids(Context()), Is.EqualTo(new[] { "good" }));
        Assert.That(_log, Has.Count.EqualTo(2));
    }

    [Test]
    public void Press_DropsAFailingClickAndKeepsWorking()
    {
        var pressed = 0;
        _registry.AddAction(Action("bad", press: _ => throw new InvalidOperationException()));
        _registry.AddAction(Action("good", press: _ => pressed++));
        Freeze();

        Assert.DoesNotThrow(new Action(() => _docks.Press(TerminalRailSide.Left, Context(), "bad", false)));
        _docks.Press(TerminalRailSide.Left, Context(), "good", false);

        Assert.That(pressed, Is.EqualTo(1));
        Assert.That(_log.Single(), Does.Contain("id=bad"));
    }

    [Test]
    public void SelectionPanels_ToggleAndExcludeEachOther()
    {
        _registry.AddAction(Group("g"));
        _registry.AddAction(Action("p", target: InGroup("g")));
        _testAvailable = true;
        Freeze();

        _docks.Press(TerminalRailSide.Left, Context(), "test:g", false);
        Assert.That(_docks.OpenFlyout?.TriggerId, Is.EqualTo("test:g"));
        Assert.That(Rail(_docks, Context(), TerminalRailSide.Left).Entries.Single(b => b.Id == "test:g").Selected, Is.True);

        _docks.Press(TerminalRailSide.Left, Context(), UiDockModel.ViewChooserId, false);
        Assert.That(_docks.OpenFlyout?.TriggerId, Is.EqualTo(UiDockModel.ViewChooserId));

        _docks.Press(TerminalRailSide.Left, Context(), UiDockModel.ViewChooserId, false);
        Assert.That(_docks.OpenFlyout, Is.Null);
    }

    [Test]
    public void ActionGroup_StaysOpenWhileRunningAMember()
    {
        bool? openWhilePressed = null;
        _registry.AddAction(Group("g"));
        _registry.AddAction(Action("p", target: InGroup("g"), press: _ => openWhilePressed = _docks.OpenFlyout != null));
        Freeze();

        _docks.Press(TerminalRailSide.Left, Context(), "test:g", false);
        SelectOpen(_docks, Context(), "p");

        Assert.That(openWhilePressed, Is.True, "Group members such as settings cycle with the panel open.");
    }

    [Test]
    public void TerminalSelection_DelegatesSwitchToHostBeforeClosingOrWriting()
    {
        _testAvailable = true;
        Freeze();
        var commands = new RecordingCommands();
        var context = Context(commands: commands);
        _docks.Press(TerminalRailSide.Left, context, UiDockModel.ViewChooserId, false);

        Assert.That(FlyoutEntries(_docks, context, TerminalRailSide.Left).Select(entry => (entry.Id, entry.Selected)),
            Is.EqualTo(new[] { ("storage", true), ("test", false) }));
        Assert.That(Rail(_docks, context, TerminalRailSide.Left).Flyout!.Layout,
            Is.EqualTo(UiActionGroupLayout.InwardHorizontalFirst),
            "The shared terminal chooser uses the inward layout when its outward area is constrained.");
        SelectOpen(_docks, context, "test");

        Assert.That(commands.Calls, Is.EqualTo(new[] { "switch:test" }));
        Assert.That(_store.Written, Is.Empty);
        Assert.That(_docks.OpenFlyout?.TriggerId, Is.EqualTo(UiDockModel.ViewChooserId));
    }

    [Test]
    public void TerminalSelection_ChoosingTheShownViewOnlyCloses()
    {
        _testAvailable = true;
        Freeze();
        var commands = new RecordingCommands();
        _docks.Press(TerminalRailSide.Left, Context(commands: commands), UiDockModel.ViewChooserId, false);

        SelectOpen(_docks, Context(commands: commands), "storage");

        Assert.That(commands.Calls, Is.Empty);
        Assert.That(_store.Written, Is.Empty);
        Assert.That(_docks.OpenFlyout, Is.Null);
    }

    [Test]
    public void TerminalSelection_IconIsTheShownViewWithCurrentTerminalTooltip()
    {
        _testAvailable = true;
        Freeze();
        var appearance = Rail(_docks, Context("test"), TerminalRailSide.Left).Entries.Single(b => b.Id == UiDockModel.ViewChooserId).Appearance;

        Assert.That(appearance.IconKey, Is.EqualTo("button_placeholder"));
        Assert.That(appearance.TooltipKey, Is.EqualTo("terminal_button_current_tip"));
        Assert.That(appearance.TooltipArgKey, Is.EqualTo("test_name"));
    }

    [TestCase("storage", "button_storage_view", "storage_name")]
    [TestCase("custom", "button_custom_view", "custom_name")]
    public void TerminalSelection_UsesExplicitViewIconsInTriggerAndEntries(string current, string iconKey, string nameKey)
    {
        var registry = Registry(log: _log.Add);
        registry.AddTerminal(new TerminalDefinition("storage", 0, "storage_name", "button_storage_view", _ => true,
            _ => new object()));
        registry.AddTerminal(new TerminalDefinition("custom", 1, "custom_name", "button_custom_view", _ => true,
            _ => new object()));
        registry.Freeze();
        var bar = new UiDockModel(registry,
            new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add);
        var context = Context(current);

        var trigger = Rail(bar, context, TerminalRailSide.Left).Entries.Single(button => button.Id == UiDockModel.ViewChooserId).Appearance;
        Assert.That(trigger.IconKey, Is.EqualTo(iconKey));
        Assert.That(trigger.TooltipKey, Is.EqualTo("terminal_button_current_tip"));
        Assert.That(trigger.TooltipArgKey, Is.EqualTo(nameKey));
        bar.Press(TerminalRailSide.Left, context, UiDockModel.ViewChooserId, false);
        var entries = FlyoutEntries(bar, context, TerminalRailSide.Left);
        Assert.That(entries.Select(entry => (entry.Id, entry.Appearance.IconKey, entry.Appearance.TooltipKey)),
            Is.EqualTo(new[]
            {
                ("storage", "button_storage_view", "storage_name"),
                ("custom", "button_custom_view", "custom_name")
            }));
        Assert.That(entries.Single(entry => entry.Selected).Id, Is.EqualTo(current));
    }

    [Test]
    public void OpenPanel_ClosesWhenItsButtonDisappears()
    {
        _testAvailable = true;
        Freeze();
        _docks.Press(TerminalRailSide.Left, Context(), UiDockModel.ViewChooserId, false);

        _testAvailable = false;
        Assert.That(Rail(_docks, Context(), TerminalRailSide.Left).Flyout, Is.Null);
        var commands = new RecordingCommands();
        SelectOpen(_docks, Context(commands: commands), "test");

        Assert.That(_docks.OpenFlyout, Is.Null);
        Assert.That(commands.Calls, Is.Empty);
    }

    [Test]
    public void EachDock_ShowsOnlyItsOwnSideAndTitle()
    {
        _registry.AddAction(Action("left"));
        _registry.AddAction(Action("right", side: TerminalRailSide.Right));
        Freeze();

        Assert.That(Ids(Context()), Is.EqualTo(new[] { "left" }));
        Assert.That(RightIds(Context()), Is.EqualTo(new[] { "right" }));
        Assert.That(Rail(_docks, Context(), TerminalRailSide.Left).TitleKey, Is.EqualTo("left_title"));
        Assert.That(Rail(_docks, Context(), TerminalRailSide.Right).TitleKey, Is.EqualTo("right_title"));
        _testAvailable = true;
        Assert.That(RightIds(Context()), Does.Not.Contain(UiDockModel.ViewChooserId));
    }

    [Test]
    public void RightDock_CollapsesWithoutVisibleButtons()
    {
        var shown = false;
        _registry.AddAction(Action("maybe", visible: _ => shown, side: TerminalRailSide.Right));
        Freeze();

        Assert.That(RightIds(Context()), Is.Empty);
        shown = true;
        Assert.That(RightIds(Context()), Is.EqualTo(new[] { "maybe" }));
    }

    [Test]
    public void RightDock_ShowsOnlyItsOwnGroups()
    {
        _registry.AddAction(Group("lg"));
        _registry.AddAction(Group("rg", side: TerminalRailSide.Right));
        _registry.AddAction(Action("lp", target: InGroup("lg")));
        _registry.AddAction(Action("rp", target: InGroup("rg")));
        Freeze();

        Assert.That(Ids(Context()), Is.EqualTo(new[] { "test:lg" }));
        Assert.That(RightIds(Context()), Is.EqualTo(new[] { "test:rg" }));
        _docks.Press(TerminalRailSide.Right, Context(), "test:rg", false);
        Assert.That(FlyoutEntries(_docks, Context(), TerminalRailSide.Right).Single().Id, Is.EqualTo("rp"));
    }

    [Test]
    public void SelectionPanels_ExcludeEachOtherAcrossDocks()
    {
        _registry.AddAction(Group("lg"));
        _registry.AddAction(Group("rg", side: TerminalRailSide.Right));
        _registry.AddAction(Action("lp", target: InGroup("lg")));
        _registry.AddAction(Action("rp", target: InGroup("rg")));
        Freeze();

        _docks.Press(TerminalRailSide.Left, Context(), "test:lg", false);
        _docks.Press(TerminalRailSide.Right, Context(), "test:rg", false);

        Assert.That(Rail(_docks, Context(), TerminalRailSide.Left).Flyout, Is.Null);
        var flyout = Rail(_docks, Context(), TerminalRailSide.Right).Flyout;
        Assert.That(flyout?.Identity.TriggerId, Is.EqualTo("test:rg"));
        Assert.That(_docks.OpenFlyout, Is.EqualTo(flyout?.Identity));
    }

    [Test]
    public void SubScreen_ShowsOnlyButtonsOfThatScreen()
    {
        _registry.AddAction(Action("modules"));
        _registry.AddAction(Action("sort", scope: UiActionScope.View("storage")));
        _registry.AddAction(Action("apply", scope: UiActionScope.Screen("editor"), side: TerminalRailSide.Right));
        _registry.AddAction(Action("other", scope: UiActionScope.Screen("list"), side: TerminalRailSide.Right));
        _testAvailable = true;
        Freeze();

        Assert.That(Ids(ScreenContext("editor", 2)), Is.Empty,
            "View-level buttons and the current terminal button stay off sub-screens.");
        Assert.That(RightIds(ScreenContext("editor", 2)), Is.EqualTo(new[] { "apply" }));
        Assert.That(RightIds(Context()), Is.Empty);
    }

    [Test]
    public void Press_FindsOnlyButtonsOfItsOwnDock()
    {
        var pressed = 0;
        _registry.AddAction(Action("right", press: _ => pressed++, side: TerminalRailSide.Right));
        Freeze();

        _docks.Press(TerminalRailSide.Left, Context(), "right", false);
        Assert.That(pressed, Is.Zero);
        _docks.Press(TerminalRailSide.Right, Context(), "right", false);
        Assert.That(pressed, Is.EqualTo(1));
    }

    [Test]
    public void Select_FromAnEarlierOpeningCannotInvokeTheCurrentGroupMember()
    {
        var invoked = 0;
        _registry.AddAction(Group("g"));
        _registry.AddAction(Action("member", target: InGroup("g"), press: _ => invoked++));
        Freeze();
        var context = Context();
        _docks.Press(TerminalRailSide.Left, context, "test:g", false);
        var first = Rail(_docks, context, TerminalRailSide.Left).Flyout!.Identity;

        _docks.CloseFlyout();
        _docks.Press(TerminalRailSide.Left, context, "test:g", false);
        var second = Rail(_docks, context, TerminalRailSide.Left).Flyout!.Identity;
        _docks.Select(context, first, "member");

        Assert.That(invoked, Is.Zero);
        Assert.That(_docks.OpenFlyout, Is.SameAs(second));
        _docks.Select(context, second, "member");
        Assert.That(invoked, Is.EqualTo(1));
    }

    [Test]
    public void Project_UsesOneFlyoutResolutionAndFreezesItsPresentation()
    {
        var projections = 0;
        var detail = new[] { "original_tip" };
        _registry.AddAction(Group("g"));
        _registry.AddAction(new UiDockAction("member", 0, InGroup("g"), UiActionScope.AllViews, _ => true,
            _ =>
            {
                projections++;
                return new UiActionAppearance("button_edit", "tip", detailKeys: detail);
            }, _ => { }));
        Freeze();
        var context = Context();
        _docks.Press(TerminalRailSide.Left, context, "test:g", false);
        projections = 0;

        var rail = Rail(_docks, context, TerminalRailSide.Left);
        detail[0] = "changed_tip";
        _docks.CloseFlyout();

        Assert.That(projections, Is.EqualTo(1));
        Assert.That(rail.Entries.Single().Selected, Is.True);
        Assert.That(rail.Flyout!.Entries.Single().Appearance.DetailKeys, Is.EqualTo(new[] { "original_tip" }));
    }

    [Test]
    public void Back_PressUsesNativeRouteOnlyWhenTheScreenActionIsCurrent()
    {
        ScreenBackButton.Register(_registry, "details", "back_title");
        Freeze();
        var commands = new RecordingCommands();
        var context = new TerminalContext(Array.Empty<string>(), false, TerminalRegistry.StorageTerminalName, commands, Window,
            screenId: "details", screenDepth: 1);
        var id = ScreenBackButton.ActionIdFor("details");
        var nativeBacks = 0;

        _docks.Press(TerminalRailSide.Left, Context(), id, false, () => nativeBacks++);
        _docks.Press(TerminalRailSide.Right, context, id, false, () => nativeBacks++);
        Assert.That(nativeBacks, Is.Zero);
        _docks.Press(TerminalRailSide.Left, context, id, false, () => nativeBacks++);
        Assert.That(nativeBacks, Is.EqualTo(1));
        Assert.That(commands.Calls, Is.Empty);

        _docks.Press(TerminalRailSide.Left, context, id, false);
        Assert.That(commands.Calls, Is.EqualTo(new[] { "pop" }));
    }

    private void Freeze()
    {
        _registry.Freeze();
        _docks = new UiDockModel(_registry, new UniversalTerminalHandler(_registry, _store, _log.Add), _log.Add);
    }

    private IEnumerable<string> RightIds(TerminalContext context) =>
        Rail(_docks, context, TerminalRailSide.Right).Entries.Select(button => button.Id).ToArray();

    private IEnumerable<string> Ids(TerminalContext context) => Rail(_docks, context, TerminalRailSide.Left).Entries.Select(button => button.Id).ToArray();
}
