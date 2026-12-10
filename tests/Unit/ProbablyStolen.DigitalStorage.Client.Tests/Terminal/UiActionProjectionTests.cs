using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class UiActionProjectionTests
{
    private const string Module = "tool_mod.scanner";
    private static readonly Identifier Group = Identifier.Parse("tools:inspect");
    private static readonly Identifier Member = Identifier.Parse("tool_mod:scan");
    private static readonly UiActionState Inspect = new(UiActionIcon.Edit, "Inspect the terminal");
    private static readonly UiActionScope StorageView = UiActionScope.View(TerminalRegistry.StorageTerminalName);

    [Test]
    public void RailAndGroup_UseOrderAndIdsWithinTheApplicableScope()
    {
        var registry = RegistryWithStorage();
        UiActionProjection.AddGroup(registry, Group, new UiActionGroupDefinition(TerminalRailSide.Right, StorageView,
            10, _ => Inspect), _ => true);
        Add(registry, "tools:a", UiActionPlacement.Rail(TerminalRailSide.Right), StorageView, 10);
        Add(registry, "tools:z", UiActionPlacement.Rail(TerminalRailSide.Right), StorageView, 10);
        Add(registry, "tools:left", UiActionPlacement.Rail(TerminalRailSide.Left), StorageView, 10);
        Add(registry, "tool_mod:late", UiActionPlacement.Group(Group), UiActionScope.AllViews, 20);
        Add(registry, "tools:early", UiActionPlacement.Group(Group), StorageView, -1);
        Add(registry, "tool_mod:early", UiActionPlacement.Group(Group), UiActionScope.AllViews, -1);
        var docks = Freeze(registry);

        Assert.That(Rail(docks, Context(), TerminalRailSide.Left).Entries.Select(button => button.Id), Is.EqualTo(new[] { "tools:left" }));
        Assert.That(Rail(docks, Context(), TerminalRailSide.Right).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { "tools:a", Group.ToString(), "tools:z" }));
        docks.Press(TerminalRailSide.Right, Context(), Group.ToString(), false);
        Assert.That(FlyoutEntries(docks, Context(), TerminalRailSide.Right).Select(button => button.Id),
            Is.EqualTo(new[] { "tool_mod:early", "tools:early", "tool_mod:late" }));
    }

    [TestCase(false, UiActionGroupLayout.Default, 124f)]
    [TestCase(true, UiActionGroupLayout.InwardHorizontalFirst, 236f)]
    public void GroupLayout_ResolvesApiPreferenceFromTheOpenGroup(bool overrideLayout, UiActionGroupLayout expected, float x)
    {
        var registry = RegistryWithStorage();
        var definition = overrideLayout
            ? new UiActionGroupDefinition(TerminalRailSide.Left, StorageView, 0, _ => Inspect,
                layout: UiActionGroupLayout.InwardHorizontalFirst)
            : new UiActionGroupDefinition(TerminalRailSide.Left, StorageView, 0, _ => Inspect);
        UiActionProjection.AddGroup(registry, Group, definition, _ => true);
        Add(registry, Member.ToString(), UiActionPlacement.Group(Group), StorageView, 0);
        Add(registry, "tools:details", UiActionPlacement.Group(Group), StorageView, 1);
        var docks = Freeze(registry);
        var context = Context();
        docks.Press(TerminalRailSide.Left, context, Group.ToString(), false);

        var rail = Rail(docks, context, TerminalRailSide.Left);
        var flyout = rail.Flyout!;
        Assert.That(flyout.Layout, Is.EqualTo(expected));
        var result = SelectionPanelLayout.PlaceGroup(flyout.Entries.Count, rail.Side, flyout.Layout,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft: 0, viewportRight: 360, viewportTop: 0, viewportBottom: 600, panelGap: 4)!.Value;
        Assert.That(result.Placement.X, Is.EqualTo(x));
    }

    [Test]
    public void GroupAndMember_RecheckOwnerModuleAndScreenOnStaleClick()
    {
        var running = new HashSet<string>(StringComparer.Ordinal) { Group.Namespace, Member.Namespace };
        var registry = RegistryWithStorage();
        var screen = UiActionScope.Screen("inspect.page");
        var pressed = new List<UiActionContext>();
        UiActionProjection.AddGroup(registry, Group, new UiActionGroupDefinition(TerminalRailSide.Right, screen, 0,
            _ => Inspect, requiredModuleId: Module), running.Contains);
        UiActionProjection.AddAction(registry, Member, new UiActionDefinition(UiActionPlacement.Group(Group),
            screen, 0, _ => Inspect, pressed.Add, requiredModuleId: Module), running.Contains);
        var docks = Freeze(registry);
        var context = new TerminalContext(new[] { Module }, false, "storage", new RecordingCommands(), Window,
            screenId: "inspect.page", screenDepth: 1);

        Assert.That(Rail(docks, Context(modules: new[] { Module }), TerminalRailSide.Right).Entries, Is.Empty);
        docks.Press(TerminalRailSide.Right, context, Group.ToString(), false);
        docks.Press(TerminalRailSide.Right, context, Member.ToString(), false);
        Assert.That(pressed, Is.Empty, "A direct rail press does not execute a group member.");
        running.Remove(Member.Namespace);
        SelectOpen(docks, context, Member.ToString());
        Assert.That(FlyoutEntries(docks, context, TerminalRailSide.Right), Is.Empty);
        Assert.That(docks.OpenFlyout, Is.Null);
        Assert.That(pressed, Is.Empty);

        running.Add(Member.Namespace);
        docks.Press(TerminalRailSide.Right, context, Group.ToString(), false);
        SelectOpen(docks, ScreenContext("inspect.page"), Member.ToString());
        Assert.That(pressed, Is.Empty);
        Assert.That(docks.OpenFlyout, Is.Null);

        docks.Press(TerminalRailSide.Right, context, Group.ToString(), false);
        running.Remove(Group.Namespace);
        SelectOpen(docks, context, Member.ToString());
        Assert.That(pressed, Is.Empty);
        Assert.That(docks.OpenFlyout, Is.Null);

        running.Add(Group.Namespace);
        docks.Press(TerminalRailSide.Right, context, Group.ToString(), false);
        SelectOpen(docks, context, Member.ToString());
        Assert.That(pressed.Single().ViewId, Is.EqualTo("storage"));
        Assert.That(pressed.Single().ScreenId, Is.EqualTo("inspect.page"));
        Assert.That(pressed.Single().ScreenDepth, Is.EqualTo(1));
        Assert.That(pressed.Single().InstalledModuleIds, Is.EqualTo(new[] { Module }));
    }

    [Test]
    public void ExternalVisibility_RemovesAndRestoresTheTriggerWithoutReopeningTheGroup()
    {
        var registry = RegistryWithStorage();
        var visible = true;
        UiActionProjection.AddGroup(registry, Group, new UiActionGroupDefinition(TerminalRailSide.Right,
            StorageView, 0, _ => Inspect), _ => true);
        UiActionProjection.AddAction(registry, Member, new UiActionDefinition(UiActionPlacement.Group(Group),
            StorageView, 0, _ => visible ? Inspect : UiActionState.Hidden, _ => { }), _ => true);
        var docks = Freeze(registry);
        var context = Context();
        docks.Press(TerminalRailSide.Right, context, Group.ToString(), false);
        var shown = Rail(docks, context, TerminalRailSide.Right).Entries;
        Assert.That(docks.HasContentActions, Is.True);
        Assert.That(UiDockEntry.SamePresentation(shown, Rail(docks, context, TerminalRailSide.Right).Entries), Is.True);
        Assert.That(FlyoutEntries(docks, context, TerminalRailSide.Right).Single().Id, Is.EqualTo(Member.ToString()));

        visible = false;
        var hidden = Rail(docks, context, TerminalRailSide.Right).Entries;
        Assert.That(hidden, Is.Empty);
        Assert.That(UiDockEntry.SamePresentation(shown, hidden), Is.False);
        Assert.That(Rail(docks, context, TerminalRailSide.Right).Flyout, Is.Null);
        SelectOpen(docks, context, Member.ToString());
        Assert.That(docks.OpenFlyout, Is.Null);

        visible = true;
        var restored = Rail(docks, context, TerminalRailSide.Right).Entries.Single();
        Assert.That(restored.Id, Is.EqualTo(Group.ToString()));
        Assert.That(restored.Selected, Is.False);
        Assert.That(FlyoutEntries(docks, context, TerminalRailSide.Right), Is.Empty);
    }

    [Test]
    public void ExternalAction_UpdatesLiteralTooltipAndRejectsRemovedModule()
    {
        var registry = RegistryWithStorage();
        var clicks = 0;
        UiActionProjection.AddAction(registry, Member, new UiActionDefinition(UiActionPlacement.Rail(TerminalRailSide.Left),
            StorageView, 0, _ => new UiActionState(clicks == 0 ? UiActionIcon.ToggleOff : UiActionIcon.ToggleOn,
                $"Scans: {clicks}"), _ => clicks++, requiredModuleId: Module), _ => true);
        var docks = Freeze(registry);
        var context = Context(modules: new[] { Module });
        var before = Rail(docks, context, TerminalRailSide.Left).Entries;
        Assert.That(before.Single().Appearance.TooltipKey, Is.EqualTo("Scans: 0"));

        docks.Press(TerminalRailSide.Left, Context(), Member.ToString(), false);
        Assert.That(clicks, Is.Zero);
        docks.Press(TerminalRailSide.Left, context, Member.ToString(), false);

        var after = Rail(docks, context, TerminalRailSide.Left).Entries;
        Assert.That(UiDockEntry.SamePresentation(before, after), Is.False);
        var appearance = after.Single().Appearance;
        Assert.That((appearance.IconKey, appearance.TooltipKey, appearance.LiteralTooltip),
            Is.EqualTo(("button_keep_open_on", "Scans: 1", true)));
    }

    [Test]
    public void SettingInGroup_CyclesAndUsesSharedOpenFlyout()
    {
        var registry = RegistryWithStorage();
        UiActionProjection.AddGroup(registry, Group, new UiActionGroupDefinition(TerminalRailSide.Left, StorageView,
            0, _ => Inspect), _ => true);
        var settings = ShadeSetting();
        registry.AddSetting(settings, 0, UiActionPlacement.Group(Group), UiActionScope.AllViews);
        var rightGroup = Identifier.Parse("tools:right");
        UiActionProjection.AddGroup(registry, rightGroup, new UiActionGroupDefinition(TerminalRailSide.Right, StorageView,
            0, _ => Inspect), _ => true);
        registry.AddAction(Action("right.member", target: UiActionPlacement.Group(rightGroup)));
        var docks = Freeze(registry);

        docks.Press(TerminalRailSide.Left, Context(), Group.ToString(), false);
        SelectOpen(docks, Context(), settings.Name);
        Assert.That(FlyoutEntries(docks, Context(), TerminalRailSide.Left).Single().Appearance.IconKey, Is.EqualTo("shade_medium"));
        docks.Press(TerminalRailSide.Right, Context(), rightGroup.ToString(), false);
        Assert.That(docks.OpenFlyout?.TriggerId, Is.EqualTo(rightGroup.ToString()));
        Assert.That(Rail(docks, Context(), TerminalRailSide.Left).Flyout, Is.Null);
    }

    [Test]
    public void Selection_OpensOnlyNamedGroupAndDoesNotRunAnotherGroupsMember()
    {
        var registry = RegistryWithStorage();
        var secondGroup = Identifier.Parse("tools:search");
        var definition = new UiActionGroupDefinition(TerminalRailSide.Left, StorageView, 0, _ => Inspect);
        UiActionProjection.AddGroup(registry, secondGroup, definition, _ => true);
        UiActionProjection.AddGroup(registry, Group, definition, _ => true);
        var presses = 0;
        UiActionProjection.AddAction(registry, Member, new UiActionDefinition(UiActionPlacement.Group(Group),
            StorageView, 0, _ => Inspect, _ => presses++), _ => true);
        Add(registry, "tools:query", UiActionPlacement.Group(secondGroup), StorageView, 0);
        var docks = Freeze(registry);

        Assert.That(Rail(docks, Context(), TerminalRailSide.Left).Entries.Select(button => button.Id), Is.EqualTo(new[] { Group.ToString(), secondGroup.ToString() }));
        docks.Press(TerminalRailSide.Left, Context(), Group.ToString(), false);
        var firstOpening = docks.OpenFlyout!;
        docks.Press(TerminalRailSide.Left, Context(), secondGroup.ToString(), false);
        docks.Select(Context(), firstOpening, Member.ToString());

        Assert.That(presses, Is.Zero);
        Assert.That(docks.OpenFlyout?.TriggerId, Is.EqualTo(secondGroup.ToString()));
        Assert.That(FlyoutEntries(docks, Context(), TerminalRailSide.Left).Single().Id, Is.EqualTo("tools:query"));
    }

    [Test]
    public void RailAction_UsesOneStatePerProjectionAndRevalidatesEnabledOnPress()
    {
        var registry = RegistryWithStorage();
        var enabled = true;
        var projections = 0;
        var presses = 0;
        UiActionProjection.AddAction(registry, Member, new UiActionDefinition(UiActionPlacement.Rail(TerminalRailSide.Left),
            StorageView, 0, _ =>
            {
                projections++;
                return new UiActionState(Inspect.Icon, Inspect.Tooltip, enabled: enabled);
            }, _ => presses++), _ => true);
        var docks = Freeze(registry);
        var context = Context();
        var before = Rail(docks, context, TerminalRailSide.Left).Entries;
        Assert.That(projections, Is.EqualTo(1));
        Assert.That(before.Single().Enabled, Is.True);

        enabled = false;
        docks.Press(TerminalRailSide.Left, context, Member.ToString(), false);
        Assert.That(projections, Is.EqualTo(2));
        Assert.That(presses, Is.Zero);

        var disabled = Rail(docks, context, TerminalRailSide.Left).Entries;
        Assert.That(disabled.Single().Enabled, Is.False);
        Assert.That(disabled.Single().Appearance.TooltipKey, Is.EqualTo(Inspect.Tooltip));
        Assert.That(UiDockEntry.SamePresentation(before, disabled), Is.False);
    }

    [Test]
    public void GroupMember_RejectsDisabledGroupAndRevalidatesMemberOnce()
    {
        var registry = RegistryWithStorage();
        var groupEnabled = true;
        var memberEnabled = true;
        var projectedMembers = 0;
        var presses = 0;
        UiActionProjection.AddGroup(registry, Group, new UiActionGroupDefinition(TerminalRailSide.Right,
            StorageView, 0, _ => new UiActionState(Inspect.Icon, Inspect.Tooltip, enabled: groupEnabled)), _ => true);
        UiActionProjection.AddAction(registry, Member, new UiActionDefinition(UiActionPlacement.Group(Group),
            StorageView, 0, _ =>
            {
                projectedMembers++;
                return new UiActionState(Inspect.Icon, Inspect.Tooltip, enabled: memberEnabled);
            }, _ => presses++), _ => true);
        var docks = Freeze(registry);
        var context = Context();
        docks.Press(TerminalRailSide.Right, context, Group.ToString(), false);

        memberEnabled = false;
        projectedMembers = 0;
        SelectOpen(docks, context, Member.ToString());
        Assert.That(projectedMembers, Is.EqualTo(1));
        Assert.That(presses, Is.Zero);
        Assert.That(FlyoutEntries(docks, context, TerminalRailSide.Right).Single().Enabled, Is.False);

        memberEnabled = true;
        groupEnabled = false;
        projectedMembers = 0;
        SelectOpen(docks, context, Member.ToString());
        Assert.That(projectedMembers, Is.Zero);
        Assert.That(presses, Is.Zero);
        Assert.That(docks.OpenFlyout, Is.Null);
        Assert.That(Rail(docks, context, TerminalRailSide.Right).Entries.Single().Enabled, Is.False);
    }

    [Test]
    public void ProjectionAndPress_ReportCallbackFailuresAndKeepOtherActionsAvailable()
    {
        var registry = RegistryWithStorage();
        var placement = UiActionPlacement.Rail(TerminalRailSide.Left);
        var log = new List<string>();
        var good = Identifier.Parse("tool_mod:works");
        var badProjection = Identifier.Parse("tool_mod:bad_projection");
        var goodPresses = 0;
        UiActionProjection.AddAction(registry, badProjection, new UiActionDefinition(placement,
            StorageView, 0, _ => throw new ArgumentException(), _ => { }), _ => true);
        UiActionProjection.AddAction(registry, Member, new UiActionDefinition(placement,
            StorageView, 1, _ => Inspect, _ => throw new InvalidOperationException()), _ => true);
        UiActionProjection.AddAction(registry, good, new UiActionDefinition(placement,
            StorageView, 2, _ => Inspect, _ => goodPresses++), _ => true);
        var docks = Freeze(registry, log.Add);
        var context = Context();

        Assert.That(Rail(docks, context, TerminalRailSide.Left).Entries.Select(button => button.Id), Is.EqualTo(new[] { Member.ToString(), good.ToString() }));
        docks.Press(TerminalRailSide.Left, context, badProjection.ToString(), false);
        docks.Press(TerminalRailSide.Left, context, Member.ToString(), false);
        docks.Press(TerminalRailSide.Left, context, good.ToString(), false);

        Assert.That(goodPresses, Is.EqualTo(1));
        Assert.That(log, Has.Count.EqualTo(2));
        Assert.That(log[0], Does.Contain("bad_projection").And.Contain(nameof(ArgumentException)));
        Assert.That(log[1], Does.Contain("stage=press").And.Contain(nameof(InvalidOperationException)));
    }

    private static void Add(TerminalRegistry registry, string id, UiActionPlacement placement, UiActionScope scope, int order) =>
        UiActionProjection.AddAction(registry, Identifier.Parse(id), new UiActionDefinition(placement, scope, order,
            _ => Inspect, _ => { }), _ => true);

    private static TerminalRegistry RegistryWithStorage()
    {
        var registry = Registry();
        registry.AddTerminal(Storage());
        return registry;
    }

    private static UiDockModel Freeze(TerminalRegistry registry, Action<string>? diagnostic = null)
    {
        registry.Freeze();
        return new UiDockModel(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _ => { }), diagnostic ?? (_ => { }));
    }
}
