using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Pathing;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// The energy of one network as it stands in one topology snapshot: the controller's own buffer and the battery in its
/// slot. Energy drains the battery first and fills the buffer first, so the buffer stays as a reserve and the battery
/// takes as little of the network's energy with it as possible when it is pulled out. A slot item that never runs down
/// pays for everything before either of them.
/// </summary>
public sealed class EnergyService : IEnergyService
{
    private const int BatteryPriority = 1;
    private const int BufferPriority = 0;

    private readonly long _idlePowerUsage;
    private readonly GridEnergyStorage _buffer;
    private readonly GridEnergyStorage _battery;
    private readonly InfiniteEnergyStorage? _infinite;
    private readonly IGridEnergyStorage[] _storages;
    private readonly IFallbackSupplyPort? _fallback;
    private readonly EnergyStatistics _statistics;

    private EnergyService(bool controllerOnline, long idlePowerUsage, GridEnergyStorage buffer, GridEnergyStorage battery,
        InfiniteEnergyStorage? infinite, IFallbackSupplyPort? fallback, EnergyStatistics statistics)
    {
        IsControllerOnline = controllerOnline;
        _idlePowerUsage = idlePowerUsage;
        _buffer = buffer;
        _battery = battery;
        _infinite = infinite;
        _storages = infinite == null
            ? new IGridEnergyStorage[] { battery, buffer }
            : new IGridEnergyStorage[] { infinite, battery, buffer };
        _fallback = fallback;
        _statistics = statistics;
    }

    /// <summary>Reads the energy of <paramref name="grid"/>.</summary>
    /// <param name="grid">The network snapshot.</param>
    /// <param name="bufferOf">Gives the saved buffer of a controller of the snapshot.</param>
    /// <param name="bufferCapacity">The capacity of a controller's buffer.</param>
    /// <param name="battery">The battery in the controller slot, counted where it is, or null.</param>
    /// <param name="fallback">The slot item that may pay a shortfall, or null.</param>
    /// <param name="infinite">The slot item that supplies any amount without running down, or null.</param>
    /// <param name="statistics">The session figures of this network.</param>
    internal static EnergyService Create(Grid grid, Func<GridNode, IEnergyBalancePort> bufferOf, long bufferCapacity,
        SlotBattery? battery = null, IFallbackSupplyPort? fallback = null,
        InfiniteEnergyStorage? infinite = null, EnergyStatistics statistics = default)
    {
        if (grid == null) throw new ArgumentNullException(nameof(grid));
        if (bufferOf == null) throw new ArgumentNullException(nameof(bufferOf));
        var buffers = grid.Nodes.Where(node => node.Kind == GridNodeKind.Controller)
            .Select(node => new EnergyBalance(bufferOf(node), Math.Max(0, bufferCapacity))).ToList();
        var batteries = battery is { } slot
            ? new[] { new EnergyBalance(slot.Port, slot.Capacity) }
            : Array.Empty<EnergyBalance>();
        return new EnergyService(grid.GetPathingService().GetControllerState() == ControllerState.Online,
            grid.Nodes.Sum(node => (long)node.PowerUsage), new GridEnergyStorage(buffers, BufferPriority),
            new GridEnergyStorage(batteries, BatteryPriority), infinite, fallback, statistics);
    }

    /// <summary>Gets whether the network has exactly one controller.</summary>
    public bool IsControllerOnline { get; }

    /// <summary>Gets whether the buffer and the battery were read; when false the network reports unavailable, not empty.</summary>
    public bool IsAvailable => _buffer.IsReadable && _battery.IsReadable;

    private bool CanMove => IsControllerOnline && IsAvailable;

    private long Stored => _buffer.Stored + _battery.Stored;

    private long Room => _buffer.Room + _battery.Room;

    // A network without standby draw still needs some energy to count as powered.
    private long PoweredThreshold => Math.Max(1, _idlePowerUsage);

    /// <inheritdoc />
    public double GetIdlePowerUsage() => _idlePowerUsage;

    /// <inheritdoc />
    public double GetChannelPowerUsage() => 0;

    /// <inheritdoc />
    public double GetAvgPowerUsage() => _statistics.LastPaidUsage;

    /// <inheritdoc />
    public double GetAvgPowerInjection() => _statistics.InjectedSinceSettlement;

    /// <inheritdoc />
    public bool IsNetworkPowered()
    {
        if (!CanMove) return false;
        if (_infinite != null) return true;
        var stored = Stored;
        return stored >= PoweredThreshold || _fallback?.CanSupply(PoweredThreshold - stored) == true;
    }

    /// <summary>Gets whether the storages can give <paramref name="amount"/> and still pay a night of standby draw.</summary>
    internal bool CanSpare(long amount) => CanMove && (_infinite != null || Stored - amount >= _idlePowerUsage);

    /// <inheritdoc />
    public double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier)
    {
        if (multiplier == null) throw new ArgumentNullException(nameof(multiplier));
        if (!CanMove) return 0;
        var writes = new List<(EnergyBalance, long)>();
        var taken = PlanDrain(EnergyAmounts.Request(multiplier.Multiply(amount)), writes);
        if (mode == Actionable.Modulate && !BalanceWrites.TryApply(writes)) return 0;
        return multiplier.Divide(taken);
    }

    /// <inheritdoc />
    public double InjectPower(double amount, Actionable mode)
    {
        if (!CanMove) return amount;
        var writes = new List<(EnergyBalance, long)>();
        var stored = PlanFill(EnergyAmounts.Request(amount), writes);
        if (mode == Actionable.Modulate && !BalanceWrites.TryApply(writes)) return amount;
        return amount - stored;
    }

    /// <inheritdoc />
    public double GetStoredPower() => Stored;

    /// <inheritdoc />
    public double GetMaxStoredPower() => _buffer.Capacity + _battery.Capacity;

    /// <inheritdoc />
    public double GetEnergyDemand(double maxRequired) =>
        CanMove ? Math.Min(EnergyAmounts.Request(maxRequired), Room) : 0;

    /// <summary>Moves battery energy into the room left in the buffer, so the buffer is a full reserve again.</summary>
    /// <returns>The amount moved; the stored total does not change.</returns>
    internal long Refill()
    {
        if (!CanMove) return 0;
        var writes = new List<(EnergyBalance, long)>();
        var moved = _battery.PlanDrain(_buffer.Room, writes);
        if (moved == 0) return 0;
        _buffer.PlanFill(moved, writes);
        return BalanceWrites.TryApply(writes) ? moved : 0;
    }

    /// <summary>
    /// Pulls energy from a slot source that holds none of its own, such as a wireless receiver or a Hypertech battery,
    /// up to the room left in the buffer. Only a network with exactly one controller pulls.
    /// </summary>
    /// <returns>The amount stored.</returns>
    /// <exception cref="EnergyLedgerException">The energy was taken but could neither be stored nor put back.</exception>
    internal long Funnel(IEnergyFunnelSourcePort source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (!CanMove) return 0;
        var room = _buffer.Room;
        if (room == 0) return 0;
        var taken = source.Take(room);
        if (taken <= 0) return 0;
        var writes = new List<(EnergyBalance, long)>();
        var stored = _buffer.PlanFill(Math.Min(taken, room), writes);
        var applied = BalanceWrites.TryApply(writes);
        var excess = taken - (applied ? stored : 0);
        if (excess > 0 && !source.TryReturn(excess))
            throw new EnergyLedgerException("Energy taken from the controller slot could not be stored or returned.");
        return applied ? stored : 0;
    }

    /// <summary>
    /// Pays one night's standby draw in full or not at all: the battery and the buffer pay what they can and the slot
    /// item pays the rest by the game's rules. Balances are only changed after the slot item has paid.
    /// </summary>
    /// <exception cref="EnergyLedgerException">The slot item paid but the balances could not be changed.</exception>
    internal EnergySettlement SettleCycle()
    {
        var demand = _idlePowerUsage;
        if (!IsControllerOnline) return new EnergySettlement(EnergySettlementStatus.NoController, demand, 0, 0);
        if (!IsAvailable) return new EnergySettlement(EnergySettlementStatus.Unavailable, demand, 0, 0);
        if (demand == 0)
        {
            return new EnergySettlement(IsNetworkPowered() ? EnergySettlementStatus.Paid : EnergySettlementStatus.Unpaid,
                0, 0, 0);
        }

        var writes = new List<(EnergyBalance, long)>();
        var fromStorage = PlanDrain(demand, writes);
        var shortfall = demand - fromStorage;
        if (shortfall > 0 && (_fallback == null || !_fallback.CanSupply(shortfall) || !_fallback.TrySupply(shortfall)))
            return new EnergySettlement(EnergySettlementStatus.Unpaid, demand, 0, 0);

        if (!BalanceWrites.TryApply(writes))
        {
            if (shortfall > 0) throw new EnergyLedgerException("The slot item paid but the stored balances changed.");
            return new EnergySettlement(EnergySettlementStatus.Unpaid, demand, 0, 0);
        }

        return new EnergySettlement(EnergySettlementStatus.Paid, demand, fromStorage, shortfall);
    }

    private long PlanDrain(long amount, List<(EnergyBalance, long)> writes)
    {
        var taken = 0L;
        foreach (var storage in _storages.OrderByDescending(storage => storage.GetPriority()))
            taken += storage.PlanDrain(amount - taken, writes);
        return taken;
    }

    private long PlanFill(long amount, List<(EnergyBalance, long)> writes)
    {
        var stored = 0L;
        foreach (var storage in _storages.OrderBy(storage => storage.GetPriority()))
            stored += storage.PlanFill(amount - stored, writes);
        return stored;
    }
}
