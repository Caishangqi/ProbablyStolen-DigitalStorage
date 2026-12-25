using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Records;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Configuration of one bus slot. A slot without configuration is simply absent. Item and fluid rules are kept apart:
/// linking the slot to the other kind of target leaves the rules of the first kind saved but unused.
/// </summary>
public sealed class BusSlotConfig
{
    /// <summary>The number of rules a slot list holds, matching its 9 × 2 grid.</summary>
    public const int ItemRuleCapacity = 18;

    /// <summary>Creates a validated slot configuration.</summary>
    internal BusSlotConfig(int ordinal, BusTargetKey? target, string? lastPath, PartitionMode mode,
        BusSlotColor color, BusSlotAppearance? appearance, string? name, IEnumerable<PartitionRule> itemRules,
        IEnumerable<PartitionRule> globalRules, string? opaqueAppearance, BusSlotContent content,
        IEnumerable<BusFluidRule> fluidRules, IEnumerable<LeafRecord> unread, bool rulesLost, bool enabled)
    {
        if (ordinal < 0) throw new ArgumentOutOfRangeException(nameof(ordinal));
        if (!Enum.IsDefined(typeof(PartitionMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var items = (itemRules ?? throw new ArgumentNullException(nameof(itemRules))).ToArray();
        var globals = (globalRules ?? throw new ArgumentNullException(nameof(globalRules))).ToArray();
        if (items.Length > ItemRuleCapacity) throw new ArgumentException("A slot holds at most 18 item rules.", nameof(itemRules));
        if (items.Any(rule => rule == null) || items.Select(rule => rule.Slot).Distinct().Count() != items.Length ||
            items.Any(rule => rule.Slot < 0 || rule.Slot >= ItemRuleCapacity))
            throw new ArgumentException("Item rules need distinct list positions inside the list.", nameof(itemRules));
        if (globals.Any(rule => rule == null) || globals.Where((rule, index) => rule.Slot != index).Any())
            throw new ArgumentException("Global rules are stored in list order.", nameof(globalRules));
        if (!Enum.IsDefined(typeof(BusSlotContent), content)) throw new ArgumentOutOfRangeException(nameof(content));
        var fluids = (fluidRules ?? throw new ArgumentNullException(nameof(fluidRules))).ToArray();
        if (fluids.Select(rule => rule.Slot).Distinct().Count() != fluids.Length ||
            fluids.Select(rule => rule.RuleId).Distinct(StringComparer.Ordinal).Count() != fluids.Length)
            throw new ArgumentException("Fluid rules need distinct list positions and identifiers.", nameof(fluidRules));

        Ordinal = ordinal;
        Target = target;
        LastPath = lastPath;
        Mode = mode;
        Color = color;
        Appearance = appearance;
        OpaqueAppearance = opaqueAppearance;
        Name = string.IsNullOrEmpty(name) ? null : name;
        ItemRules = Array.AsReadOnly(items.OrderBy(rule => rule.Slot).ToArray());
        GlobalRules = Array.AsReadOnly(globals);
        Content = content;
        FluidRules = Array.AsReadOnly(fluids.OrderBy(rule => rule.Slot).ToArray());
        Unread = unread.ToArray();
        RulesLost = rulesLost;
        Enabled = enabled;
    }

    /// <summary>Creates the configuration of a slot the player has just configured.</summary>
    public static BusSlotConfig New(int ordinal) => new(ordinal, null, null, PartitionMode.Whitelist,
        BusSlotColor.Default, null, null, Array.Empty<PartitionRule>(), Array.Empty<PartitionRule>(), null,
        BusSlotContent.Items, Array.Empty<BusFluidRule>(), Array.Empty<LeafRecord>(), rulesLost: false, enabled: true);

    /// <summary>Gets the slot ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets whether the slot is on. A slot that is off keeps its settings and moves nothing.</summary>
    public bool Enabled { get; }

    /// <summary>Gets what the slot moves, decided when it was linked.</summary>
    public BusSlotContent Content { get; }

    /// <summary>Gets the target, or null when the slot is not linked.</summary>
    public BusTargetKey? Target { get; }

    /// <summary>Gets the path recorded when the target last resolved, shown only after it is lost.</summary>
    public string? LastPath { get; }

    /// <summary>Gets whether matching items are moved (whitelist) or kept (blacklist).</summary>
    public PartitionMode Mode { get; }

    /// <summary>Gets the slot color used for its icon frame and target highlight.</summary>
    public BusSlotColor Color { get; }

    /// <summary>Gets the saved custom picture, when it could be decoded.</summary>
    public BusSlotAppearance? Appearance { get; }

    internal string? OpaqueAppearance { get; }

    /// <summary>Gets whether this slot has a custom icon field, including an unreadable one.</summary>
    public bool HasCustomAppearance => Appearance != null || OpaqueAppearance != null;

    /// <summary>Gets the player-given name.</summary>
    public string? Name { get; }

    /// <summary>Gets the item rules ordered by list position.</summary>
    public IReadOnlyList<PartitionRule> ItemRules { get; }

    /// <summary>Gets the rules that apply to every item in this slot.</summary>
    public IReadOnlyList<PartitionRule> GlobalRules { get; }

    /// <summary>Gets the fluid rules ordered by list position.</summary>
    public IReadOnlyList<BusFluidRule> FluidRules { get; }

    /// <summary>Gets whether the rule list the slot uses is empty.</summary>
    public bool HasNoRules => Content == BusSlotContent.Fluids ? FluidRules.Count == 0 : ItemRules.Count == 0 && GlobalRules.Count == 0;

    /// <summary>Gets the saved records of this slot that could not be read. They are written back unchanged.</summary>
    internal IReadOnlyList<LeafRecord> Unread { get; }

    /// <summary>Gets whether a saved line that names no slot was found, which may have been a rule of this one.</summary>
    internal bool RulesLost { get; }

    /// <summary>Gets how many saved parts of the slot could not be read.</summary>
    public int UnreadCount => Unread.Count;

    /// <summary>
    /// Gets why the slot is paused. A part that cannot be read never widens what moves: a whitelist goes on with the
    /// rules it has left, while a blacklist with a rule missing or a list with none left stops.
    /// </summary>
    public BusSlotFault Fault
    {
        get
        {
            var fault = BusSlotFault.None;
            // A container link is meaningless for items; following it would move the items around the container.
            if (HasUnread(BusRecordKinds.Content) || Content == BusSlotContent.Items && Target?.Kind == BusTargetKind.Container) fault |= BusSlotFault.Content;
            if (HasUnread(BusRecordKinds.Mode)) fault |= BusSlotFault.Mode;
            if (HasUnread(BusRecordKinds.Switch)) fault |= BusSlotFault.Switch;
            var missing = RulesLost || Unread.Any(record => IsActiveRule(record.Kind));
            if (missing && (Mode == PartitionMode.Blacklist || HasNoRules)) fault |= BusSlotFault.Rules;
            return fault;
        }
    }

    /// <summary>
    /// Returns a copy without the parts that could not be read. A paused slot also loses its link, so what it moves next
    /// is always something the player linked and saw.
    /// </summary>
    public BusSlotConfig DiscardUnread()
    {
        var paused = Fault != BusSlotFault.None;
        return Copy(clearTarget: paused, clearLastPath: paused, clearAppearance: OpaqueAppearance != null,
            unread: Array.Empty<LeafRecord>(), rulesLost: false);
    }

    /// <summary>Returns a copy that no longer counts lost lines as its own; one they had paused loses its link.</summary>
    internal BusSlotConfig ForgetLostLines()
    {
        var released = Copy(rulesLost: false);
        return Fault != BusSlotFault.None && released.Fault == BusSlotFault.None
            ? released.Copy(clearTarget: true, clearLastPath: true, rulesLost: false) : released;
    }

    /// <summary>Returns a copy with selected fields replaced. Replacing a part drops its unreadable saved record.</summary>
    public BusSlotConfig With(int? ordinal = null, BusTargetKey? target = null, bool clearTarget = false,
        string? lastPath = null, bool clearLastPath = false, PartitionMode? mode = null,
        BusSlotColor? color = null, BusSlotAppearance? appearance = null, bool clearAppearance = false, string? name = null, bool clearName = false,
        IEnumerable<PartitionRule>? itemRules = null, IEnumerable<PartitionRule>? globalRules = null,
        BusSlotContent? content = null, IEnumerable<BusFluidRule>? fluidRules = null, bool? enabled = null)
    {
        var view = color != null || appearance != null || clearAppearance || name != null || clearName;
        IEnumerable<LeafRecord> unread = Unread;
        if (target != null || clearTarget) unread = unread.Where(record => record.Kind != BusRecordKinds.Link);
        if (content != null) unread = unread.Where(record => record.Kind != BusRecordKinds.Content);
        if (mode != null) unread = unread.Where(record => record.Kind != BusRecordKinds.Mode);
        if (enabled != null) unread = unread.Where(record => record.Kind != BusRecordKinds.Switch);
        if (view) unread = unread.Where(record => record.Kind != BusRecordKinds.View);
        if (ordinal is { } moved && moved != Ordinal)
            unread = unread.Select(record => LeafRecord.Of(BusRecordKinds.SlotOwner(moved), record.Kind, record.Version, record.Payload));
        return Copy(ordinal, target, clearTarget, lastPath, clearLastPath, mode, color, appearance, clearAppearance, name, clearName,
            itemRules, globalRules, content, fluidRules, unread, RulesLost, enabled);
    }

    private BusSlotConfig Copy(int? ordinal = null, BusTargetKey? target = null, bool clearTarget = false,
        string? lastPath = null, bool clearLastPath = false, PartitionMode? mode = null,
        BusSlotColor? color = null, BusSlotAppearance? appearance = null, bool clearAppearance = false, string? name = null, bool clearName = false,
        IEnumerable<PartitionRule>? itemRules = null, IEnumerable<PartitionRule>? globalRules = null,
        BusSlotContent? content = null, IEnumerable<BusFluidRule>? fluidRules = null,
        IEnumerable<LeafRecord>? unread = null, bool rulesLost = false, bool? enabled = null) =>
        new(ordinal ?? Ordinal,
            clearTarget ? null : target ?? Target,
            clearLastPath ? null : lastPath ?? LastPath,
            mode ?? Mode,
            color ?? Color,
            clearAppearance ? null : appearance ?? Appearance,
            clearName ? null : name ?? Name,
            itemRules ?? ItemRules,
            globalRules ?? GlobalRules,
            clearAppearance || appearance != null ? null : OpaqueAppearance,
            content ?? Content,
            fluidRules ?? FluidRules,
            unread ?? Unread,
            rulesLost,
            enabled ?? Enabled);

    private bool HasUnread(string kind) => Unread.Any(record => record.Kind == kind);

    private bool IsActiveRule(string kind) => Content == BusSlotContent.Fluids
        ? kind == BusRecordKinds.FluidRule
        : kind is BusRecordKinds.ItemRule or BusRecordKinds.GlobalRule;
}

/// <summary>All slot configurations of one bus, keyed by ordinal, with the bus-wide scheduling mode.</summary>
public sealed class BusConfig
{
    private readonly SortedDictionary<int, BusSlotConfig> _slots;

    private BusConfig(SortedDictionary<int, BusSlotConfig> slots, BusSchedulingMode scheduling, IReadOnlyList<LeafRecord>? unread = null)
    {
        Unread = unread ?? Array.Empty<LeafRecord>();
        _slots = slots;
        Scheduling = scheduling;
    }

    /// <summary>Gets a configuration without configured slots.</summary>
    public static BusConfig Empty { get; } = new(new SortedDictionary<int, BusSlotConfig>(), BusSchedulingMode.Default);

    /// <summary>Creates a configuration; throws when two slots share an ordinal.</summary>
    public static BusConfig Of(IEnumerable<BusSlotConfig> slots, BusSchedulingMode scheduling = BusSchedulingMode.Default)
    {
        if (slots == null) throw new ArgumentNullException(nameof(slots));
        if (!Enum.IsDefined(typeof(BusSchedulingMode), scheduling)) throw new ArgumentOutOfRangeException(nameof(scheduling));
        var map = new SortedDictionary<int, BusSlotConfig>();
        foreach (var slot in slots)
        {
            if (slot == null) throw new ArgumentException("A slot cannot be null.", nameof(slots));
            if (map.ContainsKey(slot.Ordinal)) throw new ArgumentException($"Slot {slot.Ordinal} is configured twice.", nameof(slots));
            map.Add(slot.Ordinal, slot);
        }

        return new BusConfig(map, scheduling);
    }

    /// <summary>Gets saved records that belong to no slot and could not be read. They are written back unchanged.</summary>
    internal IReadOnlyList<LeafRecord> Unread { get; }

    /// <summary>Gets the identifiers of the rules that can have quantity limits, over all slots.</summary>
    public IEnumerable<string> LimitedRuleIds => Slots.SelectMany(slot =>
        slot.ItemRules.Select(rule => rule.RuleId).Concat(slot.FluidRules.Select(rule => rule.RuleId)));

    /// <summary>Gets how many saved parts could not be read, over the bus and all its slots.</summary>
    public int UnreadCount => Unread.Count + _slots.Values.Sum(slot => slot.UnreadCount);

    /// <summary>
    /// Returns a copy without the unreadable parts of one slot and of the bus itself. Other slots paused only because a
    /// lost line might have been theirs lose their link as well, as nothing would hold them back any more.
    /// </summary>
    public BusConfig DiscardUnread(int ordinal)
    {
        var map = new SortedDictionary<int, BusSlotConfig>();
        foreach (var slot in _slots.Values)
            map.Add(slot.Ordinal, slot.Ordinal == ordinal ? slot.DiscardUnread() : slot.RulesLost ? slot.ForgetLostLines() : slot);
        return new BusConfig(map, Scheduling);
    }

    internal BusConfig WithUnread(IReadOnlyList<LeafRecord> unread) => new(_slots, Scheduling, unread);

    /// <summary>Gets the order in which the bus works through its slots and list entries.</summary>
    public BusSchedulingMode Scheduling { get; }

    /// <summary>Gets configured slots in ordinal order.</summary>
    public IEnumerable<BusSlotConfig> Slots => _slots.Values;

    /// <summary>Gets the number of configured slots.</summary>
    public int Count => _slots.Count;

    /// <summary>Finds a slot configuration.</summary>
    public bool TryGet(int ordinal, out BusSlotConfig slot) => _slots.TryGetValue(ordinal, out slot!);

    /// <summary>Returns a copy with a slot added or replaced at its own ordinal.</summary>
    public BusConfig With(BusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        var map = new SortedDictionary<int, BusSlotConfig>(_slots) { [slot.Ordinal] = slot };
        return new BusConfig(map, Scheduling, Unread);
    }

    /// <summary>Returns a copy with another scheduling mode.</summary>
    public BusConfig With(BusSchedulingMode scheduling)
    {
        if (!Enum.IsDefined(typeof(BusSchedulingMode), scheduling)) throw new ArgumentOutOfRangeException(nameof(scheduling));
        var unread = Unread.Where(record => record.Kind != BusRecordKinds.Scheduling).ToArray();
        return scheduling == Scheduling && unread.Length == Unread.Count ? this : new BusConfig(_slots, scheduling, unread);
    }

    /// <summary>Returns a copy without the slot.</summary>
    public BusConfig Without(int ordinal)
    {
        if (!_slots.ContainsKey(ordinal)) return this;
        var map = new SortedDictionary<int, BusSlotConfig>(_slots);
        map.Remove(ordinal);
        return new BusConfig(map, Scheduling, Unread);
    }
}
