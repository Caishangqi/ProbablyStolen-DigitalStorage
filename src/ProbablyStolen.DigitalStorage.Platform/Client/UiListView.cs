using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>The controls of one row in a <see cref="UiListView{TKey,TItem}"/>.</summary>
internal interface IUiListRow<in TItem>
{
    RectTransform Rect { get; }

    void SetWidth(float width);

    /// <summary>Writes an item to the controls; runs again whenever the items are set, and keeps text being typed.</summary>
    void Bind(TItem item);

    /// <summary>Stops the row from reporting input before it is destroyed.</summary>
    void Unbind();
}

/// <summary>
/// A scrolling list that keeps the controls of a row for as long as its key stays in the list. Like Unity's ListView it
/// separates creating a row from binding data to it; rows are matched by key, not by position.
/// </summary>
internal sealed class UiListView<TKey, TItem> where TKey : notnull
{
    private const float RowHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;
    private readonly UiScrollView _view;
    private readonly float _width;
    private readonly float _gap;
    private readonly int _visibleRows;
    private readonly Func<TItem, TKey> _keyOf;
    private readonly Func<RectTransform, IUiListRow<TItem>> _makeItem;
    private readonly Dictionary<TKey, IUiListRow<TItem>> _rows = new();
    private IReadOnlyList<TKey> _order = Array.Empty<TKey>();
    private float _rowWidth;

    /// <summary>Adds the list, without rows yet, to a page being built.</summary>
    /// <param name="builder">The builder of the page content.</param>
    /// <param name="width">The width of the list box.</param>
    /// <param name="gap">The gap between rows.</param>
    /// <param name="visibleRows">The rows shown without scrolling; the list keeps this height.</param>
    /// <param name="styleEmptyNote">Styles the note shown without rows for a width, or null for a list without one.</param>
    /// <param name="keyOf">Gets the key of an item; unique in the list.</param>
    /// <param name="makeItem">Creates the controls of a row under the given parent.</param>
    internal UiListView(UiComposition builder, float width, float gap, int visibleRows, Action<UiText, float>? styleEmptyNote,
        Func<TItem, TKey> keyOf, Func<RectTransform, IUiListRow<TItem>> makeItem)
    {
        _width = width - 2 * RuleCardWidgets.ListPadding;
        _gap = gap;
        _visibleRows = visibleRows;
        _keyOf = keyOf;
        _makeItem = makeItem;
        RuleCardWidgets.BeginListBox(builder, gap, width);
        _view = builder.BeginScroll(visibleRows * (RowHeight + gap) - gap);
        if (styleEmptyNote != null)
        {
            EmptyNote = builder.AddLabel(string.Empty);
            styleEmptyNote(EmptyNote, _width);
        }

        builder.End();
        builder.End();
        _rowWidth = RuleCardWidgets.ConfigureListScroll(_view, _width, gap, overflows: false);
    }

    /// <summary>Gets the note shown while the list has no rows, or null.</summary>
    internal UiText? EmptyNote { get; }

    /// <summary>Gets the scroll view, for telling whether a press started in the list.</summary>
    internal RectTransform Rect => _view.Rect;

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
            if (!isNew) row.Bind(items[index]);
        }

        EmptyNote?.SetVisible(keys.Length == 0);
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
                ListScroll.Restore(_view.Scroll, ScrollOffset, index * (RowHeight + _gap), RowHeight);
    }

    private Dictionary<TKey, IUiListRow<TItem>> Create(IReadOnlyList<int> positions, IReadOnlyList<TItem> items, TKey[] keys)
    {
        var added = new Dictionary<TKey, IUiListRow<TItem>>();
        var content = _view.Content;
        var kept = content.childCount;
        try
        {
            foreach (var index in positions)
            {
                var row = _makeItem(content);
                added.Add(keys[index], row);
                row.Bind(items[index]);
            }
        }
        catch
        {
            foreach (var row in added.Values) row.Unbind();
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
        row.Unbind();
        // The row lives until the end of the frame; last, it takes no place among the others.
        row.Rect.SetAsLastSibling();
        UiStaging.Destroy(row.Rect.gameObject);
    }

    private void Place()
    {
        var first = EmptyNote == null ? 0 : 1;
        for (var index = 0; index < _order.Count; index++)
        {
            var rect = _rows[_order[index]].Rect;
            if (rect.GetSiblingIndex() != first + index) rect.SetSiblingIndex(first + index);
        }
    }
}
