using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// One rule slot of a fluid cell: the recipe its bucket accepts, the conditions on that recipe, and how the slot is
/// named and colored. The slot id stays with the slot for the life of the cell and is never reused, so names and
/// bucket bindings survive page changes.
/// </summary>
public sealed class FluidRuleSlot
{
    /// <summary>The longest partition or terminal name kept.</summary>
    public const int MaxNameLength = 64;

    /// <summary>The default number of liquids an automatic name lists.</summary>
    public const int DefaultAutoNameMax = 3;

    /// <summary>Creates a slot.</summary>
    /// <exception cref="ArgumentException">The recipe is empty, a condition names a liquid outside it, or a value is out of range.</exception>
    public FluidRuleSlot(int slotId, IEnumerable<FluidKey> baseRecipe, IEnumerable<FluidCondition> conditions,
        string partitionName, string? terminalName = null, bool autoNameEnabled = true, int autoNameMax = DefaultAutoNameMax,
        FluidColorMode colorMode = FluidColorMode.Auto, int? customRgb = null)
    {
        if (slotId < 0) throw new ArgumentOutOfRangeException(nameof(slotId), slotId, "Slot ids are not negative.");
        var recipe = (baseRecipe ?? throw new ArgumentNullException(nameof(baseRecipe))).Distinct().OrderBy(key => key).ToArray();
        if (recipe.Length == 0) throw new ArgumentException("A rule slot needs a sampled recipe.", nameof(baseRecipe));
        var list = (conditions ?? throw new ArgumentNullException(nameof(conditions))).ToArray();
        if (list.Any(condition => condition == null || Array.BinarySearch(recipe, condition.Key) < 0))
            throw new ArgumentException("Conditions may only test liquids of the recipe.", nameof(conditions));
        if (string.IsNullOrWhiteSpace(partitionName) || partitionName.Length > MaxNameLength)
            throw new ArgumentException("A partition name of 1 to 64 characters is required.", nameof(partitionName));
        if (terminalName != null && terminalName.Length > MaxNameLength)
            throw new ArgumentException("A terminal name is at most 64 characters.", nameof(terminalName));
        if (autoNameMax < 1 || autoNameMax > recipe.Length)
            throw new ArgumentOutOfRangeException(nameof(autoNameMax), autoNameMax, "An automatic name lists 1 to all recipe liquids.");
        if (colorMode == FluidColorMode.Custom != customRgb.HasValue || customRgb is < 0 or > 0xFFFFFF)
            throw new ArgumentException("A custom color is a 24-bit RGB value given only in custom mode.", nameof(customRgb));
        SlotId = slotId;
        BaseRecipe = recipe;
        Conditions = list;
        PartitionName = partitionName;
        TerminalName = string.IsNullOrEmpty(terminalName) ? null : terminalName;
        AutoNameEnabled = autoNameEnabled;
        AutoNameMax = autoNameMax;
        ColorMode = colorMode;
        CustomRgb = customRgb;
    }

    /// <summary>
    /// Creates a slot from a sample: one presence condition per liquid the sample holds. Automatic names list up to
    /// three liquids, or fewer when the recipe is shorter.
    /// </summary>
    public static FluidRuleSlot FromSample(int slotId, FluidMixture sample, string partitionName)
    {
        if (sample == null) throw new ArgumentNullException(nameof(sample));
        if (sample.IsEmpty) throw new ArgumentException("An empty sample has no recipe.", nameof(sample));
        var keys = sample.Keys.ToArray();
        return new FluidRuleSlot(slotId, keys, keys.Select(key => new FluidCondition(key, FluidConditionKind.Contains)),
            partitionName, autoNameMax: Math.Min(DefaultAutoNameMax, keys.Length));
    }

    /// <summary>Gets the stable slot id.</summary>
    public int SlotId { get; }

    /// <summary>Gets the liquids an accepted batch must hold, and no others, in liquid order.</summary>
    public IReadOnlyList<FluidKey> BaseRecipe { get; }

    /// <summary>Gets the conditions, all of which an accepted batch meets.</summary>
    public IReadOnlyList<FluidCondition> Conditions { get; }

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

    /// <summary>Gets this slot with a new recipe and conditions, as after a new sample.</summary>
    public FluidRuleSlot WithRecipe(IEnumerable<FluidKey> recipe, IEnumerable<FluidCondition> conditions)
    {
        var keys = recipe.Distinct().ToArray();
        return new FluidRuleSlot(SlotId, keys, conditions, PartitionName, TerminalName, AutoNameEnabled,
            Math.Min(AutoNameMax, Math.Max(1, keys.Length)), ColorMode, CustomRgb);
    }

    /// <summary>Gets this slot with new names.</summary>
    public FluidRuleSlot WithNames(string partitionName, string? terminalName) => new(SlotId, BaseRecipe, Conditions,
        partitionName, terminalName, AutoNameEnabled, AutoNameMax, ColorMode, CustomRgb);

    /// <summary>Gets this slot with new automatic name settings.</summary>
    public FluidRuleSlot WithAutoName(bool enabled, int max) => new(SlotId, BaseRecipe, Conditions, PartitionName,
        TerminalName, enabled, max, ColorMode, CustomRgb);

    /// <summary>Gets this slot with a new color setting.</summary>
    public FluidRuleSlot WithColor(FluidColorMode mode, int? customRgb) => new(SlotId, BaseRecipe, Conditions,
        PartitionName, TerminalName, AutoNameEnabled, AutoNameMax, mode, mode == FluidColorMode.Custom ? customRgb : null);
}
