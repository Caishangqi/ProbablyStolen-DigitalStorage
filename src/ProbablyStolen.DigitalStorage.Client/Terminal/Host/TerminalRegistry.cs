using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Stacks;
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
    private readonly Registry<UiDockAction> _actions = new(Identifier.Parse("digital_storage:terminal_actions"));
    private IReadOnlyList<UiDockAction>? _frozenActions;
    private readonly List<IStorageStageProvider> _stages = new();
    private readonly List<TooltipPanelDefinition> _panels = new();
    private readonly List<TooltipBadgeDefinition> _badges = new();
    private readonly Dictionary<KeyType, IReadOnlyList<string>> _controls = new();
    private readonly Dictionary<string, Func<bool>> _finalBackGuards = new(StringComparer.Ordinal);
    private readonly Dictionary<TerminalRailSide, DockDefinition> _docks = new();
    private readonly List<(TerminalRailSide Side, UiActionScope Scope, string TitleKey)> _dockTitles = new();
    private IReadOnlyDictionary<string, HashSet<string>> _lineage = new Dictionary<string, HashSet<string>>();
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

    internal IReadOnlyList<UiDockAction> Actions => _frozenActions ?? _actions.RegistrationEntries.Select(entry => entry.Value).ToArray();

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
    public DockDefinition? FindDock(TerminalRailSide side) => _docks.TryGetValue(side, out var dock) ? dock : null;

    /// <summary>Adds the dock of one side with its title; a second dock on the same side is refused and logged.</summary>
    public bool AddDock(TerminalRailSide side, string titleKey)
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
    public bool AddDockTitle(TerminalRailSide side, UiActionScope scope, string titleKey)
    {
        if (side != TerminalRailSide.Left && side != TerminalRailSide.Right) throw new ArgumentOutOfRangeException(nameof(side));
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

    /// <summary>
    /// Gets the title key a dock shows in a context: the most specific scoped title that applies, else the dock's own.
    /// </summary>
    public string DockTitleKey(DockDefinition dock, TerminalContext context)
    {
        if (dock == null) throw new ArgumentNullException(nameof(dock));
        if (context == null) throw new ArgumentNullException(nameof(context));
        var titleKey = dock.TitleKey;
        var depth = int.MinValue;
        foreach (var entry in _dockTitles)
        {
            if (entry.Side != dock.Side || !InScope(entry.Scope, context) || ScopeDepth(entry.Scope) <= depth) continue;
            titleKey = entry.TitleKey;
            depth = ScopeDepth(entry.Scope);
        }
        return titleKey;
    }

    /// <summary>
    /// Whether an entry of <paramref name="scope"/> applies in <paramref name="context"/>. A view scope also covers the
    /// views derived from it once the registry is frozen.
    /// </summary>
    public bool InScope(UiActionScope scope, TerminalContext context)
    {
        if (scope == null) throw new ArgumentNullException(nameof(scope));
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (scope.ScreenId != null) return context.ScreenId == scope.ScreenId;
        return context.ScreenId == null && CoversView(scope, context.CurrentTerminal);
    }

    /// <summary>
    /// Whether a view or all-views scope covers a view: the view itself, or a view derived from it once the registry is
    /// frozen. A screen scope covers no view.
    /// </summary>
    public bool CoversView(UiActionScope scope, string terminalName)
    {
        if (scope == null) throw new ArgumentNullException(nameof(scope));
        if (scope.ScreenId != null) return false;
        if (scope.ViewId == null || terminalName == scope.ViewId) return true;
        return terminalName != null && _lineage.TryGetValue(terminalName, out var ancestors) && ancestors.Contains(scope.ViewId);
    }

    /// <summary>
    /// Gets how specific a scope is: shared entries first, then those of a base view, then those of a view derived from it.
    /// </summary>
    internal int ScopeDepth(UiActionScope scope)
    {
        if (scope.IsAllViews) return -1;
        return scope.ViewId != null && _lineage.TryGetValue(scope.ViewId, out var ancestors) ? ancestors.Count : 0;
    }

    /// <summary>Adds a dock action. A repeated id is refused and logged.</summary>
    public bool AddAction(UiDockAction action)
    {
        if (action == null) throw new ArgumentNullException(nameof(action));
        EnsureOpen();
        var key = RegistryKey.For(action.Id);
        if (action.Id == UiDockModel.ViewChooserId || _actions.TryGetValue(key, out _))
        {
            var kind = action.GroupLayout.HasValue ? "group" : "button";
            _diagnostic($"terminal_registry refused={kind} id={action.Id} reason=duplicate");
            return false;
        }

        _actions.Register(key, action);
        return true;
    }

    internal bool HasContentActions { get; private set; }

    internal void AddContentAction(UiDockAction action)
    {
        if (AddAction(action)) HasContentActions = true;
    }

    /// <summary>Adds a setting toggle to a rail or group. Its id is the setting name.</summary>
    public bool AddSetting<T>(Setting<T> setting, int order, UiActionPlacement target, UiActionScope scope)
        where T : struct, Enum => AddSettingAction(setting, order, target, scope);

    /// <summary>Adds a size toggle whose candidate is presented before the setting is saved.</summary>
    public bool AddViewSize(Setting<TerminalSize> setting, int order, UiActionPlacement target, UiActionScope scope) =>
        AddSettingAction(setting, order, target, scope, context => context.ViewSize,
            (context, size, save) => context.Commands.ChangeViewSize(size, save));

    private bool AddSettingAction<T>(Setting<T> setting, int order, UiActionPlacement target, UiActionScope scope,
        Func<TerminalContext, T?>? readPresented = null, Action<TerminalContext, T, Action>? apply = null) where T : struct, Enum
    {
        if (setting == null) throw new ArgumentNullException(nameof(setting));
        T Read(TerminalContext context) => readPresented?.Invoke(context) ?? _config.GetSetting(setting);

        return AddAction(new UiDockAction(setting.Name, order, target, scope, _ => true,
            context => (setting.GetAppearance(Read(context)), true), (context, backwards) =>
            {
                var next = setting.NextValue(Read(context), backwards);
                if (apply != null) apply(context, next, () => _config.PutSetting(setting, next));
                else
                {
                    _config.PutSetting(setting, next);
                    context.Commands.NotifySettingChanged(setting.Name);
                }
            }));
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

    /// <summary>
    /// Adds a stage of the storage presentation; a repeated id is refused and logged. Stages run in views, so a screen
    /// scope is refused.
    /// </summary>
    public bool AddStorageStage(IStorageStageProvider provider)
    {
        if (provider == null) throw new ArgumentNullException(nameof(provider));
        EnsureOpen();
        if (string.IsNullOrEmpty(provider.Id)) throw new ArgumentException("A stage id is required.", nameof(provider));
        if (provider.Scope == null || provider.Scope.ScreenId != null)
            throw new ArgumentException("A stage runs in views, not on a screen.", nameof(provider));
        if (_stages.Any(existing => existing.Id == provider.Id))
        {
            _diagnostic($"terminal_registry refused=storage_stage id={provider.Id} reason=duplicate");
            return false;
        }

        _stages.Add(provider);
        return true;
    }

    /// <summary>Adds a supplemental tooltip panel. A repeated id is refused and logged.</summary>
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

    /// <summary>Adds a tooltip badge. A repeated id is refused and logged.</summary>
    public bool AddTooltipBadge(TooltipBadgeDefinition badge)
    {
        if (badge == null) throw new ArgumentNullException(nameof(badge));
        EnsureOpen();
        if (_badges.Any(existing => existing.Id == badge.Id))
        {
            _diagnostic($"terminal_registry refused=tooltip_badge id={badge.Id} reason=duplicate");
            return false;
        }

        _badges.Add(badge);
        return true;
    }

    /// <summary>
    /// Adds the operation hints shown for entries of a key type, as localization keys in display order. A second set
    /// for the same type is refused and logged.
    /// </summary>
    public bool AddKeyTypeControls(KeyType type, IReadOnlyList<string> hintKeys)
    {
        if (type == null) throw new ArgumentNullException(nameof(type));
        if (hintKeys == null) throw new ArgumentNullException(nameof(hintKeys));
        if (hintKeys.Count == 0 || hintKeys.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Operation hints need at least one key and no blank keys.", nameof(hintKeys));
        EnsureOpen();
        if (_controls.ContainsKey(type))
        {
            _diagnostic($"terminal_registry refused=key_type_controls type={type.Id} reason=duplicate");
            return false;
        }

        _controls.Add(type, Array.AsReadOnly(hintKeys.ToArray()));
        return true;
    }

    /// <summary>Gets the operation hint keys of a key type; empty when none were registered.</summary>
    public IReadOnlyList<string> KeyTypeControls(KeyType type) =>
        _controls.TryGetValue(type ?? throw new ArgumentNullException(nameof(type)), out var keys) ? keys : Array.Empty<string>();

    /// <summary>Gets the registered tooltip badges.</summary>
    public IReadOnlyList<TooltipBadgeDefinition> TooltipBadges => _badges;

    /// <summary>Gets the registered tooltip panels, the storage view's own first.</summary>
    public IReadOnlyList<TooltipPanelDefinition> TooltipPanels => _panels;

    /// <summary>Gets the registered storage stages.</summary>
    public IReadOnlyList<IStorageStageProvider> StorageStages => _stages;

    /// <summary>Creates the storage pipeline of one window over the registered stages.</summary>
    public StoragePresentationPipeline CreateStoragePipeline(Action<string> diagnostic) =>
        new(_stages, _panels, _badges, CoversView, diagnostic ?? throw new ArgumentNullException(nameof(diagnostic)));

    /// <summary>Closes registration. The default view and the dock of every button's side must be registered by then.</summary>
    public void Freeze()
    {
        EnsureOpen();
        if (Find(DefaultTerminalName) == null)
            throw new InvalidOperationException("The default terminal must be registered before freezing.");
        var actions = Actions;
        foreach (var action in actions)
        {
            if (action.Target.Side is { } side && !_docks.ContainsKey(side))
                throw new InvalidOperationException($"The action {action.Id} needs a dock on the {side} side.");
            if (action.Target.GroupId is { } group &&
                _actions.GetValueOrDefault(RegistryKey.For(group.ToString()))?.GroupLayout == null)
                throw new InvalidOperationException($"The action {action.Id} refers to unknown group {group}.");
        }
        if (_dockTitles.Any(entry => !_docks.ContainsKey(entry.Side)))
            throw new InvalidOperationException("A dock title needs a dock on its side.");
        _lineage = BuildLineage();
        _terminals.Freeze();
        _actions.Freeze();
        _frozenActions = Array.AsReadOnly(actions.ToArray());
        _frozen = true;
    }

    private Dictionary<string, HashSet<string>> BuildLineage()
    {
        var lineage = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var terminal in Terminals)
        {
            var ancestors = new HashSet<string>(StringComparer.Ordinal);
            for (var current = terminal; current.BaseTerminal is { } baseName;)
            {
                current = Find(baseName) ?? throw new InvalidOperationException(
                    $"The terminal {terminal.TerminalName} extends unknown terminal {baseName}.");
                if (current.TerminalName == terminal.TerminalName || !ancestors.Add(baseName))
                    throw new InvalidOperationException($"The terminal {terminal.TerminalName} extends itself.");
            }
            lineage.Add(terminal.TerminalName, ancestors);
        }
        return lineage;
    }

    /// <summary>Gets a view by name, or null.</summary>
    public TerminalDefinition? Find(string terminalName) =>
        terminalName == null ? null : _terminals.GetValueOrDefault(RegistryKey.For(terminalName));

    private void EnsureOpen()
    {
        if (_frozen) throw new InvalidOperationException("The terminal registry is frozen.");
    }
}
