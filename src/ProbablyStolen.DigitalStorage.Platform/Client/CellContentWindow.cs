using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts;
using ProbablyStolen.DigitalStorage.Common.Domain.Recipes;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.NativeContent;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class CellContentWindow : ICellAssemblyPort
{
    internal const string SlotId = "digital_storage.component_slot";
    private const string ComponentPanelRole = "component";
    internal const string BayPrefix = "digital_storage.cell_bay.";
    private readonly GameItem _host;
    private readonly CellFamily _family;
    private readonly ItemAppearance _appearance;
    private readonly CategoryLog _log;
    private readonly ModText _text;
    private readonly Action<GameItem> _contentChanged;
    private readonly CellAssemblyCallbacks _callbacks;
    private bool _reportedInvalid;

    internal GameSlotInventory Slot { get; }

    internal CellContentWindow(GameItem host, CellFamily family, StorageCellDisassemblyRecipe recipe,
        ItemAppearance appearance, ModText text, CategoryLog log, Func<bool> showPages,
        Action<GameItem> contentChanged)
    {
        _host = host;
        _family = family;
        _appearance = appearance;
        _log = log;
        _text = text;
        _contentChanged = contentChanged;
        _callbacks = new CellAssemblyCallbacks(recipe, this);
        Slot = new GameSlotInventory(1, 2) { identifier = SlotId };
        Slot.mayInventoryAddItemFunc = (item, _) =>
            !CellPages.SwapOf(_host).Pending && ShellReady() && _callbacks.CanInsert(ContentSnapshots.Item(item), ReferenceEquals(Slot.childItem, item),
                GeneralHelper.CanAddItemToInv(item, _host));
        Slot.maxSlotAmountItemFunc = (_, _, _) => 1;
        Slot.mayInventoryRemoveItemFunc = (item, _) => CanRemoveFromSlot(item);
        Slot.maxSlotRemoveItemFunc = (item, _, _) => CanRemoveFromSlot(item) ? 1 : 0;
        Slot.onSlotRemoveItemFunc = (item, _, _) =>
            _callbacks.Removing(ReferenceEquals(Slot.childItem, item));
        Slot.onSlotAddItemEndFunc = (_, _, _) =>
        {
            _callbacks.Inserted();
            OnAssemblyChanged();
        };
        Slot.onSlotRemoveItemEndFunc = (_, _, _) =>
        {
            _callbacks.Removed();
            OnAssemblyChanged();
        };
        Slot.onSlotChangeAmountItemFunc += (_, _, _) => OnAssemblyChanged();
        host.onChangeAmountItemFunc += _ => OnAssemblyChanged();
        // Panel order is the native save order. The module bay was added after the released pages panel, so saves
        // of older cells keep every child at its position; displayOrder still shows it between component and pages.
        var pages = CellPages.CreatePanel(text.Get("storage_pages_panel"));
        var component = MachineHelper.Panel(text.Get("component_panel"), Slot, ComponentPanelRole);
        var bay = new GameGridInventory(MachineHelper.DEFAULT_MODULE_BAY_CONFIG, MachineHelper.DEFAULT_MODULE_BAY_WIDTH)
        {
            identifier = CellUpgradeInventory.BayId
        };
        var modules = MachineHelper.Panel(text.Get("modules_panel"), bay, CellUpgradeInventory.ModulesPanelRole);
        var window = MachineHelper.CreateMachineryWindow(true, new[] { 0, 2, 1 }, component, pages, modules);
        host.SetContentWindow(window);
        SetupModuleBay(bay);
        ModuleBayExpansionHooks.Initialize(host);
        // The hidden panel preserves the module bay's save position while the workbench draws it.
        // Reset the component panel's stretched size as SyncPages does.
        modules.SetHidden(true);
        MachineryContainerUtils.TryResize(component.content, 0, 0);
        component.ResizePixels(0, 0);
        // Players reach stored items through the terminal; the pages show only with the debug setting. Hiding keeps
        // the panel, so the saved inventory order is unchanged.
        void SyncPages()
        {
            var hide = !showPages();
            if (pages.isHidden == hide) return;
            // The row stretches every panel to the tallest one and MachineryPanel/MachineryIntake keep that size as
            // their requested size, so the component panel would stay as tall as the hidden pages.
            MachineryContainerUtils.TryResize(component.content, 0, 0);
            component.ResizePixels(0, 0);
            pages.SetHidden(hide);
        }

        window.openCallback += SyncPages;
        // A cell sold by a customer is seeded with an unowned component, and buying it marks only the cell as owned
        // (GeneralHelper.SetItemOwned does not touch children). The component must be owned to be taken out.
        window.openCallback += () =>
        {
            var part = Slot.childItem;
            if (part != null && GeneralHelper.IsItemOwned(host) && !GeneralHelper.IsItemOwned(part))
                GeneralHelper.SetItemOwned(part);
        };
        window.openCallback += RetryReset;
        window.openCallback += SyncTitle;
        SyncPages();
        host.mayStackItemFunc = (_, _) => false;
        host.maxSlotAmountItemFunc = (_, _, _) => 1;
        var initialTier = family.TierOfCell(host.identifier);
        if (initialTier != null || host.identifier == family.HousingId)
            PresentInitial(initialTier);
    }

    CellAssemblySnapshot ICellAssemblyPort.Read() => ContentSnapshots.Cell(_host);

    private void SetupModuleBay(GameGridInventory bay)
    {
        MachineHelper.SetupModuleBay(bay, _host, null, new[] { CellUpgradeInventory.ModuleType });
        // Delegates on one inventory combine with OR. Replacing the native filter lets this check reject modules
        // that the type filter alone would accept.
        bay.mayInventoryAddItemFunc = (item, _) => CanInstall(bay, item);
        bay.mayInventoryRemoveItemFunc = (item, _) => CellUpgradeInventory.CanRemove(_host, bay, item);
        var published = new HashSet<GameItem>();
        void Update(GameItem item, bool present)
        {
            if (CellUpgradeInventory.Module(item) == null) return;
            var changed = present ? published.Add(item) : published.Remove(item);
            if (!changed || SaveManager.IsDecoding) return;
            CellChangeEvents.Modules(_host);
            _contentChanged(_host);
        }
        bay.onSlotAddItemEndFunc += (item, _, _) =>
        {
            if (ReferenceEquals(item.parentInventory, bay) && bay.childItems.Contains(item)) Update(item, true);
        };
        bay.onSlotRemoveItemEndFunc += (item, _, _) =>
        {
            if (!ReferenceEquals(item.parentInventory, bay) && !bay.childItems.Contains(item)) Update(item, false);
        };
    }

    private bool CanInstall(GameGridInventory bay, GameItem item)
    {
        if (!GeneralHelper.IsItemOwned(item) || !item.IsTag(CellUpgradeInventory.ModuleType)) return false;
        var module = CellUpgradeInventory.Module(item);
        if (module == null) return false;
        if (ReferenceEquals(item.parentInventory, bay)) return true;
        var check = CellUpgradeCallbacks.CanInstall(CellUpgradeInventory.InstallationState(_host), module.Kind);
        if (!check.IsAllowed && !SaveManager.IsDecoding) CellUpgradeInventory.ReportRefusal(_host, check);
        return check.IsAllowed;
    }

    void ICellAssemblyPort.FixComponent()
    {
        Slot.childItem.EnableTag(ModuleHelper.MODULE_STUCK_TAG);
    }

    void ICellAssemblyPort.Present(bool assembled) => Present(assembled);

    // Drive bays ask this of the dragged item. Reading the component panel by role avoids collecting every page.
    internal static GameItem? Component(GameItem host) =>
        (host.contentWindow?.childElement as MachineryPanelRow)?.GetPanel(ComponentPanelRole)?.content is MachineryIntake
            { content: GameSlotInventory { identifier: SlotId } slot }
            ? slot.childItem : null;

    internal static StorageContentsState StorageState(GameItem host)
    {
        if (!CellHealth.Get(host).IsMountable || !CellPages.IsComplete(host)) return StorageContentsState.Unavailable;
        // A fluid cell keeps empty buckets on its pages; only liquid makes it non-empty.
        if (ReferenceEquals(CellFamily.Of(host.identifier), CellFamily.Fluids))
            return FluidBucketPort.HoldsNoLiquid(host) ? StorageContentsState.Empty : StorageContentsState.NonEmpty;
        return CellPages.IsEmpty(host) ? StorageContentsState.Empty : StorageContentsState.NonEmpty;
    }

    internal static int ExpansionStage(GameItem host) => CellUpgradeInventory.Stage(host);

    internal static bool HasModules(GameItem host) => CellUpgradeInventory.HasModules(host);

    internal static bool HasPartitionRules(GameItem host) =>
        CellPartitionTags.HasRules(host) || FluidCellTags.HasPartition(host);

    internal static bool IsMounted(GameItem host) =>
        NativeCellResolver.IsInDriveBay(host) || IoPortItem.IsCellInBay(host);

    internal static bool CanRemoveComponent(GameItem component, StorageCellDisassemblyRecipe recipe)
    {
        if (component.parentInventory?.identifier != SlotId)
        {
            // Without an assembled host there is no disassembly, so the component keeps its own rule.
            return !component.IsTag(ModuleHelper.MODULE_STUCK_TAG) && component.unitCount == 1;
        }

        var host = component.parentInventory.GetParentItem();
        if (host == null)
        {
            return false;
        }

        var snapshot = ContentSnapshots.Cell(host);
        return recipe.CanDisassemble(host.identifier, host.unitCount,
            component.identifier, component.unitCount, component.IsTag(ModuleHelper.MODULE_STUCK_TAG),
            snapshot.Mounted, storageEmpty: !snapshot.Restoring && snapshot.StorageState == StorageContentsState.Empty,
            hasModules: snapshot.HasModules, hasRules: snapshot.HasPartitionRules);
    }

    private bool CanRemoveFromSlot(GameItem component) =>
        ReferenceEquals(Slot.childItem, component) && _callbacks.CanRemove();

    private void Present(bool assembled)
    {
        var tier = assembled ? StorageTier.FromComponentId(Slot.childItem?.identifier) : null;
        if (assembled && tier == null) throw new InvalidOperationException("Unknown storage component tier.");
        _host.identifier = assembled ? _family.CellId(tier!) : _family.HousingId;
        PresentInitial(tier);
        if (!SaveManager.IsDecoding) _contentChanged(_host);
        SyncTitle();
        if (!assembled)
        {
            CellPages.SwapOf(_host).Request();
            RetryReset();
        }
    }

    private void PresentInitial(StorageTier? tier)
    {
        var assembled = tier != null;
        // A housing is a material customers buy. An assembled cell is not: its value includes the stored items, so
        // selling it to a customer would sell its contents. Item types and their tags are both saved.
        if (assembled) _host.RemoveGameItemType(ItemPrices.MaterialType);
        else _host.SetGameItemType(ItemPrices.MaterialType);
        _appearance.SetPreparedSprite(_host, BasicStorageCell.SpriteOf(_family, tier));
        SyncTitle();
    }

    private bool ShellReady() => CellHealth.Get(_host).IsMountable &&
        (_host.identifier != _family.HousingId || CellPages.IsAtAnchor(_host));

    private void RetryReset()
    {
        if (SaveManager.IsDecoding || _host.identifier != _family.HousingId || Slot.childItem != null ||
            !CellHealth.Get(_host).IsMountable)
            return;
        if (!CellPages.SwapOf(_host).Pending && ShellReady()) return;
        try
        {
            if (ReferenceEquals(_family, CellFamily.Fluids) && !CellPages.IsEmpty(_host) &&
                !FluidBucketPort.RemoveEmptyBuckets(_host))
                throw new InvalidOperationException("The housing still holds liquid.");
            CellPages.ResetToAnchor(_host);
        }
        catch (Exception error)
        {
            _log.Error("cell_reset_failed", $"empty cell reset failed ({error.GetType().Name}); reassembly is blocked.");
        }
    }

    internal static void RefreshTitle(GameItem item)
    {
        var window = item.contentWindow;
        if (window == null) return;
        window.SetTitle(item.GetDisplayName(preferCustomName: true));
        MachineryTitleFit.Fit(window);
    }

    private void SyncTitle() => RefreshTitle(_host);

    private void OnAssemblyChanged()
    {
        if (SaveManager.IsDecoding) return;
        var valid = BasicCellHandler.Instance.IsAssemblyConsistent(_host);
        if (!valid && !_reportedInvalid)
        {
            _log.Error("cell_assembly_inconsistent", "inconsistent cell assembly retained. Mounting and disassembly are unavailable.");
        }

        _reportedInvalid = !valid;
        CellPages.QueueInventoryChange(_host);
    }
}
