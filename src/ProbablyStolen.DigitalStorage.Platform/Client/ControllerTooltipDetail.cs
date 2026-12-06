using System;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>The controller's stored energy and the network's standby draw, as the controller window shows them.</summary>
internal sealed class ControllerTooltipDetail : INetworkTooltipDetail
{
    private static readonly Identifier DetailId = new("digital_storage", "controller");
    private readonly ModText _text;
    private readonly Func<NativeGridSnapshot, Grid, EnergyService> _energy;

    internal ControllerTooltipDetail(ModText text, Func<NativeGridSnapshot, Grid, EnergyService> energy)
    {
        _text = text;
        _energy = energy ?? throw new ArgumentNullException(nameof(energy));
    }

    public Identifier Identity => DetailId;

    public void Append(NativeTooltipContext context, Grid grid)
    {
        if (!context.IsActive || context.Snapshot.FindNode(context.Item).Kind != GridNodeKind.Controller) return;
        var energy = _energy(context.Snapshot, grid);
        if (!context.IsActive) return;
        if (energy.IsAvailable)
            context.Builder.Detail(_text.Get("controller_energy_stored", NetworkStatus.FormatAmount((long)energy.GetStoredPower()),
                NetworkStatus.FormatAmount((long)energy.GetMaxStoredPower())));
        else
            context.Builder.Warning(_text.Get("controller_energy_unreadable"));
        if (!context.IsActive) return;
        context.Builder.Detail(_text.Get("controller_energy_idle", NetworkStatus.FormatAmount((long)energy.GetIdlePowerUsage())));
    }
}
