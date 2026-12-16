using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>
/// The right rail drain button. One click destroys the liquid in the selected buckets; the tooltip says it cannot be
/// undone. It shows only while every selected card is a bucket, so a mixed selection never offers to throw items away.
/// </summary>
public static class FluidDrainAction
{
    /// <summary>The rail action identifier.</summary>
    public const string ActionId = "fluids.drain";

    /// <summary>The icon.</summary>
    public const string IconKey = "button_drain";

    /// <summary>The tooltip.</summary>
    public const string TooltipKey = "fluid_drain_tip";

    /// <summary>Gets the selected buckets, or an empty list unless every selected card is a bucket.</summary>
    public static IReadOnlyList<FluidBucketKey> SelectedBuckets(TerminalContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        var keys = context.Selection.SelectMany(group => group.Members).Select(member => member.Key).ToArray();
        return keys.Length > 0 && keys.All(key => key is FluidBucketKey)
            ? keys.Cast<FluidBucketKey>().Distinct().ToArray()
            : Array.Empty<FluidBucketKey>();
    }

    /// <summary>Gets the status line a drain ends with.</summary>
    public static string MessageKey(FluidDrainCount count) =>
        !count.Ran ? "fluid_drain_busy"
        : count.Uncertain > 0 ? "fluid_drain_protected"
        : count.Failed > 0 ? "fluid_drain_partial"
        : count.Drained > 0 ? "fluid_drain_done"
        : "fluid_drain_nothing";

    internal static UiDockAction Create(int order, IFluidEntryPlatform platform)
    {
        var appearance = new UiActionAppearance(IconKey, TooltipKey);
        return new UiDockAction(ActionId, order, UiActionPlacement.Rail(TerminalRailSide.Right),
            UiActionScope.View(TerminalRegistry.StorageTerminalName), context => SelectedBuckets(context).Count > 0,
            _ => appearance,
            context =>
            {
                var buckets = SelectedBuckets(context);
                if (buckets.Count == 0) return;
                var count = platform.Drain(context.Window, buckets);
                context.Commands.ClearSelection();
                context.Commands.ShowMessage(MessageKey(count));
            });
    }
}
