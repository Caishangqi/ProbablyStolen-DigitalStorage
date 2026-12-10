using System;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Displays slot lore in the native tooltip style through the lifecycle scoped tooltip service. The tooltip belongs to
/// the control it describes: when that control is hidden, as when a sub-page covers its view, or destroyed, the
/// tooltip closes at once, so it can never be left over a page that did not draw it.
/// </summary>
internal sealed class SlotLoreTooltip : IDisposable
{
    private readonly TooltipVisibilityState _visibility = new();
    private readonly string _panelId;
    private LoreAnchor? _anchor;
    private IUiTooltip? _tooltip;
    private UiTooltipPanel? _panel;
    private RichTextBuilder? _content;

    internal SlotLoreTooltip(string panelId) =>
        _panelId = string.IsNullOrEmpty(panelId) ? throw new ArgumentException("A panel id is required.", nameof(panelId)) : panelId;

    /// <summary>Binds the tooltip to the control it describes; a previous binding is released.</summary>
    internal void Bind(GameObject owner)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        if (_anchor != null && _anchor.gameObject == owner) return;
        Release();
        _anchor = owner.GetComponent<LoreAnchor>() ?? owner.AddComponent<LoreAnchor>();
        _anchor.Add(this);
    }

    internal void SetContent(RichTextBuilder content)
    {
        _content = content ?? throw new ArgumentNullException(nameof(content));
        if (!OwnerShown())
        {
            Hide();
            return;
        }

        _visibility.Show();
        if (_panel != null) _panel.SetRichText(content);
        else EnsureTooltip();
    }

    internal void FollowPointer()
    {
        if (!OwnerShown())
        {
            Hide();
            return;
        }

        if (!_visibility.CanFollow || _content == null) return;
        EnsureTooltip();
        _tooltip?.Show(Input.mousePosition);
    }

    internal void Hide()
    {
        _visibility.Hide();
        _tooltip?.Hide();
    }

    private bool OwnerShown() => _anchor != null && _anchor.isActiveAndEnabled;

    private void EnsureTooltip()
    {
        if (_tooltip != null || _anchor == null) return;
        var service = TerminalTooltipPresenter.Service;
        if (service == null) return;
        // Owned by the anchor, so the service also drops the tooltip if the control goes away without telling us.
        _tooltip = service.CreateSupplementalTooltip(_anchor);
        _panel = _tooltip.AddPanel(_panelId, 0);
        _panel.SetStyle(UiTooltipStyle.Native);
        if (_content != null) _panel.SetRichText(_content);
    }

    // The service disposes a tooltip whose owner is hidden; drop it here first so a later show builds a fresh one.
    private void CloseTooltip()
    {
        _visibility.Hide();
        _tooltip?.Dispose();
        _tooltip = null;
        _panel = null;
    }

    private void Release()
    {
        CloseTooltip();
        _anchor?.Remove(this);
        _anchor = null;
    }

    public void Dispose()
    {
        Release();
        _content = null;
    }

    private sealed class LoreAnchor : MonoBehaviour
    {
        private readonly System.Collections.Generic.List<SlotLoreTooltip> _tooltips = new();

        internal void Add(SlotLoreTooltip tooltip)
        {
            if (!_tooltips.Contains(tooltip)) _tooltips.Add(tooltip);
        }

        internal void Remove(SlotLoreTooltip tooltip) => _tooltips.Remove(tooltip);

        private void OnDisable()
        {
            foreach (var tooltip in _tooltips.ToArray()) tooltip.CloseTooltip();
        }

        private void OnDestroy()
        {
            foreach (var tooltip in _tooltips.ToArray())
            {
                tooltip.CloseTooltip();
                if (ReferenceEquals(tooltip._anchor, this)) tooltip._anchor = null;
            }
            _tooltips.Clear();
        }
    }
}
