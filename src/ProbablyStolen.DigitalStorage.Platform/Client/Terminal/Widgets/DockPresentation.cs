using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>Owns both projected rails and replaces them together for the current page.</summary>
internal sealed class DockPresentation : MonoBehaviour
{
    private readonly List<RaycastResult> _hits = new();
    private List<DockRenderer> _views = new();
    private UiSurface _window = null!;
    private TerminalHost _host = null!;
    private ModText _text = null!;
    private ButtonIcons _icons = null!;
    private UiMetricsSnapshot _slots = null!;
    private UiPageSnapshot _page = null!;
    private IReadOnlyList<UiDockSnapshot> _models = null!;
    private Func<bool> _visible = null!;
    private Action<string> _diagnostic = null!;
    private Action? _nativeBack;
    private Action? _retryLayout;
    private DockPresentation? _previous;
    private bool _dirty;
    private float _nextContentRefresh;
    private UiFlyoutIdentity? _pagedFlyout;
    private int _requestedFlyoutPage;

    internal static DockPresentation Stage(UiSurface window, TerminalHost host, UiPageSnapshot page,
        IReadOnlyList<UiDockSnapshot> models, ModText text, ButtonIcons icons, UiMetricsSnapshot slots,
        Func<bool> visible, Action<string> diagnostic, Action? nativeBack = null, DockPresentation? previous = null,
        Action? retryLayout = null)
    {
        var root = new GameObject("terminal_dock_presentation");
        try
        {
            root.transform.SetParent(window.Rect, false);
            var docks = root.AddComponent<DockPresentation>();
            docks.enabled = false;
            (docks._window, docks._host, docks._page, docks._models) = (window, host, page, models);
            (docks._text, docks._icons, docks._slots) = (text, icons, slots);
            (docks._visible, docks._diagnostic, docks._nativeBack) = (visible, diagnostic, nativeBack);
            (docks._previous, docks._retryLayout) = (previous, retryLayout);
            return docks;
        }
        catch
        {
            UiStaging.Destroy(root);
            throw;
        }
    }

    internal static IUiPreparedPage StageLayout(UiSurface window, TerminalHost host, UiPageSnapshot page, ModText text,
        ButtonIcons icons, UiMetricsSnapshot metrics, Func<bool> visible, Action<string> diagnostic, Action? nativeBack,
        DockPresentation? previous, Action retry, Action<DockPresentation> complete)
    {
        var transaction = new UiBuildTransaction(page.Identity, diagnostic);
        try
        {
            var docks = Stage(window, host, page, page.ProjectDocks(host.Docks, preserveFlyout: true), text, icons,
                metrics, visible, diagnostic, nativeBack, previous, retry);
            transaction.Own(docks.Release);
            docks.Prepare();
            transaction.Ready(() =>
            {
                var position = window.Rect.localPosition;
                transaction.Apply(docks.Measure, () => { if (window.Rect != null) window.Rect.localPosition = position; });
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

    internal void Prepare() => _views = CreateViews(_models);

    internal void Measure()
    {
        Measure(_views);
    }

    internal void Publish()
    {
        foreach (var view in _views) view.Publish();
        enabled = true;
    }

    internal void Hide()
    {
        enabled = false;
        foreach (var view in _views) view.Hide();
    }

    internal void Release()
    {
        enabled = false;
        Release(_views);
        _views.Clear();
        UiStaging.Destroy(gameObject);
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
        if (_views.Exists(view => ReferenceEquals(view.Model.Flyout?.Identity, open) && view.ContainsFlyoutOrTrigger(target))) return;
        _host.Docks.CloseFlyout();
        foreach (var view in _views) view.CloseFlyout();
        _dirty = true;
    }

    private void LateUpdate()
    {
        if (!CanInteract()) return;
        _retryLayout?.Invoke();
        if (!CanInteract()) return;
        if (!DockRefreshPolicy.CanRefresh(Input.GetMouseButton(0) || Input.GetMouseButton(1)))
        {
            foreach (var view in _views) view.Anchor();
            return;
        }
        foreach (var view in _views) view.Layout(fit: false);
        var periodic = _host.Docks.HasContentActions && Time.unscaledTime >= _nextContentRefresh;
        var moved = _views.Exists(view => view.ViewportChanged);
        var missingFlyout = _host.Docks.OpenFlyout != null && !_views.Exists(view => view.HasFlyout);
        if (!_dirty && !periodic && !moved && !missingFlyout) return;
        _dirty = false;
        _nextContentRefresh = Time.unscaledTime + 0.2f;
        var previousLayout = _previous;
        _previous = null;
        try
        {
            var page = _host.ReadPage();
            if (page == null || !page.Identity.Equals(_page.Identity)) return;
            var models = page.ProjectDocks(_host.Docks, preserveFlyout: true);
            if (!moved && _pagedFlyout == null && SamePresentation(_models, models))
            {
                CloseUnavailableFlyout();
                return;
            }
            _previous = previousLayout;
            var candidates = CreateViews(models);
            var previousPosition = _window.Rect.localPosition;
            try
            {
                Measure(candidates);
                if (!CanInteract()) { Release(candidates); return; }
                foreach (var candidate in candidates) candidate.Publish();
            }
            catch
            {
                if (_window.Rect != null) _window.Rect.localPosition = previousPosition;
                Release(candidates);
                throw;
            }
            Release(_views);
            (_models, _views) = (models, candidates);
            _pagedFlyout = null;
            CloseUnavailableFlyout();
        }
        catch (Exception error)
        {
            _previous = previousLayout;
            _diagnostic($"terminal_dock refresh=failed error={error.GetType().Name}: {error.Message}");
        }
    }

    private List<DockRenderer> CreateViews(IReadOnlyList<UiDockSnapshot> models)
    {
        var candidates = new List<DockRenderer>();
        try
        {
            foreach (var model in models)
                candidates.Add(new DockRenderer(_window, _text, _icons, _slots, model, id => Press(model, id)));
            return candidates;
        }
        catch
        {
            Release(candidates);
            throw;
        }
    }

    private void Measure(List<DockRenderer> candidates)
    {
        foreach (var candidate in candidates) candidate.Layout(fit: true);
        foreach (var candidate in candidates)
        {
            var model = candidate.Model;
            if (model.Flyout is not { } flyout) continue;
            var identity = flyout.Identity;
            var page = (_previous ?? this).FlyoutPage(identity);
            candidate.PrepareFlyout(page, id => Select(identity, id), requested =>
            {
                if (!CanInteract() || !ReferenceEquals(identity, _host.Docks.OpenFlyout)) return;
                _pagedFlyout = identity;
                _requestedFlyoutPage = requested;
                _dirty = true;
            });
        }
    }

    private int FlyoutPage(UiFlyoutIdentity identity) => ReferenceEquals(identity, _pagedFlyout) ? _requestedFlyoutPage :
        _views.Find(view => ReferenceEquals(view.Model.Flyout?.Identity, identity))?.FlyoutPage ?? 0;

    private void Press(UiDockSnapshot model, string id)
    {
        if (!CanInteract()) return;
        var context = _host.Context;
        var nativeBack = context.ScreenId != null && id == ScreenBackButton.ActionIdFor(context.ScreenId) ? _nativeBack : null;
        _host.Docks.Press(model.Side, context, id, false, nativeBack);
        _dirty = true;
    }

    private void Select(UiFlyoutIdentity flyout, string id)
    {
        if (!CanInteract()) return;
        _host.Docks.Select(_host.Context, flyout, id);
        _dirty = true;
    }

    private void CloseUnavailableFlyout()
    {
        if (_host.Docks.OpenFlyout == null || _views.Exists(view => view.HasFlyout)) return;
        _host.Docks.CloseFlyout();
        _dirty = true;
    }

    private static bool SamePresentation(IReadOnlyList<UiDockSnapshot> old, IReadOnlyList<UiDockSnapshot> next)
    {
        if (old.Count != next.Count) return false;
        for (var index = 0; index < old.Count; index++)
            if (!old[index].SamePresentation(next[index])) return false;
        return true;
    }

    private static void Release(List<DockRenderer> views)
    {
        foreach (var view in views) view.Release();
    }
}
