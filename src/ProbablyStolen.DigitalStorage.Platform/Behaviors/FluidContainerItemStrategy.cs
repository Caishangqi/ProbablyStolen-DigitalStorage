using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>
/// Handles ordinary liquid containers and filter-equipped receivers. Wine, droppers and pipettes retain their native
/// direction or purity rules and are not handled by the terminal.
/// </summary>
internal sealed class FluidContainerItemStrategy : IContainerItemStrategy<FluidMixture, FluidContainerContext>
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
        NativeLiquid.Classify(item ?? throw new ArgumentNullException(nameof(item))) is NativeLiquidContainer.Usable or NativeLiquidContainer.Filter
            ? NativeLiquid.Read(item)
            : null;

    /// <inheritdoc />
    public FluidContainerContext? FindCarriedContext(GameItem item, out ContainerRefusal refusal)
    {
        refusal = Judge(item ?? throw new ArgumentNullException(nameof(item)));
        return refusal == ContainerRefusal.None ? new FluidContainerContext(item) : null;
    }

    /// <inheritdoc />
    public void PlayFillSound(GameItem item) => AudioHelper.PourWater();

    /// <inheritdoc />
    public void PlayEmptySound(GameItem item) => AudioHelper.PourWater();

    /// <inheritdoc />
    /// <remarks>Judged the way the game decides whether the player may pour it.</remarks>
    public ContainerRefusal Judge(GameItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        var kind = NativeLiquid.Classify(item);
        var usable = (kind == NativeLiquidContainer.Usable || kind == NativeLiquidContainer.Filter) &&
            WaterHelper.CanUseWaterContainer(item);
        return Judge(kind, usable);
    }

    /// <summary>Judges a container from its kind and whether the game lets the player use it.</summary>
    internal static ContainerRefusal Judge(NativeLiquidContainer kind, bool usable) => kind switch
    {
        NativeLiquidContainer.Usable => usable ? ContainerRefusal.None : ContainerRefusal.NotOwned,
        NativeLiquidContainer.Filter => usable ? ContainerRefusal.None : ContainerRefusal.NotOwned,
        NativeLiquidContainer.Wine => ContainerRefusal.Wine,
        NativeLiquidContainer.Dropper => ContainerRefusal.Dropper,
        NativeLiquidContainer.Pipette => ContainerRefusal.Pipette,
        _ => ContainerRefusal.NotContainer,
    };
}
