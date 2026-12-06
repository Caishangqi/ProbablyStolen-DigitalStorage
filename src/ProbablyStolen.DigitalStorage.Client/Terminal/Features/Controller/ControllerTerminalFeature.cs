using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;

/// <summary>
/// The controller window's registry: the network status view plus a left dock button for the module page, built
/// through the same registration as the drive window.
/// </summary>
public static class ControllerTerminalFeature
{
    /// <summary>The name of the network status view.</summary>
    public const string TerminalName = "controller";

    /// <summary>The id of the module page's back button.</summary>
    public const string ModulesBackActionId = ModulesFeature.ScreenId + ScreenBackButton.IdSuffix;

    /// <summary>Creates and freezes the registry of one controller window.</summary>
    /// <param name="config">Stores registered setting values.</param>
    /// <param name="diagnostic">Receives refused registrations.</param>
    /// <param name="createView">Creates the network status view for a window.</param>
    /// <param name="createModulesScreen">Creates the module page for a window.</param>
    public static TerminalRegistry CreateRegistry(IConfigManager config, Action<string> diagnostic,
        Func<object, object> createView, Func<object, ITerminalScreen> createModulesScreen)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        if (createView == null) throw new ArgumentNullException(nameof(createView));

        var registry = new TerminalRegistry(config, diagnostic, TerminalName);
        registry.AddDock(TerminalRailSide.Left, StorageTerminalFeature.LeftDockTitleKey);
        registry.AddTerminal(new TerminalDefinition(TerminalName, 0, "controller_name", _ => true, createView));
        ModulesFeature.Register(registry, createModulesScreen);
        ScreenBackButton.Register(registry, ModulesFeature.ScreenId, StorageTerminalFeature.RightDockTitleKey);
        registry.Freeze();
        return registry;
    }
}
