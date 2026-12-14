using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>Represents one fixed-size terminal slot with no native item ownership.</summary>
public sealed class TerminalSlotView
{
    internal TerminalSlotView(int index, DisplayEntry? group)
    {
        Index = index;
        Group = group;
        if (group == null) return;

        var key = group.Representative.Key;
        QuantityBadge = KeyType.Fluids().Contains(key)
            ? key.FormatAmount(group.Total, AmountFormat.Slot)
            : TerminalQuantityFormatter.Format(group.Total);
    }

    /// <summary>Gets the stable zero-based slot index.</summary>
    public int Index { get; }

    /// <summary>Gets the display group, or null for an intentionally empty slot.</summary>
    public DisplayEntry? Group { get; }

    /// <summary>Gets the group's first member, which supplies the picture and tooltip, or null for an empty slot.</summary>
    public TerminalEntry? Entry => Group?.Representative;

    /// <summary>Gets the stored item count or fluid volume in microlitres, zero for an empty slot or placeholder.</summary>
    public long Amount => Group?.Total ?? 0;

    /// <summary>Gets the quantity badge text, or an empty string for an empty slot.</summary>
    public string QuantityBadge { get; } = string.Empty;
}

/// <summary>Describes the terminal data state independently from the native window.</summary>
public enum TerminalDisplayState
{
    /// <summary>The terminal has not received a storage snapshot.</summary>
    Loading,

    /// <summary>The current grid is unavailable.</summary>
    Offline,

    /// <summary>The current grid is online but has no matching items.</summary>
    Empty,

    /// <summary>The current grid has matching items.</summary>
    Ready
}

/// <summary>Formats quantities for a compact badge without changing the authoritative value.</summary>
public static class TerminalQuantityFormatter
{
    /// <summary>Formats a quantity with compact suffixes only above four digits.</summary>
    public static string Format(long amount)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount));
        }

        if (amount < 10_000)
        {
            return amount.ToString(CultureInfo.InvariantCulture);
        }

        if (amount < 1_000_000)
        {
            return $"{amount / 1000.0:0.#}k";
        }

        if (amount < 1_000_000_000)
        {
            return $"{amount / 1_000_000.0:0.#}m";
        }

        return $"{amount / 1_000_000_000.0:0.#}b";
    }
}

/// <summary>Immutable view snapshot consumed by a platform renderer.</summary>
public sealed class StorageScreenPage
{
    internal StorageScreenPage(TerminalDisplayState state, string searchText, int scrollRow, int maxScroll,
        long viewRevision, long contentRevision, long presentationRevision, IReadOnlyList<TerminalSlotView> slots,
        DisplayEntry[] entries)
    {
        State = state;
        SearchText = searchText;
        ScrollRow = scrollRow;
        MaxScroll = maxScroll;
        ViewRevision = viewRevision;
        ContentRevision = contentRevision;
        PresentationRevision = presentationRevision;
        Slots = new ReadOnlyCollection<TerminalSlotView>(slots.ToArray());
        Entries = Array.AsReadOnly(entries);
    }

    /// <summary>Gets the state represented by this view.</summary>
    public TerminalDisplayState State { get; }

    /// <summary>Gets the current raw search query.</summary>
    public string SearchText { get; }

    /// <summary>Gets the revision of the visible group and slot mapping.</summary>
    public long ViewRevision { get; }

    /// <summary>
    /// Gets the revision of the filtered group order; scrolling keeps it, so a selection survives a scroll.
    /// </summary>
    public long ContentRevision { get; }

    /// <summary>Gets every filtered group in display order; slot <c>i</c> shows entry <c>ScrollRow * columns + i</c>.</summary>
    public IReadOnlyList<DisplayEntry> Entries { get; }

    /// <summary>Gets the revision supplied by the active presentation pipeline.</summary>
    public long PresentationRevision { get; }

    /// <summary>Gets the zero-based first visible row.</summary>
    public int ScrollRow { get; }

    /// <summary>Gets the largest valid first row; zero when every result fits.</summary>
    public int MaxScroll { get; }

    /// <summary>Gets exactly the configured number of fixed slots.</summary>
    public IReadOnlyList<TerminalSlotView> Slots { get; }
}

/// <summary>Pure terminal screen model for filtering, row scrolling, and fixed slot layout.</summary>
public sealed class StorageScreen
{
    /// <summary>Creates a fixed-column screen model.</summary>
    public StorageScreen(int columns = TerminalWindowMetrics.Columns, int rows = 4, TerminalSearchService? search = null)
    {
        if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns));
        if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));
        _search = search ?? CreateDefaultSearch();
        Columns = columns;
        Rows = rows;
    }

    private readonly TerminalSearchService _search;
    private readonly List<DisplayEntry> _entries = new();
    private string _searchText = string.Empty;
    private int _scrollRow;
    private TerminalDisplayState _baseState = TerminalDisplayState.Loading;
    private DisplayEntry[] _filteredEntries = Array.Empty<DisplayEntry>();
    private bool _filterDirty = true;
    private string? _filterText;
    private long _filterConfigurationRevision = -1;
    private ConditionalWeakTable<SearchDocument, SearchMatch> _matches = new();
    private Func<SearchDocument, bool>? _predicate;
    private long _viewRevision;
    private long _contentRevision;
    private long _presentationRevision;
    private StorageScreenPage? _page;

    /// <summary>Gets the fixed number of columns.</summary>
    public int Columns { get; }

    /// <summary>Gets the number of visible rows.</summary>
    public int Rows { get; private set; }

    /// <summary>Gets the revision of the current visible group and slot mapping.</summary>
    public long ViewRevision => _viewRevision;

    /// <summary>Gets the presentation pipeline revision used for new pages.</summary>
    public long PresentationRevision => _presentationRevision;

    /// <summary>Changes the presentation revision without changing the storage mapping.</summary>
    public void SetPresentationRevision(long revision)
    {
        if (_presentationRevision == revision) return;
        _presentationRevision = revision;
        _page = null;
    }

    /// <summary>Gets the rows moved per wheel notch or track click, <c>max(1, rows / 6)</c>.</summary>
    public int PageSize => Math.Max(1, Rows / 6);

    /// <summary>Gets the zero-based first visible row.</summary>
    public int ScrollRow => _scrollRow;

    /// <summary>Changes the visible row count, keeping the first visible row while it stays valid.</summary>
    public void SetRows(int rows)
    {
        if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));
        if (Rows == rows) return;
        Rows = rows;
        BumpViewRevision();
        ClampScroll();
    }

    /// <summary>Drops the cached page, for example after extension settings changed.</summary>
    public void InvalidatePage() => _page = null;

    /// <summary>Replaces the current display snapshot with single entries sorted by name, every key type mixed.</summary>
    public void SetEntries(IEnumerable<TerminalEntry> entries)
    {
        if (entries == null) throw new ArgumentNullException(nameof(entries));
        _entries.Clear();
        _entries.AddRange(entries.Where(entry => entry != null).OrderBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Key, TerminalKeyOrder.Instance).Select(DisplayEntry.Single));
        _baseState = TerminalDisplayState.Ready;
        _scrollRow = 0;
        InvalidateEntries();
    }

    /// <summary>Marks the view as loading and clears stale entries.</summary>
    public void SetLoading()
    {
        _entries.Clear();
        _baseState = TerminalDisplayState.Loading;
        _scrollRow = 0;
        InvalidateEntries();
    }

    /// <summary>Replaces the display snapshot with single entries in the caller's stable ordering.</summary>
    public void SetEntriesInOrder(IEnumerable<TerminalEntry> entries) =>
        SetEntriesInOrder((entries ?? throw new ArgumentNullException(nameof(entries))).Where(entry => entry != null)
            .Select(DisplayEntry.Single));

    /// <summary>Replaces the display snapshot with groups in the caller's stable ordering.</summary>
    public void SetEntriesInOrder(IEnumerable<DisplayEntry> entries)
    {
        if (entries == null) throw new ArgumentNullException(nameof(entries));
        _entries.Clear();
        _entries.AddRange(entries.Where(entry => entry != null));
        _baseState = TerminalDisplayState.Ready;
        _scrollRow = 0;
        InvalidateEntries();
    }

    /// <summary>Replaces network entries while retaining the current query and valid scroll row.</summary>
    public void UpdateEntries(IEnumerable<TerminalEntry> entries)
    {
        if (entries == null) throw new ArgumentNullException(nameof(entries));
        var next = entries.Where(entry => entry != null).OrderBy(entry => entry.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Key, TerminalKeyOrder.Instance).Select(DisplayEntry.Single).ToArray();
        var mappingChanged = !SameDisplayMapping(_entries, next);
        _entries.Clear();
        _entries.AddRange(next);
        _baseState = TerminalDisplayState.Ready;
        InvalidateEntries(mappingChanged);
        ClampScroll();
    }

    /// <summary>Updates entries in caller order while retaining the current query and valid scroll row.</summary>
    public void UpdateEntriesInOrder(IEnumerable<TerminalEntry> entries) =>
        UpdateEntriesInOrder((entries ?? throw new ArgumentNullException(nameof(entries))).Where(entry => entry != null)
            .Select(DisplayEntry.Single));

    /// <summary>Replaces groups in the caller's ordering while keeping the first visible row valid.</summary>
    public void UpdateEntriesInOrder(IEnumerable<DisplayEntry> entries)
    {
        UpdateGroups(entries, reuseSearch: false);
    }

    internal void ApplyInventoryChanges(IReadOnlyList<DisplayEntry> entries) =>
        UpdateGroups(entries, reuseSearch: _search.CanReusePredicate(_searchText));

    private void UpdateGroups(IEnumerable<DisplayEntry> entries, bool reuseSearch)
    {
        if (entries == null) throw new ArgumentNullException(nameof(entries));
        var next = entries.Where(entry => entry != null).ToArray();
        var mappingChanged = !SameDisplayMapping(_entries, next);
        var previousFiltered = !mappingChanged && !reuseSearch && !_filterDirty &&
            _filterConfigurationRevision == _search.ConfigurationRevision && _filterText == _searchText ? _filteredEntries : null;
        _entries.Clear();
        _entries.AddRange(next);
        _baseState = TerminalDisplayState.Ready;
        InvalidateEntries(mappingChanged, reuseSearch);
        ClampScroll();
        if (previousFiltered != null && !SameDisplayMapping(previousFiltered, _filteredEntries)) BumpViewRevision();
    }

    /// <summary>Marks the view offline and clears stale entries.</summary>
    public void SetOffline()
    {
        _entries.Clear();
        _baseState = TerminalDisplayState.Offline;
        _scrollRow = 0;
        InvalidateEntries();
    }

    /// <summary>Updates the search query and scrolls back to the first row.</summary>
    public void SetSearchText(string? searchText)
    {
        var query = searchText ?? string.Empty;
        if (string.Equals(_searchText, query, StringComparison.Ordinal)) return;
        _searchText = query;
        _scrollRow = 0;
        BumpViewRevision();
    }

    /// <summary>Moves to an explicitly clamped first visible row.</summary>
    public void SetScroll(int row)
    {
        var clamped = Math.Max(0, Math.Min(row, GetMaxScroll()));
        if (clamped == _scrollRow) return;
        _scrollRow = clamped;
        BumpViewRevision(contentChanged: false);
    }

    /// <summary>Moves the first visible row by a clamped number of rows.</summary>
    public void ScrollBy(int rows) => SetScroll(_scrollRow + rows);

    /// <summary>Gets the number of rows the filtered results occupy.</summary>
    public int GetTotalRows() => (GetFilteredEntries(_searchText).Length + Columns - 1) / Columns;

    /// <summary>Gets <c>max(0, totalRows - visibleRows)</c>.</summary>
    public int GetMaxScroll() => Math.Max(0, GetTotalRows() - Rows);

    /// <summary>Gets the current view with fixed slot count and stable ordering.</summary>
    public StorageScreenPage GetPage()
    {
        var filtered = GetFilteredEntries(_searchText);
        if (_page != null) return _page;
        var maxScroll = Math.Max(0, (filtered.Length + Columns - 1) / Columns - Rows);
        _scrollRow = Math.Min(_scrollRow, maxScroll);
        var slotCount = Columns * Rows;
        var visible = filtered.Skip(_scrollRow * Columns).Take(slotCount).ToArray();
        var slots = new List<TerminalSlotView>(slotCount);
        for (var index = 0; index < slotCount; index++)
        {
            var group = index < visible.Length ? visible[index] : null;
            slots.Add(new TerminalSlotView(index, group));
        }

        var state = _baseState == TerminalDisplayState.Ready && filtered.Length == 0
            ? TerminalDisplayState.Empty
            : _baseState;
        return _page = new StorageScreenPage(state, _searchText, _scrollRow, maxScroll,
            _viewRevision, _contentRevision, _presentationRevision, slots, filtered);
    }

    /// <summary>Gets the page after recording the current presentation pipeline revision.</summary>
    public StorageScreenPage GetPage(long presentationRevision)
    {
        SetPresentationRevision(presentationRevision);
        return GetPage();
    }

    /// <summary>Shares the cached query result with input coloring, including render-before-input-callback order.</summary>
    public bool HasSearchResults(string? query) => GetFilteredEntries(query ?? string.Empty).Length > 0;

    private DisplayEntry[] GetFilteredEntries(string query)
    {
        if (!_filterDirty && _filterConfigurationRevision == _search.ConfigurationRevision &&
            string.Equals(_filterText, query, StringComparison.Ordinal)) return _filteredEntries;
        if (_filterConfigurationRevision >= 0 && _filterConfigurationRevision != _search.ConfigurationRevision)
        {
            BumpViewRevision();
        }

        if (_predicate == null || _filterConfigurationRevision != _search.ConfigurationRevision ||
            !string.Equals(_filterText, query, StringComparison.Ordinal))
        {
            _matches = new ConditionalWeakTable<SearchDocument, SearchMatch>();
            _predicate = _search.CreatePredicate(query);
        }
        // Each member is matched on its own, so the parts of an AND or a negation never come from different members.
        var predicate = _predicate;
        var filtered = _entries.Where(group => group.Members.Any(member =>
            _matches.GetValue(member.Document, document => new SearchMatch(predicate(document))).Matches)).ToArray();
        _filteredEntries = filtered;
        _filterText = query;
        _filterConfigurationRevision = _search.ConfigurationRevision;
        _filterDirty = false;
        _page = null;
        return filtered;
    }

    private sealed class SearchMatch
    {
        internal SearchMatch(bool matches) => Matches = matches;
        internal bool Matches { get; }
    }

    private void InvalidateEntries(bool mappingChanged = true, bool reuseSearch = false)
    {
        if (!reuseSearch) _predicate = null;
        _filterDirty = true;
        _filteredEntries = Array.Empty<DisplayEntry>();
        if (mappingChanged) BumpViewRevision();
        else _page = null;
    }

    private void BumpViewRevision(bool contentChanged = true)
    {
        _viewRevision = checked(_viewRevision + 1);
        if (contentChanged) _contentRevision = checked(_contentRevision + 1);
        _page = null;
    }

    private static bool SameDisplayMapping(IReadOnlyList<DisplayEntry> left, IReadOnlyList<DisplayEntry> right)
    {
        if (left.Count != right.Count) return false;
        for (var groupIndex = 0; groupIndex < left.Count; groupIndex++)
        {
            var leftGroup = left[groupIndex];
            var rightGroup = right[groupIndex];
            if (!string.Equals(leftGroup.Id, rightGroup.Id, StringComparison.Ordinal) ||
                leftGroup.Members.Count != rightGroup.Members.Count) return false;
            for (var memberIndex = 0; memberIndex < leftGroup.Members.Count; memberIndex++)
            {
                var leftMember = leftGroup.Members[memberIndex];
                var rightMember = rightGroup.Members[memberIndex];
                if (leftMember.Serial != rightMember.Serial || !Equals(leftMember.Key, rightMember.Key) ||
                    !SamePresentation(leftMember, rightMember)) return false;
            }
        }

        return true;
    }

    private static bool SamePresentation(TerminalEntry left, TerminalEntry right) =>
        string.Equals(left.DisplayName, right.DisplayName, StringComparison.Ordinal) &&
        string.Equals(left.SpriteKey, right.SpriteKey, StringComparison.Ordinal) &&
        left.SpriteWidth == right.SpriteWidth && left.SpriteHeight == right.SpriteHeight &&
        left.Document.HasSameContent(right.Document);

    private static TerminalSearchService CreateDefaultSearch() =>
        new(SearchMatcherRegistry.CreateWithBuiltInFields(), new SearchConfiguration());

    private void ClampScroll()
    {
        var row = Math.Min(_scrollRow, GetMaxScroll());
        if (row != _scrollRow) _page = null;
        _scrollRow = row;
    }
}
