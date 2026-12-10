using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;

/// <summary>
/// The modules button, first on the rail for every view; it opens the modules sub-screen of the window.
/// </summary>
public static class ModulesFeature
{
    /// <summary>The button id.</summary>
    public const string ActionId = "modules";

    /// <summary>The screen id of the modules page.</summary>
    public const string ScreenId = "modules";

    /// <summary>Registers the modules button and the module page's back button.</summary>
    /// <param name="registry">The registry.</param>
    /// <param name="openModules">Opens the native module route for this context.</param>
    public static void Register(TerminalRegistry registry, Action<TerminalContext> openModules)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (openModules == null) throw new ArgumentNullException(nameof(openModules));
        var appearance = new UiActionAppearance("button_modules", "terminal_button_modules_tip");
        registry.AddAction(new UiDockAction(ActionId, 0, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews, _ => true, _ => appearance,
            openModules));
        ScreenBackButton.Register(registry, ScreenId, StorageTerminalFeature.RightDockTitleKey);
    }
}
