using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Network;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>What the bus window shows for one bus.</summary>
internal sealed class IOBusDisplay
{
    internal IOBusDisplay(BusReadResult read, int moduleCount, string networkKey,
        IReadOnlyDictionary<int, BusTargetStatus> targets, IReadOnlyDictionary<int, BusRunResult> results,
        IReadOnlyCollection<int> loopSlots)
    {
        LoopSlots = loopSlots;
        Read = read;
        ModuleCount = moduleCount;
        NetworkKey = networkKey;
        Targets = targets;
        Results = results;
    }

    internal BusReadResult Read { get; }
    internal int ModuleCount { get; }
    internal string NetworkKey { get; }
    internal IReadOnlyDictionary<int, BusTargetStatus> Targets { get; }
    internal IReadOnlyDictionary<int, BusRunResult> Results { get; }

    /// <summary>Gets the slots that share their target with a slot of the other kind of bus that may pass items or liquid back.</summary>
    internal IReadOnlyCollection<int> LoopSlots { get; }
}

/// <summary>Reads what the bus window shows, without moving anything.</summary>
internal sealed class IOBusDisplayReader
{
    private readonly BusTickManagerService _service;
    private readonly GridNetworkPowerCoordinator _power;
    private readonly NativeNetworkScanner _scanner;

    internal IOBusDisplayReader(BusTickManagerService service, GridNetworkPowerCoordinator power, NativeNetworkScanner scanner)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _power = power ?? throw new ArgumentNullException(nameof(power));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
    }

    internal IOBusDisplay Read(IOBusPart part)
    {
        var read = part.ReadConfig();
        return new IOBusDisplay(read, BusModuleFactory.SlotExpansionCount(part.Bus), NetworkKey(part.Bus), part.Targets,
            part.Results, LoopSlots(part, read));
    }

    /// <summary>
    /// Finds the slots whose target a slot of the other kind of bus in the same network also links to, where items the
    /// export slot sends may be taken straight back. Reading never moves anything.
    /// </summary>
    private IReadOnlyCollection<int> LoopSlots(IOBusPart part, BusReadResult read)
    {
        var loops = new HashSet<int>();
        if (read.State != BusConfigState.Readable) return loops;
        var other = part.Kind == IOBusKind.Import ? IOBusKind.Export : IOBusKind.Import;
        NativeGridSnapshot snapshot;
        Grid grid;
        try
        {
            snapshot = _scanner.Capture(part.Bus);
            grid = snapshot.FindGrid(part.Bus);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            return loops;
        }

        foreach (var slot in read.Config.Slots)
        {
            if (!slot.Enabled || slot.Target is not { } target) continue;
            foreach (var (bus, ordinal) in _service.Links.LinkedTo(target, other))
            {
                if (_service.Find(bus) is not { } peer || !SameGrid(snapshot, grid, bus)) continue;
                var peerRead = peer.ReadConfig();
                if (peerRead.State != BusConfigState.Readable || !peerRead.Config.TryGet(ordinal, out var peerSlot)) continue;
                if (peerSlot.Content != slot.Content) continue;
                if (slot.Content == BusSlotContent.Fluids)
                {
                    var (taken, sent) = part.Kind == IOBusKind.Import ? (slot, peerSlot) : (peerSlot, slot);
                    if (!BusFluidFilter.MayLoop(new BusFluidFilter(IOBusKind.Import, taken), new BusFluidFilter(IOBusKind.Export, sent))) continue;
                    loops.Add(slot.Ordinal);
                    break;
                }

                var (import, export, exportSlot) = part.Kind == IOBusKind.Import
                    ? (part.FilterOf(slot), peer.FilterOf(peerSlot), peerSlot)
                    : (peer.FilterOf(peerSlot), part.FilterOf(slot), slot);
                var samples = exportSlot.ItemRules.Where(rule => rule.DisplayKey != null).Select(rule => rule.DisplayKey!);
                if (!BusLoopDetector.MayLoop(import, export, samples)) continue;
                loops.Add(slot.Ordinal);
                break;
            }
        }

        return loops;
    }

    private static bool SameGrid(NativeGridSnapshot snapshot, Grid grid, GameItem bus)
    {
        try { return ReferenceEquals(snapshot.FindGrid(bus), grid); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException) { return false; }
    }

    private string NetworkKey(GameItem bus)
    {
        try
        {
            var snapshot = _scanner.Capture(bus);
            var grid = snapshot.FindGrid(bus);
            var status = GridNetworkStatusPresenter.Resolve(grid.GetPathingService().GetControllerState(),
                _power.IsPowered(snapshot, grid));
            return GridNetworkTooltipPresenter.GetStatusKey(status);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            return "network_status_no_controller";
        }
    }
}
