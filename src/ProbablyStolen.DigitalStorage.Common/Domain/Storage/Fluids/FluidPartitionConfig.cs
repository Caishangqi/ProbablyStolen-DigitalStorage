using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// The rule slots of one fluid cell, each at a cell of the partition grid. Gaps are allowed, and slots are kept in grid
/// order, which is also the order a batch tries them in. Slots holding liquid can change their rule, but removal
/// is refused until the bucket is emptied or drained. Moving a slot never touches its bucket.
/// </summary>
public sealed class FluidPartitionConfig
{
    private FluidPartitionConfig(int capacity, IReadOnlyList<FluidRuleSlot> slots, IReadOnlyList<int> positions, int nextSlotId)
    {
        Capacity = capacity;
        Slots = slots;
        Positions = positions;
        NextSlotId = nextSlotId;
    }

    /// <summary>Gets an empty configuration with room for <paramref name="capacity"/> slots.</summary>
    public static FluidPartitionConfig Empty(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "A fluid cell has at least one rule slot.");
        return new FluidPartitionConfig(capacity, Array.Empty<FluidRuleSlot>(), Array.Empty<int>(), 0);
    }

    /// <summary>Restores a configuration.</summary>
    /// <exception cref="ArgumentException">
    /// Ids or positions repeat, an id reaches <paramref name="nextSlotId"/>, or a position lies outside the grid.
    /// </exception>
    public static FluidPartitionConfig Of(int capacity, IEnumerable<(int Position, FluidRuleSlot Slot)> placed, int nextSlotId)
    {
        var list = (placed ?? throw new ArgumentNullException(nameof(placed))).OrderBy(entry => entry.Position).ToArray();
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (list.Any(entry => entry.Slot == null)) throw new ArgumentException("A placed slot is missing.", nameof(placed));
        if (list.Any(entry => entry.Position < 0 || entry.Position >= capacity))
            throw new ArgumentException("A rule slot lies outside the grid.", nameof(placed));
        if (list.Select(entry => entry.Position).Distinct().Count() != list.Length)
            throw new ArgumentException("Two rule slots share a grid cell.", nameof(placed));
        if (list.Select(entry => entry.Slot.SlotId).Distinct().Count() != list.Length)
            throw new ArgumentException("Rule slot ids repeat.", nameof(placed));
        if (nextSlotId < 0 || list.Any(entry => entry.Slot.SlotId >= nextSlotId))
            throw new ArgumentException("A rule slot id is not below the next id.", nameof(nextSlotId));
        return new FluidPartitionConfig(capacity, list.Select(entry => entry.Slot).ToArray(),
            list.Select(entry => entry.Position).ToArray(), nextSlotId);
    }

    /// <summary>Gets the number of grid cells, and so of rule slots, the cell offers.</summary>
    public int Capacity { get; }

    /// <summary>Gets the slots in grid order.</summary>
    public IReadOnlyList<FluidRuleSlot> Slots { get; }

    /// <summary>Gets the grid cell of each slot, parallel to <see cref="Slots"/> and ascending.</summary>
    public IReadOnlyList<int> Positions { get; }

    /// <summary>Gets the id the next new slot receives; ids are never reused.</summary>
    public int NextSlotId { get; }

    /// <summary>Gets whether no slot is configured.</summary>
    public bool IsEmpty => Slots.Count == 0;

    /// <summary>Gets whether every grid cell holds a slot.</summary>
    public bool IsFull => Slots.Count >= Capacity;

    /// <summary>Gets the slot with <paramref name="slotId"/>, or null.</summary>
    public FluidRuleSlot? Find(int slotId) => Slots.FirstOrDefault(slot => slot.SlotId == slotId);

    /// <summary>Gets the slot at a grid cell, or null.</summary>
    public FluidRuleSlot? At(int position)
    {
        for (var index = 0; index < Positions.Count; index++)
            if (Positions[index] == position) return Slots[index];
        return null;
    }

    /// <summary>Gets the grid cell of the slot with <paramref name="slotId"/>, or -1.</summary>
    public int PositionOf(int slotId)
    {
        var index = IndexOf(slotId);
        return index < 0 ? -1 : Positions[index];
    }

    /// <summary>Adds a slot built from <paramref name="create"/>, which receives the new id, at a free grid cell.</summary>
    public bool TryAdd(int position, Func<int, FluidRuleSlot> create, out FluidPartitionConfig result, out FluidRuleSlot? added)
    {
        result = this;
        added = null;
        if (position < 0 || position >= Capacity || At(position) != null || NextSlotId == int.MaxValue) return false;
        added = create(NextSlotId);
        if (added.SlotId != NextSlotId) throw new InvalidOperationException("A new slot must use the id it was given.");
        result = With(Placed().Append((position, added)), NextSlotId + 1);
        return true;
    }

    /// <summary>
    /// Moves a slot to another grid cell; a slot already there takes the moved slot's cell. Buckets stay bound to
    /// their slots, so moving is allowed while they hold liquid.
    /// </summary>
    public FluidPartitionEdit TryMove(int slotId, int position, out FluidPartitionConfig result)
    {
        result = this;
        var index = IndexOf(slotId);
        if (index < 0) return FluidPartitionEdit.UnknownSlot;
        if (position < 0 || position >= Capacity) return FluidPartitionEdit.OutsideGrid;
        var from = Positions[index];
        if (from == position) return FluidPartitionEdit.Done;
        result = With(Placed().Select(entry => entry.Slot.SlotId == slotId ? (position, entry.Slot)
            : entry.Position == position ? (from, entry.Slot) : entry), NextSlotId);
        return FluidPartitionEdit.Done;
    }

    /// <summary>
    /// Replaces the slot with the same id. A rule only decides which batches may pour in later, so a slot whose bucket
    /// holds liquid changes too, and what the bucket already holds stays as it is even when it no longer matches.
    /// </summary>
    public FluidPartitionEdit TryReplace(FluidRuleSlot slot, out FluidPartitionConfig result)
    {
        result = this;
        var index = IndexOf(slot.SlotId);
        if (index < 0) return FluidPartitionEdit.UnknownSlot;
        var slots = Slots.ToArray();
        slots[index] = slot;
        result = new FluidPartitionConfig(Capacity, slots, Positions, NextSlotId);
        return FluidPartitionEdit.Done;
    }

    /// <summary>Removes a slot whose bucket is empty.</summary>
    public FluidPartitionEdit TryRemove(int slotId, Func<int, bool> holdsLiquid, out FluidPartitionConfig result)
    {
        result = this;
        if (IndexOf(slotId) < 0) return FluidPartitionEdit.UnknownSlot;
        if (holdsLiquid(slotId)) return FluidPartitionEdit.HoldsLiquid;
        result = With(Placed().Where(entry => entry.Slot.SlotId != slotId), NextSlotId);
        return FluidPartitionEdit.Done;
    }

    private IEnumerable<(int Position, FluidRuleSlot Slot)> Placed() => Positions.Zip(Slots, (position, slot) => (position, slot));

    private FluidPartitionConfig With(IEnumerable<(int Position, FluidRuleSlot Slot)> placed, int nextSlotId)
    {
        var list = placed.OrderBy(entry => entry.Position).ToArray();
        return new FluidPartitionConfig(Capacity, list.Select(entry => entry.Slot).ToArray(),
            list.Select(entry => entry.Position).ToArray(), nextSlotId);
    }

    private int IndexOf(int slotId)
    {
        for (var index = 0; index < Slots.Count; index++)
            if (Slots[index].SlotId == slotId) return index;
        return -1;
    }
}

/// <summary>The outcome of a rule slot edit.</summary>
public enum FluidPartitionEdit
{
    /// <summary>The edit was applied.</summary>
    Done,

    /// <summary>No slot has the id.</summary>
    UnknownSlot,

    /// <summary>The slot's bucket holds liquid, so it cannot be removed.</summary>
    HoldsLiquid,

    /// <summary>The grid cell lies outside the cell's grid.</summary>
    OutsideGrid,
}
