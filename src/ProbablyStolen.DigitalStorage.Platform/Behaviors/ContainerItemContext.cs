using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>Why a player's item cannot exchange contents with the network.</summary>
internal enum ContainerRefusal
{
    /// <summary>The container can take part.</summary>
    None = 0,

    /// <summary>The item holds nothing the network stores.</summary>
    NotContainer = 1,

    /// <summary>The player does not own the container, so the game would not let them pour it either.</summary>
    NotOwned = 2,

    /// <summary>The container has a filter, which would change what it receives.</summary>
    Filter = 3,

    /// <summary>A wine bottle, whose purity the game tracks by its own rules.</summary>
    Wine = 4,

    /// <summary>A dropper, which draws where other containers pour.</summary>
    Dropper = 5,

    /// <summary>A pipette, which the game does not set up as a liquid container.</summary>
    Pipette = 6,

    /// <summary>The container was destroyed, moved or changed since it was opened.</summary>
    Gone = 7,
}

/// <summary>
/// One player container and the inventory it sat in when opened, seen by the transfer service as an endpoint. Every
/// write checks the container is still that usable, owned container, then reads the result back.
/// </summary>
internal sealed class ContainerItemContext : IFluidEndpoint
{
    private readonly GameInventory? _inventory;

    /// <summary>Opens a container the strategy has already accepted.</summary>
    internal ContainerItemContext(GameItem item)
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
        FluidContainerItemStrategy.Judge(Item) == ContainerRefusal.None;

    /// <inheritdoc />
    public FluidMixture Read() => NativeLiquid.Read(Item);

    /// <inheritdoc />
    public long GetCapacity() => NativeLiquid.Capacity(Item);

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
