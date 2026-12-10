using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

/// <summary>Resolved flyout contents and layout from the same context as the rail.</summary>
public sealed class UiFlyoutSnapshot
{
    internal UiFlyoutSnapshot(UiFlyoutIdentity identity, UiActionGroupLayout layout, List<UiDockEntry> entries) =>
        (Identity, Layout, Entries) = (identity, layout, Array.AsReadOnly(entries.ToArray()));

    /// <summary>Gets the identity of this flyout opening.</summary>
    public UiFlyoutIdentity Identity { get; }

    /// <summary>Gets the preferred layout before viewport placement.</summary>
    public UiActionGroupLayout Layout { get; }

    /// <summary>Gets the entries in display order.</summary>
    public IReadOnlyList<UiDockEntry> Entries { get; }

    internal bool SamePresentation(UiFlyoutSnapshot other) => ReferenceEquals(Identity, other.Identity) &&
        Layout == other.Layout && UiDockEntry.SamePresentation(Entries, other.Entries);
}
