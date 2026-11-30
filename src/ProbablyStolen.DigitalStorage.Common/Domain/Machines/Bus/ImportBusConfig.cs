using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>An opaque slot color.</summary>
public readonly struct BusSlotColor : IEquatable<BusSlotColor>
{
    /// <summary>Creates a color.</summary>
    public BusSlotColor(byte r, byte g, byte b)
    {
        R = r;
        G = g;
        B = b;
    }

    /// <summary>Gets the red channel.</summary>
    public byte R { get; }

    /// <summary>Gets the green channel.</summary>
    public byte G { get; }

    /// <summary>Gets the blue channel.</summary>
    public byte B { get; }

    /// <summary>Gets the color of a newly configured slot.</summary>
    public static BusSlotColor Default { get; } = new(0x4F, 0xA3, 0xE0);

    /// <summary>Returns <c>RRGGBB</c> in upper case.</summary>
    public string ToHex() => $"{R:X2}{G:X2}{B:X2}";

    /// <summary>Parses exactly six hexadecimal digits.</summary>
    public static bool TryParseHex(string? text, out BusSlotColor color)
    {
        color = default;
        if (text == null || text.Length != 6) return false;
        var value = 0;
        foreach (var ch in text)
        {
            int digit = ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'A' && ch <= 'F' ? ch - 'A' + 10 : -1;
            if (digit < 0) return false;
            value = value * 16 + digit;
        }

        color = new BusSlotColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <inheritdoc />
    public bool Equals(BusSlotColor other) => R == other.R && G == other.G && B == other.B;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is BusSlotColor other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (R << 16) | (G << 8) | B;
}

/// <summary>Configuration of one import bus slot. A slot without configuration is simply absent.</summary>
public sealed class ImportBusSlotConfig
{
    /// <summary>The largest number of items kept back per item type.</summary>
    public const int MaximumKeep = 20;

    /// <summary>The number of item rules a slot list holds, matching its 9 × 2 grid.</summary>
    public const int ItemRuleCapacity = 18;

    /// <summary>Creates a validated slot configuration.</summary>
    public ImportBusSlotConfig(int ordinal, BusTargetKey? target, string? lastPath, PartitionMode mode, int keep,
        BusSlotColor color, BusSlotAppearance? appearance, string? name, IEnumerable<PartitionRule> itemRules, IEnumerable<PartitionRule> globalRules)
        : this(ordinal, target, lastPath, mode, keep, color, appearance, name, itemRules, globalRules, null)
    {
    }

    internal ImportBusSlotConfig(int ordinal, BusTargetKey? target, string? lastPath, PartitionMode mode, int keep,
        BusSlotColor color, BusSlotAppearance? appearance, string? name, IEnumerable<PartitionRule> itemRules,
        IEnumerable<PartitionRule> globalRules, string? opaqueAppearance)
    {
        if (ordinal < 0) throw new ArgumentOutOfRangeException(nameof(ordinal));
        if (!Enum.IsDefined(typeof(PartitionMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (keep < 0 || keep > MaximumKeep) throw new ArgumentOutOfRangeException(nameof(keep));
        var items = (itemRules ?? throw new ArgumentNullException(nameof(itemRules))).ToArray();
        var globals = (globalRules ?? throw new ArgumentNullException(nameof(globalRules))).ToArray();
        if (items.Length > ItemRuleCapacity) throw new ArgumentException("A slot holds at most 18 item rules.", nameof(itemRules));
        if (items.Any(rule => rule == null) || items.Select(rule => rule.Slot).Distinct().Count() != items.Length ||
            items.Any(rule => rule.Slot < 0 || rule.Slot >= ItemRuleCapacity))
            throw new ArgumentException("Item rules need distinct list positions inside the list.", nameof(itemRules));
        if (globals.Any(rule => rule == null) || globals.Where((rule, index) => rule.Slot != index).Any())
            throw new ArgumentException("Global rules are stored in list order.", nameof(globalRules));

        Ordinal = ordinal;
        Target = target;
        LastPath = lastPath;
        Mode = mode;
        Keep = keep;
        Color = color;
        Appearance = appearance;
        OpaqueAppearance = opaqueAppearance;
        Name = string.IsNullOrEmpty(name) ? null : name;
        ItemRules = Array.AsReadOnly(items.OrderBy(rule => rule.Slot).ToArray());
        GlobalRules = Array.AsReadOnly(globals);
    }

    /// <summary>Creates the configuration of a slot the player has just configured.</summary>
    public static ImportBusSlotConfig New(int ordinal) => new(ordinal, null, null, PartitionMode.Whitelist, 0,
        BusSlotColor.Default, null, null, Array.Empty<PartitionRule>(), Array.Empty<PartitionRule>());

    /// <summary>Gets the slot ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the target, or null when the slot is not linked.</summary>
    public BusTargetKey? Target { get; }

    /// <summary>Gets the path recorded when the target last resolved, shown only after it is lost.</summary>
    public string? LastPath { get; }

    /// <summary>Gets whether matching items are moved (whitelist) or kept (blacklist).</summary>
    public PartitionMode Mode { get; }

    /// <summary>Gets the number of items of each type left in the target.</summary>
    public int Keep { get; }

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

    /// <summary>Returns a copy with selected fields replaced.</summary>
    public ImportBusSlotConfig With(int? ordinal = null, BusTargetKey? target = null, bool clearTarget = false,
        string? lastPath = null, bool clearLastPath = false, PartitionMode? mode = null, int? keep = null,
        BusSlotColor? color = null, BusSlotAppearance? appearance = null, bool clearAppearance = false, string? name = null, bool clearName = false,
        IEnumerable<PartitionRule>? itemRules = null, IEnumerable<PartitionRule>? globalRules = null) =>
        new(ordinal ?? Ordinal,
            clearTarget ? null : target ?? Target,
            clearLastPath ? null : lastPath ?? LastPath,
            mode ?? Mode,
            keep ?? Keep,
            color ?? Color,
            clearAppearance ? null : appearance ?? Appearance,
            clearName ? null : name ?? Name,
            itemRules ?? ItemRules,
            globalRules ?? GlobalRules,
            clearAppearance || appearance != null ? null : OpaqueAppearance);
}

/// <summary>All slot configurations of one import bus, keyed by ordinal.</summary>
public sealed class ImportBusConfig
{
    private readonly SortedDictionary<int, ImportBusSlotConfig> _slots;

    private ImportBusConfig(SortedDictionary<int, ImportBusSlotConfig> slots) => _slots = slots;

    /// <summary>Gets a configuration without configured slots.</summary>
    public static ImportBusConfig Empty { get; } = new(new SortedDictionary<int, ImportBusSlotConfig>());

    /// <summary>Creates a configuration; throws when two slots share an ordinal.</summary>
    public static ImportBusConfig Of(IEnumerable<ImportBusSlotConfig> slots)
    {
        if (slots == null) throw new ArgumentNullException(nameof(slots));
        var map = new SortedDictionary<int, ImportBusSlotConfig>();
        foreach (var slot in slots)
        {
            if (slot == null) throw new ArgumentException("A slot cannot be null.", nameof(slots));
            if (map.ContainsKey(slot.Ordinal)) throw new ArgumentException($"Slot {slot.Ordinal} is configured twice.", nameof(slots));
            map.Add(slot.Ordinal, slot);
        }

        return new ImportBusConfig(map);
    }

    /// <summary>Gets configured slots in ordinal order.</summary>
    public IEnumerable<ImportBusSlotConfig> Slots => _slots.Values;

    /// <summary>Gets the number of configured slots.</summary>
    public int Count => _slots.Count;

    /// <summary>Finds a slot configuration.</summary>
    public bool TryGet(int ordinal, out ImportBusSlotConfig slot) => _slots.TryGetValue(ordinal, out slot!);

    /// <summary>Returns a copy with a slot added or replaced at its own ordinal.</summary>
    public ImportBusConfig With(ImportBusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        var map = new SortedDictionary<int, ImportBusSlotConfig>(_slots) { [slot.Ordinal] = slot };
        return new ImportBusConfig(map);
    }

    /// <summary>Returns a copy without the slot.</summary>
    public ImportBusConfig Without(int ordinal)
    {
        if (!_slots.ContainsKey(ordinal)) return this;
        var map = new SortedDictionary<int, ImportBusSlotConfig>(_slots);
        map.Remove(ordinal);
        return new ImportBusConfig(map);
    }
}
