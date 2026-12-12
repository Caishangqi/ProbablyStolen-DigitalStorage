using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// The client-side display snapshot of one terminal: exact entries by serial, grouped by the current projection and
/// sorted by group. Members inside a group follow the same sort, so the first member is the piece a click takes.
/// While paused (Shift held), shown groups keep their slots and groups that disappeared leave empty placeholders.
/// The plan's filter hides entries before they are grouped, so groups hold only listed members.
/// </summary>
public sealed class Repo
{
    private readonly Dictionary<long, GridInventoryEntry> _entries = new();
    private readonly List<DisplayEntry> _view = new();
    private readonly Dictionary<long, TerminalEntry> _display = new();
    private readonly Dictionary<string, DisplayEntry> _exactGroups = new(StringComparer.Ordinal);
    private StorageViewPlan _plan = StorageViewPlan.Identity;
    private bool _paused;
    private bool _sortChangedWhilePaused;
    private TerminalSortOrder _sortOrder = TerminalSortOrder.Name;
    private TerminalSortDirection _sortDirection = TerminalSortDirection.Ascending;
    /// <inheritdoc />
    public void HandleUpdate(bool fullUpdate, IReadOnlyList<GridInventoryEntry> entries) =>
        HandleUpdate(fullUpdate, entries, null);

    internal void HandleUpdate(bool fullUpdate, IReadOnlyList<GridInventoryEntry> entries, Action? checkCancellation)
    {
        if (fullUpdate) Clear();
        var changedIds = !fullUpdate && !_sortChangedWhilePaused && _plan.ProjectChangedItems != null
            ? new HashSet<string>(StringComparer.Ordinal)
            : null;
        var addedWhilePaused = !fullUpdate && _paused && _plan.Project == null ? new List<DisplayEntry>() : null;
        foreach (var update in entries)
        {
            checkCancellation?.Invoke();
            _display.TryGetValue(update.Serial, out var old);
            ApplyEntry(update);
            _display.TryGetValue(update.Serial, out var current);
            if (!fullUpdate && _plan.Project == null) ApplyExactGroup(Shown(old), Shown(current), addedWhilePaused);
            if (changedIds == null) continue;
            if (old != null) changedIds.Add(old.Key.Identifier);
            if (current != null) changedIds.Add(current.Key.Identifier);
        }
        if (addedWhilePaused != null) _view.AddRange(Sort(addedWhilePaused));
        if (changedIds != null && TryUpdateItemGroups(changedIds)) return;
        if (fullUpdate || _plan.Project != null) UpdateView(checkCancellation);
    }

    private bool TryUpdateItemGroups(HashSet<string> changedIds)
    {
        if (changedIds.Count == 0) return true;
        var affected = _display.Values.Where(entry => changedIds.Contains(entry.Key.Identifier)).ToArray();
        var projected = _plan.ProjectChangedItems!(affected, _display.Count);
        if (projected == null) return false;
        var groups = projected.Select(BuildGroup).ToArray();
        if (_paused)
        {
            var remaining = groups.ToDictionary(group => group.Id, StringComparer.Ordinal);
            for (var index = 0; index < _view.Count; index++)
            {
                var shown = _view[index];
                if (!changedIds.Contains(shown.Representative.Key.Identifier)) continue;
                _view[index] = remaining.Remove(shown.Id, out var current) ? current : Placeholder(shown);
            }
            _view.AddRange(Sort(remaining.Values));
        }
        else
        {
            _view.RemoveAll(group => changedIds.Contains(group.Representative.Key.Identifier));
            MergeSortedGroups(groups);
        }
        return true;
    }

    private void MergeSortedGroups(DisplayEntry[] groups)
    {
        if (groups.Length == 0) return;
        var comparer = Comparer<DisplayEntry>.Create(CompareGroups);
        if (groups.Length == 1)
        {
            _view.Insert(~_view.BinarySearch(groups[0], comparer), groups[0]);
            return;
        }

        Array.Sort(groups, comparer);
        var retained = _view.Count - 1;
        // Grow the list once and fill it backwards, so each retained group moves at most once.
        _view.AddRange(groups);
        for (var added = groups.Length - 1; added >= 0;)
        {
            var destination = retained + added + 1;
            if (retained >= 0 && comparer.Compare(_view[retained], groups[added]) > 0)
                _view[destination] = _view[retained--];
            else
                _view[destination] = groups[added--];
        }
    }

    private void ApplyEntry(GridInventoryEntry update)
    {
        if (!_entries.TryGetValue(update.Serial, out var current))
        {
            if (update.What != null && update.IsMeaningful()) Keep(update);
            return;
        }

        if (!update.IsMeaningful())
        {
            _entries.Remove(update.Serial);
            _display.Remove(update.Serial);
            return;
        }

        Keep(update.What == null
            ? new GridInventoryEntry(current.Serial, current.What, update.StoredAmount, update.RequestableAmount,
                update.Craftable, current.DisplayName, current.SpriteKey, current.SpriteWidth, current.SpriteHeight,
                current.SearchDocument, update.TotalUnits)
            : update);
    }

    private void Keep(GridInventoryEntry entry)
    {
        _entries[entry.Serial] = entry;
        _display[entry.Serial] = entry.ToTerminalEntry();
    }

    private void ApplyExactGroup(TerminalEntry? old, TerminalEntry? current, List<DisplayEntry>? addedWhilePaused)
    {
        if (old == null && current == null) return;
        if (old != null && current != null && !old.Key.Equals(current.Key))
        {
            ApplyExactGroup(old, null, addedWhilePaused);
            ApplyExactGroup(null, current, addedWhilePaused);
            return;
        }
        var id = IdentityProjection.IdOf(old ?? current!);
        _exactGroups.TryGetValue(id, out var shown);
        var group = current != null ? DisplayEntry.Single(current) : null;
        if (addedWhilePaused != null)
        {
            if (shown != null)
            {
                var index = _view.IndexOf(shown);
                group ??= Placeholder(shown);
                if (index >= 0) _view[index] = group;
                else addedWhilePaused[addedWhilePaused.IndexOf(shown)] = group;
            }
            else if (group != null) addedWhilePaused.Add(group);
        }
        else
        {
            if (shown != null) _view.RemoveAt(_view.BinarySearch(shown, Comparer<DisplayEntry>.Create(CompareGroups)));
            if (group != null)
                _view.Insert(~_view.BinarySearch(group, Comparer<DisplayEntry>.Create(CompareGroups)), group);
        }
        if (group == null) _exactGroups.Remove(id);
        else _exactGroups[id] = group;
    }

    /// <summary>
    /// Replaces the plan and rebuilds the view, even while paused: groups of another plan have other identifiers or
    /// members, so kept positions would only leave empty duplicates.
    /// </summary>
    public void SetPlan(StorageViewPlan plan)
    {
        _plan = plan ?? throw new ArgumentNullException(nameof(plan));
        _view.Clear();
        UpdateView();
    }

    /// <inheritdoc cref="StorageMenu.BindPlan" />
    internal void BindPlan(StorageViewPlan plan) => _plan = plan ?? throw new ArgumentNullException(nameof(plan));

    private void UpdateView(Action? checkCancellation = null)
    {
        var groups = BuildGroups(checkCancellation);
        _sortChangedWhilePaused = false;
        _exactGroups.Clear();
        if (_paused)
        {
            var current = groups.ToDictionary(group => group.Id, StringComparer.Ordinal);
            var shownIds = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < _view.Count; index++)
            {
                var shown = _view[index];
                _view[index] = current.TryGetValue(shown.Id, out var group) ? group : Placeholder(shown);
                shownIds.Add(shown.Id);
            }

            // A group that comes back keeps its identifier, so it already took its old slot above.
            _view.AddRange(Sort(groups.Where(group => !shownIds.Contains(group.Id))));
        }
        else
        {
            _view.Clear();
            _view.AddRange(Sort(groups));
        }
        if (_plan.Project == null)
            foreach (var group in _view) _exactGroups.Add(group.Id, group);
    }

    /// <inheritdoc cref="SetSort" />
    public void SetSort(TerminalSortOrder order, TerminalSortDirection direction)
    {
        if (_sortOrder == order && _sortDirection == direction) return;
        _sortOrder = order;
        _sortDirection = direction;
        if (!_paused) UpdateView();
        else _sortChangedWhilePaused = true;
    }

    /// <summary>Removes every entry and the view.</summary>
    public void Clear()
    {
        _sortChangedWhilePaused = false;
        _entries.Clear();
        _display.Clear();
        _exactGroups.Clear();
        _view.Clear();
    }

    /// <summary>Pauses or resumes resorting; resuming rebuilds the view.</summary>
    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        if (!paused) UpdateView();
    }

    /// <inheritdoc />
    public IReadOnlyCollection<GridInventoryEntry> GetAllEntries() => _entries.Values.ToArray();

    internal bool HasProjection => _plan.Project != null;

    /// <summary>Gets the groups in view order, placeholders included while paused.</summary>
    public IReadOnlyList<DisplayEntry> GetView() => _view.ToArray();

    private IReadOnlyList<DisplayEntry> BuildGroups(Action? checkCancellation)
    {
        var plan = _plan;
        var entries = plan.Filter == null ? _display.Values : _display.Values.Where(plan.Lists);
        if (plan.Project == null)
            return entries.Select(entry =>
            {
                checkCancellation?.Invoke();
                return DisplayEntry.Single(entry);
            }).ToArray();
        var groups = plan.Project(entries.ToArray());
        return groups.Select(group =>
        {
            checkCancellation?.Invoke();
            return BuildGroup(group);
        }).ToArray();
    }

    private DisplayEntry BuildGroup(ProjectedGroup group) =>
        new(group.Id, group.Members.Count == 1 ? group.Members : OrderMembers(group.Members));

    private TerminalEntry? Shown(TerminalEntry? entry) => entry != null && _plan.Lists(entry) ? entry : null;

    private IEnumerable<TerminalEntry> OrderMembers(IEnumerable<TerminalEntry> members)
    {
        var descending = _sortDirection == TerminalSortDirection.Descending;
        var ordered = _sortOrder == TerminalSortOrder.Amount
            ? descending ? members.OrderByDescending(member => member.Amount) : members.OrderBy(member => member.Amount)
            : descending
                ? members.OrderByDescending(member => member.DisplayName, StringComparer.OrdinalIgnoreCase)
                : members.OrderBy(member => member.DisplayName, StringComparer.OrdinalIgnoreCase);
        // Ties follow identity order, so the first member stays the same between refreshes.
        return ordered.ThenBy(member => member.Key);
    }

    private IEnumerable<DisplayEntry> Sort(IEnumerable<DisplayEntry> groups) =>
        groups.OrderBy(group => group, Comparer<DisplayEntry>.Create(CompareGroups));

    private int CompareGroups(DisplayEntry left, DisplayEntry right)
    {
        var byName = StringComparer.OrdinalIgnoreCase.Compare(left.Representative.DisplayName, right.Representative.DisplayName);
        var primary = _sortOrder == TerminalSortOrder.Amount ? left.Total.CompareTo(right.Total) : byName;
        if (primary != 0) return _sortDirection == TerminalSortDirection.Descending ? -primary : primary;
        if (byName != 0) return byName;
        var byKey = left.Representative.Key.CompareTo(right.Representative.Key);
        return byKey != 0 ? byKey : StringComparer.Ordinal.Compare(left.Id, right.Id);
    }

    private static DisplayEntry Placeholder(DisplayEntry shown) =>
        shown.Total == 0 ? shown : new DisplayEntry(shown.Id, new[] { shown.Representative.WithAmount(0) });
}
