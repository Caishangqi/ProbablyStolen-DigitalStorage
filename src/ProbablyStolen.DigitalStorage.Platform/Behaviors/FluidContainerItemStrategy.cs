using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>
/// Handles the game's ordinary liquid containers. Filters, wine bottles, droppers and pipettes each carry rules of their
/// own in the game, so they stay refused until those rules are checked.
/// </summary>
internal sealed class FluidContainerItemStrategy : IContainerItemStrategy
{
    private FluidContainerItemStrategy()
    {
    }

    /// <summary>Gets the strategy.</summary>
    internal static FluidContainerItemStrategy Instance { get; } = new();

    /// <inheritdoc />
    public KeyType KeyType => KeyType.Fluids();

    /// <inheritdoc />
    public FluidMixture? GetContainedStack(GameItem item) =>
        NativeLiquid.Classify(item ?? throw new ArgumentNullException(nameof(item))) == NativeLiquidContainer.Usable
            ? NativeLiquid.Read(item)
            : null;

    /// <inheritdoc />
    public ContainerItemContext? FindCarriedContext(GameItem item, out ContainerRefusal refusal)
    {
        refusal = Judge(item ?? throw new ArgumentNullException(nameof(item)));
        return refusal == ContainerRefusal.None ? new ContainerItemContext(item) : null;
    }

    /// <inheritdoc />
    public void PlayFillSound(GameItem item) => AudioHelper.PourWater();

    /// <inheritdoc />
    public void PlayEmptySound(GameItem item) => AudioHelper.PourWater();

    /// <summary>Judges a container the way the game decides whether the player may pour it.</summary>
    internal static ContainerRefusal Judge(GameItem item)
    {
        var kind = NativeLiquid.Classify(item);
        return Judge(kind, kind == NativeLiquidContainer.Usable && WaterHelper.CanUseWaterContainer(item));
    }

    /// <summary>Judges a container from its kind and whether the game lets the player use it.</summary>
    internal static ContainerRefusal Judge(NativeLiquidContainer kind, bool usable) => kind switch
    {
        NativeLiquidContainer.Usable => usable ? ContainerRefusal.None : ContainerRefusal.NotOwned,
        NativeLiquidContainer.Wine => ContainerRefusal.Wine,
        NativeLiquidContainer.Filter => ContainerRefusal.Filter,
        NativeLiquidContainer.Dropper => ContainerRefusal.Dropper,
        NativeLiquidContainer.Pipette => ContainerRefusal.Pipette,
        _ => ContainerRefusal.NotContainer,
    };
}
