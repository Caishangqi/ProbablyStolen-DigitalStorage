using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>The proposed terminal and screen stack used by both the body and the docks of one publication.</summary>
public sealed class UiPageSnapshot
{
    internal UiPageSnapshot(UiBuildContext identity, TerminalDefinition terminal, IEnumerable<ITerminalScreen> screens,
        TerminalContext context, UiMetricsSnapshot? layoutMetrics = null)
    {
        Identity = identity;
        Terminal = terminal;
        Screens = Array.AsReadOnly(screens.ToArray());
        Context = context;
        LayoutMetrics = layoutMetrics;
    }

    /// <summary>The window, session, and generation of the proposed page.</summary>
    public UiBuildContext Identity { get; }
    /// <summary>The terminal view below any screens.</summary>
    public TerminalDefinition Terminal { get; }
    /// <summary>The proposed screen stack, bottom first.</summary>
    public IReadOnlyList<ITerminalScreen> Screens { get; }
    /// <summary>The proposed top screen, or null over the terminal view.</summary>
    public ITerminalScreen? TopScreen => Screens.Count == 0 ? null : Screens[Screens.Count - 1];
    /// <summary>The action context of the proposed page.</summary>
    public TerminalContext Context { get; }

    /// <summary>Whether this candidate refreshes the current presentation in place.</summary>
    public bool RefreshLayout => LayoutMetrics != null;

    /// <summary>The proposed metrics for a layout refresh.</summary>
    public UiMetricsSnapshot? LayoutMetrics { get; }

    /// <summary>Projects both rails and their flyout from this page. A navigation candidate starts with closed flyouts.</summary>
    public IReadOnlyList<UiDockSnapshot> ProjectDocks(UiDockModel docks, bool preserveFlyout = false) =>
        docks.Project(Context, preserveFlyout);
}
