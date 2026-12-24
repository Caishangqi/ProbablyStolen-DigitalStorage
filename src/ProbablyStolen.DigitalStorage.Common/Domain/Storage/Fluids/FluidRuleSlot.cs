using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// One rule slot of a fluid cell: the conditions a batch meets to enter its bucket, and how the slot is named and
/// colored. A slot without conditions takes any liquid. The slot id stays with the slot for the life of the cell and is
/// never reused, so names and bucket bindings survive page changes.
/// </summary>
public sealed class FluidRuleSlot
{
    /// <summary>The longest partition or terminal name kept.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The default number of liquids an automatic name lists.</summary>
    public const int DefaultAutoNameMax = 3;

    /// <summary>The most liquids an automatic name may list.</summary>
    public const int MaxAutoNameMax = 9;

    private const string DamagedName = "?";

    /// <summary>Creates a slot.</summary>
    /// <exception cref="ArgumentException">A condition is missing or a value is out of range.</exception>
    public FluidRuleSlot(int slotId, IEnumerable<FluidCondition> conditions, string partitionName,
        string? terminalName = null, bool autoNameEnabled = true, int autoNameMax = DefaultAutoNameMax,
        FluidColorMode colorMode = FluidColorMode.Auto, int? customRgb = null)
    {
        if (slotId < 0) throw new ArgumentOutOfRangeException(nameof(slotId), slotId, "Slot ids are not negative.");
        var list = (conditions ?? throw new ArgumentNullException(nameof(conditions))).ToArray();
        if (list.Any(condition => condition == null))
            throw new ArgumentException("A condition is missing.", nameof(conditions));
        if (string.IsNullOrWhiteSpace(partitionName) || partitionName.Length > MaxNameLength)
            throw new ArgumentException("A partition name of 1 to 64 characters is required.", nameof(partitionName));
        if (terminalName != null && terminalName.Length > MaxNameLength)
            throw new ArgumentException("A terminal name is at most 64 characters.", nameof(terminalName));
        if (autoNameMax < 1 || autoNameMax > MaxAutoNameMax)
            throw new ArgumentOutOfRangeException(nameof(autoNameMax), autoNameMax, "An automatic name lists 1 to 9 liquids.");
        if (colorMode == FluidColorMode.Custom != customRgb.HasValue || customRgb is < 0 or > 0xFFFFFF)
            throw new ArgumentException("A custom color is a 24-bit RGB value given only in custom mode.", nameof(customRgb));
        SlotId = slotId;
        Conditions = list;
        PartitionName = partitionName;
        TerminalName = string.IsNullOrEmpty(terminalName) ? null : terminalName;
        AutoNameEnabled = autoNameEnabled;
        AutoNameMax = autoNameMax;
        ColorMode = colorMode;
        CustomRgb = customRgb;
    }

    private FluidRuleSlot(int slotId, IReadOnlyList<string> damagedLines)
        : this(slotId, Array.Empty<FluidCondition>(), DamagedName) => DamagedLines = damagedLines;

    /// <summary>
    /// Stands in for a slot whose saved rule cannot be read. It takes no liquid, its bucket can still be emptied, and
    /// its saved lines are written back unchanged until the player gives it new conditions.
    /// </summary>
    internal static FluidRuleSlot Damaged(int slotId, IEnumerable<string> lines) => new(slotId, lines.ToArray());

    /// <summary>Creates a slot from a sample: one presence condition per liquid the sample holds.</summary>
    public static FluidRuleSlot FromSample(int slotId, FluidMixture sample, string partitionName)
    {
        if (sample == null) throw new ArgumentNullException(nameof(sample));
        if (sample.IsEmpty) throw new ArgumentException("An empty sample has no liquids.", nameof(sample));
        return new FluidRuleSlot(slotId, sample.Keys.Select(key => new FluidCondition(key, PartitionOperator.Contains)),
            partitionName);
    }

    /// <summary>Gets whether the saved rule could not be read, so the slot takes no liquid.</summary>
    public bool IsDamaged => DamagedLines != null;

    /// <summary>Gets the unreadable saved lines of a damaged slot, or null.</summary>
    internal IReadOnlyList<string>? DamagedLines { get; }

    /// <summary>Gets the stable slot id.</summary>
    public int SlotId { get; }

    /// <summary>Gets the conditions, all of which an accepted batch meets.</summary>
    public IReadOnlyList<FluidCondition> Conditions { get; }

    /// <summary>Gets whether the slot names what it takes; such a slot is preferred for the liquids it accepts.</summary>
    public bool IsPartitioned => Conditions.Count > 0;

    /// <summary>Gets the liquids the conditions name, except those they exclude, in liquid order.</summary>
    public IReadOnlyList<FluidKey> ListedLiquids => Conditions
        .Where(condition => condition.Operator != PartitionOperator.NotContains)
        .Select(condition => condition.Key)
        .Distinct()
        .OrderBy(key => key)
        .ToArray();

    /// <summary>Gets the name shown in the workbench.</summary>
    public string PartitionName { get; }

    /// <summary>Gets the name the terminal shows, or null to show the partition name.</summary>
    public string? TerminalName { get; }

    /// <summary>Gets whether the terminal names a filled bucket after what it holds.</summary>
    public bool AutoNameEnabled { get; }

    /// <summary>Gets how many liquids an automatic name lists.</summary>
    public int AutoNameMax { get; }

    /// <summary>Gets how the display color is chosen.</summary>
    public FluidColorMode ColorMode { get; }

    /// <summary>Gets the custom 24-bit RGB color, set only in custom mode.</summary>
    public int? CustomRgb { get; }

    /// <summary>Gets the name to show when the bucket is empty or automatic names are off.</summary>
    public string ManualName => TerminalName ?? PartitionName;

    /// <summary>Gets this slot with new conditions, which also replaces a rule that could not be read.</summary>
    public FluidRuleSlot WithConditions(IEnumerable<FluidCondition> conditions) => new(SlotId, conditions, PartitionName,
        TerminalName, AutoNameEnabled, AutoNameMax, ColorMode, CustomRgb);

    /// <summary>Gets this slot with new names. A damaged slot changes only through new conditions.</summary>
    public FluidRuleSlot WithNames(string partitionName, string? terminalName) => IsDamaged ? this : new(SlotId, Conditions,
        partitionName, terminalName, AutoNameEnabled, AutoNameMax, ColorMode, CustomRgb);

    /// <summary>Gets this slot with new automatic name settings.</summary>
    public FluidRuleSlot WithAutoName(bool enabled, int max) => IsDamaged ? this : new(SlotId, Conditions, PartitionName,
        TerminalName, enabled, max, ColorMode, CustomRgb);

    /// <summary>Gets this slot with a new color setting.</summary>
    public FluidRuleSlot WithColor(FluidColorMode mode, int? customRgb) => IsDamaged ? this : new(SlotId, Conditions,
        PartitionName, TerminalName, AutoNameEnabled, AutoNameMax, mode, mode == FluidColorMode.Custom ? customRgb : null);
}
