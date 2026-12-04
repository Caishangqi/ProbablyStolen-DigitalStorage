using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>A button to draw: its id, resolved appearance and whether it shows as selected.</summary>
public sealed class ButtonState
{
    /// <summary>Creates a button state.</summary>
    public ButtonState(string id, ButtonAppearance appearance, bool selected)
    {
        Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("A button id is required.", nameof(id)) : id;
        Appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
        Selected = selected;
    }

    /// <summary>Gets the button id.</summary>
    public string Id { get; }

    /// <summary>Gets the label and tooltip.</summary>
    public ButtonAppearance Appearance { get; }

    /// <summary>Gets whether it shows as selected: an open selection button, or the current entry in a panel.</summary>
    public bool Selected { get; }

    internal static bool SamePresentation(IReadOnlyList<ButtonState> left, IReadOnlyList<ButtonState> right)
    {
        if (left.Count != right.Count) return false;
        for (var index = 0; index < left.Count; index++)
        {
            var a = left[index];
            var b = right[index];
            if (a.Id != b.Id || a.Selected != b.Selected || a.Appearance.IconKey != b.Appearance.IconKey ||
                a.Appearance.TooltipKey != b.Appearance.TooltipKey || a.Appearance.TooltipArgKey != b.Appearance.TooltipArgKey ||
                a.Appearance.LiteralTooltip != b.Appearance.LiteralTooltip ||
                !a.Appearance.DetailKeys.SequenceEqual(b.Appearance.DetailKeys, StringComparer.Ordinal)) return false;
        }
        return true;
    }
}
