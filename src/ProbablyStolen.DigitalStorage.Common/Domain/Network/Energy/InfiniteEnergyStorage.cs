using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// A storage that supplies any amount and never runs down, such as a Hypertech battery in the controller slot. It is
/// drained before every balance, accepts what the others have no room for and keeps the controller's buffer full.
/// </summary>
internal sealed class InfiniteEnergyStorage : IGridEnergyStorage, IEnergyFunnelSourcePort
{
    private const long Amount = long.MaxValue / 10000;

    /// <inheritdoc />
    public double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier) => amount;

    /// <inheritdoc />
    public double InjectPower(double amount, Actionable mode) => 0;

    /// <inheritdoc />
    public double GetMaxPower() => Amount;

    /// <inheritdoc />
    public double GetCurrentPower() => Amount;

    /// <summary>Returns false: the network reports the balances it really holds, not this placeholder amount.</summary>
    public bool IsPublicPowerStorage() => false;

    /// <inheritdoc />
    public AccessRestriction GetPowerFlow() => AccessRestriction.ReadWrite;

    /// <inheritdoc />
    public int GetPriority() => int.MaxValue;

    /// <inheritdoc />
    public long PlanDrain(long amount, List<(EnergyBalance Balance, long Amount)> writes) => amount;

    /// <inheritdoc />
    public long PlanFill(long amount, List<(EnergyBalance Balance, long Amount)> writes) => amount;

    /// <inheritdoc />
    public long Take(long maximum) => maximum;

    /// <inheritdoc />
    public bool TryReturn(long amount) => true;
}
