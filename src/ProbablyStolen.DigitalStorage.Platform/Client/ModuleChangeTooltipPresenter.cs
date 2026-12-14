using System;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Explains why a module cannot be installed in or removed from a cell, with the amount still to clear.</summary>
internal static class ModuleChangeTooltipPresenter
{
#if !DIGITAL_STORAGE_INTEGRATION_TESTS
    internal static Func<GameItem, CellStatusSnapshot?>? FindWorkbenchStatus { get; set; }
    internal static ModText? Text { get; set; }

    internal static RichText? PreviewInstallation(GameItem item, GameInventory? inventory)
    {
        if (Text is not { } text || CellUpgradeInventory.Module(item) is not { } module ||
            inventory is not GameGridInventory { identifier: CellUpgradeInventory.BayId } bay ||
            bay.GetParentItem() is not { } cell || !ReferenceEquals(CellUpgradeInventory.Bay(cell), bay) ||
            ReferenceEquals(item.parentInventory, bay) || FindWorkbenchStatus?.Invoke(cell) is not { } snapshot) return null;
        if (!GeneralHelper.IsItemOwned(item) || !item.IsTag(CellUpgradeInventory.ModuleType)) return null;
        var builder = new RichTextBuilder();
        if (snapshot.Status == CellStatusSnapshot.ReadStatus.Pending) return builder.Detail(text.Get("cell_storage_pending")).Build();
        var check = CellUpgradeInventory.PreviewInstall(cell, snapshot, module);
        return check.IsAllowed ? null : builder.Warning(RefusalText(check, text)).Build();
    }
#endif

    /// <summary>Gets the player text of a refused module change.</summary>
    internal static string RefusalText(ModuleChangeCheck check, ModText text) => check.Failure switch
    {
        ModuleChangeFailure.TypesExceedLimit => text.Get("module_refusal_typesexceedlimit", check.Shortfall),
        ModuleChangeFailure.FluidRuleOutsideLimit => text.Get("module_refusal_fluidruleoutsidelimit", check.Shortfall),
        ModuleChangeFailure.BytesExceedCapacity => text.Get("module_refusal_bytesexceedcapacity", check.Shortfall),
        _ => text.Get("module_refusal_" + check.Failure.ToString().ToLowerInvariant())
    };

    internal static void AppendRemovalRefusal(RichTextBuilder builder, GameItem moduleItem, ModText text,
        Func<GameItem, CellStatusSnapshot?> findUsage)
    {
        if (CellUpgradeInventory.FindModuleBay(moduleItem) is not { } location ||
            !CellUpgradeInventory.TryReadModuleIndex(location.Bay, moduleItem, out var modules, out var index)) return;
        var cell = location.Cell;
        if (findUsage(cell) is not { } usage) return;

        if (usage.Status == CellStatusSnapshot.ReadStatus.Pending)
        {
            builder.Detail(text.Get("cell_storage_pending"));
            return;
        }
        var check = CellUpgradeCallbacks.CanRemove(CellUpgradeInventory.State(cell, usage, modules), index);
        if (!check.IsAllowed) builder.Warning(RefusalText(check, text));
    }
}
