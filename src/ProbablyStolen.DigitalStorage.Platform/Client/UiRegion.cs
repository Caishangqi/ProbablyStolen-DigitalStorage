using System;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// A part of a page that is redrawn on its own, such as its warnings. The redraw waits until the player neither types
/// nor presses on the page, since it can move the controls around it. A part drawn without controls takes no room.
/// </summary>
internal sealed class UiRegion
{
    private readonly SubScreen _page;
    private readonly string _name;
    private readonly RectTransform _host;
    private readonly Action<UiComposition> _build;
    private RectTransform _root;
    private int? _requestedFrame;
    private float _retryAt;

    private UiRegion(SubScreen page, string name, RectTransform host, RectTransform root, Action<UiComposition> build) =>
        (_page, _name, _host, _root, _build) = (page, name, host, root, build);

    /// <summary>Adds the region at the current place of a page being built and draws it.</summary>
    internal static UiRegion Add(UiComposition builder, SubScreen page, string name, Action<UiComposition> build)
    {
        var host = builder.CurrentContainer;
        var root = builder.BeginColumn();
        root.gameObject.AddComponent<LayoutElement>();
        var region = new UiRegion(page, name, host, root, build);
        region.Draw(builder);
        builder.End();
        host.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(region.Tick);
        return region;
    }

    /// <summary>Redraws the region on a later frame.</summary>
    internal void Request() => _requestedFrame = Time.frameCount;

    private void Draw(UiComposition builder)
    {
        var root = builder.CurrentContainer;
        // A replacement starts without the gap of a composed column.
        root.GetComponent<VerticalLayoutGroup>().spacing = 4f;
        _build(builder);
        root.gameObject.SetActive(root.childCount > 0);
    }

    private void Tick()
    {
        if (_requestedFrame is not { } requested || requested == Time.frameCount || Time.unscaledTime < _retryAt ||
            _host == null || _root == null || !_page.CanRedrawRegion) return;
        if (_page.TryReplaceRegion(_host, _root, _name, Draw, root => _root = root)) _requestedFrame = null;
        else _retryAt = Time.unscaledTime + 0.25f;
    }
}
