using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;

/// <summary>Why an editor change was or was not applied.</summary>
public enum FluidEditorOutcome
{
    /// <summary>The change was applied.</summary>
    Done,

    /// <summary>No slot is selected, or the selected slot is gone.</summary>
    NoSlot,

    /// <summary>The sample held no liquid; pick another container.</summary>
    EmptySample,

    /// <summary>Every rule slot is in use.</summary>
    Full,

    /// <summary>The slot's bucket holds liquid, so it cannot be removed.</summary>
    HoldsLiquid,

    /// <summary>The value is out of range for its operator.</summary>
    Invalid,

    /// <summary>The rule cannot be read, so a copy would accept any liquid.</summary>
    Damaged,
}

/// <summary>
/// The fluid rule editor of the cell workbench. It edits a copy of a cell's rule slots on the partition grid; the
/// window saves <see cref="Config"/> after each applied change. A sample is only read: the container and its liquid
/// stay put.
/// </summary>
public sealed class FluidPartitionEditor
{
    private readonly Func<int, FluidMixture> _bucketOf;
    private readonly Func<FluidKey, string> _defaultName;
    private readonly int _columns;
    private readonly Dictionary<int, FluidMixture> _samples = new();
    private FluidConditionRows _rows = new();

    /// <summary>Creates an editor.</summary>
    /// <param name="config">The cell's rule slots.</param>
    /// <param name="bucketOf">Reads what a slot's bucket holds, or an empty mixture when it has none.</param>
    /// <param name="defaultName">Names a new partition after the sample's largest liquid.</param>
    /// <param name="columns">The grid width, which decides the nearest free cell.</param>
    public FluidPartitionEditor(FluidPartitionConfig config, Func<int, FluidMixture> bucketOf, Func<FluidKey, string> defaultName,
        int columns)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        _bucketOf = bucketOf ?? throw new ArgumentNullException(nameof(bucketOf));
        _defaultName = defaultName ?? throw new ArgumentNullException(nameof(defaultName));
        if (columns < 1) throw new ArgumentOutOfRangeException(nameof(columns));
        _columns = columns;
    }

    /// <summary>Gets the edited rule slots.</summary>
    public FluidPartitionConfig Config { get; private set; }

    /// <summary>Gets the selected slot id, or null when a new slot would be created.</summary>
    public int? SelectedSlotId { get; private set; }

    /// <summary>Gets the selected slot, or null.</summary>
    public FluidRuleSlot? Selected => SelectedSlotId is { } id ? Config.Find(id) : null;

    /// <summary>Gets the selected slot's conditions with their identifiers while it stays selected.</summary>
    public IReadOnlyList<FluidConditionRow> Rows => _rows.Read(Selected?.Conditions ?? Array.Empty<FluidCondition>());

    /// <summary>Gets the number of slots in use.</summary>
    public int Used => Config.Slots.Count;

    /// <summary>Gets the number of slots the cell offers.</summary>
    public int Capacity => Config.Capacity;

    /// <summary>Gets whether a free grid cell is left.</summary>
    public bool CanAdd => !Config.IsFull;

    /// <summary>Gets the slot at a grid cell, or null.</summary>
    public FluidRuleSlot? At(int position) => Config.At(position);

    /// <summary>
    /// Gets the cell a new slot dropped on <paramref name="origin"/> lands in: that cell when free, otherwise the
    /// nearest free one; -1 when the grid is full.
    /// </summary>
    public int LandingSlot(int origin)
    {
        if (!CanAdd) return -1;
        if (origin >= 0 && origin < Capacity && At(origin) == null) return origin;
        return SlotGridOps.NearestFree(Math.Max(0, origin), new HashSet<int>(Config.Positions), Capacity, _columns);
    }

    /// <summary>
    /// Creates a slot from a sample at the cell it lands in, named after the largest liquid. Gives the cell, or -1
    /// when nothing was added.
    /// </summary>
    public FluidEditorOutcome AddSample(FluidMixture sample, int origin, out int position)
    {
        if (sample == null) throw new ArgumentNullException(nameof(sample));
        position = -1;
        if (sample.IsEmpty) return FluidEditorOutcome.EmptySample;
        var name = Clip(_defaultName(FluidNaming.DefaultPartitionComponent(sample)));
        var outcome = Insert(origin, id => FluidRuleSlot.FromSample(id, sample, name), out position);
        if (outcome == FluidEditorOutcome.Done) _samples[At(position)!.SlotId] = sample;
        return outcome;
    }

    /// <summary>Gets the sample a slot was made from while this editor is open, or null.</summary>
    public FluidMixture? SampleOf(int slotId) => _samples.TryGetValue(slotId, out var sample) ? sample : null;

    /// <summary>
    /// Copies the slot at <paramref name="source"/> under a new id into the nearest free cell: its conditions,
    /// names and color, but not its bucket. The copy matches after the source when it lands later in the grid.
    /// </summary>
    public FluidEditorOutcome Duplicate(int source, out int position)
    {
        position = -1;
        if (At(source) is not { } slot) return FluidEditorOutcome.NoSlot;
        if (slot.IsDamaged) return FluidEditorOutcome.Damaged;
        return Insert(source, id => new FluidRuleSlot(id, slot.Conditions, slot.PartitionName,
            slot.TerminalName, slot.AutoNameEnabled, slot.AutoNameMax, slot.ColorMode, slot.CustomRgb), out position);
    }

    /// <summary>Moves the slot at <paramref name="from"/> to <paramref name="to"/>, swapping with a slot already there.</summary>
    public bool Move(int from, int to)
    {
        if (from == to || At(from) is not { } slot) return false;
        if (Config.TryMove(slot.SlotId, to, out var result) != FluidPartitionEdit.Done) return false;
        Config = result;
        return true;
    }

    /// <summary>
    /// Removes the slots at the given cells whose buckets are empty. Gives how many were kept because their buckets
    /// hold liquid; <paramref name="removed"/> counts the slots taken away.
    /// </summary>
    public int RemoveMany(IEnumerable<int> positions, out int removed)
    {
        if (positions == null) throw new ArgumentNullException(nameof(positions));
        var ids = positions.Distinct().Select(At).Where(slot => slot != null).Select(slot => slot!.SlotId).ToArray();
        return RemoveIds(ids, out removed);
    }

    /// <summary>Removes every slot whose bucket is empty; gives how many were kept because they hold liquid.</summary>
    public int Clear(out int removed) => RemoveIds(Config.Slots.Select(slot => slot.SlotId).ToArray(), out removed);

    /// <summary>Selects a slot, or null to make the next sample create one.</summary>
    public void Select(int? slotId)
    {
        var selected = slotId is { } id && Config.Find(id) == null ? null : slotId;
        if (selected != SelectedSlotId) _rows = new FluidConditionRows();
        SelectedSlotId = selected;
    }

    /// <summary>Gets whether a slot's bucket holds liquid, which keeps the slot from being removed.</summary>
    public bool HoldsLiquid(int slotId) => !_bucketOf(slotId).IsEmpty;

    /// <summary>Gets what a slot's bucket holds, or an empty mixture.</summary>
    public FluidMixture StoredIn(int slotId) => _bucketOf(slotId);

    /// <summary>Gets what the selected slot's bucket holds, or an empty mixture.</summary>
    public FluidMixture Stored() => SelectedSlotId is { } id ? _bucketOf(id) : FluidMixture.Empty;

    /// <summary>Gets why the selected slot can accept nothing; empty when it can, or without a slot.</summary>
    public IReadOnlyList<FluidRuleIssue> Issues() =>
        Selected is { } slot ? FluidRuleCheck.Issues(slot) : Array.Empty<FluidRuleIssue>();

    /// <summary>Adds conditions after the present ones.</summary>
    public FluidEditorOutcome AddConditions(IEnumerable<FluidCondition> conditions)
    {
        if (conditions == null) throw new ArgumentNullException(nameof(conditions));
        var added = conditions.ToArray();
        return added.Length == 0 ? FluidEditorOutcome.Invalid : EditConditions(rows => rows.Adding(added));
    }

    /// <summary>Replaces a condition of the selected slot. Conditions no batch can meet are kept.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No condition has this identifier.</exception>
    public FluidEditorOutcome ReplaceCondition(RowId id, FluidCondition condition)
    {
        if (condition == null) throw new ArgumentNullException(nameof(condition));
        return EditConditions(rows => rows.Replacing(id, condition) ?? throw NoRow(id));
    }

    /// <summary>Removes a condition of the selected slot; a slot left without conditions takes any liquid.</summary>
    /// <exception cref="ArgumentOutOfRangeException">No condition has this identifier.</exception>
    public FluidEditorOutcome RemoveCondition(RowId id) => EditConditions(rows => rows.Removing(id) ?? throw NoRow(id));

    /// <summary>
    /// Gives the selected slot, whose saved rule could not be read, a new rule without conditions. It takes any liquid
    /// until the player adds some.
    /// </summary>
    public FluidEditorOutcome ResetDamaged() => Selected is { IsDamaged: true } slot
        ? Replace(slot.WithConditions(Array.Empty<FluidCondition>())) : FluidEditorOutcome.NoSlot;

    /// <summary>Renames the selected slot; an empty terminal name shows the partition name.</summary>
    public FluidEditorOutcome SetNames(string partitionName, string? terminalName)
    {
        if (string.IsNullOrWhiteSpace(partitionName) || partitionName.Length > FluidRuleSlot.MaxNameLength ||
            terminalName?.Length > FluidRuleSlot.MaxNameLength)
            return FluidEditorOutcome.Invalid;
        return Selected is { } slot ? Replace(slot.WithNames(partitionName, terminalName)) : FluidEditorOutcome.NoSlot;
    }

    /// <summary>Sets whether the terminal names a filled bucket after its liquids, and how many it lists.</summary>
    public FluidEditorOutcome SetAutoName(bool enabled, int max)
    {
        if (Selected is not { } slot) return FluidEditorOutcome.NoSlot;
        return max < 1 || max > FluidRuleSlot.MaxAutoNameMax ? FluidEditorOutcome.Invalid : Replace(slot.WithAutoName(enabled, max));
    }

    /// <summary>Sets the display color: automatic, or a custom 24-bit RGB value.</summary>
    public FluidEditorOutcome SetColor(FluidColorMode mode, int? customRgb)
    {
        if (Selected is not { } slot) return FluidEditorOutcome.NoSlot;
        if (mode == FluidColorMode.Custom && customRgb is not (>= 0 and <= 0xFFFFFF)) return FluidEditorOutcome.Invalid;
        return Replace(slot.WithColor(mode, customRgb));
    }

    /// <summary>Removes the selected slot; a slot holding liquid stays until its bucket is emptied.</summary>
    public FluidEditorOutcome RemoveSelected()
    {
        if (SelectedSlotId is not { } id) return FluidEditorOutcome.NoSlot;
        var edit = Config.TryRemove(id, HoldsLiquid, out var result);
        if (edit != FluidPartitionEdit.Done) return Map(edit);
        Config = result;
        SelectedSlotId = null;
        return FluidEditorOutcome.Done;
    }

    internal bool TryCommitEdit(Func<bool> edit, Func<FluidPartitionConfig, bool> save)
    {
        var previous = Config;
        var selection = SelectedSlotId;
        var rows = _rows.Current;
        var committed = false;
        try
        {
            committed = edit() && save(Config);
            return committed;
        }
        finally
        {
            if (!committed)
            {
                Config = previous;
                SelectedSlotId = selection;
                _rows.Accept(rows);
            }
        }
    }

    private FluidEditorOutcome Insert(int origin, Func<int, FluidRuleSlot> create, out int position)
    {
        position = LandingSlot(origin);
        if (position < 0 || !Config.TryAdd(position, create, out var added, out _))
        {
            position = -1;
            return FluidEditorOutcome.Full;
        }

        Config = added;
        return FluidEditorOutcome.Done;
    }

    private int RemoveIds(IReadOnlyList<int> ids, out int removed)
    {
        removed = 0;
        var kept = 0;
        var config = Config;
        foreach (var id in ids)
        {
            var edit = config.TryRemove(id, HoldsLiquid, out var result);
            if (edit == FluidPartitionEdit.HoldsLiquid) kept++;
            else if (edit == FluidPartitionEdit.Done)
            {
                config = result;
                removed++;
            }
        }

        Config = config;
        if (SelectedSlotId is { } selected && config.Find(selected) == null) SelectedSlotId = null;
        return kept;
    }

    private FluidEditorOutcome EditConditions(Func<FluidConditionRows, IReadOnlyList<FluidConditionRow>> edit)
    {
        if (Selected is not { } slot) return FluidEditorOutcome.NoSlot;
        _rows.Read(slot.Conditions);
        var rows = edit(_rows);
        var outcome = Replace(slot.WithConditions(rows.Select(row => row.Condition)));
        if (outcome == FluidEditorOutcome.Done) _rows.Accept(rows);
        return outcome;
    }

    private static ArgumentOutOfRangeException NoRow(RowId id) => new(nameof(id), id, "No condition has this identifier.");

    private FluidEditorOutcome Replace(FluidRuleSlot slot)
    {
        var edit = Config.TryReplace(slot, out var result);
        if (edit == FluidPartitionEdit.Done) Config = result;
        return Map(edit);
    }

    private static FluidEditorOutcome Map(FluidPartitionEdit edit) => edit switch
    {
        FluidPartitionEdit.Done => FluidEditorOutcome.Done,
        FluidPartitionEdit.HoldsLiquid => FluidEditorOutcome.HoldsLiquid,
        _ => FluidEditorOutcome.NoSlot,
    };

    private static string Clip(string name) =>
        name.Length <= FluidRuleSlot.MaxNameLength ? name : name.Substring(0, FluidRuleSlot.MaxNameLength);
}
