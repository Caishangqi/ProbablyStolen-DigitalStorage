using System;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>The complete display and interaction state of a contributed terminal button.</summary>
public sealed class UiActionState
{
    /// <summary>Creates a state. The tooltip is shown verbatim, so supply localized text if available.</summary>
    public UiActionState(UiActionIcon icon, string tooltip, bool visible = true, bool enabled = true)
    {
        if (!Enum.IsDefined(typeof(UiActionIcon), icon)) throw new ArgumentOutOfRangeException(nameof(icon));
        Icon = icon;
        Visible = visible;
        Enabled = enabled;
        Tooltip = visible && string.IsNullOrWhiteSpace(tooltip)
            ? throw new ArgumentException("Tooltip text is required.", nameof(tooltip)) : tooltip ?? string.Empty;
    }

    /// <summary>Gets a state omitted from the dock or group.</summary>
    public static UiActionState Hidden { get; } = new(UiActionIcon.Placeholder, string.Empty, visible: false, enabled: false);

    /// <summary>Gets whether the entry is shown.</summary>
    public bool Visible { get; }

    /// <summary>Gets whether a visible entry accepts a press.</summary>
    public bool Enabled { get; }

    /// <summary>Gets a built-in icon.</summary>
    public UiActionIcon Icon { get; }

    /// <summary>Gets display-ready tooltip text.</summary>
    public string Tooltip { get; }
}
