using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>The background of one slot.</summary>
internal enum SlotTone
{
    /// <summary>An ordinary slot.</summary>
    Normal = 0,

    /// <summary>The selected rule.</summary>
    Selected = 1,

    /// <summary>Where the dragged item or rule would land.</summary>
    Target = 2,

    /// <summary>The slot a rule is being dragged from.</summary>
    Source = 3,

    /// <summary>The slot under a dragged item that cannot land there.</summary>
    Refused = 4
}

/// <summary>
/// A grid of item slots on a <see cref="UiComposition"/>: a border panel per slot holding a button, the mirrored
/// native item layers, a fallback sprite and an optional quantity badge, with the badge's unit in the top right corner.
/// The terminal shows badges; partition rules do not. Every part inside a slot is sized by the grid's <see cref="UiMetricsSnapshot"/>.
/// </summary>
internal sealed class UiItemGrid
{
    private readonly ItemPictureCapture _pictures;
    private readonly bool _showBadge;
    private readonly UiMetricsSnapshot _slots;
    private UiButton?[] _buttons = Array.Empty<UiButton?>();
    private UiText?[] _badges = Array.Empty<UiText?>();
    private UiText?[] _units = Array.Empty<UiText?>();
    private Image?[] _icons = Array.Empty<Image?>();
    private RectTransform?[] _views = Array.Empty<RectTransform?>();
    private List<Image>[] _layers = Array.Empty<List<Image>>();

    internal UiItemGrid(ItemPictureCapture pictures, bool showBadge, UiMetricsSnapshot slots)
    {
        _pictures = pictures ?? throw new ArgumentNullException(nameof(pictures));
        _showBadge = showBadge;
        _slots = slots ?? throw new ArgumentNullException(nameof(slots));
    }

    /// <summary>Gets the number of built slots.</summary>
    internal int Count => _buttons.Length;

    /// <summary>Gets the layout parent of the slot panels, for overlays drawn behind them.</summary>
    internal RectTransform? Root { get; private set; }

    /// <summary>
    /// Adds <paramref name="count"/> slots to the builder's current container; the caller opens and closes the grid.
    /// </summary>
    internal void Build(UiComposition builder, int count, Action<int> click, Action<int>? secondaryClick = null, bool clickTint = true)
    {
        foreach (var _ in BuildSlots(builder, count, click, secondaryClick, clickTint)) { }
    }

    internal IEnumerable<int> BuildSlots(UiComposition builder, int count, Action<int> click,
        Action<int>? secondaryClick = null, bool clickTint = true)
    {
        if (builder == null) throw new ArgumentNullException(nameof(builder));
        if (click == null) throw new ArgumentNullException(nameof(click));
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "A slot count is not negative.");
        _buttons = new UiButton?[count];
        _badges = new UiText?[count];
        _units = new UiText?[count];
        _icons = new Image?[count];
        _views = new RectTransform?[count];
        _layers = new List<Image>[count];
        for (var index = 0; index < count; index++)
        {
            var slotIndex = index;
            var panel = builder.BeginPanel(_slots.SlotPixels, _slots.SlotPixels, padding: UiMetricsSnapshot.BorderPadding, spacing: 0f);
            if (index == 0) Root = panel.Rect.parent as RectTransform;
            ConfigureBorder(panel);
            var button = builder.AddPointerButton(string.Empty, () => click(slotIndex));
            // The panel's layout sizes the button to its preferred size and centers it; without one, the button keeps
            // the native prefab size and an empty slot shows a wide border once the slot is larger than that.
            button.SetPreferredSize(_slots.ButtonPixels, _slots.ButtonPixels);
            if (secondaryClick != null)
                button.Root.AddComponent<TerminalSlotClick>().Initialize(() => secondaryClick(slotIndex));
            _buttons[index] = button;
            _icons[index] = ConfigureButton(button, _slots.IconInset, clickTint);
            _views[index] = CreateItemView(button, _slots.IconInset);
            _layers[index] = new List<Image>();
            if (_showBadge)
            {
                var label = builder.AddLabel(string.Empty);
                ConfigureBadge(label, _slots, TextAlignmentOptions.BottomRight);
                _badges[index] = label;
                // Added after the quantity so overlays, which go just below the quantity, stay below both labels.
                var unit = builder.AddLabel(string.Empty);
                ConfigureBadge(unit, _slots, TextAlignmentOptions.TopRight);
                unit.SetVisible(false);
                _units[index] = unit;
            }

            builder.End();
            yield return index + 1;
        }
    }

    /// <summary>Gets a slot's button, or null outside the grid.</summary>
    internal UiButton? Button(int index) => index >= 0 && index < _buttons.Length ? _buttons[index] : null;

    internal bool TryGetScreenBounds(int index, Camera? camera, out PointerRectangle bounds)
    {
        bounds = default;
        var button = Button(index);
        if (button == null) return false;
        var corners = new Vector3[4];
        button.Rect.GetWorldCorners(corners);
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        foreach (var corner in corners)
        {
            var point = RectTransformUtility.WorldToScreenPoint(camera, corner);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        bounds = new PointerRectangle(min.x, min.y, max.x, max.y);
        return bounds.HasArea;
    }

    internal void SetSelected(int index, bool selected) => SetTone(index, selected ? SlotTone.Selected : SlotTone.Normal);

    /// <summary>Shows an unoccupied slot: no picture and no badge; clickable only when it can be a target.</summary>
    internal void SetEmpty(int index, bool interactable = false)
    {
        var button = Button(index);
        button?.SetVisible(true);
        TerminalTooltipPresenter.SetText(button, string.Empty);
        if (button?.Button != null) button.Button.interactable = interactable;
        ShowPicture(index, null, occupied: false);
        Badge(index)?.SetVisible(false);
        Unit(index)?.SetVisible(false);
    }

    /// <summary>
    /// Gets the panel that holds a slot's overlays and the child position just below its quantity badge, or null
    /// outside the grid.
    /// </summary>
    internal RectTransform? OverlayParent(int index, out int siblingIndex)
    {
        siblingIndex = 0;
        var button = Button(index);
        if (button?.Root == null || button.Root.transform.parent is not RectTransform panel) return null;
        var badge = Badge(index);
        siblingIndex = badge?.Root != null ? badge.Root.transform.GetSiblingIndex() : panel.childCount;
        return panel;
    }

    /// <summary>Shows an occupied slot. A null badge text hides the badge; an empty unit hides the unit.</summary>
    internal void SetEntry(int index, ItemPicture? picture, bool showPicture, bool interactable, string? badgeText,
        string? unitText = null)
    {
        var button = Button(index);
        button?.SetVisible(true);
        TerminalTooltipPresenter.SetText(button, string.Empty);
        if (button?.Button != null) button.Button.interactable = interactable;
        ShowPicture(index, picture, showPicture);
        var badge = Badge(index);
        if (badgeText == null) badge?.SetVisible(false);
        else if (badge != null)
        {
            badge.SetVisible(true);
            badge.SetText(badgeText);
        }

        var unit = Unit(index);
        if (unit == null) return;
        var showUnit = badgeText != null && !string.IsNullOrEmpty(unitText);
        unit.SetVisible(showUnit);
        if (showUnit) unit.SetText(unitText!);
    }

    /// <summary>Renders a cached picture, or clears the slot when it is unoccupied.</summary>
    internal void ShowPicture(int index, ItemPicture? picture, bool occupied)
    {
        if (index < 0 || index >= _buttons.Length) return;
        _pictures.Show(_views[index], _layers[index], _icons[index], picture, occupied);
    }

    /// <summary>Mirrors a live sample into a slot, hiding the fallback icon when it succeeds.</summary>
    internal bool MirrorLive(int index, GameItemElement sample)
    {
        if (index < 0 || index >= _views.Length || _views[index] == null) return false;
        var mirrored = NativeItemView.Sync(_views[index]!, _layers[index], sample);
        if (mirrored && _icons[index] != null) _icons[index]!.enabled = false;
        return mirrored;
    }

    /// <summary>Sets a slot's background.</summary>
    internal void SetTone(int index, SlotTone tone)
    {
        var button = Button(index);
        if (button?.Image == null) return;
        button.Image.color = tone switch
        {
            SlotTone.Selected => new Color32(92, 78, 120, 255),
            SlotTone.Target => new Color32(62, 118, 74, 255),
            SlotTone.Source => new Color32(22, 20, 28, 255),
            SlotTone.Refused => new Color32(118, 46, 50, 255),
            _ => new Color32(35, 32, 45, 255)
        };
    }

    /// <summary>
    /// Adds the native range highlight behind the slots, sized to the grid, and returns it hidden.
    /// A gutter of two units keeps the native border visible behind opaque slot panels.
    /// </summary>
    internal Image? CreateDropHighlight(float gridWidth, float gridHeight)
    {
        if (Root == null) return null;
        var root = UiComponentFactory.CreateRect("terminal_drop_range").gameObject;
        root.transform.SetParent(Root, false);
        root.transform.SetAsFirstSibling();
        var rect = (RectTransform)root.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(-2f, 2f);
        rect.sizeDelta = new Vector2(gridWidth + 4f, gridHeight + 4f);
        root.AddComponent<LayoutElement>().ignoreLayout = true;
        var highlight = UiComponentFactory.AttachImage((RectTransform)root.transform);
        highlight.type = Image.Type.Sliced;
        highlight.raycastTarget = false;
        highlight.enabled = false;
        return highlight;
    }

    /// <summary>
    /// Places <paramref name="cover"/>, a child of <see cref="Root"/> outside its layout, over the slot panels from
    /// <paramref name="first"/> to <paramref name="last"/>, widened by <paramref name="gutter"/> on every side.
    /// Returns false when those slots do not exist.
    /// </summary>
    internal bool CoverSlots(RectTransform cover, int first, int last, float gutter)
    {
        if (Root == null || PanelOf(first) is not { } start || PanelOf(last) is not { } end) return false;
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        var corners = new Vector3[4];
        foreach (var panel in new[] { start, end })
        {
            panel.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                var local = (Vector2)Root.InverseTransformPoint(corner);
                min = Vector2.Min(min, local);
                max = Vector2.Max(max, local);
            }
        }

        cover.anchorMin = cover.anchorMax = cover.pivot = new Vector2(0.5f, 0.5f);
        cover.localPosition = (min + max) / 2f;
        cover.sizeDelta = max - min + new Vector2(gutter * 2f, gutter * 2f);
        return true;
    }

    /// <summary>Adds a hidden border image outside the slot layout, for marking a single target slot.</summary>
    internal Image? CreateSlotStroke()
    {
        if (Root == null) return null;
        var stroke = UiComponentFactory.CreateImage("terminal_slot_stroke").Image;
        stroke.transform.SetParent(Root, false);
        stroke.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        stroke.type = Image.Type.Sliced;
        stroke.raycastTarget = false;
        stroke.enabled = false;
        return stroke;
    }

    /// <summary>Draws <paramref name="stroke"/> around slot <paramref name="index"/>, or hides it for -1.</summary>
    internal void ShowSlotStroke(Image? stroke, int index)
    {
        if (stroke == null) return;
        if (index < 0 || RenderHandler.current == null || !CoverSlots(stroke.rectTransform, index, index, 2f))
        {
            stroke.enabled = false;
            return;
        }

        RenderHandler.current.SetHighlightColor(stroke, RenderHandler.BackgroundColor.Green, RenderHandler.BackgroundType.Border);
        stroke.transform.SetAsLastSibling();
        stroke.enabled = true;
    }

    private RectTransform? PanelOf(int index) => Button(index)?.Root.transform.parent as RectTransform;

    /// <summary>Shows a range highlight in the native colours: green on hover, red when refused, blue otherwise.</summary>
    internal static void SetDropHighlight(Image? highlight, TerminalDropHighlight state)
    {
        if (highlight == null) return;
        if (state == TerminalDropHighlight.Hidden || RenderHandler.current == null)
        {
            highlight.enabled = false;
            return;
        }

        var color = state == TerminalDropHighlight.Hover ? RenderHandler.BackgroundColor.Green :
            state == TerminalDropHighlight.Rejected ? RenderHandler.BackgroundColor.Red : RenderHandler.BackgroundColor.Blue;
        RenderHandler.current.SetHighlightColor(highlight, color, RenderHandler.BackgroundType.Border);
    }

    /// <summary>Sets a slot's hover text.</summary>
    internal void SetTooltip(int index, string text) => TerminalTooltipPresenter.SetText(Button(index), text);

    /// <summary>Gets the slot under a screen point among the first <paramref name="limit"/> slots, or -1.</summary>
    internal int IndexAt(Vector2 screenPoint, Camera? camera, int limit)
    {
        for (var index = 0; index < _buttons.Length && index < limit; index++)
        {
            var button = _buttons[index];
            if (button != null && RectTransformUtility.RectangleContainsScreenPoint(button.Rect, screenPoint, camera))
                return index;
        }

        return -1;
    }

    /// <summary>Hides every slot's custom tooltip, for a hint that replaces them.</summary>
    internal void HideTooltips()
    {
        foreach (var button in _buttons)
        {
            var trigger = button?.Root.GetComponent<CustomUITooltipTrigger>();
            if (trigger != null) CustomUIManager.Instance?.HideTooltip(trigger);
        }
    }

    /// <summary>Drops references to destroyed controls after the window closes.</summary>
    internal void Reset()
    {
        foreach (var button in _buttons)
            if (button != null) TerminalTooltipPresenter.SetText(button, string.Empty);
        foreach (var badge in _badges)
            if (badge != null) TerminalTooltipPresenter.SetText(badge, string.Empty);
        _buttons = Array.Empty<UiButton?>();
        _badges = Array.Empty<UiText?>();
        _units = Array.Empty<UiText?>();
        _icons = Array.Empty<Image?>();
        _views = Array.Empty<RectTransform?>();
        _layers = Array.Empty<List<Image>>();
        Root = null;
    }

    private UiText? Badge(int index) => index >= 0 && index < _badges.Length ? _badges[index] : null;

    private UiText? Unit(int index) => index >= 0 && index < _units.Length ? _units[index] : null;

    private static void ConfigureBorder(UiPanel slot)
    {
        if (slot.Image == null) return;
        slot.Image.sprite = null;
        slot.Image.color = UiItemPreview.BorderColor;
        slot.Image.raycastTarget = false;
    }

    private static Image ConfigureButton(UiButton button, float inset, bool clickTint)
    {
        button.Image.sprite = null;
        button.Image.color = UiItemPreview.BackgroundColor;
        button.Button.transition = clickTint ? Selectable.Transition.ColorTint : Selectable.Transition.None;
        var icon = UiComponentFactory.CreateImage("terminal_icon").Image;
        icon.transform.SetParent(button.Root.transform, false);
        var rect = (RectTransform)icon.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        icon.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        return icon;
    }

    /// <summary>Creates the container that holds the mirrored native item layers, over the icon area.</summary>
    private static RectTransform CreateItemView(UiButton button, float inset)
    {
        var view = UiComponentFactory.CreateRect("terminal_item_view");
        view.SetParent(button.Root.transform, false);
        view.anchorMin = Vector2.zero;
        view.anchorMax = Vector2.one;
        view.offsetMin = new Vector2(inset, inset);
        view.offsetMax = new Vector2(-inset, -inset);
        view.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        return view;
    }

    private static void ConfigureBadge(UiText badge, UiMetricsSnapshot slots, TextAlignmentOptions alignment)
    {
        var layout = badge.Root.GetComponent<LayoutElement>() ?? badge.Root.AddComponent<LayoutElement>();
        layout.ignoreLayout = true;
        badge.Rect.anchorMin = Vector2.zero;
        badge.Rect.anchorMax = Vector2.one;
        badge.Rect.offsetMin = new Vector2(slots.BadgeOffsetX, slots.BadgeOffsetY);
        badge.Rect.offsetMax = new Vector2(-slots.BadgeOffsetX, -slots.BadgeOffsetY);
        if (badge.Text != null)
        {
            badge.Text.alignment = alignment;
            badge.Text.fontSize = slots.BadgeFontSize;
            badge.Text.raycastTarget = false;
        }
    }
}
