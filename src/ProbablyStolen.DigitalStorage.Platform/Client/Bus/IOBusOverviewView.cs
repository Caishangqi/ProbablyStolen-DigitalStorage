using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// The bus overview: the connection slots of the drawn stage around the info area. Slots use the shared slot gestures
/// (click selects, double click configures, right click deletes, Shift + right click clears the link, middle click
/// copies, drag moves) and a marquee started outside the slots selects several.
/// </summary>
internal sealed class IOBusOverviewView : ITerminalView, ITerminalBackHandler
{
    private const float GreyedAlpha = 0.4f;
    private const float ColorBarHeight = 3f;
    private readonly IOBusWindow _owner;
    private readonly SlotGestureArbiter _pointer = new(offersClearLink: true);
    private readonly SlotSelection _selection = new();
    private readonly SlotPointerBackCoordinator _back;
    private readonly BusTargetHighlighter _highlighter;
    private readonly SlotLoreTooltip _lore = new("import_bus_slot");
    private readonly SlotHoverHintCoordinator _hint;
    private readonly Dictionary<int, int> _cellOfSlot = new();
    private readonly Dictionary<int, int> _slotOfCell = new();
    private readonly Dictionary<int, Image> _colorBars = new();
    private RectTransform? _container;
    private RectTransform? _body;
    private ItemSlotGrid? _grid;
    private CustomUIElement? _info;
    private CustomUIElement? _message;
    private TerminalSelectionBandView? _band;
    private DragGhostView? _ghost;
    private BusPanelState? _state;
    private PointerPoint _marqueeOrigin;
    private int _drawnStage = -1;
    private int _generation;
    private int _target = -1;
    private string? _messageKey;
    private bool _suspended;
    private bool _fitPending;

    internal IOBusOverviewView(IOBusWindow owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _back = new SlotPointerBackCoordinator(_pointer, _selection);
        _highlighter = new BusTargetHighlighter(owner);
        _hint = new SlotHoverHintCoordinator(ShowLore, HideLore);
        owner.Overview = this;
    }

    internal int SelectedCount => _suspended || _owner.Draft.IsReadOnly ? 0 : _selection.Count;

    public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();

    /// <summary>Fits layout changes once the overview participates in layout.</summary>
    internal void Fit()
    {
        if (!_fitPending || _container == null || !_container.gameObject.activeInHierarchy) return;
        _owner.FitBodyTo(_container);
        _fitPending = false;
    }

    public void Build(RectTransform container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        var builder = new CustomUIBuilder(CustomUIManager.Instance, _owner.CustomWindow, container);
        builder.BeginColumn(spacing: 6f);
        _body = builder.CurrentContainer;
        _lore.Bind(_body.gameObject);
        builder.End();
        builder.AddLabel(string.Empty, "bus_message");
        _message = builder.Last;
        if (_message.text != null) _message.text.enableWordWrapping = true;
        var root = _owner.CustomWindow.Rect;
        _band = new TerminalSelectionBandView(root);
        _ghost = new DragGhostView(root, _owner.Pictures, _owner.SlotMetrics);
        _body.gameObject.AddComponent<FrameHandler>().Initialize(Tick);
        SelectionFrames.Strip(container);
        try { Refresh(); }
        catch (Exception error)
        {
            // The host only records a failed view at verbose level and leaves the window empty; say why.
            _owner.WriteWarning($"import_bus_overview build failed ({error.GetType().Name}: {error.Message})");
            throw;
        }
    }

    /// <summary>Redraws from the current draft and runtime state; rebuilds the slots when the drawn stage changes.</summary>
    internal void Refresh()
    {
        if (_body == null) return;
        _state = _owner.PanelState();
        if (_state.DrawStage.Index != _drawnStage) BuildSlots(_state.DrawStage);
        _generation++;
        _selection.Retain(slot => _owner.Draft.At(slot) != null);
        Paint();
        if (_messageKey == null) UpdateMessage(ConfigMessage());
        Fit();
        _owner.RefreshButtons();
    }

    internal void ShowMessage(string key, params object[] args)
    {
        _messageKey = key;
        UpdateMessage(_owner.Text.Get(key, args));
        Fit();
    }

    void ITerminalView.ShowMessage(string textKey) => ShowMessage(textKey);

    private void ClearMessage()
    {
        _messageKey = null;
        UpdateMessage(ConfigMessage());
        Fit();
    }

    private string ConfigMessage() => _owner.ConfigNotice is { } notice ? _owner.Text.Get(notice) : string.Empty;

    private void UpdateMessage(string text)
    {
        if (_message?.text is not { } label) return;
        var visible = text.Length > 0;
        if (label.text == text && _message.root.activeSelf == visible) return;
        label.text = text;
        _message.SetVisible(visible);
        _fitPending = true;
    }

    private void BuildSlots(BusLayoutStage stage)
    {
        if (_body == null) return;
        EndGesture();
        CustomUIBuilder.ClearContainer(_body);
        _cellOfSlot.Clear();
        _slotOfCell.Clear();
        _colorBars.Clear();
        var pattern = stage.Pattern;
        var slots = _owner.SlotMetrics;
        var builder = new CustomUIBuilder(CustomUIManager.Instance, _owner.CustomWindow, _body);
        var gridWidth = pattern.Width * slots.SlotPixels + (pattern.Width - 1) * TerminalWindowMetrics.CellSpacing;
        var wellWidth = gridWidth + 2 * MachineryBox.RecessInset;
        MachinerySection.BeginPanel(builder, _owner.Text.Get("bus_slots_title"), wellWidth);
        MachinerySection.BeginIntake(builder, wellWidth, 0f);
        builder.BeginGrid(pattern.Width, slots.SlotPixels, slots.SlotPixels, spacing: TerminalWindowMetrics.CellSpacing);
        _grid = new ItemSlotGrid(_owner.Pictures, showBadge: false, slots);
        _grid.Build(builder, pattern.Width * pattern.Height, _ => { });
        _grid.DisableClickTint();
        builder.End();
        builder.End();
        builder.End();
        foreach (var (ordinal, x, y) in stage.Slots)
        {
            var cell = (y + pattern.InfoY) * pattern.Width + x + pattern.InfoX;
            _cellOfSlot[ordinal] = cell;
            _slotOfCell[cell] = ordinal;
        }

        for (var cell = 0; cell < pattern.Width * pattern.Height; cell++)
        {
            if (_grid.Button(cell) is not { } button) continue;
            NativeWindowLayer.BlockWindowDrag(button.root);
            if (_slotOfCell.ContainsKey(cell)) _colorBars[cell] = AddColorBar(button);
            else Hide(button);
        }

        _info = AddInfo(pattern);
        SelectionFrames.Strip(_body);
        // TextMeshPro measures preferred width without wrapping. Set the label width to the grid span so only its height can grow.
        _message?.SetFixedWidth(MachinerySection.PanelWidth(wellWidth));
        _drawnStage = stage.Index;
        _fitPending = true;
    }

    // A cell that is not a slot keeps its place in the grid layout but draws and catches nothing.
    private static void Hide(CustomUIElement button)
    {
        var panel = button.Rect.parent.gameObject;
        var group = panel.GetComponent<CanvasGroup>() ?? panel.AddComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        group.interactable = false;
    }

    private static Image AddColorBar(CustomUIElement button)
    {
        var bar = new GameObject("bus_slot_color", typeof(RectTransform)).AddComponent<Image>();
        bar.transform.SetParent(button.Rect.parent, false);
        bar.raycastTarget = false;
        bar.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var rect = bar.rectTransform;
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.offsetMin = new Vector2(2f, 2f);
        rect.offsetMax = new Vector2(-2f, 2f + ColorBarHeight);
        bar.enabled = false;
        return bar;
    }

    private CustomUIElement? AddInfo(BusLayoutPattern pattern)
    {
        if (_grid?.Root == null) return null;
        var step = _owner.SlotMetrics.SlotPixels + TerminalWindowMetrics.CellSpacing;
        var holder = new GameObject("bus_info", typeof(RectTransform));
        holder.transform.SetParent(_grid.Root, false);
        holder.AddComponent<LayoutElement>().ignoreLayout = true;
        var rect = (RectTransform)holder.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(pattern.InfoX * step, -pattern.InfoY * step);
        rect.sizeDelta = new Vector2(pattern.InfoWidth * step - TerminalWindowMetrics.CellSpacing,
            pattern.InfoHeight * step - TerminalWindowMetrics.CellSpacing);
        // The recessed plate of native machine info boxes, as the cell workbench uses for its summary.
        var plate = holder.AddComponent<Image>();
        plate.sprite = MachineryStyle.Intake;
        plate.type = Image.Type.Sliced;
        plate.pixelsPerUnitMultiplier = 0.5f;
        plate.raycastTarget = false;
        var builder = new CustomUIBuilder(CustomUIManager.Instance, _owner.CustomWindow, rect);
        builder.AddLabel(string.Empty, "bus_info_text");
        var label = builder.Last;
        var labelRect = label.Rect;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(8f, 6f);
        labelRect.offsetMax = new Vector2(-8f, -6f);
        if (label.text != null)
        {
            label.text.color = MachineryStyle.BODY_TEXT;
            label.text.enableWordWrapping = true;
            label.text.alignment = TextAlignmentOptions.TopLeft;
            label.text.overflowMode = TextOverflowModes.Ellipsis;
        }
        return label;
    }

    private void Paint()
    {
        if (_grid == null || _state == null) return;
        foreach (var pair in _slotOfCell)
        {
            var cell = pair.Key;
            var view = _state.Slot(pair.Value);
            var button = _grid.Button(cell);
            if (button == null) continue;
            var panel = button.Rect.parent.gameObject;
            var group = panel.GetComponent<CanvasGroup>() ?? panel.AddComponent<CanvasGroup>();
            if (view == null)
            {
                // Beyond the current stage and not configured: not drawn.
                group.alpha = 0f;
                group.blocksRaycasts = false;
                continue;
            }

            group.alpha = view.State == BusSlotState.OutOfStage ? GreyedAlpha : 1f;
            group.blocksRaycasts = true;
            if (view.Config == null) _grid.SetEmpty(cell, interactable: !_owner.Draft.IsReadOnly);
            else
            {
                var picture = _owner.SlotPicture(view.Config);
                _grid.SetEntry(cell, picture, showPicture: picture != null, interactable: true, badgeText: null);
            }

            if (_colorBars.TryGetValue(cell, out var bar))
            {
                bar.enabled = view.Config != null;
                if (view.Config != null)
                    bar.color = view.State is BusSlotState.Lost ? Color.red :
                        new Color32(view.Config.Color.R, view.Config.Color.G, view.Config.Color.B, 255);
            }

        }

        _hint.Hide();
        if (_info?.text != null) _info.text.text = string.Join("\n", _state.Info.Select(line => PanelTextRenderer.Text(_owner.Text, line)));
        ApplyTones();
    }

    private void ApplyTones()
    {
        if (_grid == null) return;
        var source = _pointer.IsDragging ? _pointer.SourceSlot : -1;
        foreach (var pair in _slotOfCell)
            _grid.SetTone(pair.Key, pair.Value == source ? SlotTone.Source
                : pair.Value == _target ? SlotTone.Target
                : _selection.Contains(pair.Value) ? SlotTone.Selected
                : SlotTone.Normal);
    }

    private int SlotAt(Vector2 mouse, Camera? camera)
    {
        if (_grid == null) return -1;
        var cell = _grid.IndexAt(mouse, camera, _grid.Count);
        return cell >= 0 && _slotOfCell.TryGetValue(cell, out var slot) && _state?.Slot(slot) != null ? slot : -1;
    }

    private void Tick()
    {
        var window = _owner.CustomWindow;
        if (_suspended || !window.IsVisible || _grid == null)
        {
            EndGesture();
            _highlighter.Hide();
            _hint.Hide();
            return;
        }

        var camera = CameraOf(window);
        var mouse = (Vector2)Input.mousePosition;
        var over = SampleDropHandler.IsPointerOverWindow(window, _owner.InputShield);
        var nativeDrag = ItemMouseDragHandler.current?.IsDraggingItem == true || ItemMultiSelectHandler.current?.IsGroupDragging == true;
        if (!over || nativeDrag)
        {
            EndGesture();
            _highlighter.Hide();
            _hint.Hide();
            return;
        }

        var slot = SlotAt(mouse, camera);
        TrackPointer(slot, mouse, camera);
        // A double click can open a sub-page in the call above; this view no longer owns the pointer then.
        if (_suspended) return;
        // A click keeps the hover: hiding on press and showing on release would flash the highlight.
        var dragging = _pointer.IsDragging || _selection.IsMarqueeActive;
        if (!dragging) _highlighter.ShowSlot(slot < 0 ? null : _owner.Draft.At(slot));
        else _highlighter.Hide();
        _hint.Refresh(slot, slot < 0 ? null : LoreKey(slot), !dragging && !Input.GetMouseButton(1) && !Input.GetMouseButton(2));
        _lore.FollowPointer();
    }

    private string? LoreKey(int slot) =>
        _state?.Slot(slot) is { } view ? slot + ":" + string.Join("|", view.Tooltip.Select(line => PanelTextRenderer.Text(_owner.Text, line))) : null;

    private void ShowLore(int slot)
    {
        if (_state?.Slot(slot) is { } view) _lore.SetContent(PanelTextRenderer.Lore(_owner.Text, view.Tooltip));
    }

    private void HideLore()
    {
        _lore.Hide();
        _grid?.HideTooltips();
    }

    private void TrackPointer(int slot, Vector2 mouse, Camera? camera)
    {
        var down = new[] { Input.GetMouseButtonDown(0), Input.GetMouseButtonDown(1), Input.GetMouseButtonDown(2) };
        var downCount = down.Count(value => value);
        if (downCount > 1 || (_pointer.IsPressed && Conflicting(_pointer.Button)) ||
            (_selection.IsMarqueeActive && (Input.GetMouseButton(1) || Input.GetMouseButton(2))))
        {
            EndGesture();
            return;
        }

        if (downCount == 1)
        {
            var button = (SlotPointerButton)Array.FindIndex(down, value => value);
            if (slot < 0 && button == SlotPointerButton.Left && OverSlotArea(mouse, camera))
            {
                _pointer.Cancel();
                _marqueeOrigin = new PointerPoint(mouse.x, mouse.y);
                _selection.BeginMarquee(_marqueeOrigin, _generation);
                ApplyTones();
                _owner.RefreshButtons();
            }
            else if (slot >= 0) _pointer.Press(button, slot, Identity(slot), _generation, Gate(button));
        }

        if (_selection.IsMarqueeActive)
        {
            TrackMarquee(mouse, camera);
            return;
        }

        if (!_pointer.IsPressed) return;
        var pressed = _pointer.Button;
        if (pressed == SlotPointerButton.Left && Input.GetMouseButton(0))
        {
            if (!_selection.IsMultiple) _pointer.Move(slot);
            if (_pointer.IsDragging)
            {
                _ghost?.Show(_owner.Draft.At(_pointer.SourceSlot) is { } moving ? _owner.SlotPicture(moving) : null,
                    new PointerPoint(mouse.x, mouse.y), camera, 0.8f);
                SetTarget(slot >= 0 && slot != _pointer.SourceSlot ? slot : -1);
            }
            return;
        }

        if (!Input.GetMouseButtonUp((int)pressed)) return;
        var source = _pointer.SourceSlot;
        var identitySlot = _pointer.IsDragging ? source : slot;
        var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        var gesture = _pointer.Release(pressed, slot, identitySlot < 0 ? null : Identity(identitySlot), _generation, Gate(pressed),
            shift, Time.unscaledTime);
        EndGesture();
        Apply(gesture, slot, source);
    }

    private void Apply(SlotGesture gesture, int slot, int source)
    {
        var draft = _owner.Draft;
        var configured = slot >= 0 && draft.At(slot) != null;
        switch (gesture)
        {
            case SlotGesture.Select:
                if (configured) _selection.Select(slot);
                else _selection.Clear();
                ApplyTones();
                _owner.RefreshButtons();
                break;
            case SlotGesture.Configure when slot >= 0 && (configured || !draft.IsReadOnly):
                _owner.OpenSlot(slot);
                break;
            case SlotGesture.Delete when configured:
                ClearMessage();
                draft.Delete(Targets(slot));
                break;
            case SlotGesture.ClearLink when configured:
                ClearMessage();
                draft.ClearLinks(Targets(slot));
                break;
            case SlotGesture.Duplicate when configured && !_selection.IsMultiple:
                Duplicate(slot);
                break;
            case SlotGesture.Move when source >= 0 && slot >= 0 && source != slot:
                ClearMessage();
                if (draft.Move(source, slot)) _selection.Clear();
                break;
        }
    }

    private IReadOnlyList<int> Targets(int slot) => _selection.IsMultiple && _selection.Contains(slot) ? _selection.Selected : new[] { slot };

    private void Duplicate(int slot)
    {
        ClearMessage();
        if (_owner.Draft.Duplicate(slot) < 0) ShowMessage("bus_copy_no_space");
        _selection.Clear();
    }

    private string? Identity(int slot) => _owner.Draft.At(slot) == null ? null : "slot";

    private static bool Conflicting(SlotPointerButton pressed) =>
        Input.GetMouseButton(0) && pressed != SlotPointerButton.Left ||
        Input.GetMouseButton(1) && pressed != SlotPointerButton.Right ||
        Input.GetMouseButton(2) && pressed != SlotPointerButton.Middle;

    private SlotInputGate Gate(SlotPointerButton pressed) => new(
        SampleDropHandler.IsPointerOverWindow(_owner.CustomWindow, _owner.InputShield), !_owner.Draft.IsReadOnly || pressed == SlotPointerButton.Left,
        ItemMouseDragHandler.current?.IsDraggingItem == true || ItemMultiSelectHandler.current?.IsGroupDragging == true,
        Conflicting(pressed));

    private bool OverSlotArea(Vector2 mouse, Camera? camera) =>
        _grid?.Root != null && RectTransformUtility.RectangleContainsScreenPoint(_grid.Root, mouse, camera);

    private void TrackMarquee(Vector2 mouse, Camera? camera)
    {
        var current = new PointerPoint(mouse.x, mouse.y);
        if (Input.GetMouseButton(0))
        {
            _selection.UpdateMarquee(current, MarqueeCandidates(camera), _generation);
            if (_selection.IsMarqueeActive && PointerRectangle.TryCreate(_marqueeOrigin, current, out var area)) _band?.Show(area, camera);
            else _band?.Hide();
            ApplyTones();
            return;
        }

        _selection.CompleteMarquee(current, MarqueeCandidates(camera), _generation);
        _band?.Hide();
        ApplyTones();
        _owner.RefreshButtons();
    }

    private IReadOnlyList<DragSelectionCandidate<int>> MarqueeCandidates(Camera? camera)
    {
        var candidates = new List<DragSelectionCandidate<int>>();
        if (_grid == null) return candidates;
        foreach (var pair in _cellOfSlot)
        {
            if (_owner.Draft.At(pair.Key) == null || !_grid.TryGetScreenBounds(pair.Value, camera, out var bounds) || !bounds.HasArea) continue;
            candidates.Add(new DragSelectionCandidate<int>(pair.Key, bounds, pair.Key));
        }
        return candidates;
    }

    private void SetTarget(int slot)
    {
        if (_target == slot) return;
        _target = slot;
        ApplyTones();
    }

    private void EndGesture()
    {
        _pointer.Cancel();
        if (_selection.CancelMarquee()) _owner.RefreshButtons();
        _band?.Hide();
        _ghost?.Hide();
        SetTarget(-1);
    }

    // Dock actions

    internal void ConfigureSelected()
    {
        if (_selection.Single >= 0) _owner.OpenSlot(_selection.Single);
    }

    internal void DeleteSelected()
    {
        ClearMessage();
        _owner.Draft.Delete(_selection.Selected);
    }

    internal void ClearLinksSelected()
    {
        ClearMessage();
        _owner.Draft.ClearLinks(_selection.Selected);
    }

    internal void DuplicateSelected()
    {
        if (_selection.Single >= 0) Duplicate(_selection.Single);
    }

    public bool HandleBack()
    {
        var consumed = _back.Cancel();
        if (consumed) EndGesture();
        return consumed;
    }

    public void Resume()
    {
        _suspended = false;
        Refresh();
    }

    public void Suspend()
    {
        _suspended = true;
        EndGesture();
        _highlighter.Hide();
        _hint.Hide();
        // A selection belongs to the shown overview; another page starts without one.
        _selection.Clear();
    }

    public void ClearSelection() => _selection.Clear();

    public void OnReturnFromSubScreen()
    {
        _suspended = false;
        _owner.SlotScreen = null;
        _owner.Draft.Close();
        Refresh();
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
        if (ReferenceEquals(_owner.Overview, this)) _owner.Overview = null;
        _highlighter.Dispose();
        _lore.Dispose();
        _band?.Dispose();
        _ghost?.Dispose();
        if (_container != null) CustomUIBuilder.ClearContainer(_container);
        _container = null;
        _body = null;
        _grid = null;
    }

    private static Camera? CameraOf(CustomUIWindow window)
    {
        var canvas = window.root.GetComponentInParent<Canvas>();
        return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }

    private sealed class FrameHandler : MonoBehaviour
    {
        private Action? _tick;

        internal void Initialize(Action tick) => _tick = tick;

        private void Update() => _tick?.Invoke();
    }
}
