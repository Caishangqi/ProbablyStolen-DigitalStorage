using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>
/// Holds every terminal view and function button. Registration happens once at mod start, then <see cref="Freeze"/>
/// closes it. Internal to this mod; not part of the public API.
/// </summary>
public sealed class TerminalRegistry
{
    /// <summary>The name of the built-in storage view, the fallback whenever another view cannot show.</summary>
    public const string StorageTerminalName = "storage";

    private readonly IConfigManager _config;
    private readonly Action<string> _diagnostic;
    private readonly Registry<TerminalDefinition> _terminals = new(Identifier.Parse("digital_storage:terminals"));
    private readonly Registry<RegisteredButton> _buttonRegistry = new(Identifier.Parse("digital_storage:terminal_buttons"));
    private readonly Dictionary<Identifier, RegisteredActionGroup> _groups = new();
    private IReadOnlyList<RegisteredButton>? _buttons;
    private readonly List<IStorageEntryProjector> _projectors = new();
    private readonly List<ISlotDecorator> _decorators = new();
    private readonly List<IEntryTooltipContributor> _contributors = new();
    private readonly List<TooltipPanelDefinition> _panels = new() { TooltipPanelDefinition.Hint };
    private readonly HashSet<string> _extensionIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<bool>> _finalBackGuards = new(StringComparer.Ordinal);
    private readonly Dictionary<DockSide, DockDefinition> _docks = new();
    private readonly List<(DockSide Side, ActionScope Scope, string TitleKey)> _dockTitles = new();
    private bool _frozen;

    /// <summary>Creates an empty registry.</summary>
    /// <param name="config">Stores the values of registered settings.</param>
    /// <param name="diagnostic">Receives refused registrations.</param>
    /// <param name="defaultTerminalName">The fallback view name.</param>
    public TerminalRegistry(IConfigManager config, Action<string> diagnostic, string defaultTerminalName = StorageTerminalName)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _diagnostic = diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));
        if (string.IsNullOrWhiteSpace(defaultTerminalName)) throw new ArgumentException("A default terminal name is required.", nameof(defaultTerminalName));
        DefaultTerminalName = defaultTerminalName;
    }

    /// <summary>Gets the terminal used when the selected view is unavailable.</summary>
    public string DefaultTerminalName { get; }

    /// <summary>Gets the default view; available after <see cref="Freeze"/>.</summary>
    public TerminalDefinition DefaultTerminal =>
        Find(DefaultTerminalName) ?? throw new InvalidOperationException("The default terminal is not registered.");

    /// <summary>Gets the views by order, ties by name.</summary>
    public IReadOnlyList<TerminalDefinition> Terminals { get; private set; } = Array.Empty<TerminalDefinition>();

    /// <summary>Gets the buttons in registration order.</summary>
    public IReadOnlyList<RegisteredButton> Buttons => _buttons ?? _buttonRegistry.RegistrationEntries.Select(entry => entry.Value).ToArray();

    internal IEnumerable<RegisteredActionGroup> Groups => _groups.Values;

    internal bool IsFrozen => _frozen;

    /// <summary>Gets the storage view; available after <see cref="Freeze"/>.</summary>
    public TerminalDefinition StorageTerminal =>
        Find(StorageTerminalName) ?? throw new InvalidOperationException("The storage terminal is not registered.");

    /// <summary>Adds a view; a repeated name is refused and logged.</summary>
    public bool AddTerminal(TerminalDefinition definition)
    {
        if (definition == null) throw new ArgumentNullException(nameof(definition));
        EnsureOpen();
        if (Find(definition.TerminalName) != null)
        {
            _diagnostic($"terminal_registry refused=terminal name={definition.TerminalName} reason=duplicate");
            return false;
        }

        _terminals.Register(RegistryKey.For(definition.TerminalName), definition);
        Terminals = _terminals.Entries.Select(entry => entry.Value).OrderBy(terminal => terminal.Order)
            .ThenBy(terminal => terminal.TerminalName, StringComparer.Ordinal).ToArray();
        return true;
    }

    /// <summary>Gets the registered docks, left first.</summary>
    public IReadOnlyList<DockDefinition> Docks => _docks.Values.OrderBy(dock => dock.Side).ToArray();

    /// <summary>Gets the dock of a side, or null when that side has none.</summary>
    public DockDefinition? FindDock(DockSide side) => _docks.TryGetValue(side, out var dock) ? dock : null;

    /// <summary>Adds the dock of one side with its title; a second dock on the same side is refused and logged.</summary>
    public bool AddDock(DockSide side, string titleKey)
    {
        var dock = new DockDefinition(side, titleKey);
        EnsureOpen();
        if (_docks.ContainsKey(side))
        {
            _diagnostic($"terminal_registry refused=dock side={side} reason=duplicate");
            return false;
        }

        _docks.Add(side, dock);
        return true;
    }

    /// <summary>
    /// Gives a dock another title while <paramref name="scope"/> applies, for example on a sub-screen whose buttons on that
    /// side are actions rather than functions. A second title for the same side and scope is refused and logged.
    /// </summary>
    public bool AddDockTitle(DockSide side, ActionScope scope, string titleKey)
    {
        if (side != DockSide.Left && side != DockSide.Right) throw new ArgumentOutOfRangeException(nameof(side));
        if (scope == null) throw new ArgumentNullException(nameof(scope));
        if (string.IsNullOrWhiteSpace(titleKey)) throw new ArgumentException("A title key is required.", nameof(titleKey));
        EnsureOpen();
        if (_dockTitles.Any(entry => entry.Side == side && entry.Scope.Equals(scope)))
        {
            _diagnostic($"terminal_registry refused=dock_title side={side} scope={scope} reason=duplicate");
            return false;
        }

        _dockTitles.Add((side, scope, titleKey));
        return true;
    }

    /// <summary>Gets the title key a dock shows in a context: a scoped title that applies, else the dock's own.</summary>
    public string DockTitleKey(DockDefinition dock, TerminalContext context)
    {
        if (dock == null) throw new ArgumentNullException(nameof(dock));
        if (context == null) throw new ArgumentNullException(nameof(context));
        foreach (var entry in _dockTitles)
            if (entry.Side == dock.Side && entry.Scope.Includes(context)) return entry.TitleKey;
        return dock.TitleKey;
    }

    /// <summary>Adds an action button; a repeated id is refused and logged.</summary>
    public bool AddAction(TerminalAction action)
    {
        if (action == null) throw new ArgumentNullException(nameof(action));
        return AddButton(new ActionButton(action), action.Order, action.Target, action.Scope, action.IsVisible, action.IsPicker);
    }

    internal bool HasContentActions { get; private set; }

    internal void AddContentAction(TerminalAction action)
    {
        if (AddAction(action)) HasContentActions = true;
    }

    internal bool AddActionGroup(RegisteredActionGroup group)
    {
        EnsureOpen();
        if (_buttonRegistry.TryGetValue(RegistryKey.For(group.Id.ToString()), out _) || !_groups.TryAdd(group.Id, group))
        {
            _diagnostic($"terminal_registry refused=group id={group.Id} reason=duplicate");
            return false;
        }

        return true;
    }

    /// <summary>Adds a setting toggle to a rail or group. Its id is the setting name.</summary>
    public bool AddSetting<T>(Setting<T> setting, int order, TerminalActionPlacement target, ActionScope scope)
        where T : struct, Enum => AddSetting(setting, order, target, scope, false);

    /// <summary>Adds a setting toggle. Its id is the setting name.</summary>
    public bool AddSetting<T>(Setting<T> setting, int order, DockSide side, ActionPlacement placement, ActionScope scope)
        where T : struct, Enum => AddSetting(setting, order, TerminalActionPlacement.Rail((TerminalRailSide)side), scope,
            placement == ActionPlacement.Picker);

    private bool AddSetting<T>(Setting<T> setting, int order, TerminalActionPlacement target, ActionScope scope, bool isPicker)
        where T : struct, Enum
    {
        if (setting == null) throw new ArgumentNullException(nameof(setting));
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (scope == null) throw new ArgumentNullException(nameof(scope));
        return AddButton(new SettingToggleButton<T>(setting, _config), order, target, scope, _ => true, isPicker);
    }

    /// <summary>Adds a final window-close guard; a repeated id is refused and logged.</summary>
    public bool AddFinalBackGuard(string id, Func<bool> allowsClose)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A guard id is required.", nameof(id));
        if (allowsClose == null) throw new ArgumentNullException(nameof(allowsClose));
        EnsureOpen();
        if (!_finalBackGuards.TryAdd(id, allowsClose))
        {
            _diagnostic($"terminal_registry refused=back_guard id={id} reason=duplicate");
            return false;
        }
        return true;
    }

    /// <summary>Checks registered final-close guards. A failed read is logged and does not block closing.</summary>
    public bool AllowsFinalBackClose()
    {
        if (!_frozen) throw new InvalidOperationException("The terminal registry is not frozen.");
        foreach (var guard in _finalBackGuards.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            try
            {
                if (!guard.Value()) return false;
            }
            catch (Exception error)
            {
                _diagnostic($"terminal_registry back_guard_failed id={guard.Key} error={error.GetType().Name}");
            }
        }
        return true;
    }

    /// <summary>Adds a storage view projector; a repeated id is refused and logged.</summary>
    public bool AddStorageProjector(IStorageEntryProjector projector) =>
        AddExtension(projector ?? throw new ArgumentNullException(nameof(projector)), projector.Id, _projectors);

    /// <summary>Adds a storage slot decorator; a repeated id is refused and logged.</summary>
    public bool AddSlotDecorator(ISlotDecorator decorator) =>
        AddExtension(decorator ?? throw new ArgumentNullException(nameof(decorator)), decorator.Id, _decorators);

    /// <summary>Adds a storage tooltip contributor; a repeated id is refused and logged.</summary>
    public bool AddTooltipContributor(IEntryTooltipContributor contributor) =>
        AddExtension(contributor ?? throw new ArgumentNullException(nameof(contributor)), contributor.Id, _contributors);

    /// <summary>
    /// Adds a tooltip panel next to the native tooltip; a repeated id is refused and logged. The storage view's own
    /// panel is always registered.
    /// </summary>
    public bool AddTooltipPanel(TooltipPanelDefinition panel)
    {
        if (panel == null) throw new ArgumentNullException(nameof(panel));
        EnsureOpen();
        if (_panels.Any(existing => existing.Id == panel.Id))
        {
            _diagnostic($"terminal_registry refused=tooltip_panel id={panel.Id} reason=duplicate");
            return false;
        }

        _panels.Add(panel);
        return true;
    }

    /// <summary>Gets the registered tooltip panels, the storage view's own first.</summary>
    public IReadOnlyList<TooltipPanelDefinition> TooltipPanels => _panels;

    /// <summary>Gets the registered projectors.</summary>
    public IReadOnlyList<IStorageEntryProjector> StorageProjectors => _projectors;

    /// <summary>Creates the storage pipeline of one window over the registered extensions.</summary>
    public StoragePresentationPipeline CreateStoragePipeline(Action<string> diagnostic) =>
        new(_projectors, _decorators, _contributors, _panels,
            diagnostic ?? throw new ArgumentNullException(nameof(diagnostic)));

    /// <summary>Closes registration. The default view and the dock of every button's side must be registered by then.</summary>
    public void Freeze()
    {
        EnsureOpen();
        if (Find(DefaultTerminalName) == null)
            throw new InvalidOperationException("The default terminal must be registered before freezing.");
        var buttons = Buttons;
        foreach (var entry in buttons)
        {
            if (entry.Side is { } side && !_docks.ContainsKey(side))
                throw new InvalidOperationException($"The button {entry.Button.Id} needs a dock on the {side} side.");
            if (entry.Target.GroupId is { } group && !_groups.ContainsKey(group))
                throw new InvalidOperationException($"The button {entry.Button.Id} refers to unknown group {group}.");
        }
        if (_groups.Values.Any(group => !_docks.ContainsKey(group.Side)))
            throw new InvalidOperationException("A group needs a dock on its side.");
        if (_dockTitles.Any(entry => !_docks.ContainsKey(entry.Side)))
            throw new InvalidOperationException("A dock title needs a dock on its side.");
        _terminals.Freeze();
        _buttonRegistry.Freeze();
        _buttons = Array.AsReadOnly(buttons.ToArray());
        _frozen = true;
    }

    /// <summary>Gets a view by name, or null.</summary>
    public TerminalDefinition? Find(string terminalName) =>
        terminalName == null ? null : _terminals.GetValueOrDefault(RegistryKey.For(terminalName));

    private bool AddButton(TerminalButton button, int order, TerminalActionPlacement target, ActionScope scope,
        Func<TerminalContext, bool> isVisible, bool isPicker)
    {
        EnsureOpen();
        var key = RegistryKey.For(button.Id);
        if (_buttonRegistry.TryGetValue(key, out _) || Identifier.TryParse(button.Id, out var id) && _groups.ContainsKey(id))
        {
            _diagnostic($"terminal_registry refused=button id={button.Id} reason=duplicate");
            return false;
        }

        var entry = new RegisteredButton(button, order, target, scope, isVisible, isPicker);
        _buttonRegistry.Register(key, entry);
        return true;
    }

    private bool AddExtension<T>(T extension, string id, List<T> target)
    {
        EnsureOpen();
        if (string.IsNullOrEmpty(id)) throw new ArgumentException("An extension id is required.", nameof(extension));
        if (!_extensionIds.Add(id))
        {
            _diagnostic($"terminal_registry refused=extension id={id} reason=duplicate");
            return false;
        }

        target.Add(extension);
        return true;
    }

    private void EnsureOpen()
    {
        if (_frozen) throw new InvalidOperationException("The terminal registry is frozen.");
    }
}
