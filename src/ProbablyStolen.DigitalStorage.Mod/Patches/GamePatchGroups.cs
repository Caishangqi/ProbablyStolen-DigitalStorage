using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>Every patch group of the mod, integrity groups first. Patches on the same method apply in this order.</summary>
internal static class GamePatchGroups
{
    internal static GamePatchGroup[] Create()
    {
        var groups = Common();
        return HiddenStashScanFilterPatch.Group() is { } stash ? groups.Append(stash).ToArray() : groups;
    }

    private static GamePatchGroup[] Common() => new[]
    {
        CellPageRestorePatch.Group(),
        StoredScanFilterPatch.Group(),
        StoredNightPassPatch.Group(),
        StoredLiquidUpdatePatches.Group(),
        FluidStoragePatches.Group(),
        StoredItemChangePatches.Group(),
        StoredItemChangePatches.EnumTagGroup(),
        StoredItemChangePatches.AmountGroup(),
        ModuleBayExpansionPatches.Group(),
        TerminalOpenPatch.Group(),
        GridPowerTooltipPatch.Group(),
        TerminalSingleDropPatches.Group(),
        TerminalGroupDropPatches.Group(),
        PartitionEditorClosePatches.Group(),
        DragWheelPatch.Group(),
        MachineBayGroupDropPatch.Group(),
        ForwardFillGridPatch.Group(),
        NativeMachinePagePatches.Group(),
        WorkbenchModuleBandPatches.Group(),
        NativeMarqueeStartPatch.Group(),
        WindowBackPatches.Group(),
        WindowPositionForgetPatch.Group(),
        TypeLimitModuleTooltipPatch.Group(),
        CellTooltipValuationPatches.Group(),
        WorkbenchModuleHighlightPatch.Group(),
        HighlightTintPatch.Group(),
        HopperWindowEventsPatch.Group(),
        EnergyNightCyclePatch.Group(),
        ControllerChargePatch.Group(),
        ImportBusOverflowPatch.Group(),
        BusTargetDiscoveryPatch.Group(),
        BusUnitCountPatch.Group(),
        CellContentsSavePatch.Group(),
        LocaleSelectionPatch.Group(),
        ModConfigWindowPatch.Group(),
        ModMenuLocalizationPatch.Group(),
        ModSourceTooltipLocalizationPatch.Group(),
        NetworkBridgeMenuLabelPatch.Group()
    };
}
