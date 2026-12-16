using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ClientLayout = ProbablyStolen.DigitalStorage.Client.Tooltips;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The badge chips of one tooltip group. Each chip uses a solid UI image with a runtime Outline effect and a label in
/// the tooltip's own font. The row lives beside the group's viewport, not inside it, so scrolling and clipping of the
/// panels never cut it.
/// </summary>
internal sealed class TooltipBadgeRow : IDisposable
{
    private readonly List<Chip> _chips = new();
    private IReadOnlyList<UiTooltipBadge> _badges = Array.Empty<UiTooltipBadge>();
    private RectTransform? _root;
    private bool _dirty = true;

    internal bool HasBadges => _badges.Count > 0;

    /// <summary>Replaces the badges; returns false when they are the ones already shown.</summary>
    internal bool Set(IReadOnlyList<UiTooltipBadge> badges)
    {
        if (badges == null) throw new ArgumentNullException(nameof(badges));
        if (badges.Any(badge => badge == null)) throw new ArgumentException("A badge is missing.", nameof(badges));
        if (badges.SequenceEqual(_badges)) return false;
        _badges = badges.ToArray();
        _dirty = true;
        if (_badges.Count == 0) Hide();
        return true;
    }

    /// <summary>Builds the chips under <paramref name="parent"/> in the template's font and measures them.</summary>
    internal ClientLayout.TooltipBadgeRowSize? Measure(RectTransform parent, TMP_Text? template)
    {
        if (!HasBadges || template == null || template.font == null) return null;
        if (_root == null || _root.parent != parent)
        {
            Destroy();
            _root = UiComponentFactory.CreateRect("Digital Storage Tooltip Badges");
            _root.SetParent(parent, false);
            _root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            _root.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            _dirty = true;
        }

        var scale = Math.Abs(parent.lossyScale.y) > 0.0001f ? Math.Abs(template.rectTransform.lossyScale.y / parent.lossyScale.y) : 1f;
        var size = (float)Math.Max(ClientLayout.TooltipBadgeLayout.MinTextSize,
            template.fontSize * scale * ClientLayout.TooltipBadgeLayout.TextScale);
        while (_chips.Count < _badges.Count) _chips.Add(new Chip(_root));
        for (var index = _chips.Count - 1; index >= _badges.Count; index--)
        {
            _chips[index].Destroy();
            _chips.RemoveAt(index);
        }

        var labels = new (double, double)[_badges.Count];
        for (var index = 0; index < _badges.Count; index++)
        {
            if (_dirty || !_chips[index].Matches(template.font, size)) _chips[index].Apply(_badges[index], template, size);
            var preferred = _chips[index].Label.GetPreferredValues(_badges[index].Text);
            labels[index] = (preferred.x, preferred.y);
        }

        _dirty = false;
        return ClientLayout.TooltipBadgeLayout.Measure(labels);
    }

    /// <summary>Shows the measured row at <paramref name="bounds"/>, given in the parent's top-left coordinates.</summary>
    internal void ShowAt(RectTransform parent, double parentLeft, double parentTop, ClientLayout.TooltipRect bounds,
        ClientLayout.TooltipBadgeRowSize size)
    {
        if (_root == null) return;
        _root.anchorMin = _root.anchorMax = _root.pivot = new Vector2(0, 1);
        _root.anchoredPosition = new Vector2((float)(parentLeft + bounds.X), (float)(parentTop - bounds.Y)) -
            new Vector2(parent.rect.xMin, parent.rect.yMax);
        _root.sizeDelta = new Vector2((float)bounds.Width, (float)bounds.Height);
        for (var index = 0; index < size.Chips.Count && index < _chips.Count; index++)
            _chips[index].Place(size.Chips[index].X, size.Chips[index].Width, size.Height);
        if (!_root.gameObject.activeSelf) _root.gameObject.SetActive(true);
        _root.SetAsLastSibling();
    }

    internal void Hide()
    {
        if (_root != null && _root.gameObject.activeSelf) _root.gameObject.SetActive(false);
    }

    internal void Destroy()
    {
        if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
        _root = null;
        _chips.Clear();
        _dirty = true;
    }

    public void Dispose()
    {
        Destroy();
        _badges = Array.Empty<UiTooltipBadge>();
    }

    private static Color ToColor(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

    private sealed class Chip
    {
        private readonly RectTransform _rect;
        private readonly Image _fill;
        private readonly Outline _outline;
        private TMP_FontAsset? _font;
        private float _size;

        internal Chip(RectTransform parent)
        {
            _rect = UiComponentFactory.CreateRect("Badge", parent);
            _rect.anchorMin = _rect.anchorMax = _rect.pivot = new Vector2(0, 1);
            _fill = UiComponentFactory.AttachImage(_rect);
            _fill.sprite = null;
            _fill.type = Image.Type.Simple;
            _fill.raycastTarget = false;
            _outline = _rect.gameObject.AddComponent<Outline>();
            _outline.useGraphicAlpha = false;
            Label = UiComponentFactory.CreateUnstyledText("Label", _rect).Text;
            Stretch(Label.rectTransform, 0);
            Label.rectTransform.offsetMin = new Vector2(2, 1);
            Label.rectTransform.offsetMax = new Vector2(-2, -1);
            Label.alignment = TextAlignmentOptions.Center;
            Label.enableWordWrapping = false;
            Label.richText = false;
            Label.raycastTarget = false;
        }

        internal TextMeshProUGUI Label { get; }

        internal bool Matches(TMP_FontAsset font, float size) => _font == font && Math.Abs(_size - size) < 0.01f;

        internal void Apply(UiTooltipBadge badge, TMP_Text template, float size)
        {
            _fill.color = ToColor(badge.BackgroundRgb);
            _outline.effectColor = ToColor(badge.BorderRgb);
            _outline.effectDistance = new Vector2(1f, 1f);
            Label.font = _font = template.font;
            Label.fontSharedMaterial = template.fontSharedMaterial;
            Label.fontSize = _size = size;
            Label.color = ToColor(badge.TextRgb);
            Label.text = badge.Text;
        }

        internal void Place(double x, double width, double height)
        {
            _rect.anchoredPosition = new Vector2((float)x, 0);
            _rect.sizeDelta = new Vector2((float)width, (float)height);
        }

        internal void Destroy() => UnityEngine.Object.Destroy(_rect.gameObject);

        private static void Stretch(RectTransform rect, float inset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
        }
    }
}
