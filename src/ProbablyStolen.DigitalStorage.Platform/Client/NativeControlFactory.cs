using System;
using TMPro;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Creates game controls whose PixelElement handlers participate in Machinery layout and native input.</summary>
internal static class NativeControlFactory
{
    internal static MachineryButton Button(string? label, Action press, int width = -1, int height = -1) =>
        Require(new MachineryButton(label, press, width, height));

    internal static MachineryText Text(string? label = null, HorizontalAlignmentOptions alignment = HorizontalAlignmentOptions.Center) =>
        Require(new MachineryText(label, alignment: alignment, uppercase: false));

    internal static MachineryProgressBar ProgressBar() => Require(new MachineryProgressBar());

    internal static MachineryIntake Recess(PixelElement content, bool vents = false) =>
        Require(new MachineryIntake(content, vents: vents, styleInventories: false));

    internal static MachineryStack Column(params PixelElement[] elements) => Require(MachineryStack.Vertical(elements));

    internal static MachineryStack Row(params PixelElement[] elements) => Require(MachineryStack.Horizontal(elements));

    private static T Require<T>(T control) where T : PixelElement
    {
        if (control.handler == null) throw new InvalidOperationException($"Cannot build '{typeof(T).Name}': the native handler is missing.");
        if (control.rectTransform != null) return control;
        UiStaging.Destroy(control.handler.gameObject);
        throw new InvalidOperationException($"Cannot build '{typeof(T).Name}': the native RectTransform is missing.");
    }
}
