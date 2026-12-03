using System;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>The icon and display-ready tooltip of a contributed terminal button.</summary>
public sealed class TerminalActionAppearance
{
    /// <summary>Creates an appearance. The tooltip is shown verbatim, so supply localized text if available.</summary>
    public TerminalActionAppearance(TerminalActionIcon icon, string tooltip)
    {
        if (!Enum.IsDefined(typeof(TerminalActionIcon), icon)) throw new ArgumentOutOfRangeException(nameof(icon));
        Icon = icon;
        Tooltip = string.IsNullOrWhiteSpace(tooltip)
            ? throw new ArgumentException("Tooltip text is required.", nameof(tooltip)) : tooltip;
    }

    /// <summary>Gets a built-in icon.</summary>
    public TerminalActionIcon Icon { get; }

    /// <summary>Gets display-ready tooltip text.</summary>
    public string Tooltip { get; }
}
