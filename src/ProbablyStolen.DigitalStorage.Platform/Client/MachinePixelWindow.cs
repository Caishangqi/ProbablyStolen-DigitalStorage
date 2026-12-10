using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class MachinePixelWindow : NativeItemPixelWindow
{
    private readonly int[] _initialOrder;
    private readonly Func<MachineryPanel, bool> _showInitially;
    private int[] _displayOrder = Array.Empty<int>();
    private bool _changingPresentation;

    internal MachinePixelWindow(NativeItemWindows windows, MachineryPanelRow row, int[]? displayOrder,
        Func<MachineryPanel, bool> showInitially) : base(windows)
    {
        Row = row;
        _initialOrder = displayOrder ?? Array.Empty<int>();
        _showInitially = showInitially;
        Attach(row);
    }

    internal MachineryPanelRow Row { get; }

    internal void RestoreInitialPanels() => Present(_showInitially, _initialOrder);

    internal bool ChangingPresentation => _changingPresentation;

    internal void HidePresentation()
    {
        _changingPresentation = true;
        try { Hide(); }
        finally { _changingPresentation = false; }
    }

    internal Action CapturePresentation()
    {
        var shown = new HashSet<MachineryPanel>();
        foreach (var panel in Row.Panels)
            if (!panel.isHidden) shown.Add(panel);
        var order = _displayOrder;
        var position = rectTransform.localPosition;
        var restoreFocus = UiStaging.CaptureFocus(rectTransform);
        return () =>
        {
            if (handler == null || !IsCurrentSession) return;
            Present(shown.Contains, order);
            rectTransform.localPosition = position;
            restoreFocus();
        };
    }

    // Display order is independent of the panel list used by native storage collection and saving.
    internal void Present(Func<MachineryPanel, bool> show, params int[] order)
    {
        foreach (var panel in Row.Panels)
        {
            var hidden = !show(panel);
            if (hidden != panel.isHidden) panel.SetHidden(hidden);
            panel.SetMinWidth(0);
            MachineryContainerUtils.TryResize(panel.content, 0, 0);
            panel.ResizePixels(0, 0);
        }
        Row.SetDisplayOrder(order);
        _displayOrder = order;
        Validate();
        if (!IsVisible()) return;
        MachineryTitleFit.Fit(this);
        FixBounds();
    }
}
