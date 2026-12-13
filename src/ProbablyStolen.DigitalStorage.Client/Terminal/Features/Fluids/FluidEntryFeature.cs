using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>The fluid parts of the storage view: the bucket place lines and the drain button with its page.</summary>
public static class FluidEntryFeature
{
    /// <summary>The drain confirmation page identifier.</summary>
    public const string DrainScreenId = "fluids.drain_confirm";

    /// <summary>Registers the tooltip stage, the drain button and the drain page's back button.</summary>
    /// <param name="registry">The registry; the storage view's right dock must be registered by freeze.</param>
    /// <param name="order">The drain button's position on the right rail.</param>
    /// <param name="platform">Describes buckets and creates the drain page.</param>
    public static void Register(TerminalRegistry registry, int order, IFluidEntryPlatform platform)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (platform == null) throw new ArgumentNullException(nameof(platform));
        registry.AddAction(FluidDrainAction.Create(order, platform));
        ScreenBackButton.Register(registry, DrainScreenId, StorageTerminalFeature.RightDockTitleKey);
        registry.AddStorageStage(StorageStages.Shared(FluidEntryTooltip.ContributorId,
            UiActionScope.View(TerminalRegistry.StorageTerminalName), new FluidEntryTooltip(platform)));
    }
}
