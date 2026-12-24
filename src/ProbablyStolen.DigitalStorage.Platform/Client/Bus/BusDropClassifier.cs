using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Turns the point where the target button is released into the grid there and the item under the pointer, if any. An
/// item gives the grid it lies in, and a window's frame its only grid. What that links is decided later.
/// </summary>
internal static class BusDropClassifier
{
    internal static (GameInventory? Grid, GameItem? Item) Classify(PointerPoint pointer, Transform? ownWindow, Transform? ghost)
    {
        if (PointerElementResolver.Resolve(pointer, ownWindow, ghost, null, out var element) != PointerElementHit.Element) return default;
        return element switch
        {
            GameItemElement item when !item.IsDestroyed() => (item.parentInventory, item),
            GameInventory grid => (grid, null),
            PixelWindow window => (VisibleInventoryScanner.SingleVisibleGrid(window), null),
            _ => default
        };
    }
}
