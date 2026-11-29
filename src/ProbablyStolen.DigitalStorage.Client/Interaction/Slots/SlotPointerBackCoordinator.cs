using System;

namespace ProbablyStolen.DigitalStorage.Client.Interaction.Slots;

/// <summary>Lets back cancel the innermost pointer interaction of a slot grid before it closes a page.</summary>
public sealed class SlotPointerBackCoordinator
{
    private readonly SlotGestureArbiter _pointer;
    private readonly SlotSelection _selection;

    /// <summary>Creates a coordinator for one slot grid.</summary>
    public SlotPointerBackCoordinator(SlotGestureArbiter pointer, SlotSelection selection)
    {
        _pointer = pointer ?? throw new ArgumentNullException(nameof(pointer));
        _selection = selection ?? throw new ArgumentNullException(nameof(selection));
    }

    /// <summary>Gets whether a press or a marquee is active.</summary>
    public bool HasActiveGesture => _pointer.IsPressed || _selection.IsMarqueeActive;

    /// <summary>Cancels an active press or marquee and reports whether back consumed it.</summary>
    public bool Cancel()
    {
        var pressed = _pointer.CancelForBack();
        var marquee = _selection.CancelMarquee();
        return pressed || marquee;
    }
}
