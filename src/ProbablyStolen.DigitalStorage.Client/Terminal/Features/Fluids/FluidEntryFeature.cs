using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>The fluid parts of the storage view: operation hints, the fluid badge and panel, and the drain button.</summary>
public static class FluidEntryFeature
{
    /// <summary>
    /// The operation hints of bucket cards: a card fills containers by dragging and is a sample on a fluid rule slot.
    /// </summary>
    public static readonly IReadOnlyList<string> Controls = new[]
    {
        "fluid_terminal_hint_fill", "fluid_terminal_hint_amount", "fluid_terminal_hint_sample",
    };

    /// <summary>Registers the operation hints, the fluid badge and panel, their tooltip stage and the drain button.</summary>
    /// <param name="registry">The registry; the storage view's right dock must be registered by freeze.</param>
    /// <param name="order">The drain button's position on the right rail.</param>
    /// <param name="platform">Describes and drains buckets.</param>
    public static void Register(TerminalRegistry registry, int order, IFluidEntryPlatform platform)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (platform == null) throw new ArgumentNullException(nameof(platform));
        registry.AddKeyTypeControls(KeyType.Fluids(), Controls);
        registry.AddAction(FluidDrainAction.Create(order, platform));
        registry.AddTooltipPanel(FluidDetailsTooltip.Panel);
        registry.AddTooltipBadge(FluidDetailsTooltip.Badge);
        registry.AddStorageStage(StorageStages.Shared(FluidDetailsTooltip.ContributorId,
            UiActionScope.View(TerminalRegistry.StorageTerminalName), new FluidDetailsTooltip(platform)));
    }
}
