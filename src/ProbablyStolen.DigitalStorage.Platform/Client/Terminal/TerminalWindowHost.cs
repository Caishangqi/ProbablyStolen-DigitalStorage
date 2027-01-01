using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>
/// Owns the terminal's Unity window. The active view, stacked pages and sidebars share its lifetime and input layer.
/// </summary>
internal partial class TerminalWindowHost : ITerminalPagePresenter, ITerminalViewHost, IUiLayoutWindow
{
    internal const string WindowId = "digital_storage_terminal_storage";
    protected readonly ButtonIcons Icons;
    private readonly TerminalRegistry _registry;
    private readonly Func<bool> _testViewEnabled;
    private readonly Action<GameItem, GameInventory, SlotMarker> _modulesChanged;
    private readonly CategoryLog _log;
    private readonly Func<IReadOnlyCollection<string>>? _moduleIdentifiers;
    private readonly Func<Action<NetworkChanged>, IDisposable>? _subscribeNetwork;
    private readonly UiMetricsService _slotMetrics;
    private (TerminalSize Size, UiMetricsSnapshot Metrics, int Rows) _layout =
        (TerminalSize.Tall, UiMetricsSnapshot.Default, TerminalWindowMetrics.Rows);
    private (TerminalSize Size, UiMetricsSnapshot Metrics, int Rows)? _candidateLayout;
    private (TerminalSize Size, UiMetricsSnapshot Metrics, int Rows) _viewLayout;
    private (TerminalSize Size, UiMetricsSnapshot Metrics, int Rows) Layout => _candidateLayout ?? _layout;
    private TerminalDiagnostics? _diagnostics;
    private GameItem? _terminal;
    private CustomUIWindow? _window;
    private TreeNodeRender? _shield;
    private PlayerStore? _session;
    private RectTransform? _viewHost;
    private RectTransform? _subHost;
    private DockRailCache? _dockRails;
    private DockPresentation? _docks;
    private readonly List<ScreenPage> _pages = new();
    private TerminalHost? _host;
    private NativeMachinePageHost? _nativePage;
    private RectTransform? _viewContainer;
    private UiStaging? _viewStaging;
    private UiPageSnapshot? _building;
    private SubScreen? _buildingScreen;
    private StoragePresentationPipeline? _buildingPipeline;
    private RectTransform? _bodyToFit;
    private ITerminalView? _currentView;
    // The left column width the window size includes; the window is built for the view shown at that time.
    private int _sizedSideSpan;
    private GameGridInventory? _bay;
    private IDisposable? _configSubscription;
    private Vector2? _sizeBeforeSubScreen;
    private Vector2? _positionBeforeSubScreen;
    private bool _closing;
    private StoragePresentationPipeline? _pipeline;

    internal TerminalWindowHost(TerminalRegistry registry, StorageTerminalServices storage, ITerminalViewSettings settings,
        Func<bool> testViewEnabled, ButtonIcons icons, UiMetricsService slotMetrics) : this(registry, storage.Text, settings,
        testViewEnabled, storage.Log, null, icons, slotMetrics, storage.SubscribeNetwork)
    {
    }

    internal TerminalWindowHost(TerminalRegistry registry, ModText text, ITerminalViewSettings settings,
        Func<bool> testViewEnabled, CategoryLog log,
        Func<IReadOnlyCollection<string>>? installedModules, ButtonIcons icons, UiMetricsService slotMetrics,
        Func<Action<NetworkChanged>, IDisposable>? subscribeNetwork = null)
    {
        Icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _slotMetrics = slotMetrics ?? throw new ArgumentNullException(nameof(slotMetrics));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _ = settings ?? throw new ArgumentNullException(nameof(settings));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _testViewEnabled = testViewEnabled ?? throw new ArgumentNullException(nameof(testViewEnabled));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _moduleIdentifiers = installedModules;
        _subscribeNetwork = subscribeNetwork;
        _modulesChanged = (_, _, _) => OnModulesChanged();
    }

    internal ModText Text => _text;

    /// <summary>The button icons of this window, for pages that add icon buttons.</summary>
    internal ButtonIcons ButtonIcons => Icons;

    /// <summary>The measurements of the active presentation or the candidate being built.</summary>
    internal UiMetricsSnapshot Metrics => Layout.Metrics;

    protected int Rows => Layout.Rows;

    /// <summary>The shared slot measurements, for the page that changes them.</summary>
    internal UiMetricsService UiMetricsService => _slotMetrics;

    private readonly ModText _text;

    /// <summary>The terminal item this window belongs to.</summary>
    internal GameItem Terminal => _terminal ?? throw new InvalidOperationException("The window is not attached.");

    /// <summary>The open custom window.</summary>
    internal CustomUIWindow CustomWindow => _window ?? throw new InvalidOperationException("The window is closed.");

    internal bool IsHostClosing => _closing;

    internal TreeNodeRender InputShield => _shield ?? throw new InvalidOperationException("The host input shield is unavailable.");

    CustomUIWindow ITerminalViewHost.Window => CustomWindow;

    TreeNodeRender? ITerminalViewHost.Shield => _shield;

    TerminalDiagnostics? ITerminalViewHost.Diagnostics => _diagnostics;

    int ITerminalViewHost.Rows => Rows;

    UiMetricsSnapshot ITerminalViewHost.Metrics => Metrics;

    ButtonIcons ITerminalViewHost.Icons => Icons;

    bool ITerminalViewHost.IsCurrentSession() => IsCurrentSession();

    /// <summary>
    /// The storage stages of this window, created once from the frozen registry. Stages attach when a view in their
    /// scope is shown and detach when the window closes.
    /// </summary>
    internal StoragePresentationPipeline StoragePipeline => _buildingPipeline ?? (_pipeline ??= _registry.CreateStoragePipeline(WriteDiagnostic));

    StoragePresentationPipeline ITerminalViewHost.Pipeline => StoragePipeline;

    IReadOnlyList<string> ITerminalViewHost.KeyTypeControls(KeyType type) => _registry.KeyTypeControls(type);

    TerminalContext? ITerminalViewHost.Context => CurrentContext;

    /// <summary>A fresh context of the window, or null while it is not open.</summary>
    internal TerminalContext? CurrentContext => _building?.Context ?? _host?.Context;

    /// <summary>Writes a trace of the window, at the interface log's verbose level.</summary>
    internal void WriteDiagnostic(string message) => _log.Verbose("terminal_trace", message);

    /// <summary>Writes a window problem a player may need to report.</summary>
    internal void WriteWarning(string message) => _log.Warning("terminal_warning", message);

    protected virtual string HostWindowId => WindowId;

    protected virtual string HostTitleKey => "terminal_storage_title";

    protected virtual bool UsesPartitionSize => false;

    TerminalSize IUiLayoutWindow.PresentedSize => Layout.Size;

    UiBuildContext IUiLayoutWindow.LayoutIdentity => _host?.ReadPage()?.Identity ?? default;

    bool IUiLayoutWindow.CanRefreshLayoutNow => CanRefreshLayoutNow();

    private bool CanRefreshLayoutNow()
    {
        if (!IsLayoutSessionCurrent || _window == null || !IsOpen || _candidateLayout != null ||
            Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2) ||
            ItemMouseDragHandler.current?.IsDraggingItem == true || ItemMultiSelectHandler.current?.IsGroupDragging == true ||
            _currentView is StorageTerminalView { IsBuildingBody: true } ||
            _currentView?.HasLayoutGesture == true || TopPage?.Screen.HasLayoutGesture == true ||
            TopPage?.Screen.HasTransientInteraction == true) return false;
        var selected = EventSystem.current?.currentSelectedGameObject;
        return selected == null || !selected.transform.IsChildOf(_window.Rect) ||
            selected.GetComponent<TMP_InputField>() is not { isFocused: true };
    }

    bool IUiLayoutWindow.UsesPartitionSize => UsesPartitionSize;

    protected virtual int HostHeight => TerminalWindowMetrics.GetHeight(Metrics, Rows);

    protected virtual float HostWidth => TerminalWindowMetrics.GetWidth(Metrics, _sizedSideSpan);

    private int CurrentSideSpan => _pipeline == null ? 0
        : StorageSidePanels.Span(StorageSidePanels.Active(_pipeline, CurrentContext), Metrics);

    protected virtual GameItem? PositionOwner => _terminal;

    protected virtual ICurrentTerminalStore CreateCurrentTerminalStore() => new TerminalTags(Terminal);

    protected virtual ITerminalFeatureData CreateFeatureData() => new TerminalFeatureData(Terminal, IsCurrentSession);

    protected virtual string HostLayerId => "digital_storage_terminal_viewport";

    protected virtual string HostShieldId => "terminal_native_input_shield";

    protected virtual bool EndDomainSessionOnClose => true;

    protected bool HasCurrentView => _currentView != null;

    protected bool HasOpenActionGroup => _host?.Docks.HasOpenActionGroup == true;

    protected virtual void OnHostOpened()
    {
    }

    protected virtual void OnHostClosed(bool actualClose)
    {
    }

    protected virtual void SubscribeHostSources() => SubscribeSources();

    bool ITerminalPagePresenter.IsSessionCurrent => !_closing && SessionIsCurrent();

    protected virtual bool SessionIsCurrent() => _session != null &&
        ReferenceEquals(_session, PlayerStore.Instance) && !SaveManager.IsDecoding;

    internal GameItem? FindDisplayedSample(ProbablyStolen.DigitalStorage.Api.Stacks.ItemKey key) =>
        (_currentView as StorageTerminalView)?.FindPresentationSample(key);

    internal virtual ITerminalView CreateStorageView() => throw new InvalidOperationException("This window has no storage view.");

    /// <summary>Opens a page above the view or the top page.</summary>
    internal bool PushScreen(SubScreen screen)
    {
        _host?.PushScreen(screen);
        return IsTopScreen(screen);
    }

    /// <summary>Returns one page, as the back button does.</summary>
    internal void PopScreen() => _host?.PopScreen();

    /// <summary>Gets whether any page covers the view.</summary>
    internal bool InSubScreen => _host?.InSubScreen == true;

    /// <summary>Gets whether the left dock holds the back button of a screen.</summary>
    internal bool HasDockedBack(string screenId) => ScreenBackButton.IsRegistered(_registry, screenId);

    internal SubScreen? CurrentScreen => _building != null ? _buildingScreen : FindPage(_host?.TopScreen)?.Screen;

    /// <summary>Gets whether <paramref name="screen"/> is the page on top.</summary>
    internal bool IsTopScreen(SubScreen screen) => ReferenceEquals(FindPage(_host?.TopScreen)?.Screen, screen);

    /// <summary>Makes this window the one that opens for the terminal, in place of its native machinery window.</summary>
    internal void Attach(GameItem terminal)
    {
        _terminal = terminal ?? throw new ArgumentNullException(nameof(terminal));
        TerminalOpenRouter.Register(terminal, this);
        var native = terminal.contentWindow;
        void RedirectOpen()
        {
            if (!TerminalOpenRouter.IsRegistered(terminal)) return;
            if (native is MachinePixelWindow machine && (NativeMachinePageHost.IsPage(machine) || !machine.CanUse(terminal))) return;
            // Reached when the native window was shown without the patched OpenContentAction, for example by a
            // direct Show call (OverlayHandler.ShowInventory) or when the patch is missing. Show has already
            // finished, so hiding here still flashes for one frame.
            try
            {
                Open();
                if (IsOpen) native.Hide();
            }
            catch (Exception error)
            {
                // Show is still running; keep the native window so the click still opens something.
                WriteWarning($"terminal window failed to open ({error.GetType().Name}); native window kept");
            }
        }
        native.openCallback += RedirectOpen;
        if (native is MachinePixelWindow itemWindow)
            itemWindow.ModUiDisabled += () =>
            {
                native.openCallback -= RedirectOpen;
                TerminalOpenRouter.Unregister(terminal);
                CloseIfOpen();
            };
    }

    /// <summary>Toggles the window as a native container does on a double click.</summary>
    internal void Toggle()
    {
        if (IsOpen) CloseIfOpen();
        else Open();
    }

    internal bool IsOpen => _host?.HasPublishedPage == true &&
        _window is { IsAlive: true } && (_window.IsVisible || _nativePage != null);

    internal void CloseIfOpen()
    {
        if (_window is { IsAlive: true } window) window.Close();
    }

    internal static void CloseCurrent() => CustomUIManager.Instance?.CloseWindow(WindowId);

    internal virtual void Open()
    {
        if (_closing || CustomUIManager.Instance == null || StoredItemVisibility.IsStoredInventory(PositionOwner?.parentInventory)) return;
        if (!Icons.Ready || !_registry.IsFrozen)
        {
            Icons.ShowUnavailable(Text);
            return;
        }
        if (_window != null && _window.IsAlive && _host != null)
        {
            if (!_host.HasPublishedPage || !IsCurrentSession()) return;
            if (_nativePage is { } native)
            {
                if (native.Window.CanUse(Terminal)) native.Window.ToFront();
                else CloseIfOpen();
            }
            else
            {
                _window.Show();
                NativeWindowLayer.FocusTerminalWindow(_window);
            }
            return;
        }

        if (_window != null || _host != null) ClearControls();
        Build();
        if (_window == null || _host == null)
        {
            OnHostClosed(actualClose: true);
            return;
        }
        _session = PlayerStore.Instance;
        _window.root.AddComponent<TerminalInventoryRefreshHandler>().Initialize(() => { IsCurrentSession(); });
        SubscribeHostSources();
        var window = _window;
        var staging = new UiStaging(window.root);
        try
        {
            window.root.SetActive(true);
            if (!_host.Open())
            {
                window.Close();
                return;
            }
            OnHostOpened();
            if (!ReferenceEquals(window, _window)) return;
        }
        finally { staging.Remove(); }
    }

    private void Build()
    {
        _diagnostics = new TerminalDiagnostics(() => _log.IsEnabled(LogVerbosity.Verbose),
            message => _log.Verbose("terminal_interaction", message));
        var metrics = _slotMetrics.Refresh();
        var size = _slotMetrics.ReadSize(this);
        _layout = (size, metrics, _slotMetrics.ResolveRows(size, metrics));
        _viewLayout = _layout;
        var window = CustomWindowFrame.Create(HostWindowId, Text.Get(HostTitleKey), style: CustomUIManager.Style.Machinery);
        if (window == null) return;

        _sizedSideSpan = CurrentSideSpan;
        CustomWindowFrame.EnableDrag(window);
        window.closeOnEscape = false;
        window.SetSize(HostWidth, HostHeight);
        window.onClose = ClearControls;
        var controls = new UiComposition(window, window.ContentRoot);
        _viewHost = controls.BeginColumn(spacing: 0f);
        _viewHost.name = "view_host";
        controls.End();
        _subHost = controls.BeginColumn(spacing: 0f);
        _subHost.name = "sub_screen_host";
        controls.End();

        window.Hide();
        _window = window;
        _dockRails = new DockRailCache();
        _subHost.gameObject.AddComponent<SubScreenFitWatcher>().Initialize(_subHost, FitSubScreen, TryRefreshScreenContent);
        UiPointerPress.Attach(window.root);
        _subHost.gameObject.SetActive(false);
        AttachToNativeWindowLayer();
        WindowPositionMemory.Restore(PositionOwner, _window);
        WindowPositionMemory.Track(PositionOwner, _window);
        _shield = NativeWindowLayer.AttachInputShield(_window, HostShieldId);
        NativeWindowLayer.RestrictTerminalDrag(_window, _shield, IsWindowMoveArea);
        _diagnostics.Record("input_shield", "native_node=true placement_target=false bounds=window");

        var handler = new UniversalTerminalHandler(_registry, CreateCurrentTerminalStore(), WriteDiagnostic);
        var docks = new UiDockModel(_registry, handler, WriteWarning);
        _host = new TerminalHost(_registry, handler, docks, this, InstalledModules, _testViewEnabled, WriteDiagnostic, this,
            CreateFeatureData(), screen => FindPage(screen)?.Screen.CanReveal != false, size,
            (next, save) => _slotMetrics.SetViewSize(this, next, save));
        _slotMetrics.Register(this);
    }

    internal bool IsWindowMoveArea(Vector2 point)
    {
        if (_window == null || _window.frame == null) return false;
        var canvas = _window.root.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var close = _window.frame.closeButton;
        if (close != null && RectTransformUtility.RectangleContainsScreenPoint(close.transform as RectTransform, point, camera))
            return false;
        var header = _window.frame.titleText?.transform.parent as RectTransform;
        if (header != null && RectTransformUtility.RectangleContainsScreenPoint(header, point, camera)) return true;
        var image = _window.root.GetComponent<Image>();
        if (image == null || image.sprite == null || image.type != Image.Type.Sliced ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(_window.Rect, point, camera, out var local)) return false;
        var rect = _window.Rect.rect;
        if (!rect.Contains(local)) return false;
        var border = image.sprite.border / image.pixelsPerUnit;
        return local.x < rect.xMin + border.x || local.x > rect.xMax - border.z ||
            local.y < rect.yMin + border.y || local.y > rect.yMax - border.w;
    }

    /// <summary>The back key returns one page first; only over the view does it close the window.</summary>
    private bool Back()
    {
        if (TopPage?.Screen is ITerminalBackHandler screenBack && screenBack.HandleBack()) return true;
        if (TopPage == null && !InSubScreen && _currentView is ITerminalBackHandler viewBack && viewBack.HandleBack()) return true;
        if (_host?.HandleBack() == true) return true;
        if (!_registry.AllowsFinalBackClose()) return false;
        _window?.Close();
        return true;
    }

    private void AttachToNativeWindowLayer()
    {
        var native = RenderHandler.current;
        if (_window == null || native == null || native.windowRoot == null)
        {
            _diagnostics?.Record("layer_unavailable", "native_window_root=false");
            return;
        }

        // Raised, so the terminal and native windows share one layer and order by focus like native windows do. The
        // registered docks count as part of the window when it is fitted into the viewport, so they never end up off
        // screen sideways.
        if (NativeWindowLayer.Attach(_window, HostLayerId, Back, _diagnostics, raised: true,
                leftExtent: DockExtent(TerminalRailSide.Left), rightExtent: DockExtent(TerminalRailSide.Right)) == null) return;
        _diagnostics?.Record("drag_rebound", "native_canvas=true parent=private_viewport clamp=window_and_dock focus=viewport");
    }

    private bool IsLayoutSessionCurrent => _host != null && _window != null && !_closing && SessionIsCurrent();

    bool IUiLayoutWindow.IsLayoutSessionCurrent => IsLayoutSessionCurrent;

    bool IUiLayoutWindow.TryRefreshLayout(TerminalSize size, UiMetricsSnapshot metrics, Action? save)
    {
        if (!IsLayoutSessionCurrent || _host == null) return false;
        if (!_host.HasPublishedPage) return false;
        var layout = (size, metrics, _slotMetrics.ResolveRows(size, metrics));
        if (_layout.Equals(layout))
        {
            save?.Invoke();
            return true;
        }
        // Native and synthetic slot gestures can outlive the pointer event that released the button.
        if (!CanRefreshLayoutNow()) return false;
        _candidateLayout = layout;
        try { return _host.RefreshLayout(size, metrics, save); }
        finally { _candidateLayout = null; }
    }

    protected virtual void SubscribeSources()
    {
        _configSubscription?.Dispose();
        // The settings panel can switch the test view or change the sort while the window is open.
        _configSubscription = _subscribeNetwork == null ? null : _subscribeNetwork(change =>
        {
            if (change.Reason == NetworkChangeReason.ConfigChanged && IsCurrentSession()) _host?.Invalidate();
        });
        if (_terminal != null && MachineHelper.GetModuleInv(_terminal) is { } bay)
        {
            _bay = bay;
            _bay.onSlotAddItemEndFunc += _modulesChanged;
            _bay.onSlotRemoveItemEndFunc += _modulesChanged;
        }
        else
        {
            _diagnostics?.Record("module_bay", "subscribed=false reason=bay_not_found");
            if (_terminal != null && _moduleIdentifiers == null)
                WriteWarning($"module bay not found item={_terminal.identifier}; installed modules have no effect");
        }
    }

    private void OnModulesChanged()
    {
        if (_window == null || _closing || !IsCurrentSession()) return;
        _pipeline?.Invalidate();
        _buildingPipeline?.Invalidate();
        _host?.Invalidate();
    }

    private IReadOnlyCollection<string> InstalledModules()
    {
        if (_moduleIdentifiers != null) return _moduleIdentifiers();
        try
        {
            return _bay == null
                ? Array.Empty<string>()
                : _bay.childItems.Where(item => item != null && !string.IsNullOrEmpty(item.identifier))
                    .Select(item => item.identifier).ToArray();
        }
        catch (Exception error)
        {
            _diagnostics?.Record("module_bay", $"read=failed error={error.GetType().Name}");
            return Array.Empty<string>();
        }
    }

    /// <inheritdoc />
    public object? StoreState() => _currentView?.StoreState();

    /// <summary>
    /// Resizes the window so a machine body fits; the docks stay outside the frame. Layout measures only active objects,
    /// so this runs while the window is visible.
    /// </summary>
    internal void FitBodyTo(RectTransform content)
    {
        if (_building != null) { _bodyToFit = content; return; }
        var window = CustomWindow;
        if (!content.gameObject.activeInHierarchy) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate(window.Rect);
        var chrome = window.Rect.rect.size - window.ContentRoot.rect.size;
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        window.SetSize(LayoutUtility.GetPreferredWidth(content) + chrome.x, LayoutUtility.GetPreferredHeight(content) + chrome.y);
        LayoutRebuilder.ForceRebuildLayoutImmediate(window.Rect);
    }

    /// <inheritdoc />
    public IReadOnlyList<DisplayEntry> Selection => _currentView?.Selection ?? Array.Empty<DisplayEntry>();

    /// <inheritdoc />
    public void ClearSelection() => _currentView?.ClearSelection();

    /// <inheritdoc />
    public void ShowMessage(string textKey) => _currentView?.ShowMessage(textKey);

    internal void RefreshScreenContent(SubScreen screen)
    {
        if (IsTopScreen(screen) && TopPage is { } page) page.RefreshRequested = true;
    }

    private bool TryRefreshScreenContent()
    {
        var window = _window;
        var current = TopPage;
        if (window == null || current == null || !current.RefreshRequested || Time.unscaledTime < current.RetryAt ||
            _subHost == null || _host is not { } host || !IsTopScreen(current.Screen) ||
            !window.IsVisible || _closing || _building != null || current.Screen.HasLayoutGesture ||
            current.Screen.HasTransientInteraction || IsContentPress(current.Container) ||
            UiPointerPress.HasFocusedInput(current.Container)) return false;

        var identity = host.ReadPage()?.Identity ?? default;
        if (!host.IsCurrentPage(identity)) return false;
        using var transaction = new UiBuildTransaction(identity, WriteWarning);
        transaction.Abandon(UiStaging.CaptureFocus(window.Rect));
        try
        {
            var candidate = current.Screen.CreateLayoutPage();
            if (candidate == null) { current.RefreshRequested = false; return false; }
            transaction.Abandon(() => candidate.DiscardCandidate());
            var (container, staging) = UiStaging.CreateColumn(_subHost, "terminal_screen");
            transaction.Abandon(() => UiStaging.Destroy(container.gameObject));
            var next = new ScreenPage(current.Identity, candidate, container, staging, current.Layout);
            if (!candidate.Show(container)) throw new InvalidOperationException("The refreshed page is unavailable.");
            LayoutRebuilder.ForceRebuildLayoutImmediate(container);
            if (!host.IsCurrentPage(identity) || !ReferenceEquals(TopPage, current)) return false;

            var oldLayout = current.Container.GetComponent<LayoutElement>();
            var restoreGeometry = CaptureGeometry(window);
            transaction.Apply(() => oldLayout.ignoreLayout = true, () =>
            {
                container.gameObject.SetActive(false);
                oldLayout.ignoreLayout = false;
                restoreGeometry();
            });
            container.GetComponent<LayoutElement>().ignoreLayout = false;
            container.SetSiblingIndex(current.Container.GetSiblingIndex());
            FitSubScreen(next);
            candidate.FitPrepared();
            NativeWindowLayer.FitTerminalWindow(window);
            if (!host.IsCurrentPage(identity) || !ReferenceEquals(TopPage, current))
            {
                transaction.Rollback();
                return false;
            }

            transaction.Apply(current.Staging.Hide, current.Staging.Show);
            transaction.Apply(staging.Show, staging.Hide);
            var index = _pages.Count - 1;
            transaction.Apply(() => _pages[index] = next, () => _pages[index] = current);
            candidate.Publish();
            transaction.Complete();
        }
        catch (Exception error)
        {
            transaction.Rollback();
            current.RetryAt = Time.unscaledTime + 0.25f;
            WriteWarning($"sub_screen redraw failed screen={current.Screen.ScreenId} ({error.GetType().Name}): {error.Message}");
            return false;
        }

        RemovePage(current, replacing: true);
        RefreshButtons();
        return true;
    }

    internal bool IsContentPress(RectTransform root) => UiPointerPress.Attach(CustomWindow.root).Blocks(root);

    internal Action CaptureGeometry() => CaptureGeometry(CustomWindow);

    internal void FitSubScreenContent(SubScreen screen)
    {
        if (ReferenceEquals(TopPage?.Screen, screen) && !_closing) FitSubScreen();
    }

    private ScreenPage? TopPage => _pages.Count == 0 ? null : _pages[_pages.Count - 1];

    private ScreenPage? FindPage(ITerminalScreen? screen) =>
        _pages.Find(entry => ReferenceEquals(entry.Identity, screen));

    private float DockExtent(TerminalRailSide side, UiMetricsSnapshot? metrics = null) =>
        _registry.FindDock(side) == null ? 0f : TerminalWindowMetrics.GetDockWidth(metrics ?? Metrics) + TerminalWindowMetrics.DockGap;

    private static (RectTransform Container, UiStaging Staging) CreatePageContainer(RectTransform host, string name)
    {
        var (container, staging) = UiStaging.CreateColumn(host, name);
        container.GetComponent<LayoutElement>().ignoreLayout = false;
        return (container, staging);
    }

    private void RemovePage(ScreenPage entry, bool replacing = false)
    {
        _pages.Remove(entry);
        TryRun(replacing ? entry.Screen.DiscardCandidate : entry.Screen.Dispose, "dispose");
        if (entry.Container == null) return;
        // Inactive at once so the layout and the next fit ignore it; destroyed at the end of the frame.
        entry.Container.gameObject.SetActive(false);
        UnityEngine.Object.Destroy(entry.Container.gameObject);
    }

    private void TryRun(Action action, string stage)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            _diagnostics?.Record("sub_screen", $"{stage}=failed error={error.GetType().Name}");
        }
    }

    /// <summary>Measures the top page against the view's baseline size.</summary>
    private void FitSubScreen()
    {
        if (TopPage is { } page && _nativePage == null) FitSubScreen(page);
    }

    private void FitSubScreen(ScreenPage page)
    {
        if (_window == null || _subHost == null) return;
        var baseline = _sizeBeforeSubScreen ?? _window.Rect.sizeDelta;
        _sizeBeforeSubScreen = baseline;
        _window.SetSize(baseline.x, baseline.y);
        // A refit starts from a window the previous fit enlarged; lay the frame out at the baseline first, or the content
        // root still reports the enlarged size and the frame chrome comes out too small or negative.
        LayoutRebuilder.ForceRebuildLayoutImmediate(_window.Rect);
        LayoutRebuilder.ForceRebuildLayoutImmediate(page.Container);
        var content = _window.ContentRoot.rect.size;
        var needed = new Vector2(LayoutUtility.GetPreferredWidth(page.Container), LayoutUtility.GetPreferredHeight(page.Container));
        var chrome = Vector2.Max(Vector2.zero, _window.Rect.rect.size - content);
        var width = SubScreenMetrics.GetWidth(needed.x, chrome.x);
        var height = SubScreenMetrics.GetLength(baseline.y, needed.y, chrome.y, page.Screen.FitsContentHeight);
        _window.SetSize(width, height);
        LayoutRebuilder.ForceRebuildLayoutImmediate(_window.Rect);
    }

    /// <inheritdoc />
    public void RefreshButtons() => _docks?.MarkDirty();

    /// <inheritdoc />
    public void SettingChanged(string settingName) => _currentView?.SettingChanged(settingName);

    protected virtual bool IsCurrentSession()
    {
        if (SessionIsCurrent()) return true;
        // A stale session closes both surfaces without resuming the custom view.
        _diagnostics?.Record("session", SaveManager.IsDecoding ? "decoding=true" : "changed=true");
        _window?.Close();
        return false;
    }

    private void DisposeCurrentView()
    {
        var view = _currentView;
        _currentView = null;
        TryDispose(view);
    }

    private void TryDispose(ITerminalView? view)
    {
        if (view == null) return;
        TryRun(view.Suspend, "suspend_view");
        TryRun(view.Dispose, "dispose_view");
    }

    /// <summary>
    /// Releases the host before <c>CustomUIWindow.Close</c> destroys the root.
    /// </summary>
    private void ClearControls()
    {
        _closing = true;
        try
        {
            _slotMetrics.Unregister(this);
            _host?.Close();
            _dockRails?.Dispose();
            _dockRails = null;
            if (_nativePage is { } native) TryRun(() => RetireNative(native), "native_close");
            _nativePage = null;
            for (var index = _pages.Count - 1; index >= 0; index--) RemovePage(_pages[index]);
            DisposeCurrentView();
            _pipeline?.DetachAll();
            _pipeline = null;
            _configSubscription?.Dispose();
            _configSubscription = null;
            if (_bay != null)
            {
                _bay.onSlotAddItemEndFunc -= _modulesChanged;
                _bay.onSlotRemoveItemEndFunc -= _modulesChanged;
            }

            _bay = null;
            _sizeBeforeSubScreen = null;
            _positionBeforeSubScreen = null;
            NativeWindowLayer.Detach(_window);
            _docks = null;
            _viewContainer = null;
            _viewStaging = null;
            _host = null;
            _viewHost = null;
            _subHost = null;
            if (_window?.root != null)
                _window.root.GetComponent<TerminalInventoryRefreshHandler>()?.Detach();
            _window = null;
            _shield = null;
            _session = null;
            _diagnostics?.Record("window_closed", "controls_cleared=true");
            OnHostClosed(EndDomainSessionOnClose);
            _diagnostics = null;
        }
        finally
        {
            _closing = false;
        }
    }

    private sealed class ScreenPage
    {
        internal ScreenPage(SubScreen identity, SubScreen screen, RectTransform container, UiStaging staging,
            (TerminalSize Size, UiMetricsSnapshot Metrics, int Rows) layout) =>
            (Identity, Screen, Container, Staging, Layout) = (identity, screen, container, staging, layout);

        internal (TerminalSize Size, UiMetricsSnapshot Metrics, int Rows) Layout { get; }

        internal SubScreen Identity { get; }

        internal UiStaging Staging { get; }

        internal SubScreen Screen { get; }

        internal RectTransform Container { get; }

        internal bool RefreshRequested { get; set; }

        internal float RetryAt { get; set; }
    }

    // A custom page may settle its layout a frame after it is fitted.
    private sealed class SubScreenFitWatcher : MonoBehaviour
    {
        private RectTransform? _content;
        private Action? _fit;
        private Func<bool>? _refresh;
        private Vector2 _fitted;

        internal void Initialize(RectTransform content, Action fit, Func<bool> refresh) => (_content, _fit, _refresh) = (content, fit, refresh);

        private void OnEnable() => _fitted = Vector2.negativeInfinity;

        private void LateUpdate()
        {
            if (_content == null || _fit == null) return;
            var refreshed = _refresh?.Invoke() == true;
            if (_content == null || !_content.gameObject.activeInHierarchy) return;
            var size = new Vector2(LayoutUtility.GetPreferredWidth(_content), LayoutUtility.GetPreferredHeight(_content));
            if (Mathf.Approximately(size.x, _fitted.x) && Mathf.Approximately(size.y, _fitted.y)) return;
            _fitted = size;
            if (!refreshed) _fit();
        }
    }
}
