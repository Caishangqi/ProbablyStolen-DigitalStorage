using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Highlight;

/// <summary>
/// Highlight images this mod tinted. The native highlight colors swap sprites only and never write the image color, so
/// a tint left on a reused node would color later native red, green or blue hints. Only images listed here are reset.
/// </summary>
public static class NativeHighlightTint
{
    // The native grid cell sprite has a one-pixel outline in this color around its fill.
    private static readonly Color32 CellOutline = new(57, 46, 60, 255);
    private static readonly ConditionalWeakTable<Image, object> Tinted = new();
    private static readonly Dictionary<Sprite, Sprite?> Opaque = new();

    /// <summary>Gets whether tinting is available; without the reset patch highlights stay white.</summary>
    internal static bool Available => GamePatchStatus.IsActive(GameFeature.HighlightTint);

    internal static void Apply(Image image, Color tint)
    {
        Tinted.Remove(image);
        Tinted.Add(image, Tinted);
        image.color = tint;
    }

    internal static void Release(Image image)
    {
        if (!Tinted.TryGetValue(image, out _)) return;
        Tinted.Remove(image);
        image.color = Color.white;
    }

    /// <summary>
    /// Gets an opaque white copy of a native white highlight sprite, or null for sprites that have no copy. The native
    /// white sprite is a translucent tan (alpha 91 of 255), so a tint multiplied into it comes out grey and faint,
    /// while the native red and green sprites are opaque. Only the fill is redrawn; the size, pivot, scale and slicing
    /// stay the native sprite's, so the copy covers exactly the same cells.
    /// </summary>
    internal static Sprite? OpaqueFor(Sprite native)
    {
        if (native == null) return null;
        // A copy Unity destroyed, as on a scene change with other cleanup, compares equal to null and is made again.
        if (Opaque.TryGetValue(native, out var cached) && (cached is null || cached != null)) return cached;
        // "grid_white" is a cell with an outline and "white" is a plain fill; border sprites are outlines only.
        var outlined = native.name == "grid_white";
        Sprite? copy = null;
        if (outlined || native.name == "white")
        {
            var rect = native.rect;
            int width = Mathf.RoundToInt(rect.width), height = Mathf.RoundToInt(rect.height);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
                name = "digital_storage_highlight_" + native.name
            };
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                pixels[y * width + x] = outlined && (x == 0 || y == 0 || x == width - 1 || y == height - 1)
                    ? CellOutline
                    : new Color32(255, 255, 255, 255);
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            copy = Sprite.Create(texture, new Rect(0, 0, width, height),
                new Vector2(native.pivot.x / rect.width, native.pivot.y / rect.height), native.pixelsPerUnit, 0,
                SpriteMeshType.FullRect, native.border);
            copy.hideFlags = HideFlags.HideAndDontSave;
            copy.name = texture.name;
        }

        Opaque[native] = copy;
        return copy;
    }

    /// <summary>Called after a native highlight color write; resets the image only when this mod tinted it.</summary>
    public static void OnNativeColor(object? image)
    {
        if (image is Image target) Release(target);
    }
}

/// <summary>Displays targets in the inventory's native highlight nodes, optionally tinted with a slot color.</summary>
internal sealed class NativeHighlightView : IDisposable
{
    private const float RetryInterval = 0.25f;
    private readonly List<HighlightLease> _highlights = new();
    private SlotMarker? _marker;
    private int _expectedNodes;
    private float _nextRetry;
    private GameInventory? _inventory;
    private GameItem? _item;
    private GridShape? _shape;
    private GridDropAnchor? _anchor;
    private (int Width, int Height, int FirstRow)? _scrollRegion;
    private RenderHandler.BackgroundColor? _color;
    private Color? _tint;

    internal void Show(GameItemElement item, RenderHandler.BackgroundColor color) =>
        Show(item.parentInventory, item, null, color, null);

    internal void Show(InventoryDropTarget target, bool useAnchor, RenderHandler.BackgroundColor color) =>
        Show(target.HoveredItem?.parentInventory ?? (target.HoveredItem == null ? target.Inventory : null),
            target.HoveredItem, useAnchor ? target.Anchor : null, color, null);

    /// <summary>Highlights a whole grid in a native color, as the game does for a drop target.</summary>
    internal void ShowWhole(GameInventory grid, RenderHandler.BackgroundColor color) => Show(grid, null, null, color, null);

    /// <summary>Highlights a whole grid in a slot color; white when tinting is unavailable.</summary>
    internal void ShowTinted(GameInventory grid, Color tint) =>
        Show(grid, null, null, RenderHandler.BackgroundColor.White, NativeHighlightTint.Available ? tint : null);

    /// <summary>Highlights an item's footprint in its parent grid in a slot color; white when tinting is unavailable.</summary>
    internal void ShowTinted(GameItemElement item, Color tint) =>
        Show(item.parentInventory, item, null, RenderHandler.BackgroundColor.White, NativeHighlightTint.Available ? tint : null);

    private void Show(GameInventory? inventory, GameItemElement? item, GridDropAnchor? anchor,
        RenderHandler.BackgroundColor color, Color? tint)
    {
        if (inventory == null || !InventoryDropTarget.IsSupportedInventoryType(inventory) || RenderHandler.current == null ||
            (item != null && item.IsDestroyed()))
        {
            Hide();
            return;
        }

        var shape = item?.modifiedShape ?? (inventory as GameGridInventory)?.inventoryShape;
        var scrollRegion = item == null && inventory is GameGridScrollableInventory scrollable
            ? VisibleScrollRegion(scrollable)
            : null;
        if (ReferenceEquals(_inventory, inventory) && ReferenceEquals(_item, item) &&
            ReferenceEquals(_shape, shape) && Nullable.Equals(_anchor, anchor) &&
            _scrollRegion == scrollRegion && _color == color && _tint == tint) return;

        Hide();
        SlotMarker? marker;
        if (item != null)
        {
            marker = item.GetIncompleteSlotInInventory();
        }
        else if (inventory is GameGridInventory grid)
        {
            // Use the same footprint as HighlightWholeInventory, with doReplace disabled to preserve native highlights.
            var gridFootprint = anchor is { } cell
                ? new GridShapeBuilder(1, 1).SetDataFill(1).SetPosition(cell.X, cell.Y).Build()
                : new GridShapeBuilder(grid.inventoryShape.width, grid.inventoryShape.height).SetDataFill(1).Build();
            marker = new SlotMarker { inventory = grid, itemGridShape = gridFootprint };
        }
        else if (scrollRegion is { Width: > 0, Height: > 0 } region)
        {
            var scrollFootprint = new GridShapeBuilder(region.Width, region.Height).SetDataFill(1)
                .SetPosition(0, region.FirstRow).Build();
            marker = new SlotMarker { inventory = inventory, itemGridShape = scrollFootprint };
        }
        else if (inventory is GameSlotInventory)
        {
            marker = new SlotMarker { inventory = inventory };
        }
        else return;

        _marker = marker;
        _inventory = inventory;
        _item = item;
        _shape = shape;
        _anchor = anchor;
        _scrollRegion = scrollRegion;
        _color = color;
        _tint = tint;
        if (marker == null) return;
        _expectedNodes = marker.itemGridShape is { } footprint
            ? inventory is GameGridInventory targetGrid
                ? CountVisibleCells(targetGrid.inventoryShape, footprint)
                : inventory is GameGridScrollableInventory ? CountShapeCells(footprint) : 1
            : inventory is GameSlotInventory ? 1 : 0;
        if (_expectedNodes > 0) AcquireHighlights();
    }

    internal void RetryIncompleteHighlight()
    {
        if (_expectedNodes == 0 || Time.unscaledTime < _nextRetry || RenderHandler.current == null) return;
        _nextRetry = Time.unscaledTime + RetryInterval;
        for (var index = _highlights.Count - 1; index >= 0; index--)
        {
            var lease = _highlights[index];
            if (lease.IsVisible) continue;
            lease.Dispose();
            _highlights.RemoveAt(index);
        }
        if (_highlights.Count < _expectedNodes) AcquireHighlights();
    }

    private void AcquireHighlights()
    {
        foreach (var node in _inventory!.HighlightSlot(_marker!, _color!.Value, doReplace: false))
            if (node != null && node.image != null && node.image.sprite != null)
                _highlights.Add(new HighlightLease(node.image, _tint));
    }

    private static (int Width, int Height, int FirstRow)? VisibleScrollRegion(GameGridScrollableInventory inventory)
    {
        if (UISettings.current == null || UISettings.current.gridSize <= 0 || inventory.inner == null) return null;
        // The game translates the inner render by one grid cell for each row scrolled past.
        var firstRow = Mathf.Max(0, Mathf.RoundToInt(inventory.inner.rectTransform.anchoredPosition.y / UISettings.current.gridSize));
        return (inventory.width, Math.Min(inventory.GetVisibleHeight(), inventory.height - firstRow), firstRow);
    }

    private static int CountShapeCells(GridShape footprint)
    {
        var count = 0;
        for (var y = 0; y < footprint.height; y++)
        for (var x = 0; x < footprint.width; x++)
            if (footprint.GetLocal(x, y) != 0) count++;
        return count;
    }

    private static int CountVisibleCells(GridShape inventoryShape, GridShape footprint)
    {
        var count = 0;
        for (var y = 0; y < footprint.height; y++)
        for (var x = 0; x < footprint.width; x++)
        {
            if (footprint.GetLocal(x, y) == 0) continue;
            var (column, row) = footprint.ForwardTransform(x, y);
            if (!inventoryShape.Intersects(column, row)) count++;
        }
        return count;
    }

    internal void Hide()
    {
        foreach (var highlight in _highlights) highlight.Dispose();
        _highlights.Clear();
        _marker = null;
        _expectedNodes = 0;
        _nextRetry = 0;
        _inventory = null;
        _item = null;
        _shape = null;
        _anchor = null;
        _scrollRegion = null;
        _color = null;
        _tint = null;
    }

    public void Dispose() => Hide();

    private sealed class HighlightLease : IDisposable
    {
        private readonly Image _image;
        private readonly Sprite _sprite;
        private bool _released;

        internal HighlightLease(Image image, Color? tint)
        {
            _image = image;
            _sprite = image.sprite;
            // Render the native sprite through the override while leaving the base slot empty. A native color
            // write always fills the base slot, even when it writes the same color, and takes the node back.
            image.overrideSprite = tint == null ? _sprite : NativeHighlightTint.OpaqueFor(_sprite) ?? _sprite;
            image.sprite = null;
            if (tint is { } color) NativeHighlightTint.Apply(image, color);
            image.RegisterDirtyVerticesCallback(OnImageChanged);
        }

        internal bool IsVisible => !_released && _image != null && _image.enabled && _image.sprite == null;

        private void OnImageChanged()
        {
            if (_image.sprite != null) Dispose();
        }

        public void Dispose()
        {
            if (_released || _image == null) return;
            _released = true;
            _image.UnregisterDirtyVerticesCallback(OnImageChanged);
            NativeHighlightTint.Release(_image);
            if (_image.sprite == null)
            {
                _image.enabled = false;
                _image.sprite = _sprite;
            }
            _image.overrideSprite = null;
        }
    }
}
