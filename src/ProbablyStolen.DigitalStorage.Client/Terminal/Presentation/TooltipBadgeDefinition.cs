using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// One kind of badge shown in a row above the native tooltip, such as the fluid category. Features register their
/// badges like their panels; a tooltip stage only names the badge, so every slot shows the same label and colors.
/// </summary>
public sealed class TooltipBadgeDefinition
{
    /// <summary>Creates a badge definition; colors are 0xRRGGBB.</summary>
    /// <param name="id">The unique id stages refer to.</param>
    /// <param name="order">The order in the row, left to right.</param>
    /// <param name="textKey">The localization key of the label.</param>
    /// <param name="backgroundRgb">The chip fill.</param>
    /// <param name="borderRgb">The chip frame.</param>
    /// <param name="textRgb">The label color.</param>
    public TooltipBadgeDefinition(string id, int order, string textKey, int backgroundRgb, int borderRgb, int textRgb = 0xFFFFFF)
    {
        Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("A badge id is required.", nameof(id)) : id;
        Order = order;
        TextKey = string.IsNullOrEmpty(textKey) ? throw new ArgumentException("A text key is required.", nameof(textKey)) : textKey;
        BackgroundRgb = Rgb(backgroundRgb, nameof(backgroundRgb));
        BorderRgb = Rgb(borderRgb, nameof(borderRgb));
        TextRgb = Rgb(textRgb, nameof(textRgb));
    }

    /// <summary>Gets the unique id.</summary>
    public string Id { get; }

    /// <summary>Gets the order in the row; ties sort by id.</summary>
    public int Order { get; }

    /// <summary>Gets the localization key of the label.</summary>
    public string TextKey { get; }

    /// <summary>Gets the chip fill.</summary>
    public int BackgroundRgb { get; }

    /// <summary>Gets the chip frame.</summary>
    public int BorderRgb { get; }

    /// <summary>Gets the label color.</summary>
    public int TextRgb { get; }

    private static int Rgb(int value, string name) =>
        value is >= 0 and <= 0xFFFFFF ? value : throw new ArgumentOutOfRangeException(name);
}

/// <summary>What one slot's tooltip adds next to the native tooltip: its panels and the badges above it.</summary>
public sealed class TerminalTooltip
{
    /// <summary>Gets a tooltip that adds nothing.</summary>
    public static TerminalTooltip Empty { get; } = new(Array.Empty<TooltipPanel>(), Array.Empty<TooltipBadgeDefinition>());

    /// <summary>Creates a tooltip.</summary>
    public TerminalTooltip(IReadOnlyList<TooltipPanel> panels, IReadOnlyList<TooltipBadgeDefinition> badges)
    {
        Panels = panels ?? throw new ArgumentNullException(nameof(panels));
        Badges = badges ?? throw new ArgumentNullException(nameof(badges));
    }

    /// <summary>Gets the panels in order.</summary>
    public IReadOnlyList<TooltipPanel> Panels { get; }

    /// <summary>Gets the badges in row order, each once.</summary>
    public IReadOnlyList<TooltipBadgeDefinition> Badges { get; }

    /// <summary>Gets whether nothing is added.</summary>
    public bool IsEmpty => Panels.Count == 0 && Badges.Count == 0;
}
