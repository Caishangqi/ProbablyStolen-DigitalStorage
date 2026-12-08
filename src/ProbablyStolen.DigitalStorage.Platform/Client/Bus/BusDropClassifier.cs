using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Turns the point where the target button is released into the grid it links: an item links the grid it lies in, a
/// grid links itself, and a window's frame links its only grid. Whether that grid may be a target is decided later.
/// </summary>
internal static class BusDropClassifier
{
    internal static GameInventory? Classify(PointerPoint pointer, Transform? ownWindow, Transform? ghost,
        LiveInventoryRegistry registry, IOBusKind kind)
    {
        if (PointerElementResolver.Resolve(pointer, ownWindow, ghost, null, out var element) != PointerElementHit.Element) return null;
        return element switch
        {
            GameItemElement item when !item.IsDestroyed() => item.parentInventory,
            GameInventory grid => grid,
            PixelWindow window => SingleGrid(window, registry, kind),
            _ => null
        };
    }

    // A window with several grids is ambiguous; the player opens the one they mean.
    private static GameInventory? SingleGrid(PixelWindow window, LiveInventoryRegistry registry, IOBusKind kind) =>
        window.parentItems is { Count: > 0 } && window.parentItems[0] is GameItem owner
            ? (Logistics.BusTargetResolver.OwnGrids(owner) is { Count: 1 } grids ? grids[0] : null)
            : TerminalDragTargetResolver.ResolveContainerInventory(window) ?? VisibleInventoryScanner.SingleVisibleGrid(window, registry, kind);
}
