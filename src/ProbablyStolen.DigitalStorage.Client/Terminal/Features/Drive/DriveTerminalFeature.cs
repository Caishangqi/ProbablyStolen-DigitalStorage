using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Priority;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Drive;

/// <summary>
/// The drive window's registry: the cell bay view plus left dock buttons for the module page and the priority page,
/// whose back buttons sit on the left dock titled "Actions". Built through the same registration as the storage
/// terminal, so the dock and sub-pages behave alike.
/// </summary>
public static class DriveTerminalFeature
{
    /// <summary>The name of the cell bay view.</summary>
    public const string TerminalName = "drive";

    /// <summary>The id of the module page's back button.</summary>
    public const string ModulesBackActionId = ModulesFeature.ScreenId + ScreenBackButton.IdSuffix;

    /// <summary>Creates and freezes the registry of one drive window.</summary>
    /// <param name="config">Stores registered setting values.</param>
    /// <param name="diagnostic">Receives refused registrations.</param>
    /// <param name="openModules">Opens the native module page.</param>
    /// <param name="openPriority">Opens the native priority page.</param>
    public static TerminalRegistry CreateRegistry(IConfigManager config, Action<string> diagnostic,
        Action<TerminalContext> openModules,
        Action<TerminalContext> openPriority)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        if (openPriority == null) throw new ArgumentNullException(nameof(openPriority));

        var registry = new TerminalRegistry(config, diagnostic, TerminalName);
        registry.AddDock(TerminalRailSide.Left, StorageTerminalFeature.LeftDockTitleKey);
        registry.AddTerminal(new TerminalDefinition(TerminalName, 0, "drive_name", _ => true, _ => new object()));
        ModulesFeature.Register(registry, openModules);
        PriorityFeature.Register(registry, openPriority);
        registry.Freeze();
        return registry;
    }
}
