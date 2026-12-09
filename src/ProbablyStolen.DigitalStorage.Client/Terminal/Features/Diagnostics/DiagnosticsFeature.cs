using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Diagnostics;

/// <summary>
/// A placeholder view with one rail button and one button group of its own, so view switching, the current terminal
/// button and group panels can be checked in game before any real module exists. It is only available while
/// <see cref="TerminalContext.TestViewEnabled"/> is true.
/// </summary>
public static class DiagnosticsFeature
{
    /// <summary>The view name.</summary>
    public const string TerminalName = "diagnostics";

    /// <summary>The rail button id.</summary>
    public const string RailActionId = "diagnostics.rail";

    /// <summary>The id of the view's button group.</summary>
    public static readonly Identifier GroupId = Identifier.Parse("digital_storage:diagnostics");

    /// <summary>The id of the group member that opens the placeholder page.</summary>
    public const string PageActionId = "diagnostics.page";

    /// <summary>The id of the placeholder page.</summary>
    public const string ScreenId = "diagnostics.screen";

    /// <summary>Registers the view, its buttons and the page's back button.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="createView">Creates the placeholder view for a platform window.</param>
    /// <param name="createScreen">Creates the placeholder sub-screen for a platform window.</param>
    /// <param name="log">Receives the rail button's press; nothing else happens.</param>
    public static void Register(TerminalRegistry registry, Func<object, object> createView,
        Func<object, ITerminalScreen> createScreen, Action<string> log)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (createScreen == null) throw new ArgumentNullException(nameof(createScreen));
        if (log == null) throw new ArgumentNullException(nameof(log));
        registry.AddTerminal(new TerminalDefinition(TerminalName, 1000, "terminal_view_diagnostics",
            context => context.TestViewEnabled, createView));
        var rail = new ButtonAppearance("button_placeholder", "terminal_button_diagnostics_rail_tip");
        registry.AddAction(new TerminalAction(RailActionId, 0, TerminalActionPlacement.Rail(TerminalRailSide.Left), TerminalActionScope.View(TerminalName),
            context => context.TestViewEnabled, _ => rail, _ => log("diagnostics_rail pressed")));
        var group = new ButtonAppearance("button_functions", "terminal_button_diagnostics_group_tip");
        registry.AddActionGroup(new RegisteredActionGroup(GroupId, TerminalRailSide.Left, TerminalActionScope.View(TerminalName), 10,
            TerminalActionGroupLayout.Default, context => context.TestViewEnabled, _ => group));
        var page = new ButtonAppearance("button_placeholder", "terminal_button_diagnostics_page_tip");
        registry.AddAction(new TerminalAction(PageActionId, 0, TerminalActionPlacement.Group(GroupId), TerminalActionScope.View(TerminalName),
            context => context.TestViewEnabled, _ => page,
            context => context.Commands.PushScreen(createScreen(context.Window))));
        ScreenBackButton.Register(registry, ScreenId, StorageTerminalFeature.RightDockTitleKey);
    }
}
