using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Network;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bridge;

/// <summary>
/// The body of a bridge window. Dragging the target button onto a controller links it, hovering the button highlights
/// the linked controller in the bridge's color, and a right click removes the link.
/// </summary>
internal sealed class NetworkBridgeView : ITerminalView, ITerminalBackHandler
{
    private const float Gap = 4f;
    private const float Control = RuleCardWidgets.ControlHeight;
    private const float TargetSize = Control * 1.5f;
    private const float ColorInputWidth = 76f;
    // Room for the longest usual text, wrapped warnings included, so linking never resizes the window.
    private const int InfoLines = 7;
    private const int LinkLines = 3;
    private readonly NetworkBridgeWindow _owner;
    private readonly TargetDragController<GameItemElement> _drag;
    private readonly NativeHighlightView _linked = new();
    private RectTransform? _container;
    private RectTransform? _colorRow;
    private FrameHandler? _frames;
    private UiText? _info;
    private UiText? _link;
    private string _linkText = string.Empty;
    private string? _notice;
    private string? _dragNotice;
    private UiButton? _targetButton;
    private GameObject? _linkedFrame;
    private GameItem? _controller;
    private (int Rgb, bool Editable)? _drawnColor;
    private int _dragEndedFrame = -1;
    private bool _hovering;
    private bool _stale;
    private bool _colorDue;

    internal NetworkBridgeView(NetworkBridgeWindow owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _drag = new TargetDragController<GameItemElement>(owner, new NetworkBridgeDragRules(owner, ShowDragNotice, ShowMessage));
    }

    public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();

    public bool HasLayoutGesture => _drag.IsDragging;

    public void Build(RectTransform container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        var text = _owner.Text;
        var body = TerminalWindowMetrics.GetGridWidth(_owner.Metrics) + 2 * MachineryBox.RecessInset;
        var builder = new UiComposition(_owner.CustomWindow, container);
        builder.BeginColumn(Gap);
        MachinerySection.BeginPanel(builder, text.Get("network_bridge_link_title"), body);
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        _targetButton = UiIconButton.AddIcon(builder, _owner.ButtonIcons, "button_bus_target", false, () => { }, TargetSize);
        _linkedFrame = UiIconButton.AddSelectionFrame(_targetButton.Rect);
        _targetButton.Root.AddComponent<TargetPointer>().Initialize(this);
        TerminalTooltipPresenter.SetButtonText(_targetButton, text.Get("network_bridge_target_tip"));
        _link = AddReadout(builder, body - TargetSize - Gap, LinkLines);
        builder.End();
        builder.End();

        MachinerySection.BeginPanel(builder, text.Get("network_bridge_color_title"), body);
        _colorRow = builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        builder.End();
        builder.End();

        MachinerySection.BeginPanel(builder, text.Get("network_bridge_info_title"), body);
        _info = AddReadout(builder, body, InfoLines);
        builder.End();
        builder.End();
        _frames = container.gameObject.AddComponent<FrameHandler>();
        _frames.enabled = false;
        SelectionFrames.Strip(container);
        Refresh();
        _owner.FitBodyTo(container);
        _frames.Initialize(Tick);
    }

    private static UiText AddReadout(UiComposition builder, float width, int lines)
    {
        MachinerySection.BeginIntake(builder, width);
        var label = builder.AddLabel(string.Empty);
        TerminalControls.Wrap(label, MachinerySection.IntakeInner(width));
        label.Layout.minHeight = label.Layout.preferredHeight =
            label.Text.GetPreferredValues(string.Join("\n", Enumerable.Repeat("0", lines)), label.Layout.preferredWidth, 0f).y;
        label.Text.overflowMode = TextOverflowModes.Ellipsis;
        label.Text.color = MachineryStyle.BODY_TEXT;
        label.Text.alignment = TextAlignmentOptions.TopLeft;
        builder.End();
        return label;
    }

    /// <summary>Redraws in the next frame, so several signals of one change cost one read.</summary>
    internal void MarkStale()
    {
        _stale = true;
        if (_frames != null) _frames.enabled = true;
    }

    internal void Unlink()
    {
        _owner.Unlink();
        ResetMessage();
        MarkStale();
    }

    private void Refresh()
    {
        if (_container == null || _info == null) return;
        _stale = false;
        if (!NativeNetworkScanner.IsLiveMachine(_owner.Bridge))
        {
            _owner.CloseIfOpen();
            return;
        }

        var reading = _owner.Read();
        _info.SetText(Text(NetworkBridgePanel.Lines(reading)));
        _linkText = Text(NetworkBridgePanel.LinkLines(reading));
        DrawLink();
        _controller = _owner.LinkedController;
        if (_linkedFrame != null) _linkedFrame.SetActive(_owner.HasLink);
        _targetButton?.SetInteractable(_owner.CanEdit);
        DrawColor();
        _owner.RefreshButtons();
    }

    private string Text(IReadOnlyList<PanelText> lines) =>
        string.Join("\n", lines.Select(line => PanelTextRenderer.Text(_owner.Text, line)));

    // The box beside the button says what a drop would do during a drag, then why an action was refused, else the link.
    private void DrawLink() => _link?.SetText(_drag.IsDragging ? _owner.Text.Get(_dragNotice ?? "network_bridge_target_hint")
        : _notice != null ? _owner.Text.Get(_notice) : _linkText);

    private void DrawColor()
    {
        _colorDue = false;
        if (_colorRow == null) return;
        var current = _owner.Color;
        var next = (current.Rgb, _owner.CanEdit);
        if (_drawnColor == next) return;
        // The row is rebuilt, which would cut off a press on a swatch or an unfinished color value.
        if (_drawnColor != null && (_owner.IsContentPress(_colorRow) || UiPointerPress.HasFocusedInput(_colorRow)))
        {
            _colorDue = true;
            if (_frames != null) _frames.enabled = true;
            return;
        }

        _drawnColor = next;
        UiComposition.Clear(_colorRow);
        var builder = new UiComposition(_owner.CustomWindow, _colorRow);
        if (next.CanEdit)
        {
            var input = builder.AddInput(_owner.Text.Get("stacking_marker_placeholder"), current.Format(), value =>
            {
                if (StackingMarker.TryParse(value, out var color)) SetColor(color);
                else ShowMessage("bus_color_invalid");
            });
            RuleCardWidgets.SetSize(input, ColorInputWidth, Control);
            TerminalTooltipPresenter.SetText(input, _owner.Text.Get("network_bridge_color_tip"));
        }

        ColorSwatches.AddPreview(builder, RgbTint.Of(current.Rgb), Control);
        if (next.CanEdit) ColorSwatches.AddPresets(builder, current.Rgb, Control, color => RgbTint.Of(color.Rgb), SetColor);
        SelectionFrames.Strip(_colorRow);
    }

    private void SetColor(StackingMarker color)
    {
        _owner.SetColor(color);
        ResetMessage();
        MarkStale();
    }

    // Runs only while the button is hovered or dragged, or a redraw is due.
    private void Tick()
    {
        if (_drag.IsDragging)
        {
            _drag.Update();
            if (_drag.IsDragging) return;
            _dragEndedFrame = Time.frameCount;
            MarkStale();
        }

        if (_stale)
        {
            Refresh();
            _linked.Hide();
        }
        else if (_colorDue) DrawColor();

        if (_hovering) ShowLinked();
        else _linked.Hide();
        if (_frames != null) _frames.enabled = _hovering || _stale || _colorDue;
    }

    private void ShowLinked()
    {
        if (VisibleInventoryScanner.NearestVisible(_controller) is not { } controller)
        {
            _linked.Hide();
            return;
        }

        _linked.ShowTinted(controller, RgbTint.Of(_owner.Color.Rgb));
        _linked.RetryIncompleteHighlight();
    }

    private void Hover(bool inside)
    {
        _hovering = inside;
        if (inside) ResetMessage();
        if (_frames != null) _frames.enabled = true;
    }

    private void Press()
    {
        if (!_owner.CanEdit || ItemMouseDragHandler.current?.IsDraggingItem == true) return;
        _linked.Hide();
        _notice = _dragNotice = null;
        _drag.Begin();
        DrawLink();
        if (_frames != null) _frames.enabled = true;
    }

    private void ResetMessage()
    {
        _notice = null;
        DrawLink();
    }

    private void ShowDragNotice(string? textKey)
    {
        _dragNotice = textKey;
        DrawLink();
    }

    public void ShowMessage(string textKey)
    {
        _notice = textKey;
        DrawLink();
    }

    public bool HandleBack()
    {
        if (!_drag.IsDragging) return false;
        _drag.Cancel();
        MarkStale();
        return true;
    }

    public void Resume() => MarkStale();

    public void Suspend()
    {
        _hovering = false;
        _drag.Cancel();
        _linked.Hide();
    }

    public ITerminalView? CreateReturnView() => null;

    public ITerminalView? CreateLayoutView() => new NetworkBridgeView(_owner);

    public void Publish() => _owner.View = this;

    public void ClearSelection()
    {
    }

    public object? StoreState() => null;

    public void RestoreState(object? state)
    {
    }

    public void SettingChanged(string settingName)
    {
    }

    public void Dispose()
    {
        if (ReferenceEquals(_owner.View, this)) _owner.View = null;
        _drag.Dispose();
        _linked.Dispose();
        if (_container != null) UiComposition.Clear(_container);
        _container = _colorRow = null;
        _frames = null;
        _info = _link = null;
        _targetButton = null;
        _linkedFrame = null;
        _controller = null;
    }

    private sealed class FrameHandler : MonoBehaviour
    {
        private Action? _tick;

        internal void Initialize(Action tick) => _tick = tick;

        private void Update() => _tick?.Invoke();
    }

    private sealed class TargetPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler,
        IPointerClickHandler
    {
        private NetworkBridgeView? _view;
        private bool _unlinks;

        internal void Initialize(NetworkBridgeView view) => _view = view;

        public void OnPointerEnter(PointerEventData eventData) => _view?.Hover(true);

        public void OnPointerExit(PointerEventData eventData) => _view?.Hover(false);

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_view == null) return;
            // The right press that cancels a drag over the button must not also remove the link.
            if (eventData.button == PointerEventData.InputButton.Right)
                _unlinks = !_view._drag.IsDragging && _view._dragEndedFrame != Time.frameCount;
            else if (eventData.button == PointerEventData.InputButton.Left) _view.Press();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Right && _unlinks) _view?.Unlink();
        }

        private void OnDestroy() => _view = null;
    }
}
