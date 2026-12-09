using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Turns the point where the target button is released into the grid it links: an item links the grid it lies in, a
/// grid links itself, and a window's frame links its only grid. Whether that grid may be a target is decided later.
/// </summary>
internal static class BusDropClassifier
{
    internal static GameInventory? Classify(PointerPoint pointer, Transform? ownWindow, Transform? ghost)
    {
        if (PointerElementResolver.Resolve(pointer, ownWindow, ghost, null, out var element) != PointerElementHit.Element) return null;
        return element switch
        {
            GameItemElement item when !item.IsDestroyed() => item.parentInventory,
            GameInventory grid => grid,
            PixelWindow window => VisibleInventoryScanner.SingleVisibleGrid(window),
            _ => null
        };
    }
}
