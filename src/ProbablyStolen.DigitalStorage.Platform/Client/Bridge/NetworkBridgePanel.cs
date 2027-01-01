using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bridge;

internal sealed class NetworkBridgeReading
{
    internal NetworkBridgeStatus Status { get; set; }

    /// <summary>Gets the linked network's id, or 0 without a readable link.</summary>
    internal int LinkTarget { get; set; }

    internal string BridgeLocation { get; set; } = string.Empty;

    /// <summary>Gets where the linked controller is, or null when it cannot be found.</summary>
    internal string? ControllerLocation { get; set; }

    /// <summary>Gets the network around the bridge, or null when it could not be read.</summary>
    internal NetworkStatus? Network { get; set; }

    /// <summary>Gets the ids of every controller in that network.</summary>
    internal IReadOnlyList<int> ControllerIds { get; set; } = System.Array.Empty<int>();
}

internal static class NetworkBridgePanel
{
    /// <summary>Writes which controller the bridge is linked to, or how to link one.</summary>
    internal static IReadOnlyList<PanelText> LinkLines(NetworkBridgeReading reading)
    {
        if (reading.LinkTarget <= 0) return new[] { new PanelText("network_bridge_target_hint") };
        var lines = new List<PanelText> { new("network_id", reading.LinkTarget) };
        if (reading.ControllerLocation != null)
            lines.Add(new PanelText("network_bridge_controller_location", reading.ControllerLocation));
        return lines;
    }

    /// <summary>Writes the bridge's state and the network around it.</summary>
    internal static IReadOnlyList<PanelText> Lines(NetworkBridgeReading reading)
    {
        var lines = new List<PanelText>
        {
            new(reading.Status == NetworkBridgeStatus.Linked ? PanelTone.Status : PanelTone.Warning, "bus_info_state",
                new PanelText(reading.Status switch
                {
                    NetworkBridgeStatus.Unlinked => "bus_state_unlinked",
                    NetworkBridgeStatus.Linked => "bus_state_connected",
                    NetworkBridgeStatus.Unreadable => "network_bridge_state_unreadable",
                    _ => "network_bridge_state_interrupted"
                }))
        };
        lines.Add(new PanelText("network_bridge_location", reading.BridgeLocation));
        if (reading.Network is { } network)
        {
            lines.Add(new PanelText("network_tooltip_state", new PanelText(GridNetworkTooltipPresenter.GetStatusKey(network.State))));
            lines.Add(new PanelText("network_bridge_machines", network.MachineCount, NetworkStatus.FormatAmount(network.IdlePowerUsage)));
        }

        if (reading.Status == NetworkBridgeStatus.Unreadable) lines.Add(new PanelText(PanelTone.Warning, "network_bridge_unreadable"));
        if (reading.Status == NetworkBridgeStatus.Unreachable) lines.Add(new PanelText(PanelTone.Warning, "network_bridge_unreachable"));
        if (reading.ControllerIds.Count > 1)
            lines.Add(new PanelText(PanelTone.Warning, "network_conflict_ids",
                string.Join(", ", reading.ControllerIds.OrderBy(id => id).Select(id => "#" + id))));
        return lines;
    }
}
