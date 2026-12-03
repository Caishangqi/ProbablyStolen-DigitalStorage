using System;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>Limits a terminal action or group to the top-level views or to a named top subpage.</summary>
public sealed class TerminalActionScope
{
    private TerminalActionScope(string? viewId, string? screenId) => (ViewId, ScreenId) = (viewId, screenId);

    /// <summary>Applies to every view of the storage terminal window while no subpage is open.</summary>
    public static TerminalActionScope AllViews { get; } = new(null, null);

    /// <summary>Gets the required view identifier if the scope specifies one.</summary>
    public string? ViewId { get; }

    /// <summary>Gets the required top subpage identifier if the scope specifies one.</summary>
    public string? ScreenId { get; }

    /// <summary>Applies only to the specified terminal view, with no subpage open.</summary>
    public static TerminalActionScope View(string viewId) => new(RequireId(viewId, nameof(viewId)), null);

    /// <summary>Applies only while the specified subpage is on top.</summary>
    public static TerminalActionScope Screen(string screenId) => new(null, RequireId(screenId, nameof(screenId)));

    private static string RequireId(string id, string parameter) => string.IsNullOrWhiteSpace(id)
        ? throw new ArgumentException("An identifier is required.", parameter) : id;
}
