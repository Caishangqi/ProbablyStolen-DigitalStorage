using System;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>How one night's standby draw of a network was settled.</summary>
public enum EnergySettlementStatus
{
    /// <summary>The whole draw was paid.</summary>
    Paid,

    /// <summary>The balance and the slot item together could not pay the whole draw; nothing was taken.</summary>
    Unpaid,

    /// <summary>The network does not have exactly one controller; nothing was taken.</summary>
    NoController,

    /// <summary>A saved balance could not be read; nothing was taken.</summary>
    Unavailable
}

/// <summary>The result of settling one night's standby draw.</summary>
public readonly struct EnergySettlement
{
    internal EnergySettlement(EnergySettlementStatus status, long demand, long fromStorage, long fromFallback)
    {
        Status = status;
        Demand = demand;
        FromStorage = fromStorage;
        FromFallback = fromFallback;
    }

    /// <summary>Gets the outcome.</summary>
    public EnergySettlementStatus Status { get; }

    /// <summary>Gets the standby draw of the network.</summary>
    public long Demand { get; }

    /// <summary>Gets the amount the network's storages paid, including a storage that never runs down.</summary>
    public long FromStorage { get; }

    /// <summary>Gets the amount the slot item paid by the game's rules.</summary>
    public long FromFallback { get; }
}

/// <summary>The battery in a controller slot, whose own charge counts as network energy.</summary>
internal readonly struct SlotBattery
{
    /// <summary>Creates a slot battery.</summary>
    internal SlotBattery(IEnergyBalancePort port, long capacity)
    {
        Port = port ?? throw new ArgumentNullException(nameof(port));
        Capacity = capacity < 0 ? 0 : capacity;
    }

    /// <summary>Gets the battery's charge.</summary>
    public IEnergyBalancePort Port { get; }

    /// <summary>Gets the battery's maximum charge.</summary>
    public long Capacity { get; }
}

/// <summary>Session figures shown by the network status: the last paid draw and the energy fed in since.</summary>
public readonly struct EnergyStatistics
{
    /// <summary>Creates statistics.</summary>
    public EnergyStatistics(long lastPaidUsage, long injectedSinceSettlement)
    {
        LastPaidUsage = lastPaidUsage;
        InjectedSinceSettlement = injectedSinceSettlement;
    }

    /// <summary>Gets the draw paid in the last settled night.</summary>
    public long LastPaidUsage { get; }

    /// <summary>Gets the energy fed in since that night.</summary>
    public long InjectedSinceSettlement { get; }
}
