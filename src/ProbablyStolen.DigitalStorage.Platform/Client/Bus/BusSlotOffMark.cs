using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>Greys the slots of a grid that are off and marks them with a pause sign.</summary>
internal sealed class BusSlotOffMark
{
    private const float OffAlpha = 0.6f;
    private static readonly SlotDecoration[] Sign = { new("annotation_slot_off", 0xFFFFFF) };
    private readonly UiItemGrid _grid;
    private readonly SlotDecorationLayer _signs;

    internal BusSlotOffMark(UiItemGrid grid, IOBusWindow owner)
    {
        _grid = grid;
        _signs = new SlotDecorationLayer(grid, owner.ButtonIcons.Overlay, owner.WriteWarning);
    }

    internal void Set(int index, bool off)
    {
        _signs.Set(index, off ? Sign : Array.Empty<SlotDecoration>());
        if (_grid.Button(index)?.Root is not { } button) return;
        // Only the button is greyed, so the sign beside it stays bright.
        (button.GetComponent<CanvasGroup>() ?? button.AddComponent<CanvasGroup>()).alpha = off ? OffAlpha : 1f;
    }
}
