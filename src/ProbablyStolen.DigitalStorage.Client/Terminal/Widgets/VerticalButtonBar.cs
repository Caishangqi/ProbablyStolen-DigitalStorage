using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>Resolves one dock's buttons and dispatches presses against the current terminal context.</summary>
public sealed class VerticalButtonBar
{
    private readonly TerminalRegistry _registry;
    private readonly UniversalTerminalHandler _handler;
    private readonly TerminalDocks _docks;
    private readonly Action<string> _diagnostic;
    private readonly RegisteredButton[] _rail;
    private readonly RegisteredButton[] _picker;
    private readonly Dictionary<Identifier, RegisteredButton[]> _members;
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    internal VerticalButtonBar(TerminalRegistry registry, UniversalTerminalHandler handler, DockDefinition dock,
        TerminalDocks docks, Action<string> diagnostic)
    {
        _registry = registry;
        _handler = handler;
        Dock = dock;
        _docks = docks;
        _diagnostic = diagnostic;
        ActionSelection = new ActionSelectionButton(this);
        TerminalSelection = dock.Side == DockSide.Left ? new TerminalSelectionButton(this, registry, handler) : null;

        var groups = registry.Groups.Where(group => group.Side == Side).ToArray();
        var groupIds = groups.Select(group => group.Id).ToHashSet();
        var buttons = registry.Buttons;
        _members = buttons.Where(entry => entry.Target.GroupId is { } id && groupIds.Contains(id))
            .GroupBy(entry => entry.Target.GroupId!.Value).ToDictionary(group => group.Key,
                group => group.OrderBy(entry => entry.Order).ThenBy(entry => entry.Button.Id, StringComparer.Ordinal).ToArray());
        var groupButtons = groups.Select(group => new RegisteredButton(new ActionGroupButton(this, group), group.Order,
            TerminalActionPlacement.Rail((TerminalRailSide)Side), group.Scope, group.IsVisible, isPicker: false));
        var sideButtons = buttons.Where(entry => entry.Side == Side).ToArray();
        _rail = Ordered(sideButtons.Where(entry => !entry.IsPicker).Concat(groupButtons));
        _picker = Ordered(sideButtons.Where(entry => entry.IsPicker));
    }

    /// <summary>Gets the dock this bar draws.</summary>
    public DockDefinition Dock { get; }

    /// <summary>Gets the title key the dock shows in a context.</summary>
    public string TitleKey(TerminalContext context) => _registry.DockTitleKey(Dock, context);

    /// <summary>Gets the side of the dock.</summary>
    public DockSide Side => Dock.Side;

    internal bool HasContentActions => _registry.HasContentActions;

    /// <summary>Gets the legacy function selection button of this dock.</summary>
    public ActionSelectionButton ActionSelection { get; }

    /// <summary>Gets the current terminal button on the left dock.</summary>
    public TerminalSelectionButton? TerminalSelection { get; }

    /// <summary>Gets this bar's selection button whose panel is open, or null.</summary>
    public SelectionButton? OpenSelection =>
        _docks.OpenSelection is { } open && ReferenceEquals(open.Bar, this) ? open : null;

    /// <summary>Gets the rail entries, followed by the legacy picker and current terminal button when available.</summary>
    public IReadOnlyList<ButtonState> GetButtons(TerminalContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        var buttons = Resolve(_rail, context);
        if (GetPickerButtons(context).Count > 0 && Appearance(ActionSelection, context) is { } picker) buttons.Add(picker);
        if (TerminalSelection != null && CanSelectTerminal(context) && Appearance(TerminalSelection, context) is { } terminal)
            buttons.Add(terminal);
        if (OpenSelection is { } open && !buttons.Any(state => state.Id == open.Id)) CloseSelection();
        return buttons;
    }

    /// <summary>Gets this dock's eligible legacy picker buttons, shared before scoped.</summary>
    public IReadOnlyList<ButtonState> GetPickerButtons(TerminalContext context) => Resolve(_picker, context);

    /// <summary>Gets the entries of the open selection panel, or none.</summary>
    public IReadOnlyList<ButtonState> GetOpenEntries(TerminalContext context)
    {
        var open = OpenSelection;
        if (open == null || !GroupStillAvailable(open, context, checkMembers: false)) return Array.Empty<ButtonState>();
        try
        {
            var entries = open.GetEntries(context);
            if (open is ActionGroupButton && entries.Count == 0) CloseSelection();
            return entries;
        }
        catch (Exception error)
        {
            Report(open.Id, "entries", error);
            return Array.Empty<ButtonState>();
        }
    }

    /// <summary>Presses a visible button or selection trigger by id. A failing handler is logged.</summary>
    public void Press(TerminalContext context, string id, bool backwards)
    {
        if (id == ActionSelection.Id && GetPickerButtons(context).Count > 0)
            Invoke(ActionSelection, context, backwards);
        else if (TerminalSelection != null && id == TerminalSelection.Id && CanSelectTerminal(context))
            Invoke(TerminalSelection, context, backwards);
        else
            PressEntry(Find(_rail, id) ?? Find(_picker, id), context, backwards);
    }

    /// <summary>Selects an entry in the open panel. A failing handler is logged.</summary>
    public void Select(TerminalContext context, string entryId)
    {
        var open = OpenSelection;
        if (open == null || !GroupStillAvailable(open, context, checkMembers: true)) return;
        try
        {
            open.Select(context, entryId);
        }
        catch (Exception error)
        {
            CloseSelection();
            Report(open.Id, "select", error);
        }
    }

    /// <summary>Opens the button's panel, closing any other on either side, or closes it when it is open.</summary>
    public void Toggle(SelectionButton button) => _docks.Toggle(button);

    /// <summary>Closes the open panel on either side.</summary>
    public void CloseSelection() => _docks.CloseSelection();

    internal IReadOnlyList<ButtonState> GetGroupButtons(Identifier id, TerminalContext context) =>
        _members.TryGetValue(id, out var entries) ? Resolve(entries, context) : Array.Empty<ButtonState>();

    internal void PressGroupMember(Identifier id, TerminalContext context, string entryId)
    {
        if (_members.TryGetValue(id, out var entries)) PressEntry(Find(entries, entryId), context, false);
    }

    internal void PressPicker(TerminalContext context, string id) => PressEntry(Find(_picker, id), context, false);

    private bool CanSelectTerminal(TerminalContext context) =>
        context.ScreenId == null && _handler.InstalledTerminals(context).Count >= 2;

    private bool GroupStillAvailable(SelectionButton selection, TerminalContext context, bool checkMembers)
    {
        if (selection is not ActionGroupButton || Resolve(Find(_rail, selection.Id), context, checkMembers) != null) return true;
        CloseSelection();
        return false;
    }

    private static RegisteredButton[] Ordered(IEnumerable<RegisteredButton> entries) => entries
        .OrderByDescending(entry => entry.Scope.IsShared).ThenBy(entry => entry.Order)
        .ThenBy(entry => entry.Button.Id, StringComparer.Ordinal).ToArray();

    private static RegisteredButton? Find(IEnumerable<RegisteredButton> entries, string id) =>
        entries.FirstOrDefault(entry => entry.Button.Id == id);

    private List<ButtonState> Resolve(IEnumerable<RegisteredButton> entries, TerminalContext context)
    {
        var result = new List<ButtonState>();
        foreach (var entry in entries)
            if (Resolve(entry, context) is { } state) result.Add(state);
        return result;
    }

    private ButtonState? Resolve(RegisteredButton? entry, TerminalContext context, bool checkMembers = true)
    {
        if (entry == null || !entry.Scope.Includes(context)) return null;
        try
        {
            if (!entry.IsVisible(context)) return null;
        }
        catch (Exception error)
        {
            Report(entry.Button.Id, "visible", error);
            return null;
        }
        if (checkMembers && entry.Button is ActionGroupButton group && group.GetEntries(context).Count == 0) return null;
        return Appearance(entry.Button, context);
    }

    private ButtonState? Appearance(TerminalButton button, TerminalContext context)
    {
        try
        {
            var appearance = button.GetAppearance(context) ?? throw new InvalidOperationException("Missing button appearance.");
            return new ButtonState(button.Id, appearance, button is SelectionButton selection && selection.MenuOpen);
        }
        catch (Exception error)
        {
            Report(button.Id, "appearance", error);
            return null;
        }
    }

    private void PressEntry(RegisteredButton? entry, TerminalContext context, bool backwards)
    {
        if (entry == null) return;
        if (Resolve(entry, context) != null) Invoke(entry.Button, context, backwards);
        else if (ReferenceEquals(OpenSelection, entry.Button)) CloseSelection();
    }

    private void Invoke(TerminalButton button, TerminalContext context, bool backwards)
    {
        try
        {
            button.OnPress(context, backwards);
        }
        catch (Exception error)
        {
            Report(button.Id, "press", error);
        }
    }

    private void Report(string id, string stage, Exception error)
    {
        // Once per button and stage while this window lives, so a broken callback does not flood the log.
        if (_reported.Add(id + "/" + stage))
            _diagnostic($"terminal_button failed id={id} stage={stage} error={error.GetType().Name}");
    }
}
