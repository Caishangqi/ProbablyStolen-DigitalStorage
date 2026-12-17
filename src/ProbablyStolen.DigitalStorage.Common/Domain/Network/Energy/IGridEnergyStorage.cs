using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// A storage of the network energy service. Moves are planned first, so a draw or fill that spans several storages is
/// applied as a whole or not at all.
/// </summary>
internal interface IGridEnergyStorage : IPowerStorage
{
    /// <summary>Adds the writes that take up to <paramref name="amount"/> and returns the planned amount.</summary>
    long PlanDrain(long amount, List<(EnergyBalance Balance, long Amount)> writes);

    /// <summary>Adds the writes that store up to <paramref name="amount"/> and returns the planned amount.</summary>
    long PlanFill(long amount, List<(EnergyBalance Balance, long Amount)> writes);
}
