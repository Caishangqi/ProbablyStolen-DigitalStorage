using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using UnityEngine.UI;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal abstract class MachinePanelWindow : TerminalWindowHost
{
    private MachinePanelView? _view;

    protected MachinePanelWindow(TerminalRegistry registry, ModText text, ITerminalViewSettings settings,
        ButtonIcons icons, SlotMetricsService slotMetrics, CategoryLog log)
        : base(registry, text, settings, () => false, log, null, icons, slotMetrics) { }

    protected abstract string PanelRole { get; }
    internal virtual string PanelLogName => PanelRole;
    internal MachinePanelView CreatePanelView() => _view = new MachinePanelView(this, PanelRole);
    internal void RefreshPanel() => _view?.RefreshSize();
    internal void Release(MachinePanelView view) { if (ReferenceEquals(_view, view)) _view = null; }
    protected override void OnHostShown() => _view?.Fit();
}

/// <summary>Shows a machine’s native inventory panel in the standard mod window.</summary>
internal sealed class MachinePanelView : ITerminalView
{
    private readonly MachinePanelWindow _owner;
    private readonly MachineryPanelHost _panelHost;
    private readonly string _role;
    private RectTransform? _container;
    private RectTransform? _holder;

    internal MachinePanelView(MachinePanelWindow owner, string role)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _role = role;
        _panelHost = new MachineryPanelHost(owner.WriteDiagnostic, role, owner.PanelLogName + "_embed", owner.PanelLogName + "_restore");
    }

    /// <summary>Sizes the window to the body; called once the window is visible.</summary>
    internal void Fit()
    {
        if (_container != null) _owner.FitBodyTo(_container);
    }

    public void Build(RectTransform container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        var builder = new CustomUIBuilder(CustomUIManager.Instance, _owner.CustomWindow, container);
        builder.BeginColumn(spacing: 0f, TextAnchor.MiddleCenter);
        _holder = new GameObject(_role, typeof(RectTransform)).GetComponent<RectTransform>();
        _holder.SetParent(builder.CurrentContainer, false);
        _holder.gameObject.AddComponent<LayoutElement>();
        builder.End();
        LendPanel();
    }

    // The bays are shown only while this body is. A sub-page hands them back to the native window first, so a hidden
    // body never keeps native slots that still render, at a stale place, above the sub-page.
    private void LendPanel()
    {
        if (_holder == null) return;
        if (_owner.Terminal.contentWindow?.childElement is not MachineryPanelRow row ||
            row.GetPanel(_role) is not { } panel)
        {
            _owner.WriteWarning($"{_owner.PanelLogName} result=missing");
            return;
        }

        MachineryContainerUtils.TryResize(panel.content, 0, 0);
        panel.ResizePixels(0, 0);
        panel.Validate();
        var scale = 1f / TerminalWindowMetrics.NativeScale;
        var layout = _holder.GetComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = panel.widthPixels * scale;
        layout.minHeight = layout.preferredHeight = panel.heightPixels * scale;
        _panelHost.Show(panel, row, _holder, scale);
    }

    internal void RefreshSize()
    {
        if (!_panelHost.IsShowing) return;
        LendPanel();
        Fit();
    }

    public void Resume()
    {
    }

    public void Suspend() => _panelHost.Restore("sub_screen");

    public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();

    public void ClearSelection()
    {
    }

    public void OnReturnFromSubScreen()
    {
        LendPanel();
        Fit();
    }

    public object? StoreState() => null;

    public void RestoreState(object? state)
    {
    }

    public void SettingChanged(string settingName)
    {
    }

    public void ShowMessage(string textKey)
    {
    }

    public void Dispose()
    {
        _owner.Release(this);
        _panelHost.Dispose("view_closed");
        if (_container != null) CustomUIBuilder.ClearContainer(_container);
        _container = null;
    }
}
