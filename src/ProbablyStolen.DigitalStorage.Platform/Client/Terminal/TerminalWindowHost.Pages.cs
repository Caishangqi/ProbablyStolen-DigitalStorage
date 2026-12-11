using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

internal partial class TerminalWindowHost
{
    public IUiPreparedPage? Prepare(UiPageSnapshot? current, UiPageSnapshot proposed, object? state)
    {
        if (_window == null || _host == null || _viewHost == null || _subHost == null || _dockRails == null) return null;
        if (proposed.TopScreen is NativeMachinePage native)
            return proposed.RefreshLayout ? PrepareNativeLayout(proposed) : PrepareNative(proposed, native);
        return PrepareCustom(current, proposed, state);
    }

    private IUiPreparedPage? PrepareCustom(UiPageSnapshot? current, UiPageSnapshot proposed, object? state)
    {
        var window = CustomWindow;
        var cache = _dockRails!;
        var transaction = new UiBuildTransaction(proposed.Identity, WriteWarning);
        var previousView = _currentView;
        var previousContainer = _viewContainer;
        var previousPipeline = _pipeline;
        var previousNative = _nativePage;
        var previousTop = TopPage;
        var previousDocks = _docks;
        var previousStaging = previousTop?.Staging ?? _viewStaging;
        var changedView = current == null || current.Terminal != proposed.Terminal;
        var layout = Layout;
        var staleView = !changedView && !_viewLayout.Equals(layout);
        var returning = current != null && current.Screens.Count > proposed.Screens.Count;
        var page = FindPage(proposed.TopScreen);
        var logicalScreen = proposed.TopScreen as SubScreen;
        var newScreen = logicalScreen;
        if (proposed.TopScreen != null && newScreen == null) return null;

        var view = previousView;
        var viewContainer = previousContainer;
        var viewStaging = _viewStaging;
        var pipeline = previousPipeline;
        var position = window.Rect.anchoredPosition;
        var geometry = CaptureGeometry(window);
        var restoreFocus = UiStaging.CaptureFocus(window.Rect);
        // Keep this step last in compensation order, after candidate controls are deactivated.
        transaction.Abandon(restoreFocus);
        transaction.Abandon(geometry);
        UiStaging? windowStaging = null;
        RectTransform? bodyToFit = null;
        var fromHidden = !window.IsVisible;
        try
        {
            if (fromHidden)
            {
                windowStaging = new UiStaging(window.root);
                transaction.Abandon(windowStaging.Remove);
                transaction.Abandon(window.Hide);
                window.root.SetActive(true);
            }
            _building = proposed;
            _buildingScreen = page?.Screen ?? logicalScreen;
            var returnedView = changedView ? null : returning && logicalScreen == null
                ? previousView?.CreateReturnView() : staleView ? previousView?.CreateLayoutView() : null;
            var replaceView = changedView || staleView || returnedView != null;
            int? preparedSpan = null;
            if (replaceView)
            {
                if (returnedView != null) transaction.Abandon(() => TryDispose(returnedView));
                pipeline = _registry.CreateStoragePipeline(WriteDiagnostic);
                transaction.Abandon(pipeline.DetachAll);
                var storedStages = previousPipeline?.StoreState();
                if (storedStages != null) pipeline.RestoreState(storedStages);
                pipeline.Attach(proposed.Terminal.TerminalName);
                _buildingPipeline = pipeline;
                var viewState = proposed.RefreshLayout ? state : changedView ? state : previousView?.StoreState();
                var (container, staging) = CreatePageContainer(_viewHost!, "terminal_view");
                viewContainer = container;
                viewStaging = staging;
                transaction.Abandon(() => UiStaging.Destroy(container.gameObject));
                var candidate = returnedView ?? proposed.Terminal.CreateView(this) as ITerminalView;
                if (candidate == null) { transaction.Dispose(); return null; }
                view = candidate;
                if (returnedView == null) transaction.Abandon(() => TryDispose(candidate));
                var viewHost = _viewHost!;
                if (!viewHost.gameObject.activeSelf)
                {
                    transaction.Abandon(() => viewHost.gameObject.SetActive(false));
                    viewHost.gameObject.SetActive(true);
                }
                if (candidate is PartitionTerminalView) candidate.RestoreState(viewState);
                candidate.Build(container);
                if (candidate is StorageTerminalView storage)
                {
                    preparedSpan = storage.SideSpan;
                    if (proposed.RefreshLayout) storage.PrepareLayoutBody();
                    storage.PrepareState(viewState);
                }
                else if (candidate is not PartitionTerminalView) candidate.RestoreState(viewState);
                if (logicalScreen == null) candidate.Resume();
                bodyToFit = _bodyToFit;
                LayoutRebuilder.ForceRebuildLayoutImmediate(container);
            }
            if (page != null)
            {
                var stalePage = !page.Layout.Equals(layout);
                var refreshed = stalePage ? page.Screen.CreateLayoutPage() : returning ? page.Screen.CreateReturnPage() : null;
                if (stalePage && refreshed == null) { transaction.Dispose(); return null; }
                if (refreshed != null)
                {
                    newScreen = refreshed;
                    _buildingScreen = refreshed;
                    transaction.Abandon(() => TryRun(refreshed.DiscardCandidate, "discard"));
                    page = null;
                }
            }
            if (newScreen != null && page == null)
            {
                // The holder stays active for local measurement, while the candidate does not participate in input.
                var subHost = _subHost!;
                var wasActive = subHost.gameObject.activeSelf;
                if (!wasActive) transaction.Abandon(() => subHost.gameObject.SetActive(false));
                subHost.gameObject.SetActive(true);
                var (container, staging) = CreatePageContainer(subHost, "terminal_screen");
                var entry = new ScreenPage(logicalScreen!, newScreen, container, staging, layout);
                transaction.Abandon(() => UiStaging.Destroy(entry.Container.gameObject));
                if (ReferenceEquals(logicalScreen, newScreen)) transaction.Abandon(() => TryRun(entry.Screen.DiscardCandidate, "discard"));
                page = entry;
                if (!newScreen.Show(entry.Container))
                {
                    transaction.Dispose();
                    if (!proposed.RefreshLayout && !returning && previousTop == null) previousView?.ShowMessage(newScreen.UnavailableKey);
                    return null;
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(entry.Container);
            }

            var span = preparedSpan ?? StorageSpan(pipeline, proposed, layout.Metrics);
            var model = proposed.ProjectDocks(_host!.Docks, preserveFlyout: proposed.RefreshLayout);
            var docks = DockPresentation.Stage(transaction, cache, new CustomWindowSurface(window), _host, proposed,
                model, Text, Icons, layout.Metrics, () => !_closing && ReferenceEquals(window, _window) && window.IsVisible,
                WriteWarning, retryLayout: _slotMetrics.RetryPending);
            transaction.Ready(() =>
            {
                transaction.Apply(() =>
                {
                    var oldBody = previousTop?.Container ?? previousContainer;
                    var nextBody = page?.Container ?? viewContainer!;
                    var active = nextBody.gameObject.activeSelf;
                    var bodyHost = page == null ? _viewHost! : _subHost!;
                    var hostActive = bodyHost.gameObject.activeSelf;
                    var staging = page?.Staging ?? viewStaging!;
                    if (nextBody.GetComponent<LayoutElement>() is { ignoreLayout: true } nextLayout)
                        transaction.Apply(() => nextLayout.ignoreLayout = false, () => { if (nextLayout != null) nextLayout.ignoreLayout = true; });
                    if (!active || !hostActive) transaction.Apply(() =>
                    {
                        staging.Hide();
                        nextBody.gameObject.SetActive(true);
                        bodyHost.gameObject.SetActive(true);
                    }, () =>
                    {
                        if (nextBody != null) nextBody.gameObject.SetActive(active);
                        if (bodyHost != null) bodyHost.gameObject.SetActive(hostActive);
                    });
                    if (oldBody != null && oldBody != nextBody)
                    {
                        var layout = oldBody.GetComponent<LayoutElement>();
                        var ignore = layout.ignoreLayout;
                        transaction.Apply(() => layout.ignoreLayout = true, () => { if (layout != null) layout.ignoreLayout = ignore; });
                    }
                    if (staleView)
                    {
                        _sizedSideSpan = span;
                        window.SetSize(HostWidth, HostHeight);
                        if (bodyToFit != null) FitBodyTo(bodyToFit);
                        if (_sizeBeforeSubScreen.HasValue || page != null) _sizeBeforeSubScreen = window.Rect.sizeDelta;
                        bodyToFit = null;
                    }
                    PrepareSize(page, span, bodyToFit);
                    page?.Screen.FitPrepared();
                    if (proposed.RefreshLayout) window.Rect.anchoredPosition = position;
                    transaction.Apply(() => NativeWindowLayer.SetTerminalDockExtents(window,
                        DockExtent(TerminalRailSide.Left, layout.Metrics), DockExtent(TerminalRailSide.Right, layout.Metrics)),
                        () => NativeWindowLayer.SetTerminalDockExtents(window,
                            DockExtent(TerminalRailSide.Left, _viewLayout.Metrics),
                            DockExtent(TerminalRailSide.Right, _viewLayout.Metrics)));
                    NativeWindowLayer.FitTerminalWindow(window);
                    docks.Measure(model, proposed.RefreshLayout ? previousDocks : null);
                    NativeWindowLayer.RebindTerminalDrag(window);
                    if (oldBody != nextBody && previousStaging != null && previousNative == null)
                        transaction.Apply(previousStaging.Hide, previousStaging.Show);
                    if (previousDocks != null) transaction.Apply(previousDocks.Hide, previousDocks.Publish);
                    transaction.Apply(staging.Show, staging.Hide);
                    transaction.Apply(docks.Publish, docks.Hide);
                    if (windowStaging != null) transaction.Apply(windowStaging.Show, windowStaging.Hide);
                }, geometry);
            }, () =>
            {
                _currentView = view;
                _viewContainer = viewContainer;
                _viewStaging = viewStaging;
                _pipeline = pipeline;
                _layout = layout;
                _docks = docks;
                _nativePage = null;
                for (var index = _pages.Count - 1; index >= 0; index--)
                {
                    var entry = _pages[index];
                    var replacing = page != null && !ReferenceEquals(page, entry) && ReferenceEquals(page.Identity, entry.Identity);
                    if (replacing || !proposed.Screens.Any(screen => ReferenceEquals(screen, entry.Identity))) RemovePage(entry, replacing);
                }
                if (page != null && !_pages.Contains(page))
                {
                    _pages.Add(page);
                    page.Screen.Publish();
                }
                if (replaceView)
                {
                    _viewLayout = layout;
                    if (proposed.RefreshLayout) view?.Publish();
                    TryDispose(previousView);
                    if (previousPipeline != null) TryRun(previousPipeline.DetachAll, "detach_pipeline");
                    if (previousContainer != null) UiStaging.Destroy(previousContainer.gameObject);
                    if (!proposed.RefreshLayout) view?.Publish();
                    if (page != null && view != null) TryRun(view.Suspend, "cover");
                }
                else if (current?.TopScreen == null && page != null && view != null) TryRun(view.Suspend, "cover");
                if (previousTop != null && previousTop != page && _pages.Contains(previousTop)) TryRun(previousTop.Screen.OnCovered, "cover");
                foreach (var entry in _pages) entry.Container.gameObject.SetActive(ReferenceEquals(entry, page));
                viewContainer!.gameObject.SetActive(page == null);
                _viewHost!.gameObject.SetActive(page == null);
                _subHost!.gameObject.SetActive(page != null);
                if (previousNative != null) TryRun(() => RetireNative(previousNative), "native_close");
                if (fromHidden || current == null) NativeWindowLayer.FocusTerminalWindow(window);
                windowStaging?.Remove();
            });
            return transaction;
        }
        catch
        {
            transaction.Dispose();
            throw;
        }
        finally
        {
            _building = null;
            _buildingScreen = null;
            _buildingPipeline = null;
            _bodyToFit = null;
        }
    }

    private static int StorageSpan(StoragePresentationPipeline? pipeline, UiPageSnapshot page, UiMetricsSnapshot metrics) =>
        pipeline == null ? 0 : StorageSidePanels.Span(StorageSidePanels.Active(pipeline, page.Context), metrics);

    private IUiPreparedPage? PrepareNativeLayout(UiPageSnapshot proposed)
    {
        if (_nativePage is not { } page || !page.Window.CanUse(Terminal)) return null;
        var window = page.Window;
        var layout = Layout;
        return DockPresentation.StageLayout(_dockRails!, new NativeWindowSurface(window), _host!, proposed, Text, Icons, layout.Metrics,
            () => !_closing && ReferenceEquals(_nativePage, page) && window.CanUse(Terminal) && window.IsVisible(),
            WriteWarning, page.RequestBack, _docks, _slotMetrics.RetryPending, docks => (_layout, _docks) = (layout, docks));
    }

    private IUiPreparedPage? PrepareNative(UiPageSnapshot proposed, NativeMachinePage screen)
    {
        var page = NativeMachinePageHost.Prepare(Terminal, screen, BackFromNativeScreen, CloseIfOpen, WriteWarning);
        if (page == null)
        {
            const string key = "terminal_modules_unavailable";
            if (TopPage == null && _currentView != null) _currentView.ShowMessage(key);
            else Icons.ShowUnavailable(Text, key);
            return null;
        }
        var window = CustomWindow;
        var previousDocks = _docks;
        var transaction = new UiBuildTransaction(proposed.Identity, WriteWarning);
        transaction.Abandon(page.Dispose);
        try
        {
            var native = page.Window;
            var restoreFocus = UiStaging.CaptureFocus(window.Rect, native.rectTransform);
            transaction.Abandon(restoreFocus);
            var models = proposed.ProjectDocks(_host!.Docks);
            var docks = DockPresentation.Stage(transaction, _dockRails!, new NativeWindowSurface(native), _host!, proposed,
                models, Text, Icons, Metrics, () => !_closing && ReferenceEquals(_nativePage, page) && native.CanUse(Terminal) && native.IsVisible(),
                WriteWarning, page.RequestBack, retryLayout: _slotMetrics.RetryPending);
            UiStaging? staging = null;
            transaction.Ready(() =>
            {
                var visible = native.IsVisible();
                var restore = native.CapturePresentation();
                staging = new UiStaging(native.handler.gameObject);
                transaction.Abandon(staging.Remove);
                transaction.Apply(() =>
                {
                    page.Apply();
                    page.Show();
                    docks.Measure(models);
                }, () =>
                {
                    if (native.handler == null || !native.IsCurrentSession) return;
                    if (!visible && native.IsVisible()) native.HidePresentation();
                    restore();
                });
                if (previousDocks != null) transaction.Apply(previousDocks.Hide, previousDocks.Publish);
                transaction.Apply(docks.Publish, docks.Hide);
                transaction.Apply(staging.Show, staging.Hide);
            }, () =>
            {
                _nativePage = page;
                _docks = docks;
                if (TopPage is { } covered) TryRun(covered.Screen.OnCovered, "cover");
                else if (_currentView != null) TryRun(_currentView.Suspend, "cover");
                window.Hide();
                staging?.Remove();
            });
            return transaction;
        }
        catch
        {
            transaction.Dispose();
            throw;
        }
    }

    private bool BackFromNativeScreen()
    {
        if (_nativePage == null || !SessionIsCurrent() || !_nativePage.Window.CanUse(Terminal)) return false;
        var previous = _host?.TopScreen;
        _host?.PopScreen();
        return previous != null && !ReferenceEquals(previous, _host?.TopScreen);
    }

    private static void RetireNative(NativeMachinePageHost page)
    {
        if (page.DeferRetirementForBack()) return;
        page.Dispose();
        var window = page.Window;
        if (window.handler == null) return;
        if (window.IsVisible()) window.HidePresentation();
        window.RestoreInitialPanels();
    }

    private Action CaptureGeometry(CustomUIWindow window)
    {
        var size = window.Rect.sizeDelta;
        var position = window.Rect.anchoredPosition;
        var scale = window.Rect.localScale;
        var keptSize = _sizeBeforeSubScreen;
        var keptPosition = _positionBeforeSubScreen;
        var span = _sizedSideSpan;
        return () =>
        {
            if (!ReferenceEquals(window, _window) || !window.IsAlive) return;
            (_sizeBeforeSubScreen, _positionBeforeSubScreen, _sizedSideSpan) = (keptSize, keptPosition, span);
            window.SetSize(size.x, size.y);
            window.Rect.anchoredPosition = position;
            window.Rect.localScale = scale;
            LayoutRebuilder.ForceRebuildLayoutImmediate(window.Rect);
        };
    }

    private void PrepareSize(ScreenPage? page, int span, RectTransform? bodyToFit)
    {
        var window = CustomWindow;
        if (page == null)
        {
            if (_sizeBeforeSubScreen is { } size) window.SetSize(size.x, size.y);
            if (_positionBeforeSubScreen is { } position) window.Rect.anchoredPosition = position;
            _sizeBeforeSubScreen = null;
            _positionBeforeSubScreen = null;
            var delta = span - _sizedSideSpan;
            _sizedSideSpan = span;
            window.SetSize(window.Rect.sizeDelta.x + delta, window.Rect.sizeDelta.y);
            if (bodyToFit != null) FitBodyTo(bodyToFit);
            LayoutRebuilder.ForceRebuildLayoutImmediate(window.Rect);
        }
        else
        {
            _positionBeforeSubScreen ??= window.Rect.anchoredPosition;
            FitSubScreen(page);
        }
    }

}
