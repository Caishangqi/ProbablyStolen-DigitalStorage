using System;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>
/// Limits a terminal action or group to the top-level views, one view, or a named top subpage.
/// View-level entries never show on a subpage; a page that wants buttons names its own screen id.
/// </summary>
public sealed class TerminalActionScope : IEquatable<TerminalActionScope>
{
    private TerminalActionScope(string? viewId, string? screenId) => (ViewId, ScreenId) = (viewId, screenId);

    /// <summary>Applies to every view of the storage terminal window while no subpage is open.</summary>
    public static TerminalActionScope AllViews { get; } = new(null, null);

    /// <summary>Gets the required view identifier if the scope specifies one.</summary>
    public string? ViewId { get; }

    /// <summary>Gets the required top subpage identifier if the scope specifies one.</summary>
    public string? ScreenId { get; }

    /// <summary>Gets whether the scope applies to every view; such entries sort before view-specific ones.</summary>
    public bool IsAllViews => ViewId == null && ScreenId == null;

    /// <summary>Applies only to the specified terminal view, with no subpage open.</summary>
    public static TerminalActionScope View(string viewId) => new(RequireId(viewId, nameof(viewId)), null);

    /// <summary>Applies only while the specified subpage is on top.</summary>
    public static TerminalActionScope Screen(string screenId) => new(null, RequireId(screenId, nameof(screenId)));

    /// <inheritdoc />
    public bool Equals(TerminalActionScope? other) =>
        other != null && string.Equals(ViewId, other.ViewId, StringComparison.Ordinal) &&
        string.Equals(ScreenId, other.ScreenId, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as TerminalActionScope);

    /// <inheritdoc />
    public override int GetHashCode() =>
        (ViewId == null ? 0 : StringComparer.Ordinal.GetHashCode(ViewId)) * 397 ^
        (ScreenId == null ? 0 : StringComparer.Ordinal.GetHashCode(ScreenId));

    /// <inheritdoc />
    public override string ToString() => ScreenId != null ? "Screen:" + ScreenId : ViewId != null ? "View:" + ViewId : "AllViews";

    private static string RequireId(string id, string parameter) => string.IsNullOrWhiteSpace(id)
        ? throw new ArgumentException("An identifier is required.", parameter) : id;
}
