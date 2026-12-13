using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;

/// <summary>
/// Registers the fluid rule editor of the cell workbench: the same slot grid as the item partition editor, without
/// its list mode, and the page that configures one rule slot.
/// </summary>
public static class FluidPartitionTerminalFeature
{
    /// <summary>The rule slot grid view identifier.</summary>
    public const string TerminalName = "fluid_partition";

    /// <summary>The page that edits one rule slot.</summary>
    public const string SlotScreenId = "fluid_partition.slot";

    /// <summary>The action that removes every rule slot whose bucket is empty.</summary>
    public const string ClearActionName = "fluid_partition_clear";

    /// <summary>The id prefix of the right dock buttons for the selected rule slots.</summary>
    public const string SlotActionPrefix = "fluid_partition_slot";

    /// <summary>Creates an isolated, frozen registry for a fluid rule editor window.</summary>
    public static TerminalRegistry CreateRegistry(IConfigManager config, Action<string> diagnostic, Func<object, object> createView,
        Action<TerminalContext> clear, Func<object, ITerminalScreen> createSettings, ISlotDockActions slotActions)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        var registry = new TerminalRegistry(config, diagnostic, TerminalName);
        PartitionTerminalFeature.RegisterSlotGridView(registry, TerminalName, "fluid_partition_title", createView);
        PartitionTerminalFeature.RegisterSlotGridActions(registry, TerminalName, ClearActionName, SlotActionPrefix, SlotScreenId,
            clear, createSettings, slotActions);
        registry.Freeze();
        return registry;
    }
}
