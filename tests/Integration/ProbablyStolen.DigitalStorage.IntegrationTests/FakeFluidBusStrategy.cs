using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>Records what a bus part asks of the fluid side and answers with prepared results.</summary>
internal sealed class FakeFluidBusStrategy : IFluidBusStrategy
{
    internal List<(GameItem Container, bool Current)> Imports { get; } = new();
    internal List<IReadOnlyList<FluidExportTarget>> Exports { get; } = new();
    internal Func<GameItem, (BusRunResult Result, bool More)> OnImport { get; set; } = _ => (BusRunResult.Nothing, false);
    internal Func<FluidExportTarget, BusRunResult> OnExport { get; set; } = _ => BusRunResult.Nothing;

    public (BusRunResult Result, bool More) Import(GameItem bus, int ordinal, GameItem container, BusFluidFilter filter,
        IBusQuantityPolicySource policies, RestockLatch latch, Func<int, bool> isCurrent)
    {
        Imports.Add((container, isCurrent(ordinal)));
        return OnImport(container);
    }

    public ExportBusRun Export(GameItem bus, IReadOnlyList<FluidExportTarget> targets, IBusQuantityPolicySource policies,
        BusSchedulingMode mode, BusScheduleCursor cursor, Random random, RestockLatch latch, Func<int, bool> isCurrent)
    {
        Exports.Add(targets);
        var results = targets.ToDictionary(target => target.Ordinal, OnExport);
        var moved = results.Values.Any(result => result.MovedUnits > 0);
        return new ExportBusRun(results, moved, moved);
    }
}
