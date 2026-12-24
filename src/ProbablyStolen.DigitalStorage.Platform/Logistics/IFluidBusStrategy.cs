using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>One fluid slot of an export bus whose container was found.</summary>
internal readonly struct FluidExportTarget
{
    internal FluidExportTarget(int ordinal, BusFluidFilter filter, GameItem container) =>
        (Ordinal, Filter, Container) = (ordinal, filter, container);

    internal int Ordinal { get; }
    internal BusFluidFilter Filter { get; }
    internal GameItem Container { get; }
}

/// <summary>Moves liquid between the linked containers of a bus and its network. The caller holds the transfer scope.</summary>
internal interface IFluidBusStrategy
{
    /// <summary>Pours one container into the network.</summary>
    (BusRunResult Result, bool More) Import(GameItem bus, int ordinal, GameItem container, BusFluidFilter filter,
        IBusQuantityPolicySource policies, RestockLatch latch, Func<int, bool> isCurrent);

    /// <summary>Fills the containers of one export bus.</summary>
    ExportBusRun Export(GameItem bus, IReadOnlyList<FluidExportTarget> targets, IBusQuantityPolicySource policies,
        BusSchedulingMode mode, BusScheduleCursor cursor, Random random, RestockLatch latch, Func<int, bool> isCurrent);
}
