using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// A box shown next to the native tooltip. Features register their own panels, so the storage view lays out and draws
/// panels without knowing any feature. Line colors follow each line's role in the mod's one lore style.
/// </summary>
public sealed class TooltipPanelDefinition
{
    /// <summary>The id of the storage view's own panel, which also carries the usage hints.</summary>
    public const string HintId = "hint";

    /// <summary>Creates a panel definition; the border color is 0xRRGGBB, and without one the game's own border is used.</summary>
    public TooltipPanelDefinition(string id, int order, int? borderRgb = null, bool expandToContent = false)
    {
        Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("A panel id is required.", nameof(id)) : id;
        Order = order;
        BorderRgb = borderRgb.HasValue ? Rgb(borderRgb.Value, nameof(borderRgb)) : null;
        ExpandToContent = expandToContent;
    }

    /// <summary>Gets the storage view's own panel, which also carries the usage hints.</summary>
    public static TooltipPanelDefinition Hint { get; } = new(HintId, 0);

    /// <summary>Gets the unique id lines refer to.</summary>
    public string Id { get; }

    /// <summary>Gets the order; lower panels sit closer to the native tooltip.</summary>
    public int Order { get; }

    /// <summary>Gets the border tint, or null for the game's own border.</summary>
    public int? BorderRgb { get; }

    /// <summary>Gets whether to fit the longest line up to the available viewport width.</summary>
    public bool ExpandToContent { get; }

    private static int Rgb(int value, string name) =>
        value is >= 0 and <= 0xFFFFFF ? value : throw new ArgumentOutOfRangeException(name);
}

/// <summary>One panel to show for a slot: its definition and the lines extensions added, in order.</summary>
public sealed class TooltipPanel
{
    /// <summary>Creates a panel.</summary>
    public TooltipPanel(TooltipPanelDefinition definition, IReadOnlyList<TooltipLine> lines)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        Lines = lines ?? throw new ArgumentNullException(nameof(lines));
    }

    /// <summary>Gets the definition.</summary>
    public TooltipPanelDefinition Definition { get; }

    /// <summary>Gets the lines.</summary>
    public IReadOnlyList<TooltipLine> Lines { get; }
}
