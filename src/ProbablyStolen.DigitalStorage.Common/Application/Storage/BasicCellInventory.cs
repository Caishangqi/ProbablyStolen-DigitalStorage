using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Application.Storage;

/// <summary>
/// One storage cell: byte billing, type limit, partition, equal share and status,
/// with native moves through <see cref="ICellPagesPort"/>. Billing counts area units (units * w * h), eight per
/// byte.
/// </summary>
public sealed class BasicCellInventory : IStorageCell, IRootStorage
{
    private readonly CellView _view;
    private readonly ICellPagesPort _pages;

    /// <summary>Creates the inventory over a view read for this operation; moves keep the view current.</summary>
    public BasicCellInventory(CellView view, ICellPagesPort pages)
    {
        _view = view ?? throw new ArgumentNullException(nameof(view));
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
    }

    /// <summary>Gets the live view of this operation.</summary>
    public CellView View => _view;

    private StorageTier Tier => _view.Rules.Tier;

    /// <summary>Gets the byte capacity.</summary>
    public long GetTotalBytes() => Tier.GetBytes();

    /// <summary>Gets <c>ceil(types * typeBudget / typeLimit) + ceil(areaUnits / 8)</c>.</summary>
    public long GetUsedBytes() => _view.UsedBytes();

    /// <summary>Gets the free bytes; negative when an older cell is over its capacity.</summary>
    public long GetFreeBytes() => checked(GetTotalBytes() - GetUsedBytes());

    /// <summary>Gets the stored area units.</summary>
    public long GetStoredItemCount() => _view.Usage.AreaUnits;

    /// <summary>Gets the area units that still fit, including the unused part of the last byte; never negative.</summary>
    public long GetRemainingItemCount()
    {
        var remaining = checked(GetFreeBytes() * CellView.AreaUnitsPerByte + GetUnusedItemCount());
        return Math.Max(0, remaining);
    }

    /// <summary>Gets the stored type count.</summary>
    public long GetStoredItemTypes() => _view.TypeCount;

    /// <summary>Gets the effective type limit.</summary>
    public long GetTotalItemTypes() => _view.StorageTypeLimit;

    /// <summary>Gets how many more types fit, bounded by both the type limit and the free bytes; never negative.</summary>
    public long GetRemainingItemTypes()
    {
        // The largest type count t whose ceil(t * budget / limit) still fits beside the stored area.
        var areaBytes = (GetStoredItemCount() + CellView.AreaUnitsPerByte - 1) / CellView.AreaUnitsPerByte;
        var forTypes = Math.Max(0, checked(GetTotalBytes() - areaBytes));
        var byBytes = checked(forTypes * _view.StorageTypeLimit) / Tier.GetTypeBudget() - GetStoredItemTypes();
        return Math.Max(0, Math.Min(byBytes, GetTotalItemTypes() - GetStoredItemTypes()));
    }

    /// <summary>Gets whether one more type fits: its type cost and at least one area unit, and a free type slot.</summary>
    public bool CanHoldNewItem()
    {
        var usedAfter = CellView.UsedBytes(checked(_view.TypeCount + 1), checked(GetStoredItemCount() + 1),
            Tier.GetTypeBudget(), _view.StorageTypeLimit);
        return usedAfter <= GetTotalBytes() && GetRemainingItemTypes() > 0;
    }

    /// <inheritdoc />
    public CellState GetStatus()
    {
        if (GetStoredItemTypes() == 0) return CellState.Empty;
        if (CanHoldNewItem()) return CellState.NotEmpty;
        return GetRemainingItemCount() > 0 ? CellState.TypesFull : CellState.Full;
    }

    /// <inheritdoc />
    public KeyType GetKeyType() => KeyType.Items();

    /// <inheritdoc />
    public void Persist()
    {
    }

    /// <inheritdoc />
    public bool IsPreferredStorageFor(ItemKey what, IActionSource source) => what != null && _view.Contains(what);

    /// <inheritdoc />
    public InsertResult Insert(IRootSource roots, Actionable mode, IActionSource source)
    {
        if (roots == null) throw new ArgumentNullException(nameof(roots));
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (mode == Actionable.Simulate) return SimulateInsert(roots, source);

        var mark = TransferProfile.Mark();
        var drain = RootTransfer.Drain(roots, new CellRootSink(_view, _pages), source);
        TransferProfile.Add(TransferPart.CellInsert, mark);
        return new InsertResult(drain.MovedUnits.Changes.Values.Sum(), drain.LastStep, drain.MovedUnits);
    }

    /// <inheritdoc />
    public ExtractResult Extract(ItemKey what, long amount, IRootSink destination, Actionable mode, IActionSource source)
    {
        if (what == null) throw new ArgumentNullException(nameof(what));
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "Extract at least one unit.");
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        if (source == null) throw new ArgumentNullException(nameof(source));

        var stored = _pages.StoredRoots(what);
        var changes = new StorageChangeSet();
        long extracted = 0;
        if (mode == Actionable.Simulate)
        {
            // Each root is checked against the destination alone; the destination cannot simulate a sequence.
            foreach (var root in stored.Snapshot())
            {
                if (extracted >= amount) break;
                var planned = destination.Accept(root, Actionable.Simulate, source);
                if (!planned.IsMoved) return new ExtractResult(extracted, planned, changes);
                extracted = checked(extracted + root.Units);
                changes.Add(root.Key, -root.Units);
            }

            return new ExtractResult(extracted, extracted >= amount ? TransferStep.Moved : TransferStep.SourceEmpty, changes);
        }

        var step = TransferStep.Moved;
        var extractMark = TransferProfile.Mark();
        while (extracted < amount)
        {
            if (!stored.TryPeekFirst(out var root))
            {
                step = TransferStep.SourceEmpty;
                break;
            }
            step = MoveOut(stored, root, destination, source, out var moved);
            if (moved == 0) break;
            extracted = checked(extracted + moved);
            changes.Add(what, -moved);
        }

        TransferProfile.Add(TransferPart.SourceExtract, extractMark);
        return new ExtractResult(extracted, step, changes);
    }

    /// <summary>Moves at most one root and accounts for a confirmed partial merge without releasing its slot.</summary>
    internal ExtractResult ExtractFirstRoot(ItemKey what, IRootSink destination, IActionSource source)
    {
        var stored = _pages.StoredRoots(what);
        var changes = new StorageChangeSet();
        if (!stored.TryPeekFirst(out var root)) return new ExtractResult(0, TransferStep.SourceEmpty, changes);

        var step = MoveOut(stored, root, destination, source, out var moved);
        if (moved > 0) changes.Add(root.Key, -moved);
        return new ExtractResult(moved, step, changes);
    }

    // Moves one root and records what left. A destination may take part of it into a stack it already holds; the rest
    // stays in its slot and the step is Returned.
    private TransferStep MoveOut(IRootSource stored, RootSnapshot root, IRootSink destination, IActionSource source, out long moved)
    {
        moved = 0;
        var step = RootTransfer.MoveFirst(new SingleRootSource(stored, root), destination, source);
        var slot = _view.SlotAt(root.Page, root.X, root.Y);
        if (step.IsMoved)
        {
            moved = root.Units;
            _view.RecordRemoved(root.Page, slot, root.Key, moved, root.Size);
        }
        else if (step.Outcome == TransferOutcome.Returned)
        {
            if (!SingleRootSource.TryFind(stored, root.Page, root.X, root.Y, out var rest) ||
                !ReferenceEquals(rest.PhysicalIdentity, root.PhysicalIdentity) || !rest.Size.Equals(root.Size) ||
                !rest.Key.Equals(root.Key) || rest.Units > root.Units) return TransferStep.Unowned;

            moved = root.Units - rest.Units;
            if (moved > 0) _view.RecordUnitsRemoved(root.Page, slot, root.Key, moved, rest.Units, root.Size);
        }
        return step;
    }

    /// <summary>
    /// Moves the one stored root of <paramref name="what"/> whose top-left corner is at <paramref name="page"/>
    /// (<paramref name="x"/>, <paramref name="y"/>) into the destination, through the same atomic transfer as
    /// <see cref="Extract"/>. Page positions are only unique inside one cell, so callers address the cell first.
    /// </summary>
    /// <returns>
    /// <see cref="TransferStep.SourceEmpty"/> when this cell holds no such root, <see cref="TransferStep.Moved"/> when
    /// all of it left, or the step that stopped it with the units that left before.
    /// </returns>
    public ExtractResult ExtractRoot(ItemKey what, int page, int x, int y, IRootSink destination, Actionable mode, IActionSource source)
    {
        if (what == null) throw new ArgumentNullException(nameof(what));
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        if (source == null) throw new ArgumentNullException(nameof(source));

        var stored = _pages.StoredRoots(what);
        var changes = new StorageChangeSet();
        if (!SingleRootSource.TryFind(stored, page, x, y, out var target))
            return new ExtractResult(0, TransferStep.SourceEmpty, changes);
        if (mode == Actionable.Simulate)
        {
            var planned = destination.Accept(target, Actionable.Simulate, source);
            if (planned.IsMoved) changes.Add(target.Key, -target.Units);
            return new ExtractResult(planned.IsMoved ? target.Units : 0, planned, changes);
        }

        // After part of the root topped up one stack, the rest is offered again for another stack or a free place.
        long extracted = 0;
        TransferStep step;
        do
        {
            step = MoveOut(stored, target, destination, source, out var moved);
            if (moved == 0) break;
            extracted += moved;
        } while (!step.IsMoved && SingleRootSource.TryFind(stored, page, x, y, out target));
        if (extracted > 0) changes.Add(what, -extracted);
        return new ExtractResult(extracted, step, changes);
    }

    /// <inheritdoc />
    public void GetAvailableStacks(KeyCounter output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        foreach (var entry in _view.Usage.Types) output.Add(entry.Key, entry.Value.Units);
    }

    /// <inheritdoc />
    public void GetAvailablePieces(KeyCounter output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        foreach (var entry in _view.Usage.Types) output.Add(entry.Key, entry.Value.Pieces);
    }

    /// <inheritdoc />
    public string GetDescription() => $"{Tier.Name} storage cell";

    // Area units left unused in the last partly used byte.
    private long GetUnusedItemCount()
    {
        var used = GetStoredItemCount() % CellView.AreaUnitsPerByte;
        return used == 0 ? 0 : CellView.AreaUnitsPerByte - used;
    }

    private InsertResult SimulateInsert(IRootSource roots, IActionSource source)
    {
        // One root never sees an earlier root's effect, and the sink's simulation does not write the view, so the
        // live view answers it directly. Copying the view would cost more the larger the cell, once per offered root.
        var first = roots.Snapshot().Take(2).ToArray();
        if (first.Length == 1)
        {
            var root = first[0];
            var only = new CellRootSink(_view, NoNativePages.Instance).Accept(root, Actionable.Simulate, source);
            if (!only.IsMoved) return new InsertResult(0, only, new StorageChangeSet());
            var single = new StorageChangeSet();
            single.Add(root.Key, root.Units);
            return new InsertResult(root.Units, TransferStep.SourceEmpty, single);
        }

        var copy = _view.Clone();
        var changes = new StorageChangeSet();
        long inserted = 0;
        foreach (var root in roots.Snapshot())
        {
            var step = new CellRootSink(copy, NoNativePages.Instance).Accept(root, Actionable.Simulate, source);
            if (!step.IsMoved) return new InsertResult(inserted, step, changes);

            var plan = CellStorePlanner.Plan(copy, root.ToCandidate());
            if (plan.NewPage is { } geometry) copy.AppendPage(geometry);
            copy.RecordStored(plan.Page, plan.Slot, root.Key, root.Units, root.Size);
            inserted = checked(inserted + root.Units);
            changes.Add(root.Key, root.Units);
        }

        return new InsertResult(inserted, TransferStep.SourceEmpty, changes);
    }

    // Simulation never reaches the port; a call would mean a simulated path tried to move an item.
    private sealed class NoNativePages : ICellPagesPort
    {
        internal static readonly NoNativePages Instance = new();

        public bool TryAppendStripPage(PageGeometry page) => throw new InvalidOperationException("Simulation cannot append pages.");

        public TransferStep MoveInto(RootSnapshot root, int page, int slot, out ItemKey stored) =>
            throw new InvalidOperationException("Simulation cannot move items.");

        public IRootSource StoredRoots(ItemKey key) => throw new InvalidOperationException("Simulation cannot read pages.");
    }
}
