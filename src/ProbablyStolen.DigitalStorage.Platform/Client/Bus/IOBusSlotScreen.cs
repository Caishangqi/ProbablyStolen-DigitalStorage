using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Items;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// The connection page of one slot: icon, target button, color, name and keep amount, the slot's global rules, and
/// the 9 by 2 rule grid that uses the same slot gestures as the partition panel. A slot linked to a liquid container
/// shows fluid rules in the grid and has no global rules. Every change saves at once through the bus draft.
/// </summary>
internal sealed class IOBusSlotScreen : SubScreen, ITerminalBackHandler, ITerminalSampleSink, ITerminalFluidSampleSink
{
    private const float Gap = 4f;
    private const float Control = RuleCardWidgets.ControlHeight;
    private const float NameWidth = 150f;
    private const float ColorInputWidth = 76f;
    private const int ListCapacity = BusSlotConfig.ItemRuleCapacity;
    private readonly IOBusWindow _owner;
    private readonly SlotGestureArbiter _pointer = new();
    private readonly SlotSelection _selection = new();
    private readonly SlotPointerBackCoordinator _back;
    private readonly TargetDragController<GameInventory> _drag;
    private readonly BusTargetHighlighter _highlighter;
    private readonly SlotLoreTooltip _lore = new("import_bus_rule");
    private readonly SlotHoverHintCoordinator _hint;
    private IDisposable? _sinkRegistration;
    private int _refused = -1;
    private TerminalSelectionBandView? _band;
    private PointerPoint _marqueeOrigin;
    private int _landing = -1;
    private bool _iconLanding;
    private UiItemGrid? _list;
    private readonly string?[] _drawnRuleIds = new string?[ListCapacity];
    private UiItemGrid? _icon;
    private BusSlotOffMark? _offMark;
    private UiButton? _targetButton;
    private UiText? _message;
    private string? _actionMessage;
    private SampleDropHandler? _drops;
    private bool _sinkHovering;
    private int _generation;
    private bool _covered;
    private string? _returnRuleId;

    internal IOBusSlotScreen(IOBusWindow owner) : base(owner)
    {
        _owner = owner;
        _back = new SlotPointerBackCoordinator(_pointer, _selection);
        _drag = new TargetDragController<GameInventory>(owner,
            new BusTargetDragRules(owner, plan => Draft.SetTarget(plan.Key, plan.Path, plan.Content), ShowMessage));
        _highlighter = new BusTargetHighlighter(owner);
        _hint = new SlotHoverHintCoordinator(ShowLore, HideLore);
    }

    public override string ScreenId => IOBusTerminalFeature.SlotScreenId;

    internal override bool FitsContentHeight => true;

    private BusDraft Draft => _owner.Draft;

    // An import slot without rules takes everything; an export slot without a whitelist sends nothing.
    private string? SlotWarning(BusSlotConfig slot) => !slot.Enabled ? "bus_slot_disabled" : slot.Fault != BusSlotFault.None
        ? IOBusPart.PausedReason : BusPanelState.EmptyListKey(Draft.Kind, slot);

    private BusSlotConfig Slot => Draft.Editing ?? BusSlotConfig.New(Math.Max(0, Draft.EditingOrdinal));

    internal int SelectedCount => _covered || Draft.IsReadOnly || _selection.IsMarqueeActive ? 0 : _selection.Count;

    internal string? SelectedRuleId => SelectedCount == 1 ? RuleDrawnAt(_selection.Single) : null;

    protected override bool BuildContent(UiComposition builder)
    {
        if (Draft.Editing == null) return false;
        var text = _owner.Text;
        var slot = Slot;
        var icons = _owner.ButtonIcons;
        // Every panel is as wide as the list's intake, so their edges line up.
        var body = TerminalWindowMetrics.GetGridWidth(_owner.Metrics) + 2 * MachineryBox.RecessInset;

        MachinerySection.BeginPanel(builder, SlotTitle(slot), body);
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        builder.BeginGrid(1, _owner.Metrics.SlotPixels, _owner.Metrics.SlotPixels, spacing: 0f);
        _icon = new UiItemGrid(_owner.Pictures, showBadge: false, _owner.Metrics);
        _icon.Build(builder, 1, _ => { }, _ => Edit(() => Draft.ClearAppearance()));
        builder.End();
        _offMark = new BusSlotOffMark(_icon, _owner);
        PaintIcon(slot);
        _targetButton = UiIconButton.AddIcon(builder, icons, "button_bus_target", slot.Target != null, () => { }, Control * 1.5f);
        _targetButton.Root.AddComponent<TerminalSlotClick>().Initialize(() => Edit(() => Draft.ClearTarget()));
        RefreshTargetHint();
        var nameInput = builder.AddInput(text.Get("bus_name_placeholder"), slot.Name ?? string.Empty, value =>
        {
            if (Window.IsTopScreen(this)) Draft.SetName(value);
        });
        RuleCardWidgets.SetSize(nameInput, NameWidth, Control);
        TerminalTooltipPresenter.SetText(nameInput, text.Get("bus_name_tip"));
        builder.End();

        BuildColor(builder, slot);
        builder.End();
        BuildUnread(builder, slot, body);
        if (!Draft.EditsFluids) BuildGlobalRules(builder, slot, body);

        MachinerySection.BeginPanel(builder, text.Get(slot.Mode == PartitionMode.Whitelist
            ? "partition_mode_whitelist" : "partition_mode_blacklist"), body);
        var listHint = text.Get((Draft.EditsFluids ? "bus_fluid_list_" : "bus_list_") +
            (slot.Mode == PartitionMode.Whitelist ? "whitelist" : "blacklist"));
        var hint = builder.AddLabel(listHint);
        RuleCardWidgets.FixWidth(hint.Root, body);
        RuleCardWidgets.Ellipsis(hint);
        EllipsisHint.Attach(hint, listHint);
        if (hint.Text != null) hint.Text.color = MachineryStyle.BUTTON_TEXT_DISABLED;
        MachinerySection.BeginIntake(builder, body, 0f);
        builder.BeginGrid(BusDraft.ListColumns, _owner.Metrics.SlotPixels, _owner.Metrics.SlotPixels,
            spacing: TerminalWindowMetrics.CellSpacing);
        _list = new UiItemGrid(_owner.Pictures, showBadge: true, _owner.Metrics);
        _list.Build(builder, ListCapacity, _ => { }, clickTint: false);
        for (var index = 0; index < ListCapacity; index++)
            if (_list.Button(index) is { } button) NativeWindowLayer.BlockWindowDrag(button.Root);
        builder.End();
        builder.End();
        builder.End();
        _landing = -1;
        _refused = -1;
        _iconLanding = false;
        FillList();

        _message = builder.AddLabel(string.Empty);
        TerminalControls.Wrap(_message, body);
        RefreshConfigNotice();

        _drops = builder.CurrentContainer.gameObject.AddComponent<SampleDropHandler>();
        _drops.Initialize(Window.CustomWindow, _owner.InputShield, OnSample, SampleTargetAt,
            report: _owner.Log.Sink(LogVerbosity.Warning, "import_bus_sample_failed"), activePage: () => Window.IsTopScreen(this));
        builder.CurrentContainer.gameObject.AddComponent<FrameHandler>().Initialize(Tick);
        _lore.Bind(builder.CurrentContainer.gameObject);
        SelectionFrames.Strip(builder.CurrentContainer);
        _band = new TerminalSelectionBandView(builder.CurrentContainer);
        return true;
    }

    private void BuildColor(UiComposition builder, BusSlotConfig slot)
    {
        var text = _owner.Text;
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        var current = new StackingMarker((slot.Color.R << 16) | (slot.Color.G << 8) | slot.Color.B);
        var colorInput = builder.AddInput(text.Get("stacking_marker_placeholder"), current.Format(), value =>
        {
            if (!Window.IsTopScreen(this)) return;
            if (StackingMarker.TryParse(value, out var marker)) SetColor(marker);
            else ShowMessage("bus_color_invalid");
        });
        RuleCardWidgets.SetSize(colorInput, ColorInputWidth, Control);
        TerminalTooltipPresenter.SetText(colorInput, text.Get("bus_color_tip"));
        ColorSwatches.AddPreview(builder, RgbTint.Of(current.Rgb), Control);
        ColorSwatches.AddPresets(builder, current.Rgb, Control, marker => RgbTint.Of(marker.Rgb), SetColor);
        builder.End();
    }

    private void SetColor(StackingMarker marker)
    {
        if (Draft.SetColor(new BusSlotColor((byte)(marker.Rgb >> 16), (byte)(marker.Rgb >> 8), (byte)marker.Rgb))) Redraw();
    }

    private string SlotTitle(BusSlotConfig slot) => slot.Name is { Length: > 0 } name
        ? ProbablyStolen.DigitalStorage.Client.Tooltips.TooltipLiteralText.ForRichText(name)
        : _owner.Text.Get("bus_slot_unnamed", slot.Ordinal + 1);

    private void BuildGlobalRules(UiComposition builder, BusSlotConfig slot, float body)
    {
        var text = _owner.Text;
        if (slot.GlobalRules.Count == 0) return;
        MachinerySection.BeginPanel(builder, text.Get("bus_global_rules"), body);
        foreach (var rule in slot.GlobalRules)
        {
            var id = rule.RuleId;
            builder.BeginRow(Gap, TextAnchor.MiddleLeft);
            RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, body);
            var summary = rule.Name ?? _owner.RuleText.Summary(rule);
            var summaryLabel = builder.AddLabel(summary);
            RuleCardWidgets.Ellipsis(summaryLabel);
            EllipsisHint.Attach(summaryLabel, summary);
            var layout = summaryLabel.Root.GetComponent<LayoutElement>() ?? summaryLabel.Root.AddComponent<LayoutElement>();
            layout.flexibleWidth = 1f;
            var edit = UiIconButton.AddIcon(builder, _owner.ButtonIcons, "button_edit", false, () => OpenGlobal(id), Control);
            TerminalTooltipPresenter.SetButtonText(edit, text.Get("bus_global_edit_tip"));
            var delete = UiIconButton.AddIcon(builder, _owner.ButtonIcons, "button_delete_global", false,
                () => Edit(() => Draft.RemoveGlobal(id)), Control);
            TerminalTooltipPresenter.SetButtonText(delete, text.Get("bus_global_delete_tip"));
            builder.End();
        }

        builder.End();
    }

    // Unreadable settings are only dropped when the player asks; until then they are saved back as they are.
    private void BuildUnread(UiComposition builder, BusSlotConfig slot, float body)
    {
        if (slot.UnreadCount == 0 && slot.Fault == BusSlotFault.None) return;
        var text = _owner.Text;
        MachinerySection.BeginPanel(builder, text.Get("bus_unread_title"), body);
        var note = builder.AddLabel(slot.Fault == BusSlotFault.None ? text.Get("bus_slot_unread", slot.UnreadCount)
            : text.Get(IOBusPart.PausedReason));
        FluidConditionPanel.Note(note, body);
        if (!Draft.IsReadOnly)
        {
            var discard = builder.AddPointerButton(text.Get("bus_unread_discard"), () => Edit(Draft.DiscardUnread));
            TerminalControls.FitWidth(discard, Control, body);
            TerminalTooltipPresenter.SetButtonText(discard, text.Get("bus_unread_discard_tip"));
        }

        builder.End();
    }

    private void PaintIcon(BusSlotConfig slot)
    {
        if (_icon == null) return;
        var picture = _owner.SlotPicture(slot);
        _icon.SetEntry(0, picture, showPicture: picture != null, interactable: !Draft.IsReadOnly, badgeText: null);
        _icon.SetTooltip(0, _owner.Text.Get("bus_icon_tip"));
        _offMark?.Set(0, !slot.Enabled);
    }

    // Changes that alter what the page draws redraw it; typed fields save without a redraw so they keep focus.
    private void Edit(Func<bool> change)
    {
        if (Window.IsTopScreen(this) && change()) Redraw();
    }

    /// <summary>Updates the target button's hint after the slot or its target changed.</summary>
    internal void RefreshTargetHint()
    {
        if (_targetButton == null || Draft.Editing == null) return;
        var slot = Slot;
        var text = _owner.Text;
        var where = slot.Target == null ? text.Get("bus_state_unlinked") : slot.LastPath ?? text.Get("bus_state_connected");
        if (slot.Target != null) where += "\n" + text.Get(slot.Content == BusSlotContent.Fluids ? "bus_target_moves_fluid" : "bus_target_moves_items");
        TerminalTooltipPresenter.SetButtonText(_targetButton, where + "\n" + text.Get("bus_target_tip"));
    }

    private void FillList()
    {
        if (_list == null || Draft.Editing == null) return;
        var badges = _owner.RuleBadges();
        for (var index = 0; index < ListCapacity; index++)
        {
            var ruleId = Draft.RuleIdAt(index);
            _drawnRuleIds[index] = ruleId;
            if (ruleId == null)
            {
                _list.SetEmpty(index, interactable: !Draft.IsReadOnly);
                continue;
            }

            var picture = Draft.EditsFluids ? _owner.FluidPicture(Draft.FluidRuleAt(index)!) : _owner.RulePicture(Draft.List!.At(index)!);
            _list.SetEntry(index, picture, showPicture: picture != null, interactable: true, badgeText: badges?.Invoke(ruleId));
        }
        _hint.Hide();
        ApplyTones();
    }

    private void ApplyTones()
    {
        if (_list == null) return;
        var source = _pointer.IsDragging ? _pointer.SourceSlot : -1;
        for (var index = 0; index < ListCapacity; index++)
            _list.SetTone(index, index == source ? SlotTone.Source
                : index == _landing ? SlotTone.Target
                : index == _refused ? SlotTone.Refused
                : _selection.Contains(index) ? SlotTone.Selected
                : SlotTone.Normal);
        _icon?.SetTone(0, _iconLanding ? SlotTone.Target : SlotTone.Normal);
    }

    private RichTextBuilder Hints(RichTextBuilder lore)
    {
        var text = _owner.Text;
        return lore.Section(text.Get("partition_hint_title"))
            .Hint(text.Get("partition_hint_left"))
            .Hint(text.Get("slot_hint_double"))
            .Hint(text.Get("partition_hint_right"))
            .Hint(text.Get("partition_hint_middle"));
    }

    private RichTextBuilder FluidLore(BusFluidRule rule)
    {
        var text = _owner.Text;
        var lines = rule.Conditions.Select(condition => FluidConditionText.Describe(text, condition)).ToArray();
        var lore = new RichTextBuilder(40).Title(rule.Name ?? lines[0]);
        foreach (var line in rule.Name == null ? lines.Skip(1) : lines) lore.Detail(line);
        return lore;
    }

    private void ShowLore(int index)
    {
        if (Draft.EditsFluids)
        {
            if (Draft.FluidRuleAt(index) is { } fluid) _lore.SetContent(Hints(FluidLore(fluid)));
        }
        else if (Draft.List?.At(index) is { } rule)
            _lore.SetContent(Hints(new RichTextBuilder(40).Title(rule.Name ?? _owner.RuleText.Summary(rule))));
    }

    private void HideLore()
    {
        _lore.Hide();
        _list?.HideTooltips();
    }

    // Sample previews: a terminal sample or a native item over the list shows the slot it lands on, as the partition
    // panel does; red when the list is full.

    private Camera? Camera()
    {
        var canvas = Window.CustomWindow.root.GetComponentInParent<Canvas>();
        return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }

    private bool OverIcon(Vector2 point) =>
        _icon?.Button(0) is { } icon && RectTransformUtility.RectangleContainsScreenPoint(icon.Rect, point, Camera());

    private bool OverList(Vector2 point) =>
        _list?.Root != null && RectTransformUtility.RectangleContainsScreenPoint(_list.Root, point, Camera());

    private void PreviewSample(Vector2 point, ItemKey? key, bool detailed)
    {
        var list = Draft.List;
        if (list == null || _list == null)
        {
            ClearPreview();
            return;
        }

        if (OverIcon(point))
        {
            SetPreview(-1, icon: true);
            return;
        }

        if (!OverList(point))
        {
            ClearPreview();
            return;
        }

        var index = _list.IndexAt(point, Camera(), ListCapacity);
        if (Draft.EditsFluids)
        {
            var cell = Draft.FluidLandingSlot(index);
            SetPreview(cell, icon: false, refused: cell < 0 ? index : -1);
            return;
        }

        if (key == null || !FallbackItemKey.HasIdentifier(key))
        {
            SetPreview(-1, icon: false, refused: index);
            return;
        }

        var landing = list.PreviewSample(key, index, detailed).Slot;
        SetPreview(landing, icon: false, refused: landing < 0 ? index : -1);
    }

    // Only the slot the item would land in, or the slot it cannot land in, changes colour; the list stays as it is.
    private void SetPreview(int landing, bool icon, int refused = -1)
    {
        if (_landing == landing && _iconLanding == icon && _refused == refused) return;
        _landing = landing;
        _iconLanding = icon;
        _refused = refused;
        ApplyTones();
    }

    private void ClearPreview() => SetPreview(-1, icon: false);

    private void AddSamples(int index, IReadOnlyList<TerminalRuleSample> samples, bool detailed)
    {
        var list = Draft.List;
        ClearPreview();
        if (list == null || samples.Count == 0) return;
        if (Draft.EditsFluids)
        {
            foreach (var sample in samples)
                if (!AddFluid(index, sample.Item == null ? null : FluidPartitionBoard.ReadSample(sample.Item), samples.Count == 1)) break;
            Redraw();
            return;
        }

        foreach (var sample in samples)
        {
            if (!FallbackItemKey.HasIdentifier(sample.Key))
            {
                ShowMessage("partition_sample_unsupported");
                continue;
            }

            var key = sample.Key.IsCanonical ? sample.Key : new ItemKey(sample.Key.Identifier);
            var icon = BusAppearancePictures.CaptureRule(sample.Picture);
            var result = list.AddSample(key, index, detailed, icon);
            if (result.Status == DraftAddStatus.Full)
            {
                ShowMessage("bus_list_full");
                break;
            }
            if (result.Status == DraftAddStatus.Duplicate && samples.Count == 1) ShowMessage("partition_duplicate_found");
        }
        Redraw();
    }

    // False when the grid is full, so no further sample is tried.
    private bool AddFluid(int index, FluidMixture? sample, bool single)
    {
        if (sample == null || sample.IsEmpty)
        {
            ShowMessage(sample == null ? "fluid_partition_not_container" : "fluid_partition_empty_sample");
            return true;
        }

        var status = Draft.AddFluidSample(sample, index, IOBusWindow.ColorOf(sample)).Status;
        if (status == DraftAddStatus.Duplicate && single) ShowMessage("partition_duplicate_found");
        if (status == DraftAddStatus.Full) ShowMessage("bus_list_full");
        return status is DraftAddStatus.Added or DraftAddStatus.Duplicate;
    }

    private void SetAppearance(ItemPicture? picture, Func<bool>? stillValid = null)
    {
        ClearPreview();
        var appearance = BusAppearancePictures.Capture(picture);
        if (stillValid?.Invoke() == false) return;
        if (appearance == null)
        {
            ShowMessage("bus_icon_unsupported");
            return;
        }
        Edit(() => Draft.SetAppearance(appearance));
    }

    public bool Accepts(PointerPoint point)
    {
        if (_covered || Draft.IsReadOnly || Draft.Editing == null || !Window.CustomWindow.IsVisible) return false;
        var position = new Vector2(point.X, point.Y);
        return SampleTargetAt(position) != null && SampleDropHandler.IsPointerOverWindow(Window.CustomWindow, _owner.InputShield, position);
    }

    public void Hover(PointerPoint point, IReadOnlyList<ItemKey> samples)
    {
        _sinkHovering = true;
        PreviewSample(new Vector2(point.X, point.Y), samples.Count > 0 ? samples[0] : null, SampleDropModifier.Detailed);
    }

    public void ClearHover()
    {
        _sinkHovering = false;
        ClearPreview();
    }

    public Action? PrepareCommit(PointerPoint point, IReadOnlyList<TerminalRuleSample> samples, ItemPicture? representative)
    {
        var position = new Vector2(point.X, point.Y);
        if (samples.Count == 0 || SampleTargetAt(position) is not { } original) return null;
        var detailed = SampleDropModifier.Detailed;
        return () =>
        {
            if (!ReferenceEquals(TerminalSampleSinks.Find<ITerminalSampleSink>(point), this) || !original.Matches(SampleTargetAt(position))) return;
            if (original.Position == IconTarget) SetAppearance(representative);
            else AddSamples(original.Position, samples, detailed);
        };
    }

    void ITerminalFluidSampleSink.Hover(PointerPoint point)
    {
        _sinkHovering = true;
        var position = new Vector2(point.X, point.Y);
        if (OverIcon(position) || !Draft.EditsFluids) SetPreview(-1, icon: false, refused: OverList(position) ? _list!.IndexAt(position, Camera(), ListCapacity) : -1);
        else PreviewSample(position, null, detailed: false);
    }

    Action? ITerminalFluidSampleSink.PrepareCommit(PointerPoint point, FluidMixture sample)
    {
        var position = new Vector2(point.X, point.Y);
        if (SampleTargetAt(position) is not { } original || original.Position == IconTarget) return null;
        return () =>
        {
            if (!ReferenceEquals(TerminalSampleSinks.Find<ITerminalFluidSampleSink>(point), this) || !original.Matches(SampleTargetAt(position))) return;
            ClearPreview();
            if (!Draft.EditsFluids)
            {
                ShowMessage("bus_fluid_sample_needs_container");
                return;
            }

            AddFluid(original.Position, sample, single: true);
            Redraw();
        };
    }

    /// <summary>Redraws the page from the draft.</summary>
    internal void Redraw()
    {
        if (!_covered) RefreshContent();
    }

    internal void RefreshConfigNotice()
    {
        if (_message?.Text == null) return;
        var key = BusSlotMessage.Select(_actionMessage, _owner.ConfigNotice, SlotWarning(Slot));
        _message.SetText(key == null ? string.Empty : _owner.Text.Get(key));
    }

    internal void ShowMessage(string key)
    {
        _actionMessage = key;
        _message?.SetText(_owner.Text.Get(key));
    }

    private void Tick()
    {
        var window = Window.CustomWindow;
        if (_covered || !Window.IsTopScreen(this) || !window.IsVisible || _list == null) return;
        if (Draft.IsReadOnly && _back.HasActiveGesture) EndListGesture();
        if (_drag.IsDragging)
        {
            _drag.Update();
            if (!_drag.IsDragging) Redraw();
            return;
        }

        var camera = Camera();
        var mouse = (Vector2)Input.mousePosition;
        var over = SampleDropHandler.IsPointerOverWindow(window, _owner.InputShield);
        if (ItemMouseDragHandler.current is { IsDraggingItem: true } nativeDrag)
        {
            EndListGesture();
            _hint.Hide();
            if (over && !Draft.IsReadOnly && nativeDrag.GetCurrentItem() is GameItem dragged)
            {
                var detailed = SampleDropModifier.Detailed;
                var key = OverList(mouse) ? SampleIdentity(dragged, detailed) : null;
                PreviewSample(mouse, key, detailed);
            }
            else ClearPreview();
            return;
        }

        if (!over || ItemMultiSelectHandler.current?.IsGroupDragging == true)
        {
            EndListGesture();
            _highlighter.Hide();
            _hint.Hide();
            return;
        }

        if (!_selection.IsMarqueeActive && !_pointer.IsPressed && _targetButton != null &&
            RectTransformUtility.RectangleContainsScreenPoint(_targetButton.Rect, mouse, camera))
        {
            if (Input.GetMouseButtonDown(0) && !Draft.IsReadOnly)
            {
                _highlighter.Hide();
                _drag.Begin();
            }
            else _highlighter.ShowSlot(Draft.Editing);
            return;
        }

        _highlighter.Hide();
        var index = _list.IndexAt(mouse, camera, ListCapacity);
        TrackList(index, mouse, camera);
        // A double click can open the rule page in the call above.
        if (_covered) return;
        var canShow = !_back.HasActiveGesture && !Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2);
        _hint.Refresh(index, index >= 0 ? Draft.RuleIdAt(index) : null, canShow);
        _lore.FollowPointer();
    }

    private void TrackList(int index, Vector2 mouse, Camera? camera)
    {
        if (Draft.IsReadOnly || Draft.Editing == null) return;

        var down = new[] { Input.GetMouseButtonDown(0), Input.GetMouseButtonDown(1), Input.GetMouseButtonDown(2) };
        var count = down.Count(value => value);
        if (count > 1 || (_pointer.IsPressed && ConflictingButtons(_pointer.Button)) ||
            (_selection.IsMarqueeActive && (Input.GetMouseButton(1) || Input.GetMouseButton(2))))
        {
            EndListGesture();
            return;
        }

        var gate = new SlotInputGate(true, true, false, false);
        if (count == 1)
        {
            if (_list?.Root is not { } grid || !NativeWindowLayer.AllowsTerminalContentGesture(Window.CustomWindow, grid, mouse, camera))
            {
                EndListGesture();
                return;
            }

            var button = (SlotPointerButton)Array.FindIndex(down, value => value);
            var rule = index < 0 ? null : Draft.RuleIdAt(index);
            if (index >= 0 && _drawnRuleIds[index] != rule) return;
            if (button == SlotPointerButton.Left && rule == null)
            {
                _pointer.Cancel();
                _marqueeOrigin = new PointerPoint(mouse.x, mouse.y);
                _selection.BeginMarquee(_marqueeOrigin, _generation);
                Window.RefreshButtons();
            }
            else if (rule != null) _pointer.Press(button, index, rule, _generation, gate);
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
            if (!_selection.IsMultiple || !_selection.Contains(_pointer.SourceSlot)) _pointer.Move(index);
            ApplyTones();
            return;
        }

        if (!Input.GetMouseButtonUp((int)pressed)) return;
        var source = _pointer.SourceSlot;
        var identity = Draft.RuleIdAt(_pointer.IsDragging ? source : index);
        if (_pointer.IsDragging && index >= 0 && _drawnRuleIds[index] != Draft.RuleIdAt(index))
        {
            EndListGesture();
            return;
        }
        var gesture = _pointer.Release(pressed, index, identity, _generation, gate, false, Time.unscaledTime);
        EndListGesture();
        if (identity == null) return;
        switch (gesture)
        {
            case SlotGesture.Select:
                _selection.Select(index);
                ApplyTones();
                Window.RefreshButtons();
                break;
            case SlotGesture.Configure:
                OpenRule(index);
                break;
            case SlotGesture.Delete:
                DeleteRules(_selection.IsMultiple && _selection.Contains(index) ? _selection.Selected : new[] { index });
                break;
            case SlotGesture.Duplicate when !_selection.IsMultiple:
                DuplicateRule(index);
                break;
            case SlotGesture.Move when index >= 0 && index != source:
                if (Draft.MoveRule(source, index)) _selection.Clear();
                Redraw();
                break;
        }
    }

    private void DuplicateRule(int index)
    {
        if (Draft.RuleIdAt(index) == null) return;
        if (Draft.DuplicateRule(index).Status == DraftAddStatus.Full) ShowMessage("bus_list_full");
        _selection.Clear();
        Redraw();
    }

    private static bool ConflictingButtons(SlotPointerButton pressed) =>
        Input.GetMouseButton(0) && pressed != SlotPointerButton.Left ||
        Input.GetMouseButton(1) && pressed != SlotPointerButton.Right ||
        Input.GetMouseButton(2) && pressed != SlotPointerButton.Middle;

    private void TrackMarquee(Vector2 mouse, Camera? camera)
    {
        var current = new PointerPoint(mouse.x, mouse.y);
        var candidates = new List<DragSelectionCandidate<int>>();
        for (var index = 0; index < ListCapacity; index++)
            if (Draft.RuleIdAt(index) != null && _list != null && _list.TryGetScreenBounds(index, camera, out var bounds) && bounds.HasArea)
                candidates.Add(new DragSelectionCandidate<int>(index, bounds, index));

        if (Input.GetMouseButton(0))
        {
            _selection.UpdateMarquee(current, candidates, _generation);
            if (_selection.IsMarqueeActive && PointerRectangle.TryCreate(_marqueeOrigin, current, out var area)) _band?.Show(area, camera);
            else _band?.Hide();
        }
        else if (Input.GetMouseButtonUp(0))
        {
            _selection.CompleteMarquee(current, candidates, _generation);
            _band?.Hide();
            Window.RefreshButtons();
        }
        else EndListGesture();
        ApplyTones();
    }

    private void EndListGesture()
    {
        _pointer.Cancel();
        if (_selection.CancelMarquee()) Window.RefreshButtons();
        _band?.Hide();
        ApplyTones();
    }

    private const int IconTarget = -2;

    private SampleDropTarget? SampleTargetAt(Vector2 pointer)
    {
        if (_covered || !Window.IsTopScreen(this) || Draft.IsReadOnly || Draft.Editing is not { } slot ||
            !ReferenceEquals(_owner.SlotScreen, this)) return null;
        if (_icon != null && OverIcon(pointer)) return new SampleDropTarget(_icon, slot, IconTarget);
        if (_list != null && OverList(pointer)) return new SampleDropTarget(_list, slot, _list.IndexAt(pointer, Camera(), ListCapacity));
        return null;
    }

    private static ItemKey? SampleIdentity(GameItem item, bool readDetails)
    {
        var identifier = item.identifier;
        if (string.IsNullOrWhiteSpace(identifier)) return null;
        return readDetails ? StorageService.Identify(item) : new ItemKey(identifier);
    }

    private void OnSample(GameItem item, Vector2 point, Func<bool> stillValid)
    {
        if (SampleTargetAt(point) is not { } target) return;
        if (target.Position == IconTarget)
        {
            SetAppearance(_owner.Pictures.Capture(item), stillValid);
            return;
        }
        if (Draft.EditsFluids)
        {
            var sample = FluidPartitionBoard.ReadSample(item);
            if (!stillValid()) return;
            ClearPreview();
            AddFluid(target.Position, sample, single: true);
            Redraw();
            return;
        }

        var detailed = SampleDropModifier.Detailed;
        var key = SampleIdentity(item, readDetails: true);
        if (key == null)
        {
            if (stillValid()) ShowMessage("partition_sample_unsupported");
            return;
        }
        var picture = _owner.Pictures.Capture(item);
        if (stillValid()) AddSamples(target.Position, new[] { new TerminalRuleSample(key, picture, item) }, detailed);
    }

    private string? RuleDrawnAt(int index) => index >= 0 && index < ListCapacity && Draft.RuleIdAt(index) is { } ruleId &&
        _drawnRuleIds[index] == ruleId ? ruleId : null;

    private void OpenRule(int index)
    {
        if (RuleDrawnAt(index) is not { } ruleId) return;
        if (Draft.EditsFluids) Window.PushScreen(new IOBusFluidRuleScreen(_owner, ruleId));
        else Window.PushScreen(new IOBusRuleScreen(_owner, Draft.List!.At(index)!, isGlobal: false, isNew: false));
    }

    private void OpenGlobal(string ruleId)
    {
        var rule = Slot.GlobalRules.FirstOrDefault(candidate => candidate.RuleId == ruleId);
        if (rule != null) Window.PushScreen(new IOBusRuleScreen(_owner, rule, isGlobal: true, isNew: false));
    }

    /// <summary>Opens a new global rule, or a new fluid rule on a fluid slot; it is stored once it is valid.</summary>
    internal void AddRule()
    {
        if (Draft.IsReadOnly || Draft.Editing == null) return;
        if (Draft.EditsFluids)
        {
            if (Draft.FluidLandingSlot(0) < 0) ShowMessage("bus_list_full");
            else Window.PushScreen(new IOBusFluidRuleScreen(_owner, Draft.NewRuleId()));
            return;
        }

        var field = PartitionFieldRegistry.All.First();
        var rule = new PartitionRule(Draft.NewRuleId(), Slot.GlobalRules.Count, null, null,
            new[] { new PartitionCondition(field.Id, field.Operators[0]) });
        Window.PushScreen(new IOBusRuleScreen(_owner, rule, isGlobal: true, isNew: true));
    }

    // Dock actions

    /// <summary>Turns the slot on or off without rebuilding the page.</summary>
    internal void PressSwitch()
    {
        if (!Window.IsTopScreen(this) || Draft.Editing is not { } slot) return;
        _actionMessage = null;
        if (!Draft.SetEnabled(!slot.Enabled)) return;
        // Replacing an unreadable switch also changes the panel about unreadable settings.
        if (Slot.UnreadCount != slot.UnreadCount) Redraw();
        else PaintIcon(Slot);
    }

    internal void ConfigureSelected()
    {
        if (_selection.Single >= 0) OpenRule(_selection.Single);
    }

    internal void DeleteSelected()
    {
        if (SelectedCount != 0) DeleteRules(_selection.Selected);
    }

    private void DeleteRules(IReadOnlyList<int> slots)
    {
        if (Draft.IsReadOnly || !Draft.RemoveRules(slots)) return;
        _selection.Clear();
        Redraw();
    }

    internal void DuplicateSelected()
    {
        if (_selection.Single >= 0) DuplicateRule(_selection.Single);
    }

    public override bool HandleBack()
    {
        if (_drag.IsDragging)
        {
            _drag.Cancel();
            return true;
        }

        if (!_back.Cancel()) return false;
        _band?.Hide();
        ApplyTones();
        Window.RefreshButtons();
        return true;
    }


    internal override bool HasLayoutGesture => _back.HasActiveGesture || _drag.IsDragging;

    internal override bool HasTransientInteraction => _sinkHovering || _drops?.HasNativeRelease == true ||
        (ItemMouseDragHandler.current?.IsDraggingItem == true && (_iconLanding || _landing >= 0 || _refused >= 0));

    internal override SubScreen CreateLayoutPage()
    {
        if (_covered) return CreateReturnPage();
        var candidate = new IOBusSlotScreen(_owner) { _actionMessage = _actionMessage, _generation = _generation + 1 };
        candidate._selection.Restore(_selection);
        candidate._selection.Retain(slot => RuleDrawnAt(slot) != null);
        return candidate;
    }

    internal override void OnCovered()
    {
        _covered = true;
        ClearPreview();
        _hint.Hide();
        _drag.Cancel();
        _highlighter.Hide();
        _pointer.Cancel();
        _selection.Clear();
        _band?.Hide();
    }

    internal void RememberSelectionOnReturn(string? ruleId) => _returnRuleId = ruleId;

    internal override SubScreen CreateReturnPage()
    {
        var candidate = new IOBusSlotScreen(_owner);
        if (_returnRuleId != null && !Draft.IsReadOnly)
            for (var index = 0; index < ListCapacity; index++)
                if (Draft.RuleIdAt(index) == _returnRuleId) candidate._selection.Select(index);
        return candidate;
    }

    internal override void Publish()
    {
        _sinkRegistration ??= TerminalSampleSinks.Register(this);
        _owner.SlotScreen = this;
    }

    internal override void Dispose()
    {
        _pointer.Cancel();
        _selection.Clear();
        _band?.Dispose();
        _band = null;
        _drag.Dispose();
        _highlighter.Dispose();
        _lore.Dispose();
        _sinkRegistration?.Dispose();
        _sinkRegistration = null;
        _drops = null;
        if (ReferenceEquals(_owner.SlotScreen, this)) _owner.SlotScreen = null;
        base.Dispose();
    }

    private sealed class FrameHandler : MonoBehaviour
    {
        private Action? _tick;

        internal void Initialize(Action tick) => _tick = tick;

        private void Update() => _tick?.Invoke();
    }
}
