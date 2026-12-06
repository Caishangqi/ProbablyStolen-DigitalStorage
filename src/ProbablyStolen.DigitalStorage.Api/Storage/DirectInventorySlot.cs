namespace ProbablyStolen.DigitalStorage.Api.Storage;

internal static class DirectInventorySlot
{
    internal static SlotMarker? Find(GameGridInventory destination, GameItem root, int units)
    {
        var original = new GridShapeBuilder(root.modifiedShape).shape;
        var slot = destination.TryFindOneValidInventorySlot(root, keepOrientation: true);
        if (slot != null && (!ReferenceEquals(slot.inventory, destination) || slot.targetItem != null ||
            PreservesTransform(original, slot.itemGridShape))) return slot;
        if (original.orientation == 0 && !original.flipped) return null;

        // The native search's keepOrientation path uses the unrotated, unflipped shape for empty grid cells.
        var shape = new GridShapeBuilder(original);
        for (var y = 0; y <= destination.inventoryShape.height - original.height; y++)
        {
            for (var x = 0; x <= destination.inventoryShape.width - original.width; x++)
            {
                var candidate = destination.TryInventorySlot(root, units, shape.SetPosition(x, y).shape, root.modifiedState);
                if (candidate != null && ReferenceEquals(candidate.inventory, destination) &&
                    ReferenceEquals(candidate.item, root) && candidate.targetItem == null && candidate.numTransfer >= units &&
                    PreservesTransform(original, candidate.itemGridShape)) return candidate;
            }
        }

        return null;
    }

    internal static bool PreservesTransform(GridShape original, GridShape? candidate) => candidate != null &&
        original.orientation == candidate.orientation && original.flipped == candidate.flipped;
}
