using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using TMPro;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>
/// Confirms throwing away the selected buckets. The panel lists each bucket that is still there with its volume and
/// contents, then the total; more than a litre in all needs the confirm button held. The liquid is destroyed, not
/// dropped, and each bucket's partition stays.
/// </summary>
internal sealed class FluidDrainConfirmScreen : SubScreen
{
    private const float HoldSeconds = 1.2f;
    private readonly FluidActionPort _port;
    private readonly IReadOnlyList<FluidBucketKey> _buckets;
    private string? _result;

    internal FluidDrainConfirmScreen(TerminalWindowHost window, FluidActionPort port, IReadOnlyList<FluidBucketKey> buckets)
        : base(window)
    {
        _port = port ?? throw new ArgumentNullException(nameof(port));
        _buckets = buckets ?? throw new ArgumentNullException(nameof(buckets));
    }

    /// <inheritdoc />
    public override string ScreenId => FluidEntryFeature.DrainScreenId;

    internal override float MinimumContentWidth => 384f;
    internal override bool FitsContentHeight => true;

    internal override SubScreen CreateLayoutPage() => new FluidDrainConfirmScreen(Window, _port, _buckets) { _result = _result };

    protected override bool BuildContent(UiComposition builder)
    {
        var text = Window.Text;
        var width = 384f;
        var present = _buckets.Select(key => (Key: key, Detail: _port.Describe(key))).Where(pair => pair.Detail != null)
            .Select(pair => (pair.Key, Detail: pair.Detail!)).ToArray();
        var total = present.Aggregate(0L, (sum, pair) => checked(sum + pair.Detail.Bucket.Contents.Total));
        var hold = total > FluidKeys.Litre;

        MachinerySection.BeginPanel(builder, text.Get("fluid_drain_title"), width);
        MachinerySection.BeginIntake(builder, MachinerySection.IntakeInner(width));
        foreach (var (_, detail) in present)
            Wrap(builder.AddLabel(Line(text, detail)), MachinerySection.IntakeInner(width) - 2 * MachineryBox.RecessInset);
        if (present.Length == 0) Wrap(builder.AddLabel(text.Get("fluid_drain_nothing")), MachinerySection.IntakeInner(width));
        builder.End();
        Wrap(builder.AddLabel(text.Get("fluid_drain_total", present.Length, FluidDropHint.Format(total))), width);
        var confirm = builder.AddPointerButton(text.Get(hold ? "fluid_drain_hold" : "fluid_drain_confirm"),
            hold ? () => { } : () => Drain(present.Select(pair => pair.Key).ToArray()));
        TerminalControls.SetSize(confirm, width, 32f);
        confirm.SetInteractable(present.Length > 0);
        if (hold)
        {
            confirm.Root.AddComponent<HoldToConfirm>()
                .Initialize(HoldSeconds, () => Drain(present.Select(pair => pair.Key).ToArray()));
        }

        builder.End();
        var status = builder.AddLabel(_result ?? text.Get(hold ? "fluid_drain_hold_hint" : "fluid_drain_hint"));
        Wrap(status, width);
        return true;
    }

    private void Drain(IReadOnlyList<FluidBucketKey> keys)
    {
        if (keys.Count == 0) return;
        var result = _port.Drain(keys.Select(key => key.ToTarget()).ToArray());
        _result = Window.Text.Get(result.Failed == 0 ? "fluid_drain_done" : "fluid_drain_partial", result.Drained, result.Failed);
        RefreshContent();
    }

    private static string Line(ModText text, FluidBucketDetail detail)
    {
        var contents = detail.Bucket.Contents;
        var parts = string.Join(", ", contents.Keys.OrderByDescending(contents.Get).Select(key =>
            text.Get("fluid_drain_part", NativeLiquid.DisplayName(key),
                (contents.Get(key) * 100d / Math.Max(1L, contents.Total)).ToString("0.##", CultureInfo.InvariantCulture))));
        return text.Get("fluid_drain_line", StorageService.BucketName(detail.Bucket), FluidDropHint.Format(contents.Total), parts);
    }

    private static void Wrap(UiText label, float width)
    {
        if (label.Text != null)
        {
            label.Text.fontSize = 14f;
            label.Text.enableWordWrapping = true;
            label.Text.overflowMode = TextOverflowModes.Overflow;
        }

        TerminalControls.SetSize(label, width, -1f);
    }
}
