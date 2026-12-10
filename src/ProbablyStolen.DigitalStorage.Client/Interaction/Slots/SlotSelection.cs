using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;

namespace ProbablyStolen.DigitalStorage.Client.Interaction.Slots;

/// <summary>The selected slots of one grid: a single click selects one slot, a marquee selects several.</summary>
public sealed class SlotSelection
{
    private readonly DragSelectionModel<int> _marquee = new();
    private readonly SortedSet<int> _selected = new();

    /// <summary>Gets the selected slots in ascending order.</summary>
    public IReadOnlyList<int> Selected => _selected.ToArray();

    /// <summary>Gets the number of selected slots.</summary>
    public int Count => _selected.Count;

    /// <summary>Gets the only selected slot, or -1 when none or several are selected.</summary>
    public int Single => _selected.Count == 1 ? _selected.Min : -1;

    /// <summary>Gets whether several slots are selected.</summary>
    public bool IsMultiple => _selected.Count > 1;

    /// <summary>Gets whether a marquee gesture is active.</summary>
    public bool IsMarqueeActive => _marquee.IsActive;

    /// <summary>Gets whether the slot is selected.</summary>
    public bool Contains(int slot) => _selected.Contains(slot);

    /// <summary>Selects exactly one slot.</summary>
    public void Select(int slot)
    {
        if (slot < 0) throw new ArgumentOutOfRangeException(nameof(slot));
        _marquee.Cancel();
        _selected.Clear();
        _selected.Add(slot);
    }

    /// <summary>Copies completed selections into a replacement body.</summary>
    public void Restore(SlotSelection source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (ReferenceEquals(this, source)) return;
        Clear();
        _selected.UnionWith(source._selected);
    }

    /// <summary>Clears the selection and any marquee.</summary>
    public void Clear()
    {
        _marquee.Cancel();
        _selected.Clear();
    }

    /// <summary>Starts a marquee on empty space; the previous selection is replaced as the rectangle grows.</summary>
    public bool BeginMarquee(PointerPoint origin, long revision)
    {
        _selected.Clear();
        return _marquee.Begin(origin, revision);
    }

    /// <summary>Updates the marquee against the current slot bounds; a layout from another revision cancels it.</summary>
    public IReadOnlyList<int> UpdateMarquee(PointerPoint current, IReadOnlyList<DragSelectionCandidate<int>> candidates, long revision)
    {
        if (!_marquee.IsActive) return Selected;
        var ids = _marquee.Update(current, candidates, revision);
        _selected.Clear();
        foreach (var id in ids) _selected.Add(id);
        return Selected;
    }

    /// <summary>Completes the marquee using the release position on the current layout.</summary>
    public IReadOnlyList<int> CompleteMarquee(PointerPoint current, IReadOnlyList<DragSelectionCandidate<int>> candidates,
        long revision)
    {
        if (!_marquee.IsActive) return Selected;
        var selected = UpdateMarquee(current, candidates, revision);
        _marquee.Complete(revision);
        return selected;
    }

    /// <summary>Cancels an active marquee and reports whether one was active; the selection is cleared.</summary>
    public bool CancelMarquee()
    {
        if (!_marquee.IsActive) return false;
        Clear();
        return true;
    }

    /// <summary>Drops selected slots that no longer satisfy <paramref name="keep"/>, as after a delete or redraw.</summary>
    public void Retain(Func<int, bool> keep)
    {
        if (keep == null) throw new ArgumentNullException(nameof(keep));
        _selected.RemoveWhere(slot => !keep(slot));
    }
}
