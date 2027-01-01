using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.NetworkBridge;

/// <summary>What a network bridge window provides to its registry.</summary>
public interface INetworkBridgeTerminalPlatform
{
    /// <summary>Creates the link view for a window.</summary>
    object CreateView(object window);

    /// <summary>Gets whether the bridge has a link the player may remove.</summary>
    bool CanUnlink(TerminalContext context);

    /// <summary>Removes the bridge's link.</summary>
    void Unlink(TerminalContext context);
}

/// <summary>A network bridge window's registry: the link view, with the unlink button on the right dock.</summary>
public static class NetworkBridgeTerminalFeature
{
    /// <summary>The name of the link view.</summary>
    public const string TerminalName = "network_bridge";

    /// <summary>The id of the unlink button.</summary>
    public const string UnlinkActionId = "network_bridge.unlink";

    /// <summary>Creates and freezes the registry of one bridge window.</summary>
    /// <param name="config">Stores registered setting values.</param>
    /// <param name="diagnostic">Receives refused registrations.</param>
    /// <param name="platform">Handles bridge actions.</param>
    public static TerminalRegistry CreateRegistry(IConfigManager config, Action<string> diagnostic,
        INetworkBridgeTerminalPlatform platform)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        if (platform == null) throw new ArgumentNullException(nameof(platform));

        var registry = new TerminalRegistry(config, diagnostic, TerminalName);
        registry.AddDock(TerminalRailSide.Right, StorageTerminalFeature.RightDockTitleKey);
        registry.AddTerminal(new TerminalDefinition(TerminalName, 0, "network_bridge_name", _ => true, platform.CreateView));
        var unlink = new UiActionAppearance(SlotDockActions.ClearLinkIcon, "network_bridge_unlink");
        registry.AddAction(new UiDockAction(UnlinkActionId, 0, UiActionPlacement.Rail(TerminalRailSide.Right),
            UiActionScope.View(TerminalName), platform.CanUnlink, _ => unlink, platform.Unlink));
        registry.Freeze();
        return registry;
    }
}
