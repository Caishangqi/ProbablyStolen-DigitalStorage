using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>Binds the window's rails and optional flyout to a single published page.</summary>
internal sealed class DockPresentation : MonoBehaviour
{
    private readonly List<RaycastResult> _hits = new();
    private List<DockRenderer> _rails = new();
    private DockRailCache _cache = null!;
    private UiSurface _window = null!;
    private TerminalHost _host = null!;
    private ModText _text = null!;
    private ButtonIcons _icons = null!;
    private UiMetricsSnapshot _slots = null!;
    private UiPageSnapshot _page = null!;
    private Func<bool> _visible = null!;
    private Action<string> _diagnostic = null!;
    private Action? _nativeBack;
    private Action? _retryLayout;
    private FlyoutRenderer? _flyout;
    private string _locale = string.Empty;
    private bool _dirty;
    private float _nextContentRefresh;
    private (UiFlyoutIdentity Identity, int Page)? _requestedFlyout;

    internal static DockPresentation Stage(UiBuildTransaction transaction, DockRailCache cache, UiSurface window,
        TerminalHost host, UiPageSnapshot page, IReadOnlyList<UiDockSnapshot> models, ModText text, ButtonIcons icons,
        UiMetricsSnapshot slots, Func<bool> visible, Action<string> diagnostic, Action? nativeBack = null,
        Action? retryLayout = null)
    {
        var root = new GameObject("terminal_dock_presentation");
        transaction.Own(() => UiStaging.Destroy(root));
        root.transform.SetParent(window.Rect, false);
        var docks = root.AddComponent<DockPresentation>();
        docks.enabled = false;
        (docks._cache, docks._window, docks._host, docks._page) = (cache, window, host, page);
        (docks._text, docks._icons, docks._slots) = (text, icons, slots);
        (docks._visible, docks._diagnostic, docks._nativeBack, docks._retryLayout) = (visible, diagnostic, nativeBack, retryLayout);
        transaction.Own(docks.Release);
        transaction.OnPublished(docks.KeepRails);
        docks._locale = LocHelper.GetCurrentLocaleCode();
        foreach (var model in models) docks._rails.Add(docks.Rent(model, docks._locale));
        return docks;
    }

    internal static IUiPreparedPage StageLayout(DockRailCache cache, UiSurface window, TerminalHost host, UiPageSnapshot page,
        ModText text, ButtonIcons icons, UiMetricsSnapshot metrics, Func<bool> visible, Action<string> diagnostic,
        Action? nativeBack, DockPresentation? previous, Action retry, Action<DockPresentation> complete)
    {
        var transaction = new UiBuildTransaction(page.Identity, diagnostic);
        try
        {
            var models = page.ProjectDocks(host.Docks, preserveFlyout: true);
            var docks = Stage(transaction, cache, window, host, page, models, text, icons, metrics, visible, diagnostic, nativeBack, retry);
            transaction.Ready(() =>
            {
                var position = window.Rect.localPosition;
                transaction.Apply(() => docks.Measure(models, previous), () => { if (window.Rect != null) window.Rect.localPosition = position; });
                if (previous != null) transaction.Apply(previous.Hide, previous.Publish);
                transaction.Apply(docks.Publish, docks.Hide);
            }, () => complete(docks));
            return transaction;
        }
        catch
        {
            transaction.Dispose();
            throw;
        }
    }

    internal void Measure(IReadOnlyList<UiDockSnapshot> models, DockPresentation? previous = null)
    {
        foreach (var rail in _rails) rail.Layout(fit: !rail.Cacheable);
        var model = OpenFlyout(models);
        if (model != null)
        {
            var opposingDock = OpposingPanel(_rails, model.Identity.Side);
            _flyout = PrepareFlyout(_rails, model, previous?.FlyoutPage(model.Identity) ?? 0, opposingDock);
        }
    }

    internal void Publish()
    {
        foreach (var rail in _rails) PublishRail(rail);
        _flyout?.Publish();
        enabled = true;
    }

    internal void Hide()
    {
        enabled = false;
        foreach (var rail in _rails) rail.Hide();
        _flyout?.Conceal();
    }

    private void KeepRails()
    {
        foreach (var rail in _rails) rail.Cacheable = true;
    }

    private void Release()
    {
        enabled = false;
        CloseFlyout();
        foreach (var rail in _rails) _cache.Return(rail);
        _rails.Clear();
    }

    internal void MarkDirty() => _dirty = true;

    private bool CanInteract() => enabled && _visible() && _host.IsCurrentPage(_page.Identity);

    private void Update()
    {
        if (!CanInteract() || _host.Docks.OpenFlyout is not { } open || EventSystem.current == null ||
            !(Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1))) return;
        _hits.Clear();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, _hits);
        var target = _hits.Count > 0 ? _hits[0].gameObject.transform : null;
        if (ReferenceEquals(_flyout?.Identity, open) && _flyout!.ContainsOrTrigger(target)) return;
        _host.Docks.CloseFlyout();
        CloseFlyout();
        _dirty = true;
    }

    private void LateUpdate()
    {
        if (!CanInteract()) return;
        _retryLayout?.Invoke();
        if (!CanInteract()) return;
        if (!DockRefreshPolicy.CanRefresh(Input.GetMouseButton(0) || Input.GetMouseButton(1)))
        {
            foreach (var rail in _rails) rail.Anchor();
            return;
        }
        foreach (var rail in _rails) rail.Layout(fit: false);
        var periodic = _host.Docks.HasContentActions && Time.unscaledTime >= _nextContentRefresh;
        var locale = LocHelper.GetCurrentLocaleCode();
        var flyoutChanged = _flyout?.ViewportChanged == true || !ReferenceEquals(_flyout?.Identity, _host.Docks.OpenFlyout);
        if (!_dirty && !periodic && !flyoutChanged && locale == _locale) return;
        _dirty = false;
        _nextContentRefresh = Time.unscaledTime + 0.2f;
        try
        {
            var page = _host.ReadPage();
            if (page == null || !page.Identity.Equals(_page.Identity)) return;
            Refresh(page.ProjectDocks(_host.Docks, preserveFlyout: true), locale);
        }
        catch (Exception error)
        {
            _diagnostic($"terminal_dock refresh=failed error={error.GetType().Name}: {error.Message}");
        }
    }

    private void Refresh(IReadOnlyList<UiDockSnapshot> models, string locale)
    {
        var previousPosition = _window.Rect.localPosition;
        var nextRails = new List<DockRenderer>(models.Count);
        FlyoutRenderer? nextFlyout = null;
        var published = false;
        try
        {
            foreach (var model in models)
            {
                var current = _rails.Find(rail => rail.Matches(_window, _slots, model, locale));
                nextRails.Add(current ?? Rent(model, locale));
            }
            var railsChanged = !nextRails.SequenceEqual(_rails);
            if (railsChanged)
                foreach (var rail in nextRails) rail.Layout(fit: !rail.Cacheable);

            if (OpenFlyout(models) is { } modelToOpen)
            {
                var rail = nextRails.Find(rail => rail.Side == modelToOpen.Identity.Side);
                var requestedPage = FlyoutPage(modelToOpen.Identity);
                var trigger = rail?.Button(modelToOpen.Identity.TriggerId);
                var opposingDock = OpposingPanel(nextRails, modelToOpen.Identity.Side);
                nextFlyout = trigger != null && locale == _locale && _flyout is { } shown && shown.Page == requestedPage &&
                    shown.Matches(modelToOpen, trigger, opposingDock) ? shown :
                    PrepareFlyout(nextRails, modelToOpen, requestedPage, opposingDock);
            }
            if (!CanInteract()) return;
            foreach (var rail in nextRails)
                if (!_rails.Contains(rail)) PublishRail(rail);
            if (railsChanged || !ReferenceEquals(nextFlyout, _flyout)) nextFlyout?.Publish();
            published = true;
        }
        finally
        {
            if (!published)
            {
                if (CanInteract()) _window.Rect.localPosition = previousPosition;
                if (!ReferenceEquals(nextFlyout, _flyout)) nextFlyout?.Release();
                foreach (var rail in nextRails)
                    if (!_rails.Contains(rail)) _cache.Return(rail);
            }
        }
        if (!ReferenceEquals(_flyout, nextFlyout)) _flyout?.Release();
        foreach (var rail in _rails)
            if (!nextRails.Contains(rail)) _cache.Return(rail);
        (_rails, _flyout, _locale) = (nextRails, nextFlyout, locale);
        KeepRails();
        _requestedFlyout = null;
        if (_flyout == null && _host.Docks.OpenFlyout != null)
        {
            _host.Docks.CloseFlyout();
            _dirty = true;
        }
    }

    private static UiFlyoutSnapshot? OpenFlyout(IReadOnlyList<UiDockSnapshot> models) =>
        models.FirstOrDefault(model => model.Flyout != null)?.Flyout;

    private static RectTransform? OpposingPanel(IReadOnlyList<DockRenderer> rails, TerminalRailSide side) =>
        rails.FirstOrDefault(rail => rail.Side != side)?.Panel;

    private FlyoutRenderer? PrepareFlyout(List<DockRenderer> rails, UiFlyoutSnapshot model, int page,
        RectTransform? opposingDockPanel)
    {
        var identity = model.Identity;
        var rail = rails.Find(rail => rail.Side == identity.Side);
        if (rail?.Panel is not { } panel || rail.Button(identity.TriggerId) is not { } trigger) return null;
        var candidate = new FlyoutRenderer(_window, _text, _icons, _slots, model, trigger);
        try
        {
            if (candidate.Prepare(panel, opposingDockPanel, page, id => Select(identity, id), requested =>
            {
                if (!CanInteract() || !ReferenceEquals(identity, _host.Docks.OpenFlyout)) return;
                _requestedFlyout = (identity, requested);
                _dirty = true;
            })) return candidate;
        }
        catch
        {
            candidate.Release();
            throw;
        }
        candidate.Release();
        return null;
    }

    private int FlyoutPage(UiFlyoutIdentity identity)
    {
        if (_requestedFlyout is { } requested && ReferenceEquals(identity, requested.Identity)) return requested.Page;
        return _flyout is { } shown && ReferenceEquals(identity, shown.Identity) ? shown.Page : 0;
    }

    private DockRenderer Rent(UiDockSnapshot model, string locale) => _cache.Rent(_window, _text, _icons, _slots, model, locale);

    private void CloseFlyout()
    {
        _flyout?.Release();
        _flyout = null;
        _requestedFlyout = null;
    }

    private void PublishRail(DockRenderer rail) => rail.Publish(id => Press(rail.Side, id));

    private void Press(TerminalRailSide side, string id)
    {
        if (!CanInteract()) return;
        var context = _host.Context;
        var nativeBack = context.ScreenId != null && id == ScreenBackButton.ActionIdFor(context.ScreenId) ? _nativeBack : null;
        // Shift is the alternate press: a setting steps backwards and a page button takes its quick choice instead.
        var alternate = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        _host.Docks.Press(side, context, id, alternate, nativeBack);
        _dirty = true;
    }

    private void Select(UiFlyoutIdentity flyout, string id)
    {
        if (!CanInteract()) return;
        _host.Docks.Select(_host.Context, flyout, id);
        _dirty = true;
    }
}
