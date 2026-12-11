using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>One choice of a <see cref="PopupDropdown"/>; the detail is shown after the label in a muted color.</summary>
internal readonly struct DropdownOption
{
    internal DropdownOption(string label, string? detail = null, string? searchLabel = null)
    {
        Label = label;
        Detail = detail;
        SearchLabel = searchLabel ?? label;
    }

    internal string Label { get; }

    internal string? Detail { get; }

    internal string SearchLabel { get; }
}

internal sealed class PopupDropdownSettings
{
    internal const int DefaultMaxVisibleRows = 8;
    internal static readonly PopupDropdownSettings Default = new();

    internal PopupDropdownSettings(int maxVisibleRows = DefaultMaxVisibleRows, bool fitOptionWidth = true,
        string? searchPlaceholder = null, float? preferredWidth = null, string? searchHintKey = null)
    {
        if (maxVisibleRows < 1) throw new ArgumentOutOfRangeException(nameof(maxVisibleRows));
        if (preferredWidth is <= 0f) throw new ArgumentOutOfRangeException(nameof(preferredWidth));
        MaxVisibleRows = maxVisibleRows;
        FitOptionWidth = fitOptionWidth;
        SearchPlaceholder = searchPlaceholder;
        PreferredWidth = preferredWidth;
        SearchHintKey = searchHintKey;
    }

    internal int MaxVisibleRows { get; }

    internal bool FitOptionWidth { get; }

    internal string? SearchPlaceholder { get; }

    internal float? PreferredWidth { get; }

    internal string? SearchHintKey { get; }
}

// CustomUIMachineryStyle.Reskin replaces every native dropdown image, including its arrow, with the same plate.
// Keeping the popup on the window root also prevents the list from moving the surrounding controls.
internal sealed class PopupDropdown
{
    private const float RowHeight = 26f;
    private const float Padding = 4f;
    private const float Spacing = 2f;
    private const float MinimumWidth = 180f;
    private const float SearchableWidth = 320f;
    // Plain white tinted down to the closed and hovered colors, since a color tint can only darken.
    private static readonly Color FieldHover = new Color32(66, 58, 82, 255);
    private static readonly Color FieldNormalTint = new(0.62f, 0.59f, 0.63f, 1f);
    private static readonly string MutedColor = "#" + ColorUtility.ToHtmlStringRGB(MachineryStyle.BUTTON_TEXT_DISABLED);
    private readonly CustomUIWindow _window;
    private readonly ModText _text;
    private readonly Func<string, string, bool> _matches;
    private RectTransform? _popup;
    private RectTransform? _anchor;
    private RectTransform? _list;
    private ScrollRect? _scroll;
    private float? _preferredWidth;
    private PopupDropdownSettings _settings = PopupDropdownSettings.Default;
    private float _searchHeight;
    private float _confirmHeight;
    private PopupDropdownHover? _hover;
    private IReadOnlyList<DropdownOption> _options = Array.Empty<DropdownOption>();
    private int _selected;
    private Action<int>? _choose;
    private string _search = string.Empty;
    private bool[]? _checks;
    private Action<IReadOnlyList<int>>? _confirm;
    private Func<int, string>? _confirmLabel;
    private UiButton? _confirmButton;

    internal PopupDropdown(CustomUIWindow window, ModText text, Func<string, string, bool> matches)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _matches = matches ?? throw new ArgumentNullException(nameof(matches));
    }

    internal bool IsOpen => _popup != null;

    internal bool IsOpenFor(UiButton field) => _popup != null && _anchor == field.Rect;

    internal bool IsAnchoredIn(RectTransform subtree) => _popup != null && _anchor != null && _anchor.IsChildOf(subtree);

    internal static UiButton AddField(UiComposition builder, string value, float width, Action onClick)
    {
        var field = builder.AddPointerButton(value, onClick);
        StyleField(field, width);
        return field;
    }

    internal static void StyleField(UiButton field, float width)
    {
        if (field.Image != null)
        {
            field.Image.sprite = MachineryStyle.PlateNotched;
            field.Image.type = Image.Type.Sliced;
            field.Image.pixelsPerUnitMultiplier = 0.5f;
            field.Image.color = FieldHover;
        }

        if (field.Button != null)
        {
            field.Button.transition = Selectable.Transition.ColorTint;
            var colors = field.Button.colors;
            colors.normalColor = FieldNormalTint;
            colors.highlightedColor = Color.white;
            colors.pressedColor = Color.white;
            colors.selectedColor = FieldNormalTint;
            colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 1f);
            field.Button.colors = colors;
            ShowNormalNow(field.Button, colors.normalColor);
        }

        if (field.Root.GetComponent<HorizontalLayoutGroup>() is { } layout)
        {
            layout.padding = new RectOffset(8, 22, 0, 0);
            layout.childAlignment = TextAnchor.MiddleLeft;
        }

        if (field.Text != null)
        {
            field.Text.color = MachineryStyle.BODY_TEXT;
            field.Text.alignment = TextAlignmentOptions.MidlineLeft;
            field.Text.overflowMode = TextOverflowModes.Ellipsis;
            field.Text.enableWordWrapping = false;
            // The label takes the field's free width instead of its text width, so long values are cut with an ellipsis.
            var label = field.Text.GetComponent<LayoutElement>() ?? field.Text.gameObject.AddComponent<LayoutElement>();
            label.layoutPriority = 2;
            label.preferredWidth = 0f;
            label.flexibleWidth = 1f;
        }

        Size(field.Root, width, 28f);
        var arrow = PixelArrow.Add(field.Root.transform, PixelArrow.Direction.Down, MachineryStyle.BODY_TEXT);
        arrow.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var rect = arrow.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0.5f);
        rect.anchoredPosition = new Vector2(-8f, 0f);
    }

    /// <summary>
    /// Opens a list where each row toggles a tick instead of choosing, with a confirm button under it. Ticks survive
    /// searching; confirming passes the ticked options in list order.
    /// </summary>
    internal void OpenChecklist(UiButton field, IReadOnlyList<DropdownOption> options, IReadOnlyList<bool> ticked,
        Func<int, string> confirmLabel, Action<IReadOnlyList<int>> confirm, PopupDropdownSettings? settings = null)
    {
        if (ticked == null || ticked.Count != options.Count) throw new ArgumentException("Every option needs a tick state.", nameof(ticked));
        Open(field, options, -1, _ => { }, settings: settings);
        if (_popup == null) return;
        _checks = ticked.ToArray();
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _confirmLabel = confirmLabel ?? throw new ArgumentNullException(nameof(confirmLabel));
        try
        {
            var builder = new UiComposition(_window, _popup);
            _confirmButton = builder.AddPointerButton(confirmLabel(_checks.Count(tick => tick)), Confirm);
            _confirmHeight = LayoutUtility.GetPreferredHeight(_confirmButton.Rect) + Spacing;
            RebuildList(_search, _checks, opening: true);
        }
        catch
        {
            Close();
            throw;
        }
    }

    internal void Open(UiButton field, IReadOnlyList<DropdownOption> options, int selected, Action<int> choose,
        PopupDropdownSettings? settings = null, IDropdownOptionHover? hover = null)
    {
        Close();
        if (!_window.IsAlive || field.Root == null)
        {
            hover?.Dispose();
            return;
        }
        _anchor = field.Rect;
        _settings = settings ?? PopupDropdownSettings.Default;
        _preferredWidth = _settings.PreferredWidth ??
            (_settings.SearchPlaceholder == null ? null : SearchableWidth);
        _searchHeight = 0f;
        _confirmHeight = 0f;
        _options = options;
        _selected = selected;
        _choose = choose;
        _search = string.Empty;

        try
        {
            BuildPopup(field.Rect, options, hover);
        }
        catch
        {
            if (_hover == null) hover?.Dispose();
            Close();
            throw;
        }
    }

    private void BuildPopup(RectTransform anchor, IReadOnlyList<DropdownOption> options, IDropdownOptionHover? hover)
    {
        var root = UiComponentFactory.CreateRect("digital_storage_dropdown_list").gameObject;
        _popup = (RectTransform)root.transform;
        _popup.SetParent(_window.Rect, false);
        root.AddComponent<LayoutElement>().ignoreLayout = true;
        var background = UiComponentFactory.AttachImage((RectTransform)root.transform);
        background.sprite = MachineryStyle.Intake;
        background.type = Image.Type.Sliced;
        background.pixelsPerUnitMultiplier = 0.5f;
        background.color = Color.white;
        background.raycastTarget = true;
        NativeWindowLayer.AttachInputShield(_popup, "digital_storage_dropdown_input_shield");
        var column = root.AddComponent<VerticalLayoutGroup>();
        column.padding = new RectOffset((int)Padding, (int)Padding, (int)Padding, (int)Padding);
        column.spacing = Spacing;
        column.childControlWidth = column.childControlHeight = true;
        column.childForceExpandWidth = true;
        column.childForceExpandHeight = false;

        var builder = new UiComposition(_window, _popup);
        TMP_InputField? searchInput = null;
        if (_settings.SearchPlaceholder != null)
        {
            var search = builder.AddInput(_settings.SearchPlaceholder, string.Empty, onTyping: typed =>
            {
                if (_popup == null || _popup.gameObject != root) return;
                if (!RebuildList(typed ?? string.Empty, _checks) && _popup != null && _popup.gameObject == root)
                    searchInput?.SetTextWithoutNotify(_search);
            });
            Size(search.Root, -1f, 28f);
            SearchInputs.AttachPlain(search, _text, _settings.SearchHintKey == null
                ? _settings.SearchPlaceholder : _text.Get(_settings.SearchHintKey));
            searchInput = search.Input;
            _searchHeight = 28f + column.spacing;
        }

        var listHeight = Math.Min(Math.Max(options.Count, 1), _settings.MaxVisibleRows) * RowHeight;
        var list = builder.BeginScroll(listHeight);
        _list = list.Content;
        if (_list.GetComponent<VerticalLayoutGroup>() is { } rows)
        {
            rows.padding = new RectOffset();
            rows.spacing = Spacing;
            rows.childControlWidth = rows.childControlHeight = true;
            rows.childForceExpandWidth = true;
            rows.childForceExpandHeight = false;
        }
        _scroll = list.Scroll;
        _scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        builder.End();
        if (hover != null || _settings.SearchPlaceholder != null)
        {
            _hover = list.Scroll.gameObject.AddComponent<PopupDropdownHover>();
            hover ??= new PopupOptionTooltip(options.Select(option => (option.Label, option.Detail ?? string.Empty, (string?)null)).ToArray());
            _hover.Initialize(_popup, list.Scroll, hover, Close);
        }

        var width = Math.Max(anchor.rect.width, MinimumWidth);
        var height = _searchHeight + listHeight + 2 * Padding;
        Place(width, height);
        RebuildList(_search, _checks, opening: true);
        _popup.SetAsLastSibling();
        searchInput?.ActivateInputField();
    }

    internal void Close()
    {
        var popup = _popup;
        var hover = _hover;
        _popup = null;
        _anchor = null;
        _list = null;
        _scroll = null;
        _hover = null;
        _choose = null;
        _checks = null;
        _confirm = null;
        _confirmLabel = null;
        _confirmButton = null;
        _settings = PopupDropdownSettings.Default;
        _searchHeight = _confirmHeight = 0f;
        hover?.Release();
        if (popup == null) return;
        popup.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(popup.gameObject);
    }

    /// <summary>Closes the list when the player presses outside it and outside its field; call every frame.</summary>
    internal void CloseOnOutsidePress()
    {
        if (_popup == null || !Input.GetMouseButtonDown(0)) return;
        var canvas = _popup.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var mouse = (Vector2)Input.mousePosition;
        if (RectTransformUtility.RectangleContainsScreenPoint(_popup, mouse, camera)) return;
        if (_anchor != null && RectTransformUtility.RectangleContainsScreenPoint(_anchor, mouse, camera)) return;
        Close();
    }

    private bool RebuildList(string search, bool[]? checks, bool opening = false)
    {
        var previous = _list;
        var scroll = _scroll;
        if (previous == null || scroll == null || !_window.IsAlive) return false;
        RectTransform? candidate = null;
        UiStaging staging;
        var prepared = false;
        try
        {
            candidate = UiComponentFactory.CreateRect(previous.name);
            staging = new UiStaging(candidate.gameObject);
            candidate.SetParent(previous.parent, false);
            CopyListLayout(previous, candidate);
            var builder = new UiComposition(_window, candidate);
            var query = search.Trim();
            var visibleOptions = 0;
            for (var index = 0; index < _options.Count; index++)
            {
                var option = _options[index];
                if (query.Length > 0 && !_matches(option.SearchLabel, query)) continue;
                visibleOptions++;
                var chosen = index;
                var label = option.Detail is { Length: > 0 } detail
                    ? option.Label + "  <color=" + MutedColor + ">" + detail + "</color>"
                    : option.Label;
                var button = builder.AddPointerButton(label, () =>
                {
                    if (ReferenceEquals(_list, candidate) && candidate != null && candidate.gameObject.activeInHierarchy)
                        Choose(chosen);
                });
                ChecklistRowStyle.Apply(button, checks != null ? checks[index] : index == _selected, RowHeight - 2f,
                    preserveFontSize: true);
                _hover?.Bind(button.Root, index);
            }

            var confirmText = checks != null && !ReferenceEquals(checks, _checks)
                ? _confirmLabel?.Invoke(checks.Count(tick => tick)) : null;
            var listHeight = Math.Min(Math.Max(visibleOptions, 1), _settings.MaxVisibleRows) * RowHeight;
            Size(scroll.gameObject, -1f, listHeight);
            var overflows = visibleOptions > _settings.MaxVisibleRows;
            scroll.vertical = overflows;
            if (scroll.verticalScrollbar != null)
            {
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
                scroll.verticalScrollbar.gameObject.SetActive(overflows);
            }
            var popupHeight = _searchHeight + listHeight + _confirmHeight + 2 * Padding;
            Place(_popup?.sizeDelta.x ?? 0f, popupHeight);
            if (_settings.FitOptionWidth && _anchor != null && _popup != null)
            {
                var widest = candidate.GetComponentsInChildren<TextMeshProUGUI>(false)
                    .Select(label => label.GetPreferredValues(label.text).x).DefaultIfEmpty(0f).Max();
                _preferredWidth = Mathf.Max(_preferredWidth ?? 0f, widest + 38f);
                Place(_popup.sizeDelta.x, popupHeight);
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(candidate);
            if (_popup != null) LayoutRebuilder.ForceRebuildLayoutImmediate(_popup);
            if (_list != previous || _scroll != scroll || !_window.IsAlive) return false;
            var position = previous.anchoredPosition;
            var maxOffset = Mathf.Max(0f, candidate.rect.height - scroll.viewport.rect.height);
            candidate.anchoredPosition = new Vector2(position.x, Mathf.Clamp(position.y, 0f, maxOffset));
            if (confirmText != null && _confirmButton?.Text != null) _confirmButton.Text.text = confirmText;
            prepared = true;
        }
        catch (Exception error) when (!opening)
        {
            Debug.LogWarning($"[Digital Storage] Dropdown list rebuild failed ({error.GetType().Name}): {error.Message}");
            return false;
        }
        finally
        {
            if (!prepared && candidate != null) UiStaging.Destroy(candidate.gameObject);
        }

        candidate.SetSiblingIndex(previous.GetSiblingIndex());
        scroll.content = candidate;
        scroll.StopMovement();
        _list = candidate;
        _search = search;
        _checks = checks;
        _hover?.ResetForRebuild();
        UiStaging.Destroy(previous.gameObject);
        staging.Remove();
        return true;
    }

    private static void CopyListLayout(RectTransform source, RectTransform candidate)
    {
        var layout = UiMissingComponentException.Require(source.GetComponent<VerticalLayoutGroup>(), "dropdown list layout");
        var fitter = UiMissingComponentException.Require(source.GetComponent<ContentSizeFitter>(), "dropdown list size fitter");
        candidate.pivot = source.pivot;
        candidate.anchorMin = source.anchorMin;
        candidate.anchorMax = source.anchorMax;
        candidate.sizeDelta = source.sizeDelta;
        candidate.anchoredPosition = source.anchoredPosition;
        var rows = candidate.gameObject.AddComponent<VerticalLayoutGroup>();
        var padding = layout.padding;
        rows.padding = new RectOffset(padding.left, padding.right, padding.top, padding.bottom);
        rows.spacing = layout.spacing;
        rows.childAlignment = layout.childAlignment;
        rows.childControlWidth = layout.childControlWidth;
        rows.childControlHeight = layout.childControlHeight;
        rows.childForceExpandWidth = layout.childForceExpandWidth;
        rows.childForceExpandHeight = layout.childForceExpandHeight;
        rows.childScaleWidth = layout.childScaleWidth;
        rows.childScaleHeight = layout.childScaleHeight;
        rows.reverseArrangement = layout.reverseArrangement;
        var size = candidate.gameObject.AddComponent<ContentSizeFitter>();
        size.horizontalFit = fitter.horizontalFit;
        size.verticalFit = fitter.verticalFit;
    }

    private void Choose(int index)
    {
        if (_checks != null)
        {
            var checks = (bool[])_checks.Clone();
            checks[index] = !checks[index];
            RebuildList(_search, checks);
            return;
        }

        var choose = _choose;
        Close();
        choose?.Invoke(index);
    }

    private void Confirm()
    {
        var checks = _checks;
        var confirm = _confirm;
        Close();
        if (checks == null || confirm == null) return;
        confirm(Enumerable.Range(0, checks.Length).Where(index => checks[index]).ToArray());
    }

    private void Place(float width, float height)
    {
        if (_popup == null || _anchor == null) return;
        var parent = _window.Rect;
        var corners = new Vector3[4];
        _anchor.GetWorldCorners(corners);
        var bottomLeft = parent.InverseTransformPoint(corners[0]);
        var topLeft = parent.InverseTransformPoint(corners[1]);
        var bounds = parent.rect;
        if (parent.parent is RectTransform viewport)
        {
            viewport.GetWorldCorners(corners);
            var min = parent.InverseTransformPoint(corners[0]);
            var max = parent.InverseTransformPoint(corners[2]);
            bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        if (_preferredWidth is { } preferredWidth && bounds.width > 0f)
            width = Mathf.Min(bounds.width, Mathf.Max(width, preferredWidth));
        var below = bottomLeft.y - 2f;
        var above = topLeft.y + 2f + height;
        var roomBelow = below - bounds.yMin;
        var roomAbove = bounds.yMax - (topLeft.y + 2f);
        var top = roomBelow >= height || roomBelow >= roomAbove ? below : above;
        top = Mathf.Clamp(top, bounds.yMin + height, Mathf.Max(bounds.yMin + height, bounds.yMax));
        var left = Mathf.Clamp(bottomLeft.x, bounds.xMin, Mathf.Max(bounds.xMin, bounds.xMax - width));
        // Anchored at the parent's pivot, so anchored positions equal the parent's local coordinates.
        _popup.anchorMin = _popup.anchorMax = parent.pivot;
        _popup.pivot = new Vector2(0f, 1f);
        _popup.anchoredPosition = new Vector2(left, top);
        _popup.sizeDelta = new Vector2(width, height);
    }

    // Changing Selectable.transition starts a fade from the image color, making rebuilt rows flash on each keystroke.
    private static void ShowNormalNow(Selectable selectable, Color normal) =>
        selectable.targetGraphic?.CrossFadeColor(normal, 0f, true, true);

    private static void Size(GameObject root, float width, float height)
    {
        var layout = root.GetComponent<LayoutElement>() ?? root.AddComponent<LayoutElement>();
        // Outranks the control's own layout values (TMP_InputField and TMP text report priority 1).
        layout.layoutPriority = 2;
        if (width > 0f)
        {
            layout.minWidth = layout.preferredWidth = width;
            layout.flexibleWidth = 0f;
        }

        layout.minHeight = layout.preferredHeight = height;
        layout.flexibleHeight = 0f;
    }
}
