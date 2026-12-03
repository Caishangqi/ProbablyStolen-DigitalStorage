using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>
/// The icon and tooltip of a button, resolved by the platform.
/// </summary>
public sealed class ButtonAppearance
{
    /// <summary>Creates an appearance.</summary>
    /// <param name="iconKey">The icon resource key.</param>
    /// <param name="tooltipKey">The key of the tooltip, which may take one argument.</param>
    /// <param name="tooltipArgKey">The key whose text fills the tooltip argument, or null.</param>
    /// <param name="detailKeys">
    /// Keys of lines shown under the tooltip heading, each indented one step further than the line above it.
    /// </param>
    public ButtonAppearance(string iconKey, string tooltipKey, string? tooltipArgKey = null,
        IReadOnlyList<string>? detailKeys = null) : this(iconKey, tooltipKey, tooltipArgKey, detailKeys, false)
    {
    }

    private ButtonAppearance(string iconKey, string tooltipKey, string? tooltipArgKey,
        IReadOnlyList<string>? detailKeys, bool literalTooltip)
    {
        LiteralTooltip = literalTooltip;
        DetailKeys = detailKeys ?? Array.Empty<string>();
        IconKey = string.IsNullOrWhiteSpace(iconKey) ? throw new ArgumentException("An icon key is required.", nameof(iconKey)) : iconKey;
        TooltipKey = string.IsNullOrEmpty(tooltipKey) ? throw new ArgumentException("A tooltip key is required.", nameof(tooltipKey)) : tooltipKey;
        TooltipArgKey = tooltipArgKey;
    }

    internal static ButtonAppearance WithLiteralTooltip(string iconKey, string tooltip) =>
        new(iconKey, tooltip, null, null, true);

    internal bool LiteralTooltip { get; }

    /// <summary>Gets the icon resource key.</summary>
    public string IconKey { get; }

    /// <summary>Gets the key of the tooltip.</summary>
    public string TooltipKey { get; }

    /// <summary>Gets the key whose text fills the tooltip argument, or null.</summary>
    public string? TooltipArgKey { get; }

    /// <summary>Gets the keys of the lines under the tooltip heading, each indented one step further.</summary>
    public IReadOnlyList<string> DetailKeys { get; }
}
