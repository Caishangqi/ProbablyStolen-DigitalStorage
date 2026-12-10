using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>A button to draw: its id, resolved appearance, selection and availability.</summary>
public sealed class UiDockEntry
{
    /// <summary>Creates a button state.</summary>
    public UiDockEntry(string id, UiActionAppearance appearance, bool selected, bool enabled = true)
    {
        Id = string.IsNullOrEmpty(id) ? throw new ArgumentException("A button id is required.", nameof(id)) : id;
        Appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
        Selected = selected;
        Enabled = enabled;
    }

    /// <summary>Gets the button id.</summary>
    public string Id { get; }

    /// <summary>Gets the label and tooltip.</summary>
    public UiActionAppearance Appearance { get; }

    /// <summary>Gets whether it shows as selected: an open selection button, or the current entry in a panel.</summary>
    public bool Selected { get; }

    /// <summary>Gets whether the button accepts a press.</summary>
    public bool Enabled { get; }

    internal static bool SamePresentation(IReadOnlyList<UiDockEntry> left, IReadOnlyList<UiDockEntry> right)
    {
        if (left.Count != right.Count) return false;
        for (var index = 0; index < left.Count; index++)
        {
            var a = left[index];
            var b = right[index];
            if (a.Id != b.Id || a.Selected != b.Selected || a.Enabled != b.Enabled ||
                a.Appearance.IconKey != b.Appearance.IconKey ||
                a.Appearance.TooltipKey != b.Appearance.TooltipKey || a.Appearance.TooltipArgKey != b.Appearance.TooltipArgKey ||
                a.Appearance.LiteralTooltip != b.Appearance.LiteralTooltip ||
                !a.Appearance.DetailKeys.SequenceEqual(b.Appearance.DetailKeys, StringComparer.Ordinal)) return false;
        }
        return true;
    }
}
