using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Reads the native module bay of a cell as a Common <see cref="IUpgradeInventory"/>, and answers the questions the
/// bay's callbacks ask. The bay is found by its inventory identifier, never by storage index: it comes after the
/// pages in save order, so its index changes whenever pages are added or removed.
/// </summary>
internal static class CellUpgradeInventory
{
    /// <summary>The module type tag that only cell module bays accept.</summary>
    internal const string ModuleType = "digital_storage.cell_module";

    /// <summary>The item identifier of type limit modules.</summary>
    internal const string TypeLimitId = "digital_storage.module_type_limit";

    /// <summary>The item identifier of the equal distribution module.</summary>
    internal const string EqualDistributionId = "digital_storage.module_equal_distribution";

    /// <summary>The identifier of a cell's module bay inventory.</summary>
    internal const string BayId = "digital_storage.module_bay";

    /// <summary>The identifier of the cell workbench's cell slot; modules change only while a cell sits there.</summary>
    internal const string WorkbenchSlotId = "digital_storage.workbench_slot";

    /// <summary>The native tag holding the module bay expansion stage; native machines use the same key.</summary>
    internal const string StageTag = "MODULE_UPGRADE_STAGE_INT";

    private static readonly ConditionalWeakTable<GameSlotInventory, Action<GameItem, ModuleChangeCheck>> RefusalListeners = new();

    /// <summary>
    /// Registers the workbench slot that shows why a module cannot be installed in the cell it holds. The native drop
    /// refusal has no text, so the reason goes to the workbench status line. Entries go away with their slot.
    /// </summary>
    internal static void ListenForRefusals(GameSlotInventory workbenchSlot, Action<GameItem, ModuleChangeCheck> listener)
    {
        RefusalListeners.Remove(workbenchSlot);
        RefusalListeners.Add(workbenchSlot, listener);
    }

    /// <summary>Reports a refused installation to the workbench that holds the cell, if any.</summary>
    internal static void ReportRefusal(GameItem cell, ModuleChangeCheck check)
    {
        if (cell.parentInventory is GameSlotInventory slot && RefusalListeners.TryGetValue(slot, out var listener))
            listener(cell, check);
    }

    /// <summary>The role of the cell's own modules panel; it is always hidden and the workbench draws the bay.</summary>
    internal const string ModulesPanelRole = "cell_modules";

    /// <summary>Gets the cell's own modules panel, which holds the bay as its content, or null.</summary>
    internal static MachineryPanel? BayPanel(GameItem cell) =>
        (cell.contentWindow?.childElement as MachineryPanelRow)?.GetPanel(ModulesPanelRole);

    /// <summary>
    /// Gets the element that holds the bay inside the cell's modules panel: <c>MachineHelper.Panel</c> wraps an
    /// inventory in a <see cref="MachineryIntake"/> (MachineHelper.WrapInIntake), so the panel's content is the intake.
    /// </summary>
    internal static MachineryIntake? BayHolder(GameItem cell) => BayPanel(cell)?.content as MachineryIntake;

    /// <summary>Gets the module bay of a cell or housing, or null.</summary>
    /// <remarks>
    /// Read from the modules panel directly: <c>MachineryPanelRow.GetStorage</c> collects every storage of the row on
    /// each call, and the bay comes after every page.
    /// </remarks>
    internal static GameGridInventory? Bay(GameItem cell) =>
        BayHolder(cell)?.content is GameGridInventory { identifier: BayId } bay ? bay : null;

    internal static (GameItem Cell, GameGridInventory Bay)? FindModuleBay(GameItem moduleItem) =>
        moduleItem.parentInventory is GameGridInventory { identifier: BayId } bay &&
        bay.GetParentItem() is { } cell && ReferenceEquals(Bay(cell), bay) ? (cell, bay) : null;

    /// <summary>Gets the module an item stands for, or null for any other item.</summary>
    internal static InstalledModule? Module(GameItem item) => item.identifier switch
    {
        TypeLimitId => InstalledModule.TypeLimit(ModuleTags.Read(item)),
        EqualDistributionId => InstalledModule.EqualDistribution(),
        _ => null
    };

    /// <summary>Gets the modules in a cell's bay, in bay order.</summary>
    internal static IUpgradeInventory Read(GameItem cell)
    {
        var bay = Bay(cell);
        if (bay == null) return UpgradeInventory.Empty;
        var modules = new List<InstalledModule>();
        foreach (var item in bay.childItems)
        {
            if (Module(item) is { } module) modules.Add(module);
        }

        return new UpgradeInventory(modules);
    }

    /// <summary>Gets whether the bay holds any item.</summary>
    internal static bool HasModules(GameItem cell) => Bay(cell)?.childItems.Count > 0;

    /// <summary>Gets the recorded expansion stage.</summary>
    internal static int Stage(GameItem item) => item.GetTagReadonly(StageTag).GetInt();

    /// <summary>Restores the cell's registered module layout without changing its inventory nodes.</summary>
    internal static void ApplyShape(GameItem cell) => ModuleBayExpansionHooks.Initialize(cell);

    /// <summary>Gets whether a cell sits in a cell workbench.</summary>
    internal static bool InWorkbench(GameItem cell) => cell.parentInventory is GameSlotInventory { identifier: WorkbenchSlotId } slot &&
        ReferenceEquals(slot.childItem, cell);

    internal static ModuleChangeCheck PreviewInstall(GameItem cell, CellStatusSnapshot status, InstalledModule module) =>
        CellUpgradeCallbacks.CanInstall(State(cell, status, status.Upgrades), module.Kind);

    internal static CellModuleState InstallationState(GameItem cell)
    {
        var family = CellFamily.Of(cell.identifier);
        var tier = family?.TierOfCell(cell.identifier);
        var modules = Read(cell);
        return ReadLiveModuleState(cell, family, tier, modules);
    }

    internal static bool TryReadModuleIndex(GameGridInventory bay, GameItem item, out IUpgradeInventory modules, out int index)
    {
        index = -1;
        var installed = new List<InstalledModule>();
        foreach (var child in bay.childItems)
        {
            if (Module(child) is not { } module) continue;
            if (ReferenceEquals(child, item) && ReferenceEquals(item.parentInventory, bay)) index = installed.Count;
            installed.Add(module);
        }

        modules = new UpgradeInventory(installed);
        return index >= 0;
    }

    internal static bool CanRemove(GameItem cell, GameGridInventory bay, GameItem item)
    {
        if (item.identifier != TypeLimitId && item.identifier != EqualDistributionId) return true;
        if (!TryReadModuleIndex(bay, item, out var modules, out var index)) return false;
        var family = CellFamily.Of(cell.identifier);
        var state = ReadLiveModuleState(cell, family, family?.TierOfCell(cell.identifier), modules);
        var check = CellUpgradeCallbacks.CanRemove(state, index);
        if (!check.IsAllowed && !SaveManager.IsDecoding) ReportRefusal(cell, check);
        return check.IsAllowed;
    }

    internal static CellModuleState State(GameItem cell, CellStatusSnapshot status, IUpgradeInventory modules) =>
        new(status.Tier, modules, InWorkbench(cell), status.Status == CellStatusSnapshot.ReadStatus.Ready,
            SaveManager.IsDecoding, status.StoredTypes, status.StoredAmount, status.Medium,
            status.FluidPartition is { Positions.Count: > 0 } partition ? partition.Positions[partition.Positions.Count - 1] : -1);

    private static CellModuleState ReadLiveModuleState(GameItem cell, CellFamily? family, StorageTier? tier, IUpgradeInventory modules)
    {
        var restoring = SaveManager.IsDecoding;
        var inWorkbench = InWorkbench(cell);
        if (!restoring && inWorkbench && family != null && tier != null)
            return State(cell, ReadStatus(cell, family, tier, modules, ReadLive), modules);
        return new CellModuleState(tier, modules, inWorkbench, false, restoring, 0, 0, family?.KeyType);
    }

    internal static CellStatusSnapshot ReadStatus(GameItem cell, CellFamily family, StorageTier tier,
        IUpgradeInventory modules, Func<GameItem, CellView> read, Action<Exception>? reportError = null)
    {
        var snapshot = new CellStatusSnapshot
        {
            Tier = tier,
            Medium = family.KeyType,
            Schema = family == CellFamily.Fluids ? FluidCellTags.ReadSchema(cell) : CellTags.ReadSchema(cell),
            Health = CellHealth.Get(cell),
            Upgrades = modules,
            ExpansionStage = Stage(cell),
            Status = CellStatusSnapshot.ReadStatus.Unavailable
        };
        try
        {
            if (!BasicCellHandler.IsAssembled(cell, family) || !snapshot.Health.IsMountable ||
                snapshot.Health.Status == CellHealthStatus.Protected || !CellPages.IsComplete(cell)) return snapshot;
            if (family == CellFamily.Fluids)
            {
                if (FluidCellRestore.Read(cell, modules, out var partition, out var filled, out var volume) != null) return snapshot;
                snapshot.FluidPartition = partition;
                snapshot.StoredTypes = filled;
                snapshot.StoredAmount = volume;
            }
            else
            {
                var view = read(cell);
                if (view.Pages.Any(page => page.IsProtected) || CellPages.HasExcludedRoots(cell)) return snapshot;
                snapshot.Partition = view.Partition;
                snapshot.StoredTypes = view.TypeCount;
                snapshot.StoredAmount = view.Usage.AreaUnits;
            }
            snapshot.Status = CellStatusSnapshot.ReadStatus.Ready;
        }
        catch (Exception error)
        {
            reportError?.Invoke(error);
        }
        return snapshot;
    }

    private static CellView ReadLive(GameItem cell) => CellPages.Read(cell, StorageService.Identify, CellWriteState.Writable);
}
