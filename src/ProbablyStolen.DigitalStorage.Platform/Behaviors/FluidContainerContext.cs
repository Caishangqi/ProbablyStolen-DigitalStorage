using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>
/// One player liquid container and the inventory it sat in when opened, seen by the transfer service as an endpoint.
/// Every write checks the container is still that usable, owned container, then reads the result back.
/// </summary>
internal sealed class FluidContainerContext : IFluidEndpoint, IFluidReceiveEndpoint
{
    private readonly GameInventory? _inventory;

    /// <summary>Opens a container the strategy has already accepted.</summary>
    internal FluidContainerContext(GameItem item)
    {
        Item = item ?? throw new ArgumentNullException(nameof(item));
        _inventory = item.parentInventory;
    }

    /// <summary>Gets the container.</summary>
    internal GameItem Item { get; }

    /// <summary>Gets the inventory the container sat in when it was opened.</summary>
    internal GameInventory? Inventory => _inventory;

    /// <summary>Gets whether the container is still in place and still one the player may pour.</summary>
    internal bool IsCurrent =>
        ReferenceEquals(Item.parentInventory, _inventory) && !(Item is GameItemElement element && element.IsDestroyed()) &&
        FluidContainerItemStrategy.Instance.Judge(Item) == ContainerRefusal.None;

    /// <inheritdoc />
    public FluidMixture Read() => NativeLiquid.Read(Item);

    /// <inheritdoc />
    public long GetCapacity() => NativeLiquid.Capacity(Item);

    /// <inheritdoc />
    public FluidReceivePreview PreviewReceive(FluidMixture incoming) => NativeLiquid.PreviewFilter(Item, incoming);

    /// <inheritdoc />
    public bool ApplyReceive(FluidMixture incoming, FluidReceivePreview preview) =>
        IsCurrent && NativeLiquid.ApplyFilter(Item, preview);

    /// <inheritdoc />
    public FluidWriteOutcome Write(FluidMixture next)
    {
        if (next == null) throw new ArgumentNullException(nameof(next));
        if (!IsCurrent || !NativeLiquid.Write(Item, next)) return FluidWriteOutcome.Refused;
        // The game's liquid refresh leaves the sprite of a dragged item alone, while a native pour refreshes both
        // containers outright; the container here is often the one being dragged onto the terminal.
        SpriteHelper.UpdateWaterContainerSprite(Item);
        WaterHelper.UpdateWaterBottleSound(Item);
        return NativeLiquid.Read(Item).SameAmounts(next) ? FluidWriteOutcome.Written : FluidWriteOutcome.Mismatch;
    }
}
