using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Machines.Bus;

/// <summary>How a slot shows on the overview.</summary>
public enum BusSlotState
{
    /// <summary>Nothing is configured.</summary>
    Empty,
    /// <summary>Configured but not linked.</summary>
    Unlinked,
    /// <summary>Linked and the target resolves; an empty target still counts.</summary>
    Connected,
    /// <summary>Linked but the target no longer resolves.</summary>
    Lost,
    /// <summary>Configured beyond the current stage after a slot expansion module was removed; greyed and idle.</summary>
    OutOfStage,
    /// <summary>An export slot linked to a target without a whitelist, so it sends nothing.</summary>
    WhitelistEmpty,
    /// <summary>Paused because saved parts of the slot cannot be read.</summary>
    Paused,
    /// <summary>Turned off by the player.</summary>
    Disabled,
}

/// <summary>Everything the overview reads for one redraw; holds no game objects.</summary>
public sealed class BusPanelSnapshot
{
    /// <summary>Creates a snapshot.</summary>
    /// <param name="kind">Which way the bus moves items and liquid.</param>
    /// <param name="layout">The bus layout.</param>
    /// <param name="moduleCount">The installed slot expansion modules.</param>
    /// <param name="config">The configuration, empty when unreadable.</param>
    /// <param name="readable">Whether the stored configuration could be read.</param>
    /// <param name="networkKey">The localization key of the bus's network state.</param>
    /// <param name="targets">The target state of linked slots by ordinal.</param>
    /// <param name="results">The latest run of each slot by ordinal.</param>
    /// <param name="loopSlots">The slots that share their target with the other kind of bus and may pass items back.</param>
    public BusPanelSnapshot(IOBusKind kind, BusLayoutDefinition layout, int moduleCount, BusConfig config, bool readable,
        string networkKey, IReadOnlyDictionary<int, BusTargetStatus> targets, IReadOnlyDictionary<int, BusRunResult> results,
        IReadOnlyCollection<int> loopSlots)
    {
        LoopSlots = loopSlots ?? throw new ArgumentNullException(nameof(loopSlots));
        if (!Enum.IsDefined(typeof(IOBusKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        Kind = kind;
        Layout = layout ?? throw new ArgumentNullException(nameof(layout));
        ModuleCount = Math.Max(0, moduleCount);
        Config = config ?? throw new ArgumentNullException(nameof(config));
        Readable = readable;
        NetworkKey = networkKey ?? throw new ArgumentNullException(nameof(networkKey));
        Targets = targets ?? throw new ArgumentNullException(nameof(targets));
        Results = results ?? throw new ArgumentNullException(nameof(results));
    }

    /// <summary>Gets which way the bus moves items and liquid.</summary>
    public IOBusKind Kind { get; }

    /// <summary>Gets the bus layout.</summary>
    public BusLayoutDefinition Layout { get; }

    /// <summary>Gets the installed slot expansion modules.</summary>
    public int ModuleCount { get; }

    /// <summary>Gets the configuration.</summary>
    public BusConfig Config { get; }

    /// <summary>Gets whether the stored configuration could be read.</summary>
    public bool Readable { get; }

    /// <summary>Gets the network state key.</summary>
    public string NetworkKey { get; }

    /// <summary>Gets the target state of linked slots.</summary>
    public IReadOnlyDictionary<int, BusTargetStatus> Targets { get; }

    /// <summary>Gets the latest run of each slot.</summary>
    public IReadOnlyDictionary<int, BusRunResult> Results { get; }

    /// <summary>Gets the slots that may pass items back and forth with a slot of the other kind of bus.</summary>
    public IReadOnlyCollection<int> LoopSlots { get; }
}

/// <summary>One slot as the overview draws it.</summary>
public sealed class BusSlotView
{
    internal BusSlotView(int ordinal, int x, int y, BusSlotState state, BusSlotConfig? config,
        bool admitsEverything, bool loopWarning, int neededModules, IReadOnlyList<PanelText> tooltip)
    {
        LoopWarning = loopWarning;
        Ordinal = ordinal;
        X = x;
        Y = y;
        State = state;
        Config = config;
        AdmitsEverything = admitsEverything;
        NeededModules = neededModules;
        Tooltip = tooltip;
    }

    /// <summary>Gets the slot ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the column relative to the info area's top-left cell.</summary>
    public int X { get; }

    /// <summary>Gets the row relative to the info area's top-left cell.</summary>
    public int Y { get; }

    /// <summary>Gets how the slot shows.</summary>
    public BusSlotState State { get; }

    /// <summary>Gets the configuration, or null for an empty slot.</summary>
    public BusSlotConfig? Config { get; }

    /// <summary>Gets whether the slot has no rules and would move everything.</summary>
    public bool AdmitsEverything { get; }

    /// <summary>Gets whether a slot of the other kind of bus on the same target may take its items straight back.</summary>
    public bool LoopWarning { get; }

    /// <summary>Gets how many slot expansion modules the slot needs; 0 when it is inside the current stage.</summary>
    public int NeededModules { get; }

    /// <summary>Gets the tooltip lines.</summary>
    public IReadOnlyList<PanelText> Tooltip { get; }
}

/// <summary>
/// What the bus overview shows. After a slot expansion module is removed, configured slots beyond the stage
/// stay in place and greyed, so the overview draws the lowest stage that still contains them.
/// </summary>
public sealed class BusPanelState
{
    private BusPanelState(BusLayoutStage drawStage, int currentSlotCount, IReadOnlyList<BusSlotView> slots,
        IReadOnlyList<PanelText> info, bool readable)
    {
        DrawStage = drawStage;
        CurrentSlotCount = currentSlotCount;
        Slots = slots;
        Info = info;
        Readable = readable;
    }

    /// <summary>Gets the stage whose pattern is drawn.</summary>
    public BusLayoutStage DrawStage { get; }

    /// <summary>Gets how many slots the installed modules give.</summary>
    public int CurrentSlotCount { get; }

    /// <summary>Gets the slots to draw; empty slots beyond the current stage are left out.</summary>
    public IReadOnlyList<BusSlotView> Slots { get; }

    /// <summary>Gets the info area lines.</summary>
    public IReadOnlyList<PanelText> Info { get; }

    /// <summary>Gets whether the configuration could be read; otherwise the overview is read-only.</summary>
    public bool Readable { get; }

    /// <summary>Gets a slot view by ordinal, or null when it is not drawn.</summary>
    public BusSlotView? Slot(int ordinal) => Slots.FirstOrDefault(slot => slot.Ordinal == ordinal);

    /// <summary>Projects a snapshot.</summary>
    public static BusPanelState From(BusPanelSnapshot snapshot)
    {
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        var layout = snapshot.Layout;
        var current = layout.StageFor(snapshot.ModuleCount);
        var drawIndex = current.Index;
        foreach (var slot in snapshot.Config.Slots)
            drawIndex = Math.Max(drawIndex, layout.LowestStageCovering(slot.Ordinal));
        var draw = layout.Stages[drawIndex];

        var views = new List<BusSlotView>();
        foreach (var (ordinal, x, y) in draw.Slots)
        {
            var config = snapshot.Config.TryGet(ordinal, out var found) ? found : null;
            var beyond = ordinal >= current.SlotCount;
            if (beyond && config == null) continue;
            var state = config == null ? BusSlotState.Empty
                : beyond ? BusSlotState.OutOfStage
                : !config.Enabled ? BusSlotState.Disabled
                : config.Fault != BusSlotFault.None ? BusSlotState.Paused
                : config.Target == null ? BusSlotState.Unlinked
                : snapshot.Targets.TryGetValue(ordinal, out var target) && target == BusTargetStatus.Lost ? BusSlotState.Lost
                : snapshot.Kind == IOBusKind.Export && config.HasNoRules ? BusSlotState.WhitelistEmpty
                : BusSlotState.Connected;
            var moves = snapshot.Kind == IOBusKind.Import && config is { HasNoRules: true, Fault: BusSlotFault.None };
            var loop = config != null && snapshot.LoopSlots.Contains(ordinal);
            var needed = beyond ? layout.LowestStageCovering(ordinal) : 0;
            snapshot.Results.TryGetValue(ordinal, out var result);
            views.Add(new BusSlotView(ordinal, x, y, state, config, moves, loop, needed,
                Tooltip(snapshot.Kind, state, config, moves, loop, needed, result, snapshot.Readable)));
        }

        var info = new List<PanelText>
        {
            new(PanelTone.Status, "bus_info_state",
                new PanelText(snapshot.Readable ? snapshot.NetworkKey : "bus_status_config_unreadable"))
        };
        if (snapshot.Kind == IOBusKind.Export)
            info.Add(new PanelText("bus_info_scheduling", new PanelText(SchedulingKey(snapshot.Config.Scheduling))));
        info.Add(new PanelText(PanelTone.Muted, "bus_info_history"));
        if (snapshot.Results.Count == 0) info.Add(new PanelText("bus_info_no_run").Indent());
        else
        {
            var fluid = snapshot.Results.Where(entry => IsFluid(snapshot.Config, entry.Key)).Select(entry => entry.Value).ToArray();
            var items = snapshot.Results.Where(entry => !IsFluid(snapshot.Config, entry.Key)).Select(entry => entry.Value).ToArray();
            if (items.Length > 0)
            {
                info.Add(new PanelText("bus_info_moved", items.Sum(result => result.MovedUnits)).Indent());
                info.Add(new PanelText("bus_info_stuck", items.Sum(result => result.StuckUnits)).Indent());
            }

            if (fluid.Length > 0)
            {
                info.Add(new PanelText("bus_info_moved_fluid", Volume(fluid.Sum(result => result.MovedUnits))).Indent());
                info.Add(new PanelText("bus_info_stuck_fluid", Volume(fluid.Sum(result => result.StuckUnits))).Indent());
            }
            var reason = snapshot.Results.Values.Select(result => result.ReasonKey).FirstOrDefault(key => key != null);
            if (reason != null) info.Add(new PanelText(PanelTone.Warning, reason).Indent());
        }
        info.Add(new PanelText("bus_info_slots", snapshot.Config.Slots.Count(slot => slot.Ordinal < current.SlotCount), current.SlotCount));
        return new BusPanelState(draw, current.SlotCount, views, info, snapshot.Readable);
    }

    /// <summary>Gets the localization key naming a scheduling mode.</summary>
    public static string SchedulingKey(BusSchedulingMode mode) => mode switch
    {
        BusSchedulingMode.RoundRobin => "bus_scheduling_round_robin",
        BusSchedulingMode.Random => "bus_scheduling_random",
        _ => "bus_scheduling_default",
    };

    /// <summary>Gets the localization key warning about a slot whose list is empty, or null when it needs no warning.</summary>
    public static string? EmptyListKey(IOBusKind kind, BusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        if (!slot.HasNoRules) return null;
        var fluid = slot.Content == BusSlotContent.Fluids;
        return kind == IOBusKind.Import ? fluid ? "bus_moves_all_fluid" : "bus_moves_everything"
            : fluid ? "bus_fluid_whitelist_empty" : "bus_whitelist_empty";
    }

    private static bool IsFluid(BusConfig config, int ordinal) =>
        config.TryGet(ordinal, out var slot) && slot.Content == BusSlotContent.Fluids;

    private static string Volume(long microlitres) => KeyType.Fluids().FormatAmount(microlitres, AmountFormat.Full);

    private static IReadOnlyList<PanelText> Tooltip(IOBusKind kind, BusSlotState state, BusSlotConfig? config, bool moves,
        bool loop, int needed, BusRunResult? result, bool readable)
    {
        var lines = new List<PanelText>();
        if (config == null)
        {
            lines.Add(new PanelText(PanelTone.Title, "bus_slot_empty"));
            if (readable)
            {
                lines.Add(new PanelText(PanelTone.Muted, "partition_hint_title"));
                lines.Add(new PanelText(PanelTone.Hint, "slot_hint_double"));
            }
            return lines;
        }

        lines.Add(config.Name == null ? new PanelText(PanelTone.Title, "bus_slot_unnamed", config.Ordinal + 1)
            : new PanelText(PanelTone.Title, "bus_slot_name", config.Name));
        var tone = state is BusSlotState.Lost or BusSlotState.OutOfStage or BusSlotState.WhitelistEmpty
            or BusSlotState.Paused ? PanelTone.Warning : state == BusSlotState.Disabled ? PanelTone.Caution : PanelTone.Status;
        lines.Add(new PanelText(tone, state switch
        {
            BusSlotState.Unlinked => "bus_state_unlinked",
            BusSlotState.Lost => "bus_state_lost",
            BusSlotState.OutOfStage => "bus_state_out_of_stage",
            BusSlotState.WhitelistEmpty => "bus_state_whitelist_empty",
            BusSlotState.Paused => "bus_slot_paused_unreadable",
            BusSlotState.Disabled => "bus_slot_disabled",
            _ => "bus_state_connected"
        }));
        if (state == BusSlotState.OutOfStage)
        {
            lines.Add(new PanelText(PanelTone.Warning, "bus_slot_needs_modules", needed));
            if (!config.Enabled) lines.Add(new PanelText(PanelTone.Caution, "bus_slot_disabled"));
        }
        if (state == BusSlotState.Disabled && config.Fault != BusSlotFault.None)
            lines.Add(new PanelText(PanelTone.Warning, "bus_slot_paused_unreadable"));
        if (config.LastPath != null && state is BusSlotState.Connected or BusSlotState.Lost or BusSlotState.OutOfStage
                or BusSlotState.WhitelistEmpty or BusSlotState.Paused or BusSlotState.Disabled)
            lines.Add(new PanelText(state == BusSlotState.Lost ? "bus_slot_last_path" : "bus_slot_path", config.LastPath));
        var fluid = config.Content == BusSlotContent.Fluids;
        if (fluid)
            lines.Add(new PanelText(kind == IOBusKind.Export ? "bus_slot_fluid_export_whitelist"
                : config.Mode == PartitionMode.Whitelist ? "bus_slot_fluid_whitelist" : "bus_slot_fluid_blacklist", config.FluidRules.Count));
        else
            lines.Add(new PanelText(kind == IOBusKind.Export ? "bus_slot_export_whitelist"
                    : config.Mode == PartitionMode.Whitelist ? "bus_slot_whitelist" : "bus_slot_blacklist",
                config.ItemRules.Count, config.GlobalRules.Count));
        if ((moves || kind == IOBusKind.Export) && EmptyListKey(kind, config) is { } empty) lines.Add(new PanelText(PanelTone.Warning, empty));
        if (config.UnreadCount > 0 && state != BusSlotState.Paused)
            lines.Add(new PanelText(PanelTone.Warning, "bus_slot_unread", config.UnreadCount));
        if (loop) lines.Add(new PanelText(PanelTone.Warning, "bus_loop_warning"));
        if (result != null)
        {
            lines.Add(fluid ? new PanelText("bus_slot_last_run_fluid", Volume(result.MovedUnits), Volume(result.StuckUnits))
                : new PanelText("bus_slot_last_run", result.MovedUnits, result.StuckUnits));
            if (result.ReasonKey != null && state != BusSlotState.Paused) lines.Add(new PanelText(PanelTone.Warning, result.ReasonKey));
        }

        if (!readable) return lines;
        lines.Add(new PanelText(PanelTone.Muted, "partition_hint_title"));
        lines.Add(new PanelText(PanelTone.Hint, "partition_hint_left"));
        lines.Add(new PanelText(PanelTone.Hint, "slot_hint_double"));
        lines.Add(new PanelText(PanelTone.Hint, "bus_hint_clear_link"));
        lines.Add(new PanelText(PanelTone.Hint, "bus_hint_delete"));
        lines.Add(new PanelText(PanelTone.Hint, "partition_hint_middle"));
        return lines;
    }
}
