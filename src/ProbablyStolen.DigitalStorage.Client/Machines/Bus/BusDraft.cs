using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Machines.Bus;

/// <summary>
/// The editable configuration of one bus. An edit is persisted before it raises <see cref="Changed"/>.
/// Unreadable configurations are shown read-only so their stored text is never overwritten.
/// </summary>
public sealed class BusDraft
{
    /// <summary>The number of columns of a slot's item list.</summary>
    public const int ListColumns = 9;

    private readonly Func<string> _newId;
    private readonly Func<IReadOnlyList<(int Ordinal, int X, int Y)>> _layoutSlots;
    private readonly Func<BusConfig, IReadOnlyList<(string Source, string Copy)>, bool>? _save;
    private PartitionDraft? _list;

    /// <summary>Opens a draft.</summary>
    /// <param name="kind">Which way the bus moves items.</param>
    /// <param name="config">The stored configuration.</param>
    /// <param name="readOnly">Whether the stored configuration could not be read.</param>
    /// <param name="layoutSlots">The slots of the current layout stage, for placing copies.</param>
    /// <param name="newId">Creates stable rule identifiers.</param>
    /// <param name="save">Persists the proposed configuration and copied item-rule IDs, if any, before accepting the edit.</param>
    public BusDraft(IOBusKind kind, BusConfig config, bool readOnly, Func<IReadOnlyList<(int Ordinal, int X, int Y)>> layoutSlots,
        Func<string> newId, Func<BusConfig, IReadOnlyList<(string Source, string Copy)>, bool>? save = null)
    {
        if (!Enum.IsDefined(typeof(IOBusKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        Kind = kind;
        Config = config ?? throw new ArgumentNullException(nameof(config));
        IsReadOnly = readOnly;
        _layoutSlots = layoutSlots ?? throw new ArgumentNullException(nameof(layoutSlots));
        _newId = newId ?? throw new ArgumentNullException(nameof(newId));
        _save = save;
    }

    /// <summary>Raised after every change of the configuration.</summary>
    public event Action? Changed;

    /// <summary>Gets which way the bus moves items.</summary>
    public IOBusKind Kind { get; }

    /// <summary>Gets the current configuration.</summary>
    public BusConfig Config { get; private set; }

    /// <summary>Gets whether the stored configuration could not be read and every write is refused.</summary>
    public bool IsReadOnly { get; }

    /// <summary>Gets the ordinal of the slot open on the configuration page, or -1.</summary>
    public int EditingOrdinal { get; private set; } = -1;

    /// <summary>
    /// Gets the slot open on the configuration page. An empty slot opens as a new configuration that is stored with
    /// its first change.
    /// </summary>
    public BusSlotConfig? Editing { get; private set; }

    /// <summary>Gets the item list of the slot being edited, or null.</summary>
    public PartitionDraft? List => _list;

    /// <summary>Gets the configured slot at an ordinal, or null.</summary>
    public BusSlotConfig? At(int ordinal) => Config.TryGet(ordinal, out var slot) ? slot : null;

    /// <summary>Takes a configuration stored elsewhere, as after a failed save; the slot page follows it.</summary>
    public void Rebase(BusConfig config)
    {
        Config = config ?? throw new ArgumentNullException(nameof(config));
        if (EditingOrdinal >= 0) Open(EditingOrdinal);
    }

    // Overview

    /// <summary>Opens a slot on the configuration page.</summary>
    public void Open(int ordinal)
    {
        if (ordinal < 0) throw new ArgumentOutOfRangeException(nameof(ordinal));
        EditingOrdinal = ordinal;
        Editing = At(ordinal) ?? BusSlotConfig.New(ordinal);
        if (_list != null) _list.Changed -= OnListChanged;
        _list = new PartitionDraft(new PartitionConfig(PartitionMode.Whitelist, Editing.ItemRules),
            BusSlotConfig.ItemRuleCapacity, ListColumns, _newId);
        _list.Changed += OnListChanged;
    }

    /// <summary>Closes the configuration page.</summary>
    public void Close()
    {
        if (_list != null) _list.Changed -= OnListChanged;
        _list = null;
        Editing = null;
        EditingOrdinal = -1;
    }

    /// <summary>Deletes the configuration of every given slot.</summary>
    public bool Delete(IEnumerable<int> ordinals)
    {
        if (ordinals == null) throw new ArgumentNullException(nameof(ordinals));
        if (IsReadOnly) return false;
        var config = Config;
        foreach (var ordinal in ordinals.Distinct()) config = config.Without(ordinal);
        return Commit(config);
    }

    /// <summary>Clears only the link of every given slot; rules and looks stay.</summary>
    public bool ClearLinks(IEnumerable<int> ordinals)
    {
        if (ordinals == null) throw new ArgumentNullException(nameof(ordinals));
        if (IsReadOnly) return false;
        var config = Config;
        foreach (var ordinal in ordinals.Distinct())
            if (config.TryGet(ordinal, out var slot) && slot.Target != null)
                config = config.With(slot.With(clearTarget: true, clearLastPath: true));
        return Commit(config);
    }

    /// <summary>
    /// Copies a slot to the nearest empty slot of the current layout; the copy has no link.
    /// </summary>
    public DraftAddResult Duplicate(int ordinal)
    {
        if (IsReadOnly) return new DraftAddResult(DraftAddStatus.NotSaved, -1);
        if (!Config.TryGet(ordinal, out var source)) return new DraftAddResult(DraftAddStatus.Full, -1);
        var slots = _layoutSlots();
        var origin = slots.FirstOrDefault(slot => slot.Ordinal == ordinal);
        if (origin.Ordinal != ordinal) return new DraftAddResult(DraftAddStatus.Full, -1);
        var occupied = new HashSet<int>(Config.Slots.Select(slot => slot.Ordinal));
        var target = SlotGridOps.NearestFree((origin.X, origin.Y), slots, occupied);
        if (target < 0) return new DraftAddResult(DraftAddStatus.Full, -1);
        var itemRules = source.ItemRules.Select(rule => rule.With(ruleId: _newId())).ToArray();
        var copy = source.With(ordinal: target, clearTarget: true, clearLastPath: true, itemRules: itemRules,
            globalRules: source.GlobalRules.Select(rule => rule.With(ruleId: _newId())));
        var copies = source.ItemRules.Select((rule, index) => (rule.RuleId, itemRules[index].RuleId)).ToArray();
        return Commit(Config.With(copy), copies)
            ? new DraftAddResult(DraftAddStatus.Added, target)
            : new DraftAddResult(DraftAddStatus.NotSaved, -1);
    }

    /// <summary>Moves a slot's configuration to another slot, swapping with the configuration there.</summary>
    public bool Move(int from, int to)
    {
        if (IsReadOnly || from == to || to < 0 || !Config.TryGet(from, out var moving)) return false;
        var config = Config.Without(from);
        if (Config.TryGet(to, out var other)) config = config.With(other.With(ordinal: from));
        return Commit(config.With(moving.With(ordinal: to)));
    }

    /// <summary>Copies a rule into the nearest empty list slot with a new id.</summary>
    public DraftAddResult DuplicateRule(int index)
    {
        if (IsReadOnly) return new DraftAddResult(DraftAddStatus.NotSaved, -1);
        if (_list == null || Editing == null) throw new InvalidOperationException("No slot is open.");
        var source = _list.At(index) ?? throw new ArgumentException("No rule at this slot.", nameof(index));
        var target = _list.LandingSlot(index);
        if (target < 0) return new DraftAddResult(DraftAddStatus.Full, -1);
        var copy = source.With(slot: target, ruleId: _newId());
        var edited = Editing.With(itemRules: _list.Rules.Append(copy));
        return Commit(Config.With(edited), new[] { (source.RuleId, copy.RuleId) })
            ? new DraftAddResult(DraftAddStatus.Added, target)
            : new DraftAddResult(DraftAddStatus.NotSaved, -1);
    }

    // Slot settings

    /// <summary>Links the slot being edited to a target and records its path.</summary>
    public bool SetTarget(BusTargetKey target, string path) =>
        Edit(slot => slot.With(target: target, lastPath: path ?? throw new ArgumentNullException(nameof(path))));

    /// <summary>Clears the link of the slot being edited.</summary>
    public bool ClearTarget() => Edit(slot => slot.With(clearTarget: true, clearLastPath: true));

    /// <summary>Sets the slot icon to a validated snapshot.</summary>
    public bool SetAppearance(BusSlotAppearance appearance) =>
        Edit(slot => slot.With(appearance: appearance ?? throw new ArgumentNullException(nameof(appearance))));

    /// <summary>Restores the default icon from the first listed item.</summary>
    public bool ClearAppearance() => Edit(slot => slot.With(clearAppearance: true));

    /// <summary>Sets the slot color.</summary>
    public bool SetColor(BusSlotColor color) => Edit(slot => slot.With(color: color));

    /// <summary>Sets the slot name; an empty name clears it.</summary>
    public bool SetName(string? name) =>
        Edit(slot => string.IsNullOrWhiteSpace(name) ? slot.With(clearName: true) : slot.With(name: name!.Trim()));

    /// <summary>
    /// Switches between moving listed items (whitelist) and moving unlisted items (blacklist). Export slots are
    /// whitelists only, so nothing changes there.
    /// </summary>
    public bool ToggleMode() => Kind == IOBusKind.Import && Edit(slot =>
        slot.With(mode: slot.Mode == PartitionMode.Whitelist ? PartitionMode.Blacklist : PartitionMode.Whitelist));

    /// <summary>Sets the bus scheduling mode. Only export buses also schedule list entries.</summary>
    public bool SetScheduling(BusSchedulingMode mode) =>
        !IsReadOnly && Enum.IsDefined(typeof(BusSchedulingMode), mode) &&
        (Kind == IOBusKind.Export || mode != BusSchedulingMode.Random) && Commit(Config.With(mode));

    // Global rules

    /// <summary>
    /// Adds a complete global rule at the end of the list. Incomplete rules are kept on the rule page until they are
    /// valid, so a half-edited condition never filters items.
    /// </summary>
    public bool AddGlobal(PartitionRule rule)
    {
        if (rule == null) throw new ArgumentNullException(nameof(rule));
        if (rule.Validate() != null) return false;
        return Edit(slot => slot.With(globalRules: slot.GlobalRules.Concat(new[] { rule.With(slot: slot.GlobalRules.Count) })));
    }

    /// <summary>Creates an identifier for a new rule.</summary>
    public string NewRuleId() => _newId();

    /// <summary>Replaces a global rule with its edited copy.</summary>
    public bool ReplaceGlobal(PartitionRule edited)
    {
        if (edited == null) throw new ArgumentNullException(nameof(edited));
        if (edited.Validate() != null) return false;
        return Edit(slot =>
        {
            var index = IndexOf(slot.GlobalRules, edited.RuleId);
            if (index < 0) return slot;
            var rules = slot.GlobalRules.ToArray();
            rules[index] = edited.With(slot: index);
            return slot.With(globalRules: rules);
        });
    }

    /// <summary>Removes a global rule; the others keep their order.</summary>
    public bool RemoveGlobal(string ruleId) => Edit(slot =>
    {
        var index = IndexOf(slot.GlobalRules, ruleId);
        if (index < 0) return slot;
        return slot.With(globalRules: slot.GlobalRules.Where((_, at) => at != index).Select((rule, at) => rule.With(slot: at)));
    });

    private static int IndexOf(IReadOnlyList<PartitionRule> rules, string ruleId)
    {
        for (var index = 0; index < rules.Count; index++)
            if (rules[index].RuleId == ruleId) return index;
        return -1;
    }

    private void OnListChanged()
    {
        if (_list == null) return;
        if (!Edit(slot => slot.With(itemRules: _list.Rules))) SyncList();
    }

    private bool Edit(Func<BusSlotConfig, BusSlotConfig> change)
    {
        if (IsReadOnly || Editing == null) return false;
        var edited = change(Editing);
        if (ReferenceEquals(edited, Editing)) return false;
        return Commit(Config.With(edited));
    }

    private void SyncList() =>
        _list?.Rebase(new PartitionConfig(PartitionMode.Whitelist, Editing?.ItemRules ?? Array.Empty<PartitionRule>()));

    private bool Commit(BusConfig config, IReadOnlyList<(string Source, string Copy)>? copies = null)
    {
        if (Kind == IOBusKind.Import ? ImportBusConfigCodec.SameAs(config, Config) : ExportBusConfigCodec.SameAs(config, Config))
            return false;
        if (_save != null && !_save(config, copies ?? Array.Empty<(string, string)>())) return false;
        Config = config;
        if (EditingOrdinal >= 0)
        {
            // Keep the open page on the stored slot, as after a delete or move from the overview.
            Editing = At(EditingOrdinal) ?? Editing;
            if (copies != null) SyncList();
        }
        Changed?.Invoke();
        return true;
    }
}
