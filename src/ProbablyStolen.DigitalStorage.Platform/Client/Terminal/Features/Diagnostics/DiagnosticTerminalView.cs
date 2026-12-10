using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Diagnostics;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Diagnostics;

/// <summary>
/// The diagnostic test view: placeholder text only, so view switching and view-owned rail buttons and groups can be
/// checked in game before any module exists. It reads and changes no items.
/// </summary>
internal sealed class DiagnosticTerminalView : ITerminalView
{
    private readonly TerminalWindowHost _window;
    private RectTransform? _container;

    internal DiagnosticTerminalView(TerminalWindowHost window) =>
        _window = window ?? throw new ArgumentNullException(nameof(window));

    /// <inheritdoc />
    public void Build(RectTransform container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        DiagnosticText.Add(container, _window.Text.Get("terminal_diagnostics_view_text"), _window);
    }

    /// <inheritdoc />
    public void Resume()
    {
    }

    /// <inheritdoc />
    public void Suspend()
    {
    }

    public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();

    public void ClearSelection()
    {
    }

    /// <inheritdoc />
    public ITerminalView? CreateReturnView() => null;

    public ITerminalView? CreateLayoutView() => null;

    public bool HasLayoutGesture => false;

    public void Publish()
    {
    }

    /// <inheritdoc />
    public object? StoreState() => null;

    /// <inheritdoc />
    public void RestoreState(object? state)
    {
    }

    /// <inheritdoc />
    public void SettingChanged(string settingName)
    {
    }

    /// <inheritdoc />
    public void ShowMessage(string textKey)
    {
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_container != null) UiComposition.Clear(_container);
        _container = null;
    }
}

/// <summary>The placeholder page opened from the diagnostic button group.</summary>
internal sealed class DiagnosticScreen : SubScreen
{
    internal DiagnosticScreen(TerminalWindowHost window) : base(window)
    {
    }

    public override string ScreenId => DiagnosticsFeature.ScreenId;

    internal override SubScreen CreateLayoutPage() => new DiagnosticScreen(Window);

    /// <inheritdoc />
    protected override bool BuildContent(UiComposition builder)
    {
        DiagnosticText.Add(builder.CurrentContainer, Window.Text.Get("terminal_diagnostics_screen_text"), Window);
        return true;
    }
}

/// <summary>A wrapped placeholder line for the diagnostic view and page.</summary>
internal static class DiagnosticText
{
    internal static void Add(Transform parent, string text, TerminalWindowHost window)
    {
        var result = new UiComponentFactory().CreateText(parent, text, "label");
        var label = result.Value ?? throw new InvalidOperationException(result.Error!.Message);
        var layout = label.Root.GetComponent<LayoutElement>() ?? label.Root.AddComponent<LayoutElement>();
        var width = TerminalWindowMetrics.GetGridWidth(window.Metrics);
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = 40f;
        layout.flexibleWidth = layout.flexibleHeight = 0f;
        label.Text.fontSize = 14f;
        label.Text.enableWordWrapping = true;
        label.Text.alignment = TextAlignmentOptions.TopLeft;
    }
}
