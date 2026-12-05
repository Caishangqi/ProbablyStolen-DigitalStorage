using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;

/// <summary>Whether a band adds the categories it covers or removes them.</summary>
public enum CategoryBandMode
{
    /// <summary>A left-button drag; releasing selects every available category in the band.</summary>
    Add,

    /// <summary>A right-button drag; releasing deselects every category in the band.</summary>
    Remove
}

/// <summary>The rows a drag covers, from the pressed row to the current one in either order.</summary>
public readonly struct CategoryBand
{
    internal CategoryBand(int anchor, int current, CategoryBandMode mode)
    {
        First = Math.Min(anchor, current);
        Last = Math.Max(anchor, current);
        Mode = mode;
    }

    /// <summary>Gets the first covered row.</summary>
    public int First { get; }

    /// <summary>Gets the last covered row.</summary>
    public int Last { get; }

    /// <summary>Gets what releasing does.</summary>
    public CategoryBandMode Mode { get; }

    /// <summary>Gets whether a row is covered.</summary>
    public bool Covers(int row) => row >= First && row <= Last;
}

/// <summary>
/// The selected categories and the pointer gestures that change them. A press that is released on its own row is a
/// click; moving to another row turns it into a band. Two right clicks close together clear everything. Times are
/// in seconds from any fixed origin, rows are indexes into the category list.
/// </summary>
public sealed class CategorySelection
{
    /// <summary>The longest gap between two right clicks that still clears the selection.</summary>
    public const double DoubleClickSeconds = 0.35;

    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private IReadOnlyList<TerminalCategory> _categories = Array.Empty<TerminalCategory>();
    private Gesture _gesture;
    private int _anchor;
    private int _current;
    private double _pressTime;
    private double? _lastRightClick;

    private enum Gesture { None, PendingLeft, PendingRight, BandAdd, BandRemove }

    /// <summary>Gets the ids of the selected categories.</summary>
    public IReadOnlyCollection<string> Selected => _selected;

    /// <summary>Gets the dragged band, or null while no band is dragged.</summary>
    public CategoryBand? Band => _gesture switch
    {
        Gesture.BandAdd => new CategoryBand(_anchor, _current, CategoryBandMode.Add),
        Gesture.BandRemove => new CategoryBand(_anchor, _current, CategoryBandMode.Remove),
        _ => null
    };

    /// <summary>Gets whether a press is held.</summary>
    public bool IsPressed => _gesture != Gesture.None;

    /// <summary>
    /// Replaces the category list. Selected categories that are gone or no longer available are deselected, and a held
    /// gesture is dropped because its rows may now name other categories. Returns whether the selection changed.
    /// </summary>
    public bool SetCategories(IReadOnlyList<TerminalCategory> categories)
    {
        _categories = categories ?? throw new ArgumentNullException(nameof(categories));
        _gesture = Gesture.None;
        var available = new HashSet<string>(categories.Where(category => category.IsAvailable).Select(category => category.Id),
            StringComparer.Ordinal);
        return _selected.RemoveWhere(id => !available.Contains(id)) > 0;
    }

    /// <summary>Restores a selection kept while the window was open; unknown or unavailable ids are skipped.</summary>
    public void Restore(IEnumerable<string> ids)
    {
        _selected.Clear();
        foreach (var id in ids ?? throw new ArgumentNullException(nameof(ids)))
        {
            if (_categories.Any(category => category.Id == id && category.IsAvailable)) _selected.Add(id);
        }
    }

    /// <summary>Gets whether a row is selected.</summary>
    public bool IsSelected(int row) => Category(row) is { } category && _selected.Contains(category.Id);

    /// <summary>Gets whether a row shows as selected, counting what the dragged band would do on release.</summary>
    public bool ShowsSelected(int row)
    {
        if (Band is { } band && band.Covers(row))
            return band.Mode == CategoryBandMode.Add && Category(row)?.IsAvailable == true;
        return IsSelected(row);
    }

    /// <summary>Starts a left press on a row. Ignored while another press is held.</summary>
    public void PressLeft(int row)
    {
        if (_gesture != Gesture.None || Category(row) == null) return;
        _gesture = Gesture.PendingLeft;
        _anchor = _current = row;
        _lastRightClick = null;
    }

    /// <summary>Starts a right press on a row. Ignored while another press is held.</summary>
    public void PressRight(int row, double time)
    {
        if (_gesture != Gesture.None || Category(row) == null) return;
        _gesture = Gesture.PendingRight;
        _anchor = _current = row;
        _pressTime = time;
    }

    /// <summary>Moves a held press to a row; leaving the pressed row starts a band. Returns whether the band changed.</summary>
    public bool DragTo(int row)
    {
        if (_gesture == Gesture.None || Category(row) == null) return false;
        if (_gesture is Gesture.PendingLeft or Gesture.PendingRight)
        {
            if (row == _anchor) return false;
            _gesture = _gesture == Gesture.PendingLeft ? Gesture.BandAdd : Gesture.BandRemove;
            _lastRightClick = null;
        }
        else if (row == _current)
        {
            return false;
        }

        _current = row;
        return true;
    }

    /// <summary>Ends a held press and applies it. Returns whether the selection changed.</summary>
    public bool Release()
    {
        var gesture = _gesture;
        _gesture = Gesture.None;
        switch (gesture)
        {
            case Gesture.PendingLeft:
                return Toggle(_anchor);
            case Gesture.PendingRight:
                if (_lastRightClick is { } last && _pressTime - last <= DoubleClickSeconds && _pressTime >= last)
                {
                    _lastRightClick = null;
                    return Clear();
                }

                _lastRightClick = _pressTime;
                return Category(_anchor) is { } category && _selected.Remove(category.Id);
            case Gesture.BandAdd:
                return ApplyBand(add: true);
            case Gesture.BandRemove:
                return ApplyBand(add: false);
            default:
                return false;
        }
    }

    /// <summary>Drops a held press without applying it, for example when the pointer is lost.</summary>
    public void Cancel() => _gesture = Gesture.None;

    /// <summary>Deselects everything. Returns whether anything was selected.</summary>
    public bool Clear()
    {
        if (_selected.Count == 0) return false;
        _selected.Clear();
        return true;
    }

    private bool Toggle(int row)
    {
        var category = Category(row);
        if (category == null || !category.IsAvailable) return false;
        if (!_selected.Remove(category.Id)) _selected.Add(category.Id);
        return true;
    }

    private bool ApplyBand(bool add)
    {
        var changed = false;
        for (var row = Math.Min(_anchor, _current); row <= Math.Max(_anchor, _current); row++)
        {
            var category = Category(row);
            if (category == null) continue;
            if (add) changed |= category.IsAvailable && _selected.Add(category.Id);
            else changed |= _selected.Remove(category.Id);
        }

        return changed;
    }

    private TerminalCategory? Category(int row) => row >= 0 && row < _categories.Count ? _categories[row] : null;
}
