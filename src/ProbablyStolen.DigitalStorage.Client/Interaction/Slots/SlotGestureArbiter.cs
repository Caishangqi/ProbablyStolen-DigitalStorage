using System;

namespace ProbablyStolen.DigitalStorage.Client.Interaction.Slots;

/// <summary>The physical pointer button pressed on a slot grid.</summary>
public enum SlotPointerButton
{
    /// <summary>Primary pointer button.</summary>
    Left,
    /// <summary>Secondary pointer button.</summary>
    Right,
    /// <summary>Middle pointer button.</summary>
    Middle
}

/// <summary>The action produced by one validated release on a slot grid.</summary>
public enum SlotGesture
{
    /// <summary>No action.</summary>
    None,
    /// <summary>Select the slot.</summary>
    Select,
    /// <summary>Open the slot configuration (double click).</summary>
    Configure,
    /// <summary>Delete the slot content.</summary>
    Delete,
    /// <summary>Clear only the slot's link (Shift + right click), where the grid offers links.</summary>
    ClearLink,
    /// <summary>Copy the slot content to the nearest free slot.</summary>
    Duplicate,
    /// <summary>Move the slot content to another slot or swap it.</summary>
    Move
}

/// <summary>Conditions under which a slot grid may take pointer input.</summary>
public readonly struct SlotInputGate
{
    /// <summary>Creates a gate.</summary>
    /// <param name="visibleAndTopmost">The grid is shown and nothing covers the pointer.</param>
    /// <param name="sessionActive">The page still edits its own target.</param>
    /// <param name="nativeDrag">A native item drag is in progress.</param>
    /// <param name="conflictingButtons">Another pointer button is held.</param>
    public SlotInputGate(bool visibleAndTopmost, bool sessionActive, bool nativeDrag, bool conflictingButtons)
    {
        VisibleAndTopmost = visibleAndTopmost;
        SessionActive = sessionActive;
        NativeDrag = nativeDrag;
        ConflictingButtons = conflictingButtons;
    }

    /// <summary>Gets whether the grid is shown and topmost.</summary>
    public bool VisibleAndTopmost { get; }

    /// <summary>Gets whether the page session is active.</summary>
    public bool SessionActive { get; }

    /// <summary>Gets whether a native item drag is in progress.</summary>
    public bool NativeDrag { get; }

    /// <summary>Gets whether another pointer button is held.</summary>
    public bool ConflictingButtons { get; }

    /// <summary>Gets whether input is accepted.</summary>
    public bool IsOpen => VisibleAndTopmost && SessionActive && !NativeDrag && !ConflictingButtons;
}

/// <summary>
/// Turns presses, moves and releases on a slot grid into at most one gesture per release. The slot's content identity
/// and the page generation are captured at press time; if either changes before release, as after a redraw or a save
/// from elsewhere, the press is dropped so a stale click can never act on different content.
/// </summary>
public sealed class SlotGestureArbiter
{
    private readonly bool _offersClearLink;
    private readonly double _doubleClickSeconds;
    private SlotPointerButton _button;
    private int _slot = -1;
    private string? _identity;
    private int _generation;
    private bool _pressed;
    private bool _dragged;
    private int _lastClickSlot = -1;
    private string? _lastClickIdentity;
    private double _lastClickTime = double.NegativeInfinity;

    /// <summary>Creates an arbiter.</summary>
    /// <param name="offersClearLink">Whether Shift + right click clears a link instead of deleting.</param>
    /// <param name="doubleClickSeconds">The longest interval between the two clicks of a double click.</param>
    public SlotGestureArbiter(bool offersClearLink = false, double doubleClickSeconds = 0.35)
    {
        if (doubleClickSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(doubleClickSeconds));
        _offersClearLink = offersClearLink;
        _doubleClickSeconds = doubleClickSeconds;
    }

    /// <summary>Gets whether a press is active.</summary>
    public bool IsPressed => _pressed;

    /// <summary>Gets whether the active press became a drag.</summary>
    public bool IsDragging => _pressed && _dragged;

    /// <summary>Gets the active button.</summary>
    public SlotPointerButton Button => _button;

    /// <summary>Gets the slot the active press started on, or -1.</summary>
    public int SourceSlot => _pressed ? _slot : -1;

    /// <summary>Gets the content identity captured at press time; null for an empty slot.</summary>
    public string? Identity => _identity;

    /// <summary>Starts a press on a slot; an empty slot has a null identity and can be selected or configured but not dragged.</summary>
    public bool Press(SlotPointerButton button, int slot, string? identity, int generation, SlotInputGate gate)
    {
        Cancel();
        if (!gate.IsOpen || slot < 0) return false;
        _button = button;
        _slot = slot;
        _identity = identity;
        _generation = generation;
        _pressed = true;
        return true;
    }

    /// <summary>Marks a left press on a filled slot as a drag once the pointer leaves its source slot.</summary>
    public void Move(int slot)
    {
        if (_pressed && _button == SlotPointerButton.Left && _identity != null && slot != _slot) _dragged = true;
    }

    /// <summary>Completes the active press; later calls for the same release return <see cref="SlotGesture.None"/>.</summary>
    /// <param name="button">The released button.</param>
    /// <param name="slot">The slot under the pointer, or -1.</param>
    /// <param name="identity">The content identity now at the press slot for a drag, or at <paramref name="slot"/> otherwise.</param>
    /// <param name="generation">The current page generation.</param>
    /// <param name="gate">The current input conditions.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="time">The unscaled time of the release.</param>
    public SlotGesture Release(SlotPointerButton button, int slot, string? identity, int generation, SlotInputGate gate,
        bool shift, double time)
    {
        if (!_pressed) return SlotGesture.None;
        var dragged = _dragged;
        var source = _slot;
        var valid = _button == button && _generation == generation && gate.IsOpen &&
            string.Equals(_identity, identity, StringComparison.Ordinal) &&
            (dragged ? slot >= 0 && slot != source : slot == source);
        var pressButton = _button;
        Cancel();
        if (!valid)
        {
            if (dragged) ForgetClick();
            return SlotGesture.None;
        }

        switch (pressButton)
        {
            case SlotPointerButton.Left when dragged:
                ForgetClick();
                return SlotGesture.Move;
            case SlotPointerButton.Left:
                if (slot == _lastClickSlot && string.Equals(identity, _lastClickIdentity, StringComparison.Ordinal) &&
                    time - _lastClickTime <= _doubleClickSeconds)
                {
                    ForgetClick();
                    return SlotGesture.Configure;
                }

                _lastClickSlot = slot;
                _lastClickIdentity = identity;
                _lastClickTime = time;
                return SlotGesture.Select;
            case SlotPointerButton.Right:
                return shift && _offersClearLink ? SlotGesture.ClearLink : SlotGesture.Delete;
            default:
                return SlotGesture.Duplicate;
        }
    }

    /// <summary>Cancels an active press when back consumes this interaction layer.</summary>
    public bool CancelForBack()
    {
        var consumed = _pressed;
        Cancel();
        return consumed;
    }

    /// <summary>Cancels the active press; a pending first click of a double click is kept.</summary>
    public void Cancel()
    {
        _pressed = false;
        _dragged = false;
        _slot = -1;
        _identity = null;
    }

    private void ForgetClick()
    {
        _lastClickSlot = -1;
        _lastClickIdentity = null;
        _lastClickTime = double.NegativeInfinity;
    }
}
