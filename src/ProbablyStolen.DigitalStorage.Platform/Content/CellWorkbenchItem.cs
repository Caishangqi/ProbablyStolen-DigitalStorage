using System;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>
/// The cell workbench: a 3x3 item with one cell slot and a button that opens the partition editor. It needs no
/// network or power. A cell in its slot is outside every network, and its modules are shown and changed only here.
/// </summary>
internal sealed class CellWorkbenchItem
{
    internal const string ItemId = "digital_storage.cell_workbench";
    internal const string SpriteKey = "workbench";
    internal const int Width = 3;
    internal const int Height = 3;
    internal const string NameKey = "workbench_name";
    internal const string DescriptionKey = "workbench_desc";
    private readonly ModText _text;
    private readonly ItemAppearance _appearance;
    private readonly Action<GameItem> _openPartition;
    private readonly Action<GameItem> _cellLeft;
    private readonly Action<string> _log;
    private readonly WorkbenchUsage _usage;
    private readonly IDisposable[] _cellChanges;
    private readonly NativeItemWindows _windows;
    private bool _summaryFailureLogged;

    internal CellWorkbenchItem(ModText text, ItemAppearance appearance,
        Action<GameItem> openPartition, Action<GameItem> cellLeft, Action<string> log, NativeItemWindows windows,
        StorageEventBus events, CellLoreCache lore)
    {
        _windows = windows;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _appearance = appearance ?? throw new ArgumentNullException(nameof(appearance));
        _openPartition = openPartition ?? throw new ArgumentNullException(nameof(openPartition));
        _cellLeft = cellLeft ?? throw new ArgumentNullException(nameof(cellLeft));
        _usage = new WorkbenchUsage(lore.ReadStatus);
        _cellChanges = new[]
        {
            events.Subscribe<CellContentsChanged>(change => _usage.InvalidateContents(change.Cell)),
            events.Subscribe<CellModulesChanged>(change => _usage.RefreshSummary(change.Cell)),
            events.Subscribe<CellPartitionCommitted>(change => _usage.RefreshSummary(change.Cell))
        };
    }

    internal void Detach()
    {
        foreach (var change in _cellChanges) change.Dispose();
        _usage.Detach();
    }

    internal CellStatusSnapshot? FindUsage(GameItem cell) => _usage.Find(cell);

    private string Summary(GameItem? cell, string? notice) =>
        WorkbenchCellSummary.Render(cell, notice, _text, FindUsage, error => ReportSummaryFailure("summarize its cell", error));

    private void ReportSummaryFailure(string operation, Exception error)
    {
        if (_summaryFailureLogged) return;
        _summaryFailureLogged = true;
        _log($"workbench cannot {operation} ({error.GetType().Name}).");
    }

    internal static string? Refusal(GameItem candidate)
    {
        if (CellFamily.OfCell(candidate.identifier) == null) return "workbench_reject_not_cell";
        var health = CellHealth.Get(candidate);
        if (health.Status == CellHealthStatus.Locked) return "workbench_reject_schema";
        if (!CanConfigure(candidate, health)) return "workbench_reject_unavailable";
        return GeneralHelper.IsItemOwned(candidate) ? null : "workbench_reject_not_owned";
    }

    private static bool CanConfigure(GameItem cell, CellHealthState health) =>
        CellFamily.OfCell(cell.identifier) is { } family && health.IsMountable &&
        (family != CellFamily.Fluids || health.Status != CellHealthStatus.Protected) && CellPages.IsComplete(cell);

    internal GameItem Create()
    {
        _appearance.EnsureReady(SpriteKey);
        var item = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            _appearance.Apply(item, SpriteKey, Width, Height);
            var slot = new GameSlotInventory(1, 2) { identifier = CellUpgradeInventory.WorkbenchSlotId };
            var info = NativeControlFactory.Text(string.Empty, alignment: TMPro.HorizontalAlignmentOptions.Left);
            string? notice = null;
            void Render() => info.SetText(Summary(slot.childItem, notice));
            void RefreshSummary()
            {
                notice = null;
                Render();
            }
            void ShowNotice(string message)
            {
                notice = message;
                Render();
            }
            slot.mayInventoryAddItemFunc = (cell, _) =>
            {
                if (SaveManager.IsDecoding) return true;
                var refusal = Refusal(cell);
                // The native slot gives no reason for a refused drop, so the info box says why until the next refresh.
                if (refusal != null) ShowNotice(_text.Get(refusal));
                return refusal == null;
            };
            slot.maxSlotAmountItemFunc = (_, _, _) => 1;
            // A text button fills the panel width by default; keep it at its label width, centered.
            var configure = NativeControlFactory.Button(_text.Get("workbench_configure"), () =>
            {
                if (item.contentWindow is CellWorkbenchPixelWindow window && window.CanUse(item) &&
                    slot.childItem is { } cell && CanConfigure(cell, CellHealth.Get(cell))) _openPartition(cell);
            }).SetFillWidth(false);
            var bayView = new WorkbenchModuleMount();
            CellUpgradeInventory.ListenForRefusals(slot, (target, check) =>
            {
                if (ReferenceEquals(target, slot.childItem)) ShowNotice(ModuleChangeTooltipPresenter.RefusalText(check, _text));
            });

            void Sync()
            {
                var cell = slot.childItem;
                RefreshSummary();
                // Without the close patches an open editor would outlive its cell's removal from the slot.
                var canConfigure = cell != null && CanConfigure(cell, CellHealth.Get(cell));
                if (!canConfigure || !GamePatchStatus.IsActive(GameFeature.PartitionEditorClose)) configure.Disable();
                else configure.Enable();
                if (bayView.handler.gameObject.activeInHierarchy && canConfigure && cell != null &&
                    CellUpgradeInventory.Bay(cell) is { } bay && CellUpgradeInventory.BayHolder(cell) is { } home)
                    bayView.Show(bay, home);
                else
                    bayView.Clear();
                if (item.contentWindow is CellWorkbenchPixelWindow workbench) workbench.RefreshBandSurface();
            }

            var window = new CellWorkbenchPixelWindow(_windows, item, slot, bayView,
                MachineHelper.Panel(_text.Get("workbench_cell_panel"), slot, "workbench_cell"),
                MachineHelper.Panel(_text.Get("modules_panel"), NativeControlFactory.Recess(bayView, vents: true), "workbench_modules"),
                MachineHelper.Panel(_text.Get("workbench_actions_panel"),
                    NativeControlFactory.Column(NativeControlFactory.Recess(info), configure),
                    "workbench_actions"));
            item.SetContentWindow(window);
            var usage = _usage.Register(slot, item, window,
                () => window.handler != null && window.handler.gameObject.activeInHierarchy, RefreshSummary);
            window.handler.gameObject.AddComponent<WorkbenchUsageRefresh>().Bind(usage, Render);
            void InvalidateAndSync()
            {
                if (!window.ModUiEnabled) return;
                usage.Invalidate();
                Sync();
                WorkbenchModuleBand.CancelInvalid();
            }

            slot.onSlotAddItemEndFunc += (_, _, _) => InvalidateAndSync();
            slot.onSlotRemoveItemEndFunc += (cell, _, _) =>
            {
                if (!window.ModUiEnabled) return;
                _cellLeft(cell);
                InvalidateAndSync();
            };
            window.openCallback += InvalidateAndSync;
            window.ModUiDisabled += () =>
            {
                window.openCallback -= InvalidateAndSync;
                configure.Disable();
                bayView.Clear();
                window.RefreshBandSurface();
            };
            window.openCallback += () => window.SetTitle(item.GetDisplayName(preferCustomName: true));
            // Classified like vanilla machines: no nesting in containers.
            item.SetGameItemType("MACHINE");
            item.mayStackItemFunc = (_, _) => false;
            item.maxSlotAmountItemFunc = (_, _, _) => 1;
            Sync();
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }
}
