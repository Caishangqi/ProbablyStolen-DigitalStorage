using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>The controls of one row in a <see cref="UiListView{TKey,TItem,TView}"/>.</summary>
internal interface IUiListRow
{
    RectTransform Rect { get; }

    void SetWidth(float width);
}

/// <summary>
/// A scrolling list that keeps the controls of a row for as long as its key stays in the list. Like Unity's ListView it
/// separates creating a row from binding data to it; rows are matched by key, not by position.
/// </summary>
internal sealed class UiListView<TKey, TItem, TView> where TKey : notnull where TView : class, IUiListRow
{
    private readonly UiScrollView _view;
    private readonly float _width;
    private readonly float _rowHeight;
    private readonly float _gap;
    private readonly int _visibleRows;
    private readonly RectTransform? _emptyNote;
    private readonly Func<TItem, TKey> _keyOf;
    private readonly Func<RectTransform, TView> _makeItem;
    private readonly Action<TView, TItem> _bindItem;
    private readonly Action<TView> _unbindItem;
    private readonly Dictionary<TKey, TView> _rows = new();
    private IReadOnlyList<TKey> _order = Array.Empty<TKey>();
    private float _rowWidth;

    /// <param name="view">The scroll view, empty but for <paramref name="emptyNote"/>.</param>
    /// <param name="width">The width of the scroll view.</param>
    /// <param name="rowHeight">The height every row has.</param>
    /// <param name="gap">The gap between rows.</param>
    /// <param name="visibleRows">The rows shown without scrolling.</param>
    /// <param name="emptyNote">What the list shows without rows, or null.</param>
    /// <param name="keyOf">Gets the key of an item; unique in the list.</param>
    /// <param name="makeItem">Creates the controls of a row under the given parent.</param>
    /// <param name="bindItem">Writes an item to a row's controls; runs again whenever the items are set.</param>
    /// <param name="unbindItem">Stops a row from reporting input before it is destroyed.</param>
    internal UiListView(UiScrollView view, float width, float rowHeight, float gap, int visibleRows, RectTransform? emptyNote,
        Func<TItem, TKey> keyOf, Func<RectTransform, TView> makeItem, Action<TView, TItem> bindItem, Action<TView> unbindItem)
    {
        _view = view;
        _width = width;
        _rowHeight = rowHeight;
        _gap = gap;
        _visibleRows = visibleRows;
        _emptyNote = emptyNote;
        _keyOf = keyOf;
        _makeItem = makeItem;
        _bindItem = bindItem;
        _unbindItem = unbindItem;
        _rowWidth = RuleCardWidgets.ConfigureListScroll(view, width, gap, overflows: false);
    }

    /// <summary>Gets how far the list is scrolled from its top.</summary>
    internal float ScrollOffset => ListScroll.Offset(_view.Scroll);

    /// <summary>
    /// Shows items: creates rows for new keys, removes rows whose key is gone and binds the others again. When a new row
    /// cannot be created, the list stays as it was.
    /// </summary>
    internal void SetItems(IReadOnlyList<TItem> items)
    {
        var keys = items.Select(_keyOf).ToArray();
        var diff = KeyedListDiff<TKey>.Compare(_order, keys);
        var added = Create(diff.Added, items, keys);

        foreach (var key in diff.Removed) Remove(key);
        foreach (var pair in added) _rows.Add(pair.Key, pair.Value);
        _order = keys;
        if (diff.OrderChanged) Place();

        var gutter = RuleCardWidgets.SetListGutter(_view.Scroll, _view.Viewport, keys.Length > _visibleRows);
        var resized = !Mathf.Approximately(_rowWidth, _width - gutter);
        _rowWidth = _width - gutter;
        for (var index = 0; index < keys.Length; index++)
        {
            var row = _rows[keys[index]];
            var isNew = added.ContainsKey(keys[index]);
            if (resized || isNew) row.SetWidth(_rowWidth);
            if (!isNew) _bindItem(row, items[index]);
        }

        if (_emptyNote != null) _emptyNote.gameObject.SetActive(keys.Length == 0);
        // A shorter list may no longer reach the offset it was scrolled to.
        if (diff.Removed.Count > 0) ScrollBackTo(ScrollOffset);
    }

    /// <summary>Scrolls to an offset from the top, or as far as the rows reach.</summary>
    internal void ScrollBackTo(float offset) => ListScroll.Restore(_view.Scroll, offset);

    /// <summary>Scrolls just far enough to show a row whole.</summary>
    internal void ScrollTo(TKey key)
    {
        for (var index = 0; index < _order.Count; index++)
            if (EqualityComparer<TKey>.Default.Equals(_order[index], key))
                ListScroll.Restore(_view.Scroll, ScrollOffset, index * (_rowHeight + _gap), _rowHeight);
    }

    private Dictionary<TKey, TView> Create(IReadOnlyList<int> positions, IReadOnlyList<TItem> items, TKey[] keys)
    {
        var added = new Dictionary<TKey, TView>();
        var content = _view.Content;
        var kept = content.childCount;
        try
        {
            foreach (var index in positions)
            {
                var row = _makeItem(content);
                added.Add(keys[index], row);
                _bindItem(row, items[index]);
            }
        }
        catch
        {
            foreach (var row in added.Values) _unbindItem(row);
            for (var index = content.childCount - 1; index >= kept; index--) UiStaging.Destroy(content.GetChild(index).gameObject);
            throw;
        }

        return added;
    }

    private void Remove(TKey key)
    {
        var row = _rows[key];
        _rows.Remove(key);
        // First, because hiding a focused input ends its edit.
        _unbindItem(row);
        // The row lives until the end of the frame; last, it takes no place among the others.
        row.Rect.SetAsLastSibling();
        UiStaging.Destroy(row.Rect.gameObject);
    }

    private void Place()
    {
        var first = _emptyNote == null ? 0 : 1;
        for (var index = 0; index < _order.Count; index++)
        {
            var rect = _rows[_order[index]].Rect;
            if (rect.GetSiblingIndex() != first + index) rect.SetSiblingIndex(first + index);
        }
    }
}
