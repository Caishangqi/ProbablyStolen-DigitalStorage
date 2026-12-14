using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>Projects and dispatches dock actions, with one open flyout per window.</summary>
public sealed class UiDockModel
{
    /// <summary>The built-in view chooser action id.</summary>
    public const string ViewChooserId = "terminal_selection";

    private readonly TerminalRegistry _registry;
    private readonly UniversalTerminalHandler _handler;
    private readonly Action<string> _diagnostic;
    private readonly IReadOnlyList<DockDefinition> _docks;
    private readonly Dictionary<TerminalRailSide, UiDockAction[]> _rails;
    private readonly Dictionary<string, UiDockAction[]> _members;
    private readonly HashSet<(string Id, string Stage)> _reported = new();

    /// <summary>Creates the dock model for a window from its frozen registry.</summary>
    public UiDockModel(TerminalRegistry registry, UniversalTerminalHandler handler, Action<string> diagnostic)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _diagnostic = diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));
        if (!registry.IsFrozen) throw new InvalidOperationException("The terminal registry is not frozen.");
        _docks = registry.Docks;
        _rails = registry.Actions.Where(action => action.Target.Side.HasValue).GroupBy(action => action.Target.Side!.Value)
            .ToDictionary(group => group.Key, group => group.OrderBy(action => registry.ScopeDepth(action.Scope))
                .ThenBy(action => action.Order).ThenBy(action => action.Id, StringComparer.Ordinal).ToArray());
        _members = registry.Actions.Where(action => action.Target.GroupId.HasValue).GroupBy(action => action.Target.GroupId!.Value)
            .ToDictionary(group => group.Key.ToString(), group => group.OrderBy(action => action.Order)
                .ThenBy(action => action.Id, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
    }

    internal bool HasContentActions => _registry.HasContentActions;

    /// <summary>Gets the identity of the current flyout, if open.</summary>
    public UiFlyoutIdentity? OpenFlyout { get; private set; }

    internal bool HasOpenActionGroup => OpenFlyout is { } open && open.TriggerId != ViewChooserId;

    /// <summary>Projects both rails without changing the active flyout.</summary>
    public IReadOnlyList<UiDockSnapshot> Project(TerminalContext context, bool preserveFlyout = false)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        var open = preserveFlyout ? OpenFlyout : null;
        return Array.AsReadOnly(_docks.Select(dock => Project(dock, context, open)).ToArray());
    }

    /// <summary>Dispatches a rail action after checking it against the current context.</summary>
    public void Press(TerminalRailSide side, TerminalContext context, string id, bool backwards) =>
        Press(side, context, id, backwards, null);

    internal void Press(TerminalRailSide side, TerminalContext context, string id, bool backwards, Action? pressOverride)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (side == TerminalRailSide.Left && id == ViewChooserId && _registry.FindDock(side) != null)
        {
            if (AvailableViews(context).Count >= 2) ToggleFlyout(side, id);
            else CloseIfOpen(side, id);
            return;
        }

        var action = FindRailAction(side, id);
        if (action == null || Resolve(action, context)?.Enabled != true)
        {
            CloseIfOpen(side, id);
            return;
        }
        if (action.GroupLayout.HasValue)
        {
            if (Members(id).Any(member => Resolve(member, context) != null)) ToggleFlyout(side, id);
            else CloseIfOpen(side, id);
            return;
        }

        Invoke(id, "press", () =>
        {
            if (pressOverride != null) pressOverride();
            else action.OnPress!(context, backwards);
        });
    }

    /// <summary>Dispatches a selection from the given flyout opening if the trigger and entry still apply.</summary>
    public void Select(TerminalContext context, UiFlyoutIdentity flyout, string entryId)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (flyout == null) throw new ArgumentNullException(nameof(flyout));
        if (!ReferenceEquals(flyout, OpenFlyout)) return;
        if (flyout.TriggerId == ViewChooserId)
        {
            var views = AvailableViews(context);
            if (views.Count < 2 || entryId == context.CurrentTerminal || !views.Any(view => view.TerminalName == entryId))
                CloseFlyout();
            else if (!Invoke(flyout.TriggerId, "select", () => context.Commands.Switch(entryId)) && ReferenceEquals(flyout, OpenFlyout))
                CloseFlyout();
            return;
        }

        var group = FindRailAction(flyout.Side, flyout.TriggerId);
        if (group == null || Resolve(group, context)?.Enabled != true)
        {
            CloseFlyout();
            return;
        }
        var members = Members(flyout.TriggerId);
        var action = members.FirstOrDefault(member => member.Id == entryId);
        var entry = action == null ? null : Resolve(action, context);
        if (!ReferenceEquals(flyout, OpenFlyout)) return;
        if (entry?.Enabled == true) Invoke(entryId, "press", () => action!.OnPress!(context, false));
        else if (entry == null && !members.Any(member => member != action && Resolve(member, context) != null) && ReferenceEquals(flyout, OpenFlyout))
            CloseFlyout();
    }

    /// <summary>Closes the active flyout on either side.</summary>
    public void CloseFlyout() => OpenFlyout = null;

    private UiDockSnapshot Project(DockDefinition dock, TerminalContext context, UiFlyoutIdentity? open)
    {
        var entries = new List<UiDockEntry>();
        UiFlyoutSnapshot? flyout = null;
        if (_rails.TryGetValue(dock.Side, out var actions))
            foreach (var action in actions)
            {
                var entry = Resolve(action, context);
                if (entry == null) continue;
                if (action.GroupLayout is { } layout)
                {
                    var members = Members(action.Id);
                    if (entry.Enabled && Matches(open, dock.Side, action.Id))
                    {
                        var projected = members.Select(member => Resolve(member, context)).OfType<UiDockEntry>().ToList();
                        if (projected.Count == 0) continue;
                        flyout = new UiFlyoutSnapshot(open!, layout, projected);
                        entry = new UiDockEntry(entry.Id, entry.Appearance, selected: true);
                    }
                    else if (!members.Any(member => Resolve(member, context) != null)) continue;
                }
                entries.Add(entry);
            }

        if (dock.Side == TerminalRailSide.Left && AvailableViews(context) is { Count: >= 2 } views)
        {
            var current = _registry.Find(context.CurrentTerminal) ?? _registry.DefaultTerminal;
            var selected = Matches(open, dock.Side, ViewChooserId);
            entries.Add(new UiDockEntry(ViewChooserId,
                new UiActionAppearance(current.IconKey, "terminal_button_current_tip", current.TranslationKey), selected));
            if (selected)
            {
                var choices = views.Select(view => new UiDockEntry(view.TerminalName,
                    new UiActionAppearance(view.IconKey, view.TranslationKey), view.TerminalName == context.CurrentTerminal)).ToList();
                flyout = new UiFlyoutSnapshot(open!, UiActionGroupLayout.InwardHorizontalFirst, choices);
            }
        }
        return new UiDockSnapshot(dock.Side, _registry.DockTitleKey(dock, context), entries, flyout);
    }

    private IReadOnlyList<TerminalDefinition> AvailableViews(TerminalContext context) =>
        context.ScreenId == null ? _handler.InstalledTerminals(context) : Array.Empty<TerminalDefinition>();

    private UiDockAction? FindRailAction(TerminalRailSide side, string id) =>
        _rails.TryGetValue(side, out var actions) ? actions.FirstOrDefault(action => action.Id == id) : null;

    private UiDockAction[] Members(string groupId) =>
        _members.TryGetValue(groupId, out var actions) ? actions : Array.Empty<UiDockAction>();

    private static bool Matches(UiFlyoutIdentity? open, TerminalRailSide side, string id) =>
        open is { } flyout && flyout.Side == side && flyout.TriggerId == id;

    private void ToggleFlyout(TerminalRailSide side, string id) =>
        OpenFlyout = Matches(OpenFlyout, side, id) ? null : new UiFlyoutIdentity(side, id);

    private void CloseIfOpen(TerminalRailSide side, string id)
    {
        if (Matches(OpenFlyout, side, id)) CloseFlyout();
    }

    private UiDockEntry? Resolve(UiDockAction action, TerminalContext context)
    {
        if (!_registry.InScope(action.Scope, context)) return null;
        try
        {
            if (!action.IsVisible(context)) return null;
        }
        catch (Exception error)
        {
            Report(action.Id, "visible", error);
            return null;
        }
        try
        {
            return action.Project(context) is { } shown ? new UiDockEntry(action.Id, shown.Appearance, false, shown.Enabled) : null;
        }
        catch (Exception error)
        {
            Report(action.Id, "appearance", error);
            return null;
        }
    }

    private bool Invoke(string id, string stage, Action callback)
    {
        try
        {
            callback();
            return true;
        }
        catch (Exception error)
        {
            Report(id, stage, error);
            return false;
        }
    }

    private void Report(string id, string stage, Exception error)
    {
        // Emit once per window so callback failures during refresh do not flood the log.
        if (_reported.Add((id, stage))) _diagnostic($"terminal_button failed id={id} stage={stage} error={error.GetType().Name}");
    }
}
