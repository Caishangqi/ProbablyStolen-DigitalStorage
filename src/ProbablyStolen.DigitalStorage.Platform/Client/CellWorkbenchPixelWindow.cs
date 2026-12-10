using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class CellWorkbenchPixelWindow : NativeItemPixelWindow
{
    private readonly WorkbenchModuleMount _mount;
    private readonly GameSlotInventory _slot;
    private readonly MachineryPanelRow _row;
    private readonly TreeNodeRender _bandSurface;

    internal CellWorkbenchPixelWindow(NativeItemWindows windows, GameItem owner, GameSlotInventory slot,
        WorkbenchModuleMount mount, params MachineryPanel[] panels) : base(windows)
    {
        (_slot, _mount) = (slot, mount);
        _row = new MachineryPanelRow(panels);
        Attach(_row);
        // The row's blank areas otherwise hit the movable window background. This native node leaves the
        // outer frame and title as drag surfaces and stays behind all inventory cells and controls.
        _bandSurface = TreeNodeRender.Instantiate().SetParent(_row.handler);
        _bandSurface.rectTransform.SetAsFirstSibling();
        _bandSurface.image.color = Color.clear;
        _bandSurface.InitEventHandler();
        _bandSurface.eventHandler.mouseDownFunc.Add(_ => { ToFront(); return true; });
        _bandSurface.image.enabled = false;
        var lifetime = handler.gameObject.AddComponent<TerminalInventoryRefreshHandler>();
        lifetime.Initialize(() => { if (!CanUse(owner)) Hide(); }, hidden: () =>
        {
            WorkbenchModuleBand.Cancel(this);
            mount.Clear();
            RefreshBandSurface();
        });
        ModUiDisabled += () => { if (lifetime != null) lifetime.Detach(); };
    }

    internal GameGridInventory? VisibleModuleBay => ModUiEnabled && IsCurrentSession && _slot.childItem is { } cell &&
        ReferenceEquals(cell.parentInventory, _slot) && ReferenceEquals(CellUpgradeInventory.Bay(cell), _mount.VisibleBay) ? _mount.VisibleBay : null;

    internal bool IsBandWhitespace(TreeNodeRender hit) => hit == _bandSurface;

    internal void RefreshLayout()
    {
        _mount.RefreshLayout();
        RefreshBandSurface();
        FixBounds();
    }

    internal void RefreshBandSurface()
    {
        _bandSurface.image.enabled = GamePatchStatus.IsActive(GameFeature.WorkbenchModuleBand) && VisibleModuleBay != null;
        _bandSurface.image.raycastTarget = _bandSurface.image.enabled;
        MachineryStyle.Place(_bandSurface, 0, 0, _row.widthPixels, _row.heightPixels);
    }
}
