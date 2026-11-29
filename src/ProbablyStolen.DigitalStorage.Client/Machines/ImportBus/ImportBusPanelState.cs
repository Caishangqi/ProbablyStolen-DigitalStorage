using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Machines.ImportBus;

/// <summary>How a slot shows on the overview.</summary>
public enum ImportBusSlotState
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
}

/// <summary>How a line is drawn, following the native tooltip colors.</summary>
public enum PanelTone
{
    /// <summary>Ordinary detail.</summary>
    Normal,
    /// <summary>The heading, such as the slot name.</summary>
    Title,
    /// <summary>A state, such as connected or the network state.</summary>
    Status,
    /// <summary>Something the player should notice.</summary>
    Warning,
    /// <summary>A section heading of lesser weight.</summary>
    Muted,
    /// <summary>A control hint.</summary>
    Hint,
}

/// <summary>A localization key with its arguments; an argument that is itself a <see cref="PanelText"/> is localized too.</summary>
public readonly struct PanelText
{
    /// <summary>Creates an ordinary text.</summary>
    public PanelText(string key, params object[] args) : this(PanelTone.Normal, key, args)
    {
    }

    /// <summary>Creates a text drawn in a tone.</summary>
    public PanelText(PanelTone tone, string key, params object[] args) : this(tone, false, key, args)
    {
    }

    private PanelText(PanelTone tone, bool indented, string key, object[] args)
    {
        Tone = tone;
        Indented = indented;
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Args = args ?? Array.Empty<object>();
    }

    /// <summary>Gets whether the line sits under the line before it.</summary>
    public bool Indented { get; }

    /// <summary>Returns the line indented under the one before it.</summary>
    public PanelText Indent() => new(Tone, true, Key, Args);

    /// <summary>Gets how the line is drawn.</summary>
    public PanelTone Tone { get; }

    /// <summary>Gets the localization key.</summary>
    public string Key { get; }

    /// <summary>Gets the format arguments.</summary>
    public object[] Args { get; }
}

/// <summary>Everything the overview reads for one redraw; holds no game objects.</summary>
public sealed class ImportBusPanelSnapshot
{
    /// <summary>Creates a snapshot.</summary>
    /// <param name="layout">The bus layout.</param>
    /// <param name="moduleCount">The installed slot expansion modules.</param>
    /// <param name="config">The configuration, empty when unreadable.</param>
    /// <param name="readable">Whether the stored configuration could be read.</param>
    /// <param name="networkKey">The localization key of the bus's network state.</param>
    /// <param name="targets">The target state of linked slots by ordinal.</param>
    /// <param name="results">The latest run of each slot by ordinal.</param>
    public ImportBusPanelSnapshot(BusLayoutDefinition layout, int moduleCount, ImportBusConfig config, bool readable,
        string networkKey, IReadOnlyDictionary<int, BusTargetStatus> targets, IReadOnlyDictionary<int, ImportBusRunResult> results)
    {
        Layout = layout ?? throw new ArgumentNullException(nameof(layout));
        ModuleCount = Math.Max(0, moduleCount);
        Config = config ?? throw new ArgumentNullException(nameof(config));
        Readable = readable;
        NetworkKey = networkKey ?? throw new ArgumentNullException(nameof(networkKey));
        Targets = targets ?? throw new ArgumentNullException(nameof(targets));
        Results = results ?? throw new ArgumentNullException(nameof(results));
    }

    /// <summary>Gets the bus layout.</summary>
    public BusLayoutDefinition Layout { get; }

    /// <summary>Gets the installed slot expansion modules.</summary>
    public int ModuleCount { get; }

    /// <summary>Gets the configuration.</summary>
    public ImportBusConfig Config { get; }

    /// <summary>Gets whether the stored configuration could be read.</summary>
    public bool Readable { get; }

    /// <summary>Gets the network state key.</summary>
    public string NetworkKey { get; }

    /// <summary>Gets the target state of linked slots.</summary>
    public IReadOnlyDictionary<int, BusTargetStatus> Targets { get; }

    /// <summary>Gets the latest run of each slot.</summary>
    public IReadOnlyDictionary<int, ImportBusRunResult> Results { get; }
}

/// <summary>One slot as the overview draws it.</summary>
public sealed class ImportBusSlotView
{
    internal ImportBusSlotView(int ordinal, int x, int y, ImportBusSlotState state, ImportBusSlotConfig? config,
        bool movesEverything, int neededModules, IReadOnlyList<PanelText> tooltip)
    {
        Ordinal = ordinal;
        X = x;
        Y = y;
        State = state;
        Config = config;
        MovesEverything = movesEverything;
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
    public ImportBusSlotState State { get; }

    /// <summary>Gets the configuration, or null for an empty slot.</summary>
    public ImportBusSlotConfig? Config { get; }

    /// <summary>Gets whether the slot has no rules and would move every item.</summary>
    public bool MovesEverything { get; }

    /// <summary>Gets how many slot expansion modules the slot needs; 0 when it is inside the current stage.</summary>
    public int NeededModules { get; }

    /// <summary>Gets the tooltip lines.</summary>
    public IReadOnlyList<PanelText> Tooltip { get; }
}

/// <summary>
/// What the import bus overview shows. After a slot expansion module is removed, configured slots beyond the stage
/// stay in place and greyed, so the overview draws the lowest stage that still contains them.
/// </summary>
public sealed class ImportBusPanelState
{
    private ImportBusPanelState(BusLayoutStage drawStage, int currentSlotCount, IReadOnlyList<ImportBusSlotView> slots,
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
    public IReadOnlyList<ImportBusSlotView> Slots { get; }

    /// <summary>Gets the info area lines.</summary>
    public IReadOnlyList<PanelText> Info { get; }

    /// <summary>Gets whether the configuration could be read; otherwise the overview is read-only.</summary>
    public bool Readable { get; }

    /// <summary>Gets a slot view by ordinal, or null when it is not drawn.</summary>
    public ImportBusSlotView? Slot(int ordinal) => Slots.FirstOrDefault(slot => slot.Ordinal == ordinal);

    /// <summary>Projects a snapshot.</summary>
    public static ImportBusPanelState From(ImportBusPanelSnapshot snapshot)
    {
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        var layout = snapshot.Layout;
        var current = layout.StageFor(snapshot.ModuleCount);
        var drawIndex = current.Index;
        foreach (var slot in snapshot.Config.Slots)
            drawIndex = Math.Max(drawIndex, layout.LowestStageCovering(slot.Ordinal));
        var draw = layout.Stages[drawIndex];

        var views = new List<ImportBusSlotView>();
        foreach (var (ordinal, x, y) in draw.Slots)
        {
            var config = snapshot.Config.TryGet(ordinal, out var found) ? found : null;
            var beyond = ordinal >= current.SlotCount;
            if (beyond && config == null) continue;
            var state = config == null ? ImportBusSlotState.Empty
                : beyond ? ImportBusSlotState.OutOfStage
                : config.Target == null ? ImportBusSlotState.Unlinked
                : snapshot.Targets.TryGetValue(ordinal, out var target) && target == BusTargetStatus.Lost ? ImportBusSlotState.Lost
                : ImportBusSlotState.Connected;
            var moves = config != null && MovesEverything(config);
            var needed = beyond ? layout.LowestStageCovering(ordinal) : 0;
            snapshot.Results.TryGetValue(ordinal, out var result);
            views.Add(new ImportBusSlotView(ordinal, x, y, state, config, moves, needed,
                Tooltip(state, config, moves, needed, result, snapshot.Readable)));
        }

        var info = new List<PanelText>
        {
            new(PanelTone.Status, "bus_info_state",
                new PanelText(snapshot.Readable ? snapshot.NetworkKey : "bus_status_config_unreadable")),
            new(PanelTone.Muted, "bus_info_history")
        };
        if (snapshot.Results.Count == 0) info.Add(new PanelText("bus_info_no_run").Indent());
        else
        {
            info.Add(new PanelText("bus_info_moved", snapshot.Results.Values.Sum(result => result.MovedUnits)).Indent());
            info.Add(new PanelText("bus_info_stuck", snapshot.Results.Values.Sum(result => result.StuckUnits)).Indent());
            var reason = snapshot.Results.Values.Select(result => result.ReasonKey).FirstOrDefault(key => key != null);
            if (reason != null) info.Add(new PanelText(PanelTone.Warning, reason).Indent());
        }
        info.Add(new PanelText("bus_info_slots", snapshot.Config.Slots.Count(slot => slot.Ordinal < current.SlotCount), current.SlotCount));
        return new ImportBusPanelState(draw, current.SlotCount, views, info, snapshot.Readable);
    }

    /// <summary>Gets whether a slot moves every item: without item and global rules, in either mode.</summary>
    public static bool MovesEverything(ImportBusSlotConfig slot) =>
        slot.ItemRules.Count == 0 && slot.GlobalRules.Count == 0;

    private static IReadOnlyList<PanelText> Tooltip(ImportBusSlotState state, ImportBusSlotConfig? config, bool moves,
        int needed, ImportBusRunResult? result, bool readable)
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
        lines.Add(new PanelText(state is ImportBusSlotState.Lost or ImportBusSlotState.OutOfStage ? PanelTone.Warning : PanelTone.Status, state switch
        {
            ImportBusSlotState.Unlinked => "bus_state_unlinked",
            ImportBusSlotState.Lost => "bus_state_lost",
            ImportBusSlotState.OutOfStage => "bus_state_out_of_stage",
            _ => "bus_state_connected"
        }));
        if (state == ImportBusSlotState.OutOfStage) lines.Add(new PanelText(PanelTone.Warning, "bus_slot_needs_modules", needed));
        if (config.LastPath != null && state is ImportBusSlotState.Connected or ImportBusSlotState.Lost or ImportBusSlotState.OutOfStage)
            lines.Add(new PanelText(state == ImportBusSlotState.Lost ? "bus_slot_last_path" : "bus_slot_path", config.LastPath));
        lines.Add(new PanelText(config.Mode == PartitionMode.Whitelist ? "bus_slot_whitelist" : "bus_slot_blacklist",
            config.ItemRules.Count, config.GlobalRules.Count, config.Keep));
        if (moves) lines.Add(new PanelText(PanelTone.Warning, "bus_moves_everything"));
        if (result != null)
        {
            lines.Add(new PanelText("bus_slot_last_run", result.MovedUnits, result.StuckUnits));
            if (result.ReasonKey != null) lines.Add(new PanelText(PanelTone.Warning, result.ReasonKey));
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
