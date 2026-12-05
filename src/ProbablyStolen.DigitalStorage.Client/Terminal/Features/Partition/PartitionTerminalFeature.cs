using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;

/// <summary>
/// Registers the partition view, its mode and clear actions, its global view size setting, the display settings page and
/// the right dock buttons for the selected rules.
/// </summary>
public static class PartitionTerminalFeature
{
    /// <summary>The partition overview view identifier.</summary>
    public const string TerminalName = "partition";

    /// <summary>The page that configures one partition rule.</summary>
    public const string RuleScreenId = "partition.rule";

    /// <summary>The draft mode action identifier.</summary>
    public const string ModeActionName = "partition_mode";

    /// <summary>The action that clears every rule on the current cell.</summary>
    public const string ClearActionName = "partition_clear";

    /// <summary>The id prefix of the right dock buttons for the selected rules.</summary>
    public const string SlotActionPrefix = "partition_slot";

    /// <summary>The independent partition window size setting key.</summary>
    public const string SizeSettingName = "partition_view_size";

    /// <summary>The partition size setting values in cycle order.</summary>
    public static readonly Setting<TerminalSize> ViewSize = new(SizeSettingName,
        new[] { TerminalSize.Small, TerminalSize.Medium, TerminalSize.Tall, TerminalSize.Full },
        size =>
        {
            var name = size.ToString().ToLowerInvariant();
            return new ButtonAppearance("button_size_" + name, "terminal_button_size_tip",
                "terminal_size_" + name);
        });

    /// <summary>Creates an isolated, frozen registry for a partition window.</summary>
    public static TerminalRegistry CreateRegistry(IConfigManager config, Action<string> diagnostic,
        Func<object, object> createView, Func<TerminalContext, PartitionMode> readMode,
        Action<TerminalContext> toggleMode, Action<TerminalContext> clear, Func<object, ITerminalScreen> createSettings,
        ISlotDockActions slotActions)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (diagnostic == null) throw new ArgumentNullException(nameof(diagnostic));
        var registry = new TerminalRegistry(config, diagnostic, TerminalName);
        Register(registry, createView, readMode, toggleMode, clear, createSettings, slotActions);
        registry.Freeze();
        return registry;
    }

    /// <summary>Registers the partition view, mode, size, display settings, view-scoped clear button and rule buttons.</summary>
    public static void Register(TerminalRegistry registry, Func<object, object> createView,
        Func<TerminalContext, PartitionMode> readMode, Action<TerminalContext> toggleMode,
        Action<TerminalContext> clear, Func<object, ITerminalScreen> createSettings, ISlotDockActions slotActions)
    {
        if (registry == null) throw new ArgumentNullException(nameof(registry));
        if (createView == null) throw new ArgumentNullException(nameof(createView));
        if (readMode == null) throw new ArgumentNullException(nameof(readMode));
        if (toggleMode == null) throw new ArgumentNullException(nameof(toggleMode));
        if (clear == null) throw new ArgumentNullException(nameof(clear));
        if (createSettings == null) throw new ArgumentNullException(nameof(createSettings));
        if (slotActions == null) throw new ArgumentNullException(nameof(slotActions));

        registry.AddDock(TerminalRailSide.Left, StorageTerminal.StorageTerminalFeature.LeftDockTitleKey);
        registry.AddDock(TerminalRailSide.Right, StorageTerminal.StorageTerminalFeature.RightDockTitleKey);
        registry.AddTerminal(new TerminalDefinition(TerminalName, 0, "partition_title", _ => true, createView));
        registry.AddAction(new TerminalAction(ModeActionName, 0, TerminalActionPlacement.Rail(TerminalRailSide.Left), TerminalActionScope.AllViews, _ => true,
            context => new ButtonAppearance(readMode(context) == PartitionMode.Blacklist
                ? "button_blacklist" : "button_whitelist", "partition_mode_button",
                readMode(context) == PartitionMode.Blacklist ? "partition_mode_blacklist" : "partition_mode_whitelist"),
            toggleMode));
        registry.AddSetting(ViewSize, 1, TerminalActionPlacement.Rail(TerminalRailSide.Left), TerminalActionScope.AllViews);
        DisplaySettingsFeature.Register(registry, 2, createSettings);
        registry.AddAction(new TerminalAction(ClearActionName, 3, TerminalActionPlacement.Rail(TerminalRailSide.Left), TerminalActionScope.View(TerminalName), _ => true,
            _ => new ButtonAppearance("button_clear", "partition_clear"), clear));
        // Middle click and the copy button act only on one rule; several selected rules can only be deleted.
        SlotDockActions.Register(registry, SlotActionPrefix, TerminalActionScope.View(TerminalName), slotActions, offersClearLink: false);
        ScreenBackButton.Register(registry, RuleScreenId, StorageTerminal.StorageTerminalFeature.RightDockTitleKey);
    }
}
