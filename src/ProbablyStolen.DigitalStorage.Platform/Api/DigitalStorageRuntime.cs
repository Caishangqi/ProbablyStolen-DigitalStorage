using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Api;

/// <summary>The public API entry of one mod lifecycle; created by the platform composition.</summary>
internal sealed class DigitalStorageRuntime : IDigitalStorageRuntime
{
    private readonly ExternalAccessScope _access;
    private readonly GridHelper _grids;
    private readonly SlotMetricsService _slotMetrics;
    private long _run;

    /// <param name="networkPower">Network scanning, power and terminal storage operations.</param>
    /// <param name="scanner">The network scanner.</param>
    /// <param name="slotMetrics">The slot measurements of the terminal and the partition editor.</param>
    /// <param name="log">Writes a warning.</param>
    /// <param name="retryTransfers">Lets logistics retry after the API moves an item.</param>
    internal DigitalStorageRuntime(GridNetworkPowerCoordinator networkPower, NativeNetworkScanner scanner,
        SlotMetricsService slotMetrics, Action<string> log, Action retryTransfers)
    {
        _slotMetrics = slotMetrics ?? throw new ArgumentNullException(nameof(slotMetrics));
        if (networkPower == null) throw new ArgumentNullException(nameof(networkPower));
        if (scanner == null) throw new ArgumentNullException(nameof(scanner));
        if (log == null) throw new ArgumentNullException(nameof(log));
        if (retryTransfers == null) throw new ArgumentNullException(nameof(retryTransfers));

        var thread = new ApiThread();
        _access = new ExternalAccessScope(root => CellPages.CellOfStored(root, out _), IsCellOnline, networkPower.Storage.Compact,
            () => UnityEngine.Time.frameCount, () => thread.IsMain, log);
        _grids = new GridHelper(scanner,
            (snapshot, grid) =>
            {
                var controller = GridNetworkPowerCoordinator.OnlineController(snapshot, grid);
                var revision = scanner.TopologyRevision;
                var anchor = snapshot.FindMachine(grid.Nodes[0]);
                var run = _run;
                bool IsLive()
                {
                    if (_run != run || !grid.Nodes.All(node => NativeNetworkScanner.CanAccessGrid(snapshot.FindMachine(node))))
                        return false;
                    if (scanner.TopologyRevision == revision) return true;
                    var current = scanner.Capture(anchor);
                    var nodes = current.FindGrid(anchor).Nodes;
                    if (nodes.Count != grid.Nodes.Count || !grid.Nodes.All(node =>
                        nodes.Any(candidate => ReferenceEquals(current.FindMachine(candidate), snapshot.FindMachine(node))))) return false;
                    revision = scanner.TopologyRevision;
                    return true;
                }
                return new ApiEnergyService(networkPower.GetEnergyService(snapshot, grid), thread, IsLive,
                    (wasPowered, powered, increased) => networkPower.ReportCommittedEnergy(controller, wasPowered, powered, increased));
            },
            machine =>
            {
                var run = _run;
                return new NetworkStorageFacade(networkPower.Storage, machine, _access, thread, log, retryTransfers, () => _run == run);
            });
    }

    /// <inheritdoc />
    public IGridHelper Grids => _grids;

    /// <inheritdoc />
    public IExternalAccess ExternalAccess => _access;

    /// <inheritdoc />
    public ISlotMetricsProvider SlotMetrics => _slotMetrics;

    /// <summary>Forgets work left from the previous game; call before integrations see the new one.</summary>
    internal void OnGameLoading()
    {
        _run++;
        _access.DiscardPending();
    }

    // A cell is reachable when it sits in a drive bay of an online network and its pages can be read.
    private bool IsCellOnline(GameItem cell)
    {
        var drive = cell.parentInventory?.GetParentItem();
        return drive != null && drive.identifier == DriveItem.ItemId && NativeCellResolver.IsInDriveBay(cell) &&
            CellHealth.Get(cell).IsMountable &&
            _grids.TryGetNode(drive, out var node) && node!.IsOnline;
    }
}
