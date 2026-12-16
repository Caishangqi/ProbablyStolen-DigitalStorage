using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;

/// <summary>
/// The storage presentation of one window: attaches the registered stages whose scope covers the shown view and
/// disposes the others, then runs them as filter, projection, slot marks and tooltip lines. A failing stage is skipped
/// instead of breaking the terminal. The storage view only talks to this class.
/// </summary>
public sealed class StoragePresentationPipeline
{
    private readonly IReadOnlyList<IStorageStageProvider> _providers;
    private readonly Func<UiActionScope, string, bool> _covers;
    private readonly IReadOnlyDictionary<string, TooltipPanelDefinition> _panels;
    private readonly IReadOnlyDictionary<string, TooltipBadgeDefinition> _badges;
    private readonly Action<string> _diagnostic;
    private readonly StorageStageHost _stageHost;
    private readonly List<Attached> _attached = new();
    private IReadOnlyDictionary<string, object?>? _pendingState;

    /// <summary>Creates a pipeline over registered stages; none is attached until <see cref="Attach"/>.</summary>
    /// <param name="providers">The registered stages.</param>
    /// <param name="panels">The registered tooltip panels besides the storage view's own.</param>
    /// <param name="badges">The registered tooltip badges.</param>
    /// <param name="covers">Whether a scope covers a view, counting the views it derives from.</param>
    /// <param name="diagnostic">Receives refused and failing stages.</param>
    public StoragePresentationPipeline(IEnumerable<IStorageStageProvider> providers,
        IEnumerable<TooltipPanelDefinition> panels, IEnumerable<TooltipBadgeDefinition> badges,
        Func<UiActionScope, string, bool> covers, Action<string> diagnostic)
    {
        _providers = (providers ?? throw new ArgumentNullException(nameof(providers)))
            .OrderBy(provider => provider.Id, StringComparer.Ordinal).ToArray();
        var byId = new Dictionary<string, TooltipPanelDefinition>(StringComparer.Ordinal);
        foreach (var panel in panels ?? throw new ArgumentNullException(nameof(panels))) byId[panel.Id] = panel;
        _panels = byId;
        var badgesById = new Dictionary<string, TooltipBadgeDefinition>(StringComparer.Ordinal);
        foreach (var badge in badges ?? throw new ArgumentNullException(nameof(badges))) badgesById[badge.Id] = badge;
        _badges = badgesById;
        _covers = covers ?? throw new ArgumentNullException(nameof(covers));
        _diagnostic = diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));
        _stageHost = new StorageStageHost(_diagnostic, Invalidate, InvalidateFilter);
    }

    /// <summary>Gets a pipeline without stages: every entry listed, identity projection, no overlays, no added lines.</summary>
    public static StoragePresentationPipeline Empty { get; } = new(Array.Empty<IStorageStageProvider>(),
        Array.Empty<TooltipPanelDefinition>(), Array.Empty<TooltipBadgeDefinition>(), (_, _) => false, _ => { });

    /// <summary>Gets a number that changes whenever cached groups, marks or lines must be rebuilt.</summary>
    public long Revision { get; private set; }

    /// <summary>Gets a number that changes whenever only the listed entries must be found again.</summary>
    public long FilterRevision { get; private set; }

    /// <summary>Asks for a rebuild, for example after settings were saved or modules changed.</summary>
    public void Invalidate() => Revision++;

    /// <summary>Asks for the listed entries to be found again, for example after a filter stage changed what it accepts.</summary>
    public void InvalidateFilter() => FilterRevision++;

    /// <summary>
    /// Attaches the stages whose scope covers a view and disposes the attached stages whose scope does not. A stage
    /// that fails to attach stays detached. Returns whether any stage came or went.
    /// </summary>
    /// <param name="terminalName">The view about to be shown.</param>
    public bool Attach(string terminalName)
    {
        if (string.IsNullOrEmpty(terminalName)) throw new ArgumentException("A view name is required.", nameof(terminalName));
        var changed = false;
        for (var index = _attached.Count - 1; index >= 0; index--)
        {
            var attached = _attached[index];
            if (_covers(attached.Provider.Scope, terminalName)) continue;
            _attached.RemoveAt(index);
            Dispose(attached);
            changed = true;
        }

        foreach (var provider in _providers)
        {
            if (!_covers(provider.Scope, terminalName) || _attached.Any(attached => attached.Provider == provider)) continue;
            var stage = Guard(provider.Id, "attach", () => provider.Attach(_stageHost), null);
            if (stage == null) continue;
            if (stage is IStoredStage stored && _pendingState != null && _pendingState.TryGetValue(provider.Id, out var state))
                Guard(provider.Id, "restore", () =>
                {
                    stored.RestoreState(state);
                    return true;
                }, false);
            _attached.Add(new Attached(provider, stage));
            changed = true;
        }

        _pendingState = null;
        if (!changed) return false;
        _attached.Sort((left, right) => StringComparer.Ordinal.Compare(left.Provider.Id, right.Provider.Id));
        Invalidate();
        InvalidateFilter();
        return true;
    }

    /// <summary>Disposes every attached stage, as the window closes.</summary>
    public void DetachAll()
    {
        if (_attached.Count == 0) return;
        foreach (var attached in _attached) Dispose(attached);
        _attached.Clear();
        Invalidate();
        InvalidateFilter();
    }

    /// <summary>Captures the state of the attached stages that keep one, by stage id.</summary>
    public IReadOnlyDictionary<string, object?> StoreState()
    {
        var states = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var attached in _attached)
        {
            if (attached.Stage is not IStoredStage stored) continue;
            var ran = Guard(attached.Provider.Id, "store", () => (true, stored.StoreState()), (false, null));
            if (ran.Item1) states[attached.Provider.Id] = ran.Item2;
        }

        return states;
    }

    /// <summary>Gives captured states to the stages the next <see cref="Attach"/> attaches.</summary>
    public void RestoreState(IReadOnlyDictionary<string, object?> states) =>
        _pendingState = states ?? throw new ArgumentNullException(nameof(states));

    /// <summary>Gets the attached stages with a capability that are active in this terminal, ordered by id.</summary>
    public IReadOnlyList<T> Active<T>(TerminalContext? context) where T : class, IStorageStage
    {
        if (context == null || _attached.Count == 0) return Array.Empty<T>();
        List<T>? active = null;
        foreach (var attached in _attached)
        {
            if (attached.Stage is T stage && IsActive(attached, context)) (active ??= new List<T>()).Add(stage);
        }

        return active ?? (IReadOnlyList<T>)Array.Empty<T>();
    }

    /// <summary>Gets the id an attached stage was registered with, or null for a stage this window has not attached.</summary>
    public string? StageId(IStorageStage stage) =>
        _attached.FirstOrDefault(attached => ReferenceEquals(attached.Stage, stage))?.Provider.Id;

    /// <summary>
    /// Gets the active projection, or null. When more than one is active none is used, so the result never depends on
    /// registration order.
    /// </summary>
    public IProjectionStage? ActiveProjection(TerminalContext? context)
    {
        if (context == null) return null;
        var active = _attached.Where(attached => attached.Stage is IProjectionStage && IsActive(attached, context)).ToArray();
        if (active.Length <= 1) return (IProjectionStage?)active.FirstOrDefault()?.Stage;
        _diagnostic($"storage_pipeline refused=projections ids={string.Join(",", active.Select(attached => attached.Provider.Id))} reason=several_active");
        return null;
    }

    /// <summary>
    /// Creates the filter of the active filter stages for the main thread, or null when none lists anything out. A
    /// filter stage that fails shows everything it would hide, so a broken stage never hides the player's items.
    /// </summary>
    public Func<TerminalEntry, bool>? CreateFilter(TerminalContext? context)
    {
        var filters = Filters(context);
        if (filters.Count == 0) return null;
        return entry =>
        {
            foreach (var filter in filters)
                if (!filter.Lists(entry)) return false;
            return true;
        };
    }

    /// <summary>
    /// Creates the filter of the active filter stages for a worker thread, or null when none lists anything out. The
    /// filter throws where the main-thread filter would skip a failing stage, so the caller filters on the main
    /// thread again and the usual diagnostics run there.
    /// </summary>
    internal Func<TerminalEntry, bool>? DetachFilter(TerminalContext? context)
    {
        var filters = Filters(context).Select(filter => filter.Test).ToArray();
        if (filters.Length == 0) return null;
        return entry =>
        {
            foreach (var filter in filters)
                if (!filter(entry)) return false;
            return true;
        };
    }

    /// <summary>Groups entries with the active projection, or one group per entry when none is usable.</summary>
    public IReadOnlyList<ProjectedGroup> Project(IReadOnlyList<TerminalEntry> entries, TerminalContext? context,
        EntryAttributes attributes) => Project(entries, context, attributes, out _);

    internal IReadOnlyList<ProjectedGroup> Project(IReadOnlyList<TerminalEntry> entries, TerminalContext? context,
        EntryAttributes attributes, out IProjectionStage? applied)
    {
        if (entries == null) throw new ArgumentNullException(nameof(entries));
        if (attributes == null) throw new ArgumentNullException(nameof(attributes));
        applied = null;
        var projection = ActiveProjection(context);
        if (projection == null) return IdentityProjection.Project(entries);
        var id = StageId(projection) ?? string.Empty;
        var groups = Guard(id, "projection", () => projection.Project(entries, context!, attributes), null);
        if (groups != null && IsPartition(entries, groups))
        {
            applied = projection;
            return groups;
        }
        if (groups != null) _diagnostic($"storage_pipeline refused=projection id={id} reason=invalid_groups");
        return IdentityProjection.Project(entries);
    }

    internal IReadOnlyList<ProjectedGroup>? ProjectChangedItems(IItemScopedProjection projection,
        IReadOnlyList<TerminalEntry> entries, TerminalContext context, EntryAttributes attributes, int totalEntries)
    {
        if (!ReferenceEquals(ActiveProjection(context), projection)) return null;
        var id = StageId(projection) ?? string.Empty;
        var groups = Guard(id, "projection", () => projection.ProjectChangedItems(entries, context, attributes, totalEntries), null);
        if (groups != null && IsPartition(entries, groups)) return groups;
        if (groups != null) _diagnostic($"storage_pipeline refused=projection id={id} reason=invalid_groups");
        return null;
    }

    /// <summary>
    /// Gets the active projection's grouping of these entries as a function to run off the main thread, or null when
    /// it has none ready. The function throws instead of reporting groups that do not partition its entries, so the
    /// caller projects on the main thread again and the usual diagnostics run there.
    /// </summary>
    internal Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? Detach(
        IReadOnlyList<TerminalEntry> entries, TerminalContext context, EntryAttributes attributes)
    {
        if (ActiveProjection(context) is not IPrecomputedProjection projection) return null;
        var detached = Guard(StageId(projection) ?? string.Empty, "projection", () => projection.Detach(entries, context, attributes), null);
        if (detached == null) return null;
        return items =>
        {
            var groups = detached(items);
            return IsPartition(items, groups) ? groups : throw new InvalidOperationException("Projected groups are invalid.");
        };
    }

    /// <summary>Collects overlays in slot order, with external overlays above the registered rules.</summary>
    /// <param name="page">The exact page whose slots are being decorated.</param>
    /// <param name="context">The current terminal context.</param>
    /// <param name="external">One list per slot, or null when no external results are available.</param>
    public IReadOnlyList<IReadOnlyList<SlotDecoration>> DecoratePage(StorageScreenPage page, TerminalContext? context,
        IReadOnlyList<IReadOnlyList<SlotDecoration>>? external = null)
    {
        if (page == null) throw new ArgumentNullException(nameof(page));
        if (external != null && external.Count != page.Slots.Count)
            throw new ArgumentException("External decorations must align with the page slots.", nameof(external));

        var result = new IReadOnlyList<SlotDecoration>[page.Slots.Count];
        foreach (var slot in page.Slots)
        {
            if (slot.Group is not { Total: > 0 } group)
            {
                result[slot.Index] = Array.Empty<SlotDecoration>();
                continue;
            }

            var builtIn = Decorate(group, context);
            var added = external?[slot.Index];
            result[slot.Index] = added is not { Count: > 0 } ? builtIn
                : builtIn.Count == 0 ? added : builtIn.Concat(added).ToArray();
        }
        return result;
    }

    /// <summary>Collects the overlays of one slot, bottom first: stages by order, each in the order it added them.</summary>
    public IReadOnlyList<SlotDecoration> Decorate(DisplayEntry entry, TerminalContext? context)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));
        if (context == null) return Array.Empty<SlotDecoration>();
        List<SlotDecoration>? decorations = null;
        foreach (var attached in Ordered<ISlotDecorationStage>(stage => stage.Order))
        {
            var decorator = (ISlotDecorationStage)attached.Stage;
            var sink = new SlotDecorationSink();
            var ran = Guard(attached.Provider.Id, "decorator", () =>
            {
                if (!decorator.IsActive(context)) return false;
                decorator.Decorate(entry, context, sink);
                return true;
            }, false);
            if (ran && sink.Items.Count > 0) (decorations ??= new List<SlotDecoration>()).AddRange(sink.Items);
        }

        return decorations ?? (IReadOnlyList<SlotDecoration>)Array.Empty<SlotDecoration>();
    }

    /// <summary>Collects tooltip lines and badges for one slot.</summary>
    public TerminalTooltip Tooltip(DisplayEntry entry, TerminalContext? context, EntryAttributes? attributes = null)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));
        return BuildTooltip(entry, context, null, attributes ?? EntryAttributes.Empty);
    }

    /// <summary>Collects tooltip lines and badges for one slot and its current retained selection.</summary>
    public TerminalTooltip TooltipForSelection(DisplayEntry entry, TerminalContext? context,
        IReadOnlyList<DisplayEntry> selection, EntryAttributes attributes)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));
        if (selection == null) throw new ArgumentNullException(nameof(selection));
        if (attributes == null) throw new ArgumentNullException(nameof(attributes));
        return BuildTooltip(entry, context, selection, attributes);
    }

    private TerminalTooltip BuildTooltip(DisplayEntry entry, TerminalContext? context,
        IReadOnlyList<DisplayEntry>? selection, EntryAttributes attributes)
    {
        if (context == null) return TerminalTooltip.Empty;
        var lines = new Dictionary<string, List<TooltipLine>>(StringComparer.Ordinal);
        var badges = new Dictionary<string, TooltipBadgeDefinition>(StringComparer.Ordinal);
        foreach (var attached in Ordered<ITooltipStage>(stage => stage.Order))
        {
            var contributor = (ITooltipStage)attached.Stage;
            var sink = new EntryTooltipSink();
            var ran = Guard(attached.Provider.Id, "tooltip", () =>
            {
                if (!contributor.IsActive(context)) return false;
                contributor.Contribute(entry, context, attributes, sink);
                return true;
            }, false);
            if (ran) AddTooltipLines(attached.Provider.Id, sink, lines, badges);
        }

        if (selection is { Count: > 1 })
        {
            foreach (var attached in Ordered<ISelectionTooltipStage>(stage => stage is ITooltipStage tooltip ? tooltip.Order : 0))
            {
                var contributor = (ISelectionTooltipStage)attached.Stage;
                var sink = new EntryTooltipSink();
                var ran = Guard(attached.Provider.Id, "selection_tooltip", () =>
                {
                    if (!contributor.IsActive(context)) return false;
                    contributor.ContributeSelection(entry, selection, context, attributes, sink);
                    return true;
                }, false);
                if (ran) AddTooltipLines(attached.Provider.Id, sink, lines, badges);
            }
        }

        if (lines.Count == 0 && badges.Count == 0) return TerminalTooltip.Empty;
        return new TerminalTooltip(
            lines.Select(pair => new TooltipPanel(_panels[pair.Key], pair.Value))
                .OrderBy(panel => panel.Definition.Order).ThenBy(panel => panel.Definition.Id, StringComparer.Ordinal)
                .ToArray(),
            badges.Values.OrderBy(badge => badge.Order).ThenBy(badge => badge.Id, StringComparer.Ordinal).ToArray());
    }

    private void AddTooltipLines(string stageId, EntryTooltipSink sink, Dictionary<string, List<TooltipLine>> lines,
        Dictionary<string, TooltipBadgeDefinition> badges)
    {
        foreach (var id in sink.Badges)
        {
            if (_badges.TryGetValue(id, out var badge)) badges[id] = badge;
            else _diagnostic($"storage_pipeline skipped=tooltip id={stageId} badge={id} reason=unknown_badge");
        }

        foreach (var line in sink.Lines)
        {
            if (!_panels.ContainsKey(line.PanelId))
            {
                _diagnostic($"storage_pipeline skipped=tooltip id={stageId} panel={line.PanelId} reason=unknown_panel");
                continue;
            }

            if (!lines.TryGetValue(line.PanelId, out var list)) lines.Add(line.PanelId, list = new List<TooltipLine>());
            list.Add(line);
        }
    }

    private IReadOnlyList<GuardedFilter> Filters(TerminalContext? context)
    {
        if (context == null || _attached.Count == 0) return Array.Empty<GuardedFilter>();
        List<GuardedFilter>? filters = null;
        foreach (var attached in _attached)
        {
            if (attached.Stage is not IEntryFilterStage stage || !IsActive(attached, context)) continue;
            var filter = Guard(attached.Provider.Id, "filter", () => stage.CreateFilter(context), null);
            if (filter != null) (filters ??= new List<GuardedFilter>()).Add(new GuardedFilter(attached.Provider.Id, filter, _diagnostic));
        }

        return filters ?? (IReadOnlyList<GuardedFilter>)Array.Empty<GuardedFilter>();
    }

    private IEnumerable<Attached> Ordered<T>(Func<T, int> order) where T : class =>
        _attached.Where(attached => attached.Stage is T).OrderBy(attached => order((T)(object)attached.Stage));

    private bool IsActive(Attached attached, TerminalContext context) =>
        Guard(attached.Provider.Id, "stage", () => attached.Stage.IsActive(context), false);


    private void Dispose(Attached attached) => Guard(attached.Provider.Id, "detach", () =>
    {
        attached.Stage.Dispose();
        return true;
    }, false);

    private static bool IsPartition(IReadOnlyList<TerminalEntry> entries, IReadOnlyList<ProjectedGroup> groups)
    {
        var expected = new HashSet<TerminalEntry>(entries);
        var seen = new HashSet<TerminalEntry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (group == null || group.Members.Count == 0 || !ids.Add(group.Id)) return false;
            var identifier = group.Members[0]?.Key.GetId();
            foreach (var member in group.Members)
            {
                if (member == null || !expected.Contains(member) || !seen.Add(member) ||
                    member.Key.GetId() != identifier) return false;
            }
        }

        return seen.Count == expected.Count;
    }

    // Stages are mod code the terminal does not control; a failure skips that stage instead of the view.
    private T Guard<T>(string id, string kind, Func<T> action, T fallback)
    {
        try
        {
            return action();
        }
        catch (Exception error)
        {
            _diagnostic($"storage_pipeline failed={kind} id={id} error={error.GetType().Name}");
            return fallback;
        }
    }

    private sealed class Attached
    {
        internal Attached(IStorageStageProvider provider, IStorageStage stage)
        {
            Provider = provider;
            Stage = stage;
        }

        internal IStorageStageProvider Provider { get; }

        internal IStorageStage Stage { get; }
    }

    // One stage's filter on the main thread: after a failure it lists everything and says so once.
    private sealed class GuardedFilter
    {
        private readonly string _id;
        private readonly Action<string> _diagnostic;
        private bool _failed;

        internal GuardedFilter(string id, Func<TerminalEntry, bool> test, Action<string> diagnostic)
        {
            _id = id;
            Test = test;
            _diagnostic = diagnostic;
        }

        internal Func<TerminalEntry, bool> Test { get; }

        internal bool Lists(TerminalEntry entry)
        {
            if (_failed) return true;
            try
            {
                return Test(entry);
            }
            catch (Exception error)
            {
                _failed = true;
                _diagnostic($"storage_pipeline failed=filter id={_id} error={error.GetType().Name}");
                return true;
            }
        }
    }
}
