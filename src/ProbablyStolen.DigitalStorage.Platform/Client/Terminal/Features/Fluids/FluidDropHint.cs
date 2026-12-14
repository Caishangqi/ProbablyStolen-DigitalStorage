using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>One line of a drop hint in one color.</summary>
internal readonly struct HintLine
{
    internal HintLine(string text, RenderHandler.ColorPalette color) => (Text, Color) = (text, color);

    internal string Text { get; }
    internal RenderHandler.ColorPalette Color { get; }
}

/// <summary>
/// What a held liquid container does over the terminal grid: <see cref="Left"/> replaces the item store line when a
/// release fills the container instead, and <see cref="Right"/> says what a right click pours, its first line naming the
/// button.
/// </summary>
internal sealed class FluidDragHint
{
    internal FluidDragHint(HintLine? left, IReadOnlyList<HintLine>? right) => (Left, Right) = (left, right);

    internal HintLine? Left { get; }
    internal IReadOnlyList<HintLine>? Right { get; }
}

/// <summary>
/// The tooltip beside the pointer while liquid is poured into the terminal or filled out of it: what moves, the
/// requested and largest amounts, and why nothing would move.
/// </summary>
internal static class FluidDropHint
{
    /// <summary>Builds the hint of a bucket card dragged onto a container.</summary>
    internal static RichText Build(ModText text, FluidDropPreview preview, long requested, long max) =>
        Compose(Moved(preview)
            ? Planned(text, preview, text.Get("fluid_drop_fill", Format(preview.Amount), Format(requested), Format(max)))
            : new[] { Reason(text, preview) });

    /// <summary>Builds the hint of a container the terminal will not fill.</summary>
    internal static RichText Refused(ModText text, ContainerRefusal refusal) => Compose(new[] { RefusedLine(text, refusal) });

    /// <summary>The right click lines of a held container: the planned pour and its dilution warnings.</summary>
    internal static IReadOnlyList<HintLine> PourLines(ModText text, FluidDropPreview preview, long requested, long max) =>
        Moved(preview)
            ? Planned(text, preview, text.Get("fluid_drop_deposit", Format(preview.Amount), Format(requested), Format(max)))
            : new[] { Reason(text, preview) };

    /// <summary>The release line of a held container over a bucket card: what topping it up would take.</summary>
    internal static HintLine FillLine(ModText text, FluidDropPreview preview) => Moved(preview)
        ? new HintLine(text.Get("fluid_drop_top_up", Format(preview.Amount)), RenderHandler.ColorPalette.LightGreen)
        : Reason(text, preview);

    /// <summary>The right click line of a held group: each container pours in turn.</summary>
    internal static IReadOnlyList<HintLine> GroupLine(ModText text, int containers) =>
        new[] { new HintLine(text.Get("fluid_drop_group", containers), RenderHandler.ColorPalette.LightGray) };

    /// <summary>The line of a container the terminal will not pour into or fill.</summary>
    internal static HintLine RefusedLine(ModText text, ContainerRefusal refusal) =>
        new(text.Get(RefusalKey(refusal)), RenderHandler.ColorPalette.Red);

    private static bool Moved(FluidDropPreview preview) => preview.Outcome == FluidTransferOutcome.Moved && preview.Amount > 0;

    private static HintLine Reason(ModText text, FluidDropPreview preview) =>
        new(text.Get(ReasonKey(preview.Outcome, preview.Reason)), RenderHandler.ColorPalette.Red);

    private static HintLine[] Planned(ModText text, FluidDropPreview preview, string line) =>
        new[] { new HintLine(line, RenderHandler.ColorPalette.LightGreen) }
            .Concat(preview.Reason == FluidStoreReason.DistributionQuota
                ? new[] { new HintLine(text.Get("fluid_reason_distribution_quota"), RenderHandler.ColorPalette.Yellow) }
                : System.Array.Empty<HintLine>())
            .Concat(preview.Warnings.Select(warning => new HintLine(text.Get("fluid_drop_dilution",
                NativeLiquid.DisplayName(warning.Key), Percent(warning.BeforePartsPerMillion),
                Percent(warning.AfterPartsPerMillion)), RenderHandler.ColorPalette.Yellow)))
            .ToArray();

    private static RichText Compose(IReadOnlyList<HintLine> lines)
    {
        var builder = new RichTextBuilder(80);
        for (var index = 0; index < lines.Count; index++)
            builder.Add((index == 0 ? string.Empty : "\n") + lines[index].Text, lines[index].Color);
        return builder.Build();
    }

    /// <summary>Gets the text key of a container refusal.</summary>
    internal static string RefusalKey(ContainerRefusal refusal) => refusal switch
    {
        ContainerRefusal.NotOwned => "fluid_container_not_owned",
        ContainerRefusal.Filter => "fluid_container_filter",
        ContainerRefusal.Wine => "fluid_container_wine",
        ContainerRefusal.Dropper => "fluid_container_dropper",
        ContainerRefusal.Pipette => "fluid_container_pipette",
        ContainerRefusal.Gone => "fluid_container_gone",
        _ => "fluid_container_none",
    };

    /// <summary>Gets the text key saying why a transfer moved nothing or less than asked.</summary>
    internal static string ReasonKey(FluidTransferOutcome outcome, FluidStoreReason reason) => outcome switch
    {
        FluidTransferOutcome.Moved or FluidTransferOutcome.Rejected => reason switch
        {
            FluidStoreReason.Mismatch => "fluid_reason_mismatch",
            FluidStoreReason.Capacity => "fluid_reason_capacity",
            FluidStoreReason.TypeLimit => "fluid_reason_type_limit",
            FluidStoreReason.DistributionQuota => "fluid_reason_distribution_quota",
            FluidStoreReason.BucketFull => "fluid_reason_bucket_full",
            FluidStoreReason.ReadOnly => "fluid_reason_read_only",
            FluidStoreReason.Empty => "fluid_reason_empty",
            FluidStoreReason.UnknownSlot => "fluid_reason_gone",
            FluidStoreReason.Refused => "fluid_reason_refused",
            FluidStoreReason.Uncertain => "fluid_reason_uncertain",
            FluidStoreReason.TargetFull => "fluid_reason_target_full",
            _ => "fluid_reason_nothing",
        },
        FluidTransferOutcome.Replan => "fluid_reason_replan",
        FluidTransferOutcome.Unavailable => "fluid_reason_unavailable",
        FluidTransferOutcome.Restored => "fluid_reason_restored",
        FluidTransferOutcome.Uncertain => "fluid_reason_uncertain",
        FluidTransferOutcome.Busy or FluidTransferOutcome.Duplicate => "fluid_reason_busy",
        _ => "fluid_reason_nothing",
    };

    /// <summary>Formats microlitres the way the terminal labels them.</summary>
    internal static string Format(long amount) => KeyType.Fluids().FormatAmount(amount, AmountFormat.Full);

    private static string Percent(int partsPerMillion) =>
        (partsPerMillion / 10_000d).ToString("0.#", CultureInfo.InvariantCulture) + "%";
}
