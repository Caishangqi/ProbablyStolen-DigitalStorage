using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Native;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Where a fluid cell sits, as the terminal names it.</summary>
internal sealed class FluidCellPlace
{
    internal FluidCellPlace(GameItem cell, string driveName, int bay)
    {
        Cell = cell;
        DriveName = driveName;
        Bay = bay;
    }

    internal GameItem Cell { get; }
    internal string DriveName { get; }
    internal int Bay { get; }
}

/// <summary>The fluid cells of a terminal's network, read again on the game thread for one request or one refresh.</summary>
internal sealed class FluidReading
{
    internal FluidReading(bool online, IReadOnlyList<FluidCellMount> cells, IReadOnlyDictionary<int, FluidCellPlace> places)
    {
        Online = online;
        Cells = cells;
        Places = places;
    }

    internal bool Online { get; }
    internal IReadOnlyList<FluidCellMount> Cells { get; }
    internal IReadOnlyDictionary<int, FluidCellPlace> Places { get; }
}

internal sealed partial class StorageService
{
    private readonly FluidTransferService _fluidTransfers = new(new FluidOperationLedger(), Player);
    private long _fluidRequests;

    /// <summary>Gets the session's fluid transfer service; one per session, so its ledger sees every request.</summary>
    internal FluidTransferService FluidTransfers => _fluidTransfers;

    /// <summary>Gets a request id no earlier request of this session used.</summary>
    internal long NextFluidRequestId() => ++_fluidRequests;

    /// <summary>Opens the healthy fluid cells of the terminal's network in mount order, each with its drive priority.</summary>
    internal FluidReading ReadFluids(GameItem terminal)
    {
        var network = Connect(terminal);
        var cells = new List<FluidCellMount>();
        var places = new Dictionary<int, FluidCellPlace>();
        if (!network.Online || _sourceTransferActive) return new FluidReading(false, cells, places);
        foreach (var cell in network.Cells)
        {
            if (!FluidCellHandler.Instance.IsCell(cell)) continue;
            var bay = cell.parentInventory;
            bool StillMounted() => ReferenceEquals(cell.parentInventory, bay) && NativeCellResolver.IsInDriveBay(cell) &&
                NativeNetworkScanner.CanAccessGrid(network.Anchor);
            if (FluidCellHandler.Instance.GetCellInventory(cell, new CellMountContext(_diagnostics, null, StillMounted, null))
                is not FluidCellInventory inventory) continue;
            var drive = bay?.GetParentItem();
            var token = FluidCellTokens.Of(cell);
            var priority = drive == null ? IStorageMounts.DefaultPriority : new DriveHost(drive).GetPriority();
            cells.Add(new FluidCellMount(token, inventory, priority));
            places[token] = PlaceOf(cell);
        }
        return new FluidReading(true, cells, places);
    }

    /// <summary>Gets the drive a cell sits in and its bay, counted from one; zero when it is not in a drive bay.</summary>
    internal static FluidCellPlace PlaceOf(GameItem cell)
    {
        var bay = cell.parentInventory;
        var drive = bay?.GetParentItem();
        var bays = drive == null ? null : NativeCellResolver.GetBays(drive);
        var index = bays == null ? -1 : bays.ToList().FindIndex(slot => ReferenceEquals(slot, bay));
        return new FluidCellPlace(cell, drive == null ? string.Empty : DriveName(drive), index + 1);
    }

    /// <summary>Gets the scene the transfer service plans and commits against.</summary>
    internal FluidTransferScene FluidScene(FluidReading reading, IFluidEndpoint? container) =>
        new(reading.Online, container, reading.Cells, new FluidCellGuard(reading));

    /// <summary>Builds one terminal entry per bucket that holds liquid.</summary>
    internal static IReadOnlyList<TerminalEntry> FluidEntries(FluidReading reading)
    {
        var entries = new List<TerminalEntry>();
        var buckets = new List<FluidBucketView>();
        foreach (var mount in reading.Cells)
        {
            buckets.Clear();
            mount.Storage.GetAvailableBuckets(buckets);
            foreach (var bucket in buckets)
                if (!bucket.Contents.IsEmpty) entries.Add(FluidEntry(mount.CellToken, bucket));
        }
        return entries;
    }

    private static TerminalEntry FluidEntry(int cellToken, FluidBucketView bucket)
    {
        var key = new FluidBucketKey(cellToken, bucket.Rule.SlotId);
        var name = BucketName(bucket);
        var contents = bucket.Contents.Keys.Select(NativeLiquid.DisplayName).ToArray();
        var labels = new[] { bucket.Rule.PartitionName, bucket.Rule.TerminalName ?? string.Empty }.Concat(contents)
            .Where(text => !string.IsNullOrWhiteSpace(text)).ToArray();
        var document = new SearchDocument(name, key.GetId(), labels, descriptions: labels);
        var color = FluidColor.Resolve(bucket.Rule, NativeLiquid.ColorParts(bucket.Contents));
        return new TerminalEntry(key, bucket.Contents.Total, name, FluidKeyRenderer.SpriteKeyOf(color), document: document);
    }

    /// <summary>Gets the name a bucket card shows: its automatic or manual terminal name.</summary>
    internal static string BucketName(FluidBucketView bucket)
    {
        var components = FluidNaming.TerminalNameComponents(bucket.Rule, bucket.Contents);
        var name = components.Count == 0
            ? bucket.Rule.ManualName
            : string.Join(" / ", components.Select(NativeLiquid.DisplayName));
        return string.IsNullOrWhiteSpace(name) ? "?" : name!;
    }

    /// <summary>Gets the source that lists buckets in terminal reads.</summary>
    internal ITerminalEntrySource FluidEntrySource => _fluidEntrySource ??= new BucketEntrySource(this);

    private ITerminalEntrySource? _fluidEntrySource;

    private sealed class BucketEntrySource : ITerminalEntrySource
    {
        private readonly StorageService _service;

        internal BucketEntrySource(StorageService service) => _service = service;

        public bool OwnsCell(GameItem cell) => FluidCellHandler.Instance.IsCell(cell);

        public long Revision => FluidCellTokens.Revision;

        public IReadOnlyList<TerminalEntry> Read(GameItem terminal) => FluidEntries(_service.ReadFluids(terminal));
    }

    private static string DriveName(GameItem drive) => string.IsNullOrWhiteSpace(drive.name) ? drive.identifier : drive.name;

    // Protects cells whose bucket could not be confirmed: the cell is no longer mounted and nothing writes to it again.
    private sealed class FluidCellGuard : IFluidCellGuard
    {
        private readonly FluidReading _reading;

        internal FluidCellGuard(FluidReading reading) => _reading = reading;

        public void Protect(int cellToken)
        {
            var cell = _reading.Places.TryGetValue(cellToken, out var place) ? place.Cell : FluidCellTokens.Find(cellToken);
            if (cell == null) return;
            CellHealth.Set(cell, new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RecordInvalid));
            FluidCellTokens.Touch();
        }
    }
}
