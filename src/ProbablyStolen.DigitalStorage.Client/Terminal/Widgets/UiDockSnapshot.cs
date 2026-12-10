using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>Resolved rail and flyout data for one side of a proposed page.</summary>
public sealed class UiDockSnapshot
{
    internal UiDockSnapshot(TerminalRailSide side, string titleKey, List<UiDockEntry> entries, UiFlyoutSnapshot? flyout) =>
        (Side, TitleKey, Entries, Flyout) = (side, titleKey, Array.AsReadOnly(entries.ToArray()), flyout);

    /// <summary>Gets the side of this rail.</summary>
    public TerminalRailSide Side { get; }

    /// <summary>Gets the dock title localization key.</summary>
    public string TitleKey { get; }

    /// <summary>Gets the rail entries in display order.</summary>
    public IReadOnlyList<UiDockEntry> Entries { get; }

    /// <summary>Gets the flyout on this side, if available in the proposed context.</summary>
    public UiFlyoutSnapshot? Flyout { get; }

    internal bool SamePresentation(UiDockSnapshot other) =>
        Side == other.Side && TitleKey == other.TitleKey && UiDockEntry.SamePresentation(Entries, other.Entries) &&
        (Flyout == null ? other.Flyout == null : other.Flyout != null && Flyout.Identity.Equals(other.Flyout.Identity) &&
            Flyout.Layout == other.Flyout.Layout && UiDockEntry.SamePresentation(Flyout.Entries, other.Flyout.Entries));
}
