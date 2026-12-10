using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Offers the render-mounted bay only to the native band started in that workbench.</summary>
public static class WorkbenchModuleBand
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly WorkbenchBandScope<CellWorkbenchPixelWindow, GameGridInventory> Scope = new();
    private static readonly List<RaycastResult> Hits = new();

    /// <summary>The public build selects from the window under the press.</summary>
    public static bool HasWindowBand => typeof(ItemMultiSelectHandler).GetField("bandWindow", Instance)?.FieldType == typeof(PixelWindow);

    /// <summary>The beta build finds the first grid touched by the band.</summary>
    public static bool HasGridBand => typeof(ItemMultiSelectHandler)
        .GetMethod("FindFirstGridTouched", Instance, null, new[] { typeof(Rect), typeof(Vector2) }, null)?.ReturnType == typeof(GameInventory) &&
        typeof(ItemMultiSelectHandler).GetField("bandInventory", Instance)?.FieldType == typeof(GameInventory) &&
        typeof(ItemMultiSelectHandler).GetField("bandLocksOnTouch", Instance)?.FieldType == typeof(bool);

    /// <summary>Records the visible render mount at the native press.</summary>
    public static void TrackPress(Vector2 point, bool dragSurface)
    {
        if (!Application.isFocused || ItemMouseDragHandler.current?.IsDraggingItem == true ||
            ItemMultiSelectHandler.current?.IsGroupDragging == true || TopHit(point) is not { } hit ||
            hit.GetComponent<TreeNodeRender>() is not { } node || node.FindParentElement<PixelWindow>() is not CellWorkbenchPixelWindow workbench ||
            workbench.VisibleModuleBay is not { } bay) return;
        var overBay = ReferenceEquals(node.FindParentElement<GameInventory>(), bay);
        if (Scope.TryBegin(workbench, bay, dragSurface, node.FindParentElement() is GameItemElement,
            overBay || workbench.IsBandWhitespace(node))) workbench.ToFront();
    }

    /// <summary>Augments the public branch's window candidate list before the native item checks.</summary>
    public static List<GameItem> WindowItems(List<GameItem> items, PixelWindow? window)
    {
        if (window is CellWorkbenchPixelWindow workbench && CurrentBay(workbench) is { } bay)
            foreach (var item in bay.childItems)
                if (!items.Contains(item)) items.Add(item);
        return items;
    }

    /// <summary>Augments only the tracked workbench's first-touch candidates before native intersection and ordering.</summary>
    public static List<GameInventory> WindowGrids(List<GameInventory> grids, PixelWindow window)
    {
        if (window is CellWorkbenchPixelWindow workbench && CurrentBay(workbench) is { } bay && !grids.Contains(bay)) grids.Add(bay);
        return grids;
    }

    private static GameGridInventory? CurrentBay(CellWorkbenchPixelWindow window)
    {
        if (!ReferenceEquals(window, Scope.Window)) return null;
        var hit = TopHit(Input.mousePosition);
        var eligible = Application.isFocused && WindowBackBridge.IsFocused(window) &&
            ItemMouseDragHandler.current?.IsDraggingItem != true && ItemMultiSelectHandler.current?.IsGroupDragging != true &&
            (hit == null || hit.transform.IsChildOf(window.rectTransform));
        return eligible ? Scope.Candidate(window, window.VisibleModuleBay, eligible) : null;
    }

    private static GameObject? TopHit(Vector2 point)
    {
        if (EventSystem.current is not { } events) return null;
        Hits.Clear();
        events.RaycastAll(new PointerEventData(events) { position = point }, Hits);
        var hit = Hits.Count > 0 ? Hits[0].gameObject : null;
        Hits.Clear();
        return hit;
    }

    /// <summary>Asks the native handler to cancel a tracked band when its render mount is no longer eligible.</summary>
    public static void CancelInvalid()
    {
        if (Scope.Window is { } window && CurrentBay(window) == null) Cancel(window);
    }

    /// <summary>Forgets the previous press without changing native selection state.</summary>
    public static void Clear() => Scope.Clear();

    internal static void Cancel(CellWorkbenchPixelWindow window)
    {
        if (!ReferenceEquals(window, Scope.Window)) return;
        Clear();
        ItemMultiSelectHandler.current?.Cancel();
    }
}
