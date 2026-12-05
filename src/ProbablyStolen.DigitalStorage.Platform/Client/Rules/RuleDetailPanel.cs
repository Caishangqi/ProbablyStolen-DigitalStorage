using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets.RuleCardWidgets;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rules;

/// <summary>What a page that shows a rule detail panel provides to it.</summary>
internal interface IRuleDetailHost
{
    /// <summary>Gets the rule being edited, or null after a failed save left the page.</summary>
    RuleDraft? Detail { get; }

    /// <summary>Gets whether the page still edits its target.</summary>
    bool IsActive { get; }

    /// <summary>Gets whether the page is redrawing; edits that end during a redraw belong to the redraw.</summary>
    bool IsRendering { get; }

    /// <summary>Gets the window the panel is drawn in.</summary>
    CustomUIWindow? Window { get; }

    /// <summary>Gets the page's shared dropdown.</summary>
    PopupDropdown? Dropdown { get; }

    /// <summary>Saves the edited rule when it is valid.</summary>
    void Save();

    /// <summary>Redraws the detail page.</summary>
    void Refresh();

    /// <summary>Redraws the whole page, as after a failed save.</summary>
    void Rerender();

    /// <summary>Fits the active detail page without using the overview's dimensions.</summary>
    void FitContent();
}

/// <summary>
/// The rule detail page: header with picture and name, condition cards, the add-condition, copy-details and
/// sample-attribute buttons, and the sample attribute table. It edits a <see cref="RuleDraft"/> and reports through its host.
/// </summary>
internal sealed class RuleDetailPanel
{
    private const float Gap = 3f;
    private const float ControlHeight = RuleCardWidgets.ControlHeight;
    // The rule page header keeps the original slot size; only the overview grid follows the slot size setting.
    private const float RulePicturePixels = SlotMetrics.BaseSlotPixels;
    private const float FieldWidth = 156f;
    private const float OperatorWidth = 76f;
    private const float ValueWidth = 140f;
    private const float NumberWidth = 120f;
    private const float RangeWidth = 56f;
    private const float RangeSeparatorWidth = 10f;
    private const float UnitWidth = 32f;
    private const int VisibleCards = 4;
    private const int SampleRowsBeforeScroll = 5;
    private const float SampleRowHeight = 22f;
    private const float SampleGap = 2f;
    private readonly RuleText _text;
    private readonly ButtonIcons _icons;
    private readonly ItemPictureCapture _pictures;
    private readonly IRuleDetailHost _host;
    private readonly List<Image> _layers = new();
    private RectTransform? _diagnostics;
    private int? _diagnosticsRequestedFrame;
    private ScrollRect? _scroll;
    private ItemAttributeSet? _sample;
    private ItemKey? _displayKey;
    private Func<IReadOnlyList<ItemKey>>? _knownItems;
    private float _bodyWidth;

    /// <param name="text">The rule texts.</param>
    /// <param name="icons">The button icons.</param>
    /// <param name="pictures">Captures the sample picture.</param>
    /// <param name="host">The page showing the panel.</param>
    internal RuleDetailPanel(RuleText text, ButtonIcons icons, ItemPictureCapture pictures, IRuleDetailHost host)
    {
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _pictures = pictures ?? throw new ArgumentNullException(nameof(pictures));
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>
    /// Gets the hidden native border around the rule picture, the slot a dropped sample fills; pages that take samples
    /// show it while an item is dragged. Null before the first build.
    /// </summary>
    internal Image? SampleHighlight { get; private set; }

    /// <summary>Gets or sets whether the sample attribute table is shown.</summary>
    internal bool ShowSample { get; set; }

    /// <summary>Gets how far the condition list is scrolled from its top, for keeping it across a redraw.</summary>
    internal float ScrollOffset => _scroll != null && _scroll.content != null && _scroll.viewport != null
        ? Mathf.Max(0f, _scroll.content.rect.height - _scroll.viewport.rect.height) * (1f - _scroll.verticalNormalizedPosition)
        : 0f;

    /// <summary>Forgets the controls of the last build; the redraw replaces them.</summary>
    internal void Reset()
    {
        _layers.Clear();
        SampleHighlight = null;
        _diagnostics = null;
        _diagnosticsRequestedFrame = null;
        _scroll = null;
    }

    /// <summary>Builds the panel for a rule.</summary>
    /// <param name="builder">The builder of the page content.</param>
    /// <param name="rule">The rule being edited.</param>
    /// <param name="sample">The sample's attributes, or null.</param>
    /// <param name="displayKey">The sample identity, whose exposed features become extra fields, or null.</param>
    /// <param name="picture">The picture shown in the header, or null.</param>
    /// <param name="bodyWidth">The width of the page body.</param>
    /// <param name="knownItems">
    /// Reads items whose features and tags the field list offers besides the sample's, such as everything stored; read
    /// only when the list opens. Null offers the fixed fields and the sample's.
    /// </param>
    internal void Build(CustomUIBuilder builder, RuleDraft rule, ItemAttributeSet? sample, ItemKey? displayKey,
        ItemPicture? picture, float bodyWidth, Func<IReadOnlyList<ItemKey>>? knownItems = null)
    {
        Reset();
        _sample = sample;
        _displayKey = displayKey;
        _knownItems = knownItems;
        _bodyWidth = WidthFor(bodyWidth);
        BuildHeader(builder, rule, picture);

        PageTitle.Add(builder, _text.Get("partition_all_conditions"), _bodyWidth,
            _text.Get("partition_condition_count", rule.Rows.Count));

        var cardHeight = ControlHeight + 2 * CardPadding;
        var innerWidth = _bodyWidth - 2 * ListPadding;
        BeginListBox(builder, Gap, _bodyWidth);
        var parent = builder.CurrentContainer;
        builder.BeginScroll(VisibleCards * (cardHeight + Gap) - Gap);
        var view = parent.GetChild(parent.childCount - 1).gameObject;
        var cardWidth = ConfigureListScroll(view, innerWidth, Gap, rule.Rows.Count > VisibleCards);
        _scroll = view.GetComponentInChildren<ScrollRect>(true);
        for (var index = 0; index < rule.Rows.Count; index++) BuildCard(builder, rule, index, cardWidth);
        builder.End();
        builder.End();

        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        FixWidth(builder.CurrentContainer.gameObject, _bodyWidth);
        CustomUIElement? add = null;
        add = TerminalButtonView.AddIcon(builder, _icons, ButtonIcons.Add, false,
            () => OpenFieldPicker(add!, -1), ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, _text.Get("partition_add_condition"));
        if (_displayKey != null)
        {
            CustomUIElement? copy = null;
            copy = TerminalButtonView.AddIcon(builder, _icons, "button_copy", false, () => OpenDetailPicker(copy!), ControlHeight);
            TerminalTooltipPresenter.SetButtonText(copy, _text.Get("partition_copy_details_tip"));
        }
        builder.AddFlexibleSpace();
        var sampleButton = TerminalButtonView.AddIcon(builder, _icons, ButtonIcons.SampleAttributes, ShowSample, () =>
        {
            ShowSample = !ShowSample;
            _host.Refresh();
        }, ControlHeight);
        TerminalTooltipPresenter.SetButtonText(sampleButton, _text.Get("partition_sample_attributes"));
        builder.End();

        builder.BeginColumn(Gap);
        _diagnostics = builder.CurrentContainer;
        RenderDiagnostics(builder, rule);
        builder.End();
        if (ShowSample) BuildSampleTable(builder);
        var dropdown = _host.Dropdown;
        var root = builder.CurrentContainer.gameObject;
        var frame = root.GetComponent<TerminalInventoryRefreshHandler>();
        if (frame == null) frame = root.AddComponent<TerminalInventoryRefreshHandler>();
        frame.Initialize(Tick, hidden: () => dropdown?.Close());
    }

    /// <summary>Gets the width the panel takes for a page body: never narrower than the default page.</summary>
    internal static float WidthFor(float bodyWidth) => Mathf.Max(bodyWidth, TerminalWindowMetrics.GetGridWidth(SlotMetrics.Default) + 36f);

    /// <summary>Scrolls the condition list back to an offset from its top after a redraw.</summary>
    internal void RestoreScroll(float offset)
    {
        if (_scroll == null || _scroll.content == null || _scroll.viewport == null) return;
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)_scroll.transform);
        _scroll.StopMovement();
        var content = _scroll.content;
        var maxOffset = Mathf.Max(0f, content.rect.height - _scroll.viewport.rect.height);
        var clampedOffset = PartitionViewRefreshCoordinator.ClampScrollOffset(offset, content.rect.height,
            _scroll.viewport.rect.height);
        _scroll.verticalNormalizedPosition = maxOffset <= 0f ? 1f : 1f - clampedOffset / maxOffset;
    }

    private void BuildHeader(CustomUIBuilder builder, RuleDraft rule, ItemPicture? picture)
    {
        builder.BeginRow(6f, TextAnchor.MiddleLeft);
        AddRulePicture(builder.CurrentContainer, picture);

        builder.AddInput(_text.Get("partition_rule_name"), rule.Name ?? string.Empty, value =>
        {
            if (_host.IsRendering) return;
            rule.Name = value;
            _host.Save();
            // A failed save leaves the detail page; redraw so later edits never reach a discarded copy.
            if (_host.Detail == null) _host.Rerender();
        }, "rule_name");
        SetSize(builder.Last, _bodyWidth - 6f - RulePicturePixels, ControlHeight);
        InputEllipsis.Attach(builder.Last);
        builder.End();
    }

    private void AddRulePicture(Transform parent, ItemPicture? picture)
    {
        var slot = new GameObject("partition_rule_picture", typeof(RectTransform)).AddComponent<Image>();
        slot.transform.SetParent(parent, false);
        slot.sprite = MachineryStyle.Cell;
        slot.type = Image.Type.Sliced;
        slot.pixelsPerUnitMultiplier = 0.5f;
        slot.raycastTarget = false;
        var layout = slot.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = layout.minHeight = layout.preferredHeight = RulePicturePixels;
        var icon = new GameObject("partition_rule_icon", typeof(RectTransform)).AddComponent<Image>();
        icon.transform.SetParent(slot.transform, false);
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        Stretch(icon.rectTransform);
        var view = (RectTransform)new GameObject("partition_rule_view", typeof(RectTransform)).transform;
        view.SetParent(slot.transform, false);
        Stretch(view);
        _layers.Clear();
        _pictures.Show(view, _layers, icon, picture, true);

        var highlight = new GameObject("partition_rule_drop", typeof(RectTransform)).AddComponent<Image>();
        highlight.transform.SetParent(slot.transform, false);
        var rect = highlight.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(-2f, -2f);
        rect.offsetMax = new Vector2(2f, 2f);
        highlight.type = Image.Type.Sliced;
        highlight.raycastTarget = false;
        highlight.enabled = false;
        SampleHighlight = highlight;
    }

    private void BuildCard(CustomUIBuilder builder, RuleDraft rule, int index, float width)
    {
        var row = rule.Rows[index];
        BeginCard(builder, Gap, width);
        var range = row.Field.Kind == PartitionFieldKind.Number && row.Operator == PartitionOperator.Range;
        var hasUnit = row.Field.Kind == PartitionFieldKind.Number && row.Field.UnitKey != null;
        var (valueWidth, valueControls) = row.Field.Kind switch
        {
            PartitionFieldKind.Number when range => (2 * RangeWidth + RangeSeparatorWidth, 3),
            PartitionFieldKind.Number => (NumberWidth, 1),
            PartitionFieldKind.Bool => (0f, 0),
            _ => (ValueWidth, 1)
        };
        var available = width - 2 * CardPadding - OperatorWidth - ControlHeight - valueWidth -
            (hasUnit ? UnitWidth + Gap : 0f) - (3 + valueControls) * Gap;
        var fieldName = TooltipLiteralText.ForRichText(_text.FieldName(row.Field));
        CustomUIElement? field = null;
        field = PopupDropdown.AddField(builder, fieldName, Mathf.Min(FieldWidth, available), () => OpenFieldPicker(field!, index));
        TerminalTooltipPresenter.SetButtonText(field, fieldName);

        var operators = row.Field.Operators;
        var operatorLabels = operators.Select(op => new DropdownOption(_text.Get(row.Field.Kind == PartitionFieldKind.Bool
            ? (op == PartitionOperator.Is ? "partition_op_yes" : "partition_op_no")
            : "partition_op_" + op.ToString().ToLowerInvariant()))).ToList();
        var currentOperator = Math.Max(0, IndexOf(operators, row.Operator));
        CustomUIElement? op = null;
        if (operatorLabels.Count > 0)
            op = PopupDropdown.AddField(builder, operatorLabels[currentOperator].Label, OperatorWidth, () =>
            Toggle(op!, operatorLabels, currentOperator, choice =>
            {
                rule.SetOperator(index, operators[choice]);
                _host.Save();
                _host.Refresh();
            }));

        switch (row.Field.Kind)
        {
            case PartitionFieldKind.Enum:
                var values = row.Field.EnumValues!;
                AddChoice(builder, rule, index, values.Select(value => _text.EnumText(row.Field, value)).ToList(), values,
                    row.Target?.Text);
                break;
            case PartitionFieldKind.TypeSet:
                AddTypeChoice(builder, rule, index, row.Target);
                break;
            case PartitionFieldKind.Number:
                CustomUIElement? lower = null;
                builder.AddInput(_text.Get("partition_value_placeholder"), NumberText(row.Target), value =>
                {
                    rule.SetTarget(index, ParseNumber(value));
                    CommitValue(lower, NumberText(rule.Rows[index].Target));
                });
                lower = builder.Last;
                SetSize(builder.Last, range ? RangeWidth : NumberWidth, ControlHeight);
                InputEllipsis.Attach(builder.Last);
                if (range)
                {
                    builder.AddLabel("–");
                    SetSize(builder.Last, RangeSeparatorWidth, ControlHeight);
                    if (builder.Last.text != null) builder.Last.text.alignment = TextAlignmentOptions.Center;
                    CustomUIElement? upper = null;
                    builder.AddInput(_text.Get("partition_upper_placeholder"), NumberText(row.Upper), value =>
                    {
                        rule.SetUpper(index, ParseNumber(value));
                        CommitValue(upper, NumberText(rule.Rows[index].Upper));
                    });
                    upper = builder.Last;
                    SetSize(builder.Last, RangeWidth, ControlHeight);
                    InputEllipsis.Attach(builder.Last);
                }
                if (row.Field.UnitKey != null)
                {
                    builder.AddLabel(_text.Get(row.Field.UnitKey));
                    SetSize(builder.Last, UnitWidth, ControlHeight);
                    Ellipsis(builder.Last);
                    EllipsisHint.Attach(builder.Last, _text.Get(row.Field.UnitKey));
                }
                break;
            case PartitionFieldKind.ItemId:
            case PartitionFieldKind.Text:
                CustomUIElement? id = null;
                builder.AddInput(_text.Get("partition_value_placeholder"), row.Target?.Text ?? string.Empty, value =>
                {
                    rule.SetTarget(index, string.IsNullOrWhiteSpace(value) ? null : PartitionValue.Of(value.Trim()));
                    CommitValue(id, rule.Rows[index].Target?.Text ?? string.Empty);
                });
                id = builder.Last;
                SetSize(builder.Last, ValueWidth, ControlHeight);
                InputEllipsis.Attach(builder.Last);
                break;
        }

        builder.AddFlexibleSpace();
        var delete = TerminalButtonView.AddIcon(builder, _icons, "button_delete", false, () =>
        {
            rule.Remove(index);
            _host.Save();
            _host.Refresh();
        }, ControlHeight);
        TerminalTooltipPresenter.SetButtonText(delete, _text.Get("partition_remove_condition_tip"));
        builder.End();
    }

    /// <summary>A value chosen from a list; the first entry asks the player to choose and clears the value.</summary>
    private void AddChoice(CustomUIBuilder builder, RuleDraft rule, int index, IReadOnlyList<string> labels,
        IReadOnlyList<string> values, string? current)
    {
        var options = new List<DropdownOption> { new(_text.Get("partition_choose")) };
        options.AddRange(labels.Select((label, i) => new DropdownOption(TooltipLiteralText.ForRichText(label),
            searchLabel: label + " " + values[i])));
        var selected = current == null ? 0 : Math.Max(0, IndexOf(values, current) + 1);
        CustomUIElement? field = null;
        field = PopupDropdown.AddField(builder, options[selected].Label, ValueWidth, () =>
            Toggle(field!, options, selected, choice =>
            {
                rule.SetTarget(index, choice == 0 ? null : PartitionValue.Of(values[choice - 1]));
                _host.Save();
                _host.Refresh();
            }));
        TerminalTooltipPresenter.SetButtonText(field, options[selected].Label);
    }

    /// <summary>
    /// The types of a type condition, ticked in a list: the condition holds for an item of any ticked type. Confirming
    /// with nothing ticked clears the value.
    /// </summary>
    private void AddTypeChoice(CustomUIBuilder builder, RuleDraft rule, int index, PartitionValue? current)
    {
        var chosen = current?.Texts ?? Array.Empty<string>();
        var types = RuleText.TypeChoices(chosen, _sample);
        var label = TooltipLiteralText.ForRichText(current == null ? _text.Get("partition_choose") : _text.TypeNames(current));
        CustomUIElement? field = null;
        field = PopupDropdown.AddField(builder, label, ValueWidth, () =>
        {
            var dropdown = _host.Dropdown;
            if (dropdown == null || !_host.IsActive) return;
            if (dropdown.IsOpenFor(field!))
            {
                dropdown.Close();
                return;
            }

            var options = types.Select(type =>
            {
                var name = RuleText.TypeName(type);
                return new DropdownOption(TooltipLiteralText.ForRichText(name), searchLabel: name + " " + type);
            }).ToList();
            dropdown.OpenChecklist(field!, options, types.Select(chosen.Contains).ToList(),
                count => _text.Get("partition_type_confirm", count), ticked =>
                {
                    if (_host.Detail != rule) return;
                    rule.SetTarget(index, ticked.Count == 0 ? null : PartitionValue.OfAny(ticked.Select(choice => types[choice])));
                    _host.Save();
                    _host.Refresh();
                }, _text.Get("partition_search_value"));
        });
        TerminalTooltipPresenter.SetButtonText(field, label);
    }

    /// <summary>
    /// Opens the sample's details as a list of ticks, with the ones players tell items apart by already ticked;
    /// confirming adds the ticked conditions the rule does not have yet.
    /// </summary>
    private void OpenDetailPicker(CustomUIElement anchor)
    {
        var detail = _host.Detail;
        var dropdown = _host.Dropdown;
        if (detail == null || dropdown == null || !_host.IsActive || _displayKey == null) return;
        if (dropdown.IsOpenFor(anchor))
        {
            dropdown.Close();
            return;
        }

        var offered = SampleConditions.For(_displayKey, CanonicalAttributeSource.Instance)
            .Where(entry => !detail.Contains(entry.Condition)).ToList();
        var options = offered.Select(entry =>
        {
            var label = _text.ConditionLabel(entry.Condition);
            return new DropdownOption(TooltipLiteralText.ForRichText(label), searchLabel: label + " " + entry.Condition.FieldId);
        }).ToList();
        dropdown.OpenChecklist(anchor, options, offered.Select(entry => entry.Suggested).ToList(),
            count => _text.Get("partition_copy_details_confirm", count), chosen =>
            {
                var edited = _host.Detail;
                if (edited == null || chosen.Count == 0) return;
                edited.AddConditions(chosen.Select(index => offered[index].Condition));
                _host.Save();
                _host.Refresh();
            }, _text.Get("partition_search"), searchHintKey: "partition_attribute_search_tip");
    }

    /// <summary>Opens the field list for a condition, or for a new condition when <paramref name="row"/> is -1.</summary>
    private void OpenFieldPicker(CustomUIElement anchor, int row)
    {
        var fields = MenuFields(includeKnown: true).ToList();
        var options = fields.Select(field =>
        {
            var name = _text.FieldName(field);
            return new DropdownOption(TooltipLiteralText.ForRichText(name),
                TooltipLiteralText.ForRichText(_text.SampleText(field, _sample)), name + " " + field.Id);
        }).ToList();
        var detail = _host.Detail;
        var current = row < 0 || detail == null ? -1 : fields.FindIndex(field => field.Id == detail.Rows[row].Field.Id);
        Toggle(anchor, options, current, choice =>
        {
            var edited = _host.Detail;
            if (edited == null) return;
            var id = fields[choice].Id;
            if (row < 0) edited.AddCondition(id);
            else edited.ChangeField(row, id);
            _host.Save();
            _host.Refresh();
        }, _text.Get("partition_search"), "partition_attribute_search_tip");
    }

    private void Toggle(CustomUIElement field, IReadOnlyList<DropdownOption> options, int selected, Action<int> choose,
        string? searchPlaceholder = null, string? searchHintKey = null)
    {
        var dropdown = _host.Dropdown;
        if (dropdown == null || !_host.IsActive) return;
        if (dropdown.IsOpenFor(field)) dropdown.Close();
        else dropdown.Open(field, options, selected, choose, searchPlaceholder, searchHintKey: searchHintKey);
    }

    private void CommitValue(CustomUIElement? input, string stored)
    {
        if (_host.IsRendering) return;
        input?.input?.SetTextWithoutNotify(stored);
        _host.Save();
        if (_host.Detail == null) _host.Rerender();
        else _diagnosticsRequestedFrame = Time.frameCount;
    }

    private void Tick()
    {
        var dropdown = _host.Dropdown;
        dropdown?.CloseOnOutsidePress();
        if (_diagnosticsRequestedFrame is not { } requested || requested == Time.frameCount || dropdown?.IsOpen == true) return;

        // A pointer press can end an input edit. Wait past the release frame so a window refit cannot move the
        // pressed control out from under the pointer or shift the anchor of a popup opened by that click.
        for (var button = 0; button < 3; button++)
            if (Input.GetMouseButton(button) || Input.GetMouseButtonUp(button)) return;

        _diagnosticsRequestedFrame = null;
        var diagnostics = _diagnostics;
        if (diagnostics == null || !_host.IsActive || _host.Detail is not { } detail || _host.Window is not { } window) return;
        var wasVisible = diagnostics.gameObject.activeSelf;
        CustomUIBuilder.ClearContainer(diagnostics);
        RenderDiagnostics(new CustomUIBuilder(CustomUIManager.Instance, window, diagnostics), detail);
        if (wasVisible || diagnostics.gameObject.activeSelf) _host.FitContent();
    }

    private void RenderDiagnostics(CustomUIBuilder builder, RuleDraft rule)
    {
        var issue = rule.Validate();
        var warnings = rule.Lint().ToArray();
        var hasDiagnostics = issue != null || warnings.Length > 0;
        builder.CurrentContainer.gameObject.SetActive(hasDiagnostics);
        if (!hasDiagnostics) return;
        BeginNoticeBox(builder);
        if (issue != null)
            AddWrapped(builder, _text.Get("partition_not_saved", _text.Get("partition_issue_" + issue.Value.ToString().ToLowerInvariant())),
                MachineryStyle.PROGRESS_FILL_DANGER);
        foreach (var warning in warnings)
            AddWrapped(builder, _text.Get("partition_warning_" + warning.Kind.ToString().ToLowerInvariant()),
                MachineryStyle.PROGRESS_FILL_WARNING);
        builder.End();
    }

    private void AddWrapped(CustomUIBuilder builder, string text, Color color)
    {
        builder.AddLabel(text);
        SetWidth(builder.Last, _bodyWidth - 20f);
        if (builder.Last.text == null) return;
        builder.Last.text.color = color;
        builder.Last.text.enableWordWrapping = true;
    }

    /// <summary>
    /// Lists the sample's attributes. A sample with many tags would make the window very tall, so beyond a few rows
    /// the table scrolls with the mouse wheel.
    /// </summary>
    private void BuildSampleTable(CustomUIBuilder builder)
    {
        var fields = MenuFields(includeKnown: false).ToList();
        // The attributes are a readout, so they sit in an intake like the condition list.
        MachinerySection.BeginIntake(builder, _bodyWidth, SampleGap);
        var width = MachinerySection.IntakeInner(_bodyWidth);
        if (fields.Count > SampleRowsBeforeScroll)
        {
            var parent = builder.CurrentContainer;
            builder.BeginScroll(SampleRowsBeforeScroll * (SampleRowHeight + SampleGap) - SampleGap);
            var view = parent.GetChild(parent.childCount - 1).gameObject;
            width = RuleCardWidgets.ConfigureListScroll(view, width, SampleGap);
        }
        else builder.BeginColumn(SampleGap);

        var nameWidth = Mathf.Floor((width - 24f) * 0.56f);
        var stripe = false;
        foreach (var field in fields)
        {
            var name = TooltipLiteralText.ForRichText(_text.FieldName(field));
            var value = _text.SampleText(field, _sample);
            var shownValue = TooltipLiteralText.ForRichText(value.Length == 0 ? _text.Get("partition_unknown_value") : value);
            builder.BeginRow(8f, TextAnchor.MiddleLeft);
            var row = builder.CurrentContainer.gameObject;
            FixWidth(row, width);
            var height = row.GetComponent<LayoutElement>() ?? row.AddComponent<LayoutElement>();
            height.minHeight = height.preferredHeight = SampleRowHeight;
            height.flexibleHeight = 0f;
            if (stripe) Fill(row, RuleCardWidgets.StripeFill);
            stripe = !stripe;
            if (builder.CurrentContainer.GetComponent<HorizontalLayoutGroup>() is { } line)
                line.padding = new RectOffset(8, 8, 2, 2);
            builder.AddLabel(name);
            SetWidth(builder.Last, nameWidth);
            Ellipsis(builder.Last);
            TerminalTooltipPresenter.SetText(builder.Last, name);
            builder.AddLabel(shownValue);
            SetWidth(builder.Last, width - nameWidth - 24f);
            Ellipsis(builder.Last);
            TerminalTooltipPresenter.SetText(builder.Last, shownValue);
            if (builder.Last.text != null)
                builder.Last.text.color = value.Length == 0 ? MachineryStyle.BUTTON_TEXT_DISABLED : MachineryStyle.VALUE_TEXT;
            builder.End();
        }

        builder.End();
        builder.End();
    }

    // The sample's fields, and with includeKnown also those of the page's known items, after the fixed fields.
    private IReadOnlyList<PartitionField> MenuFields(bool includeKnown)
    {
        var items = new List<ItemKey?> { _host.Detail == null ? null : _displayKey };
        if (includeKnown && _knownItems != null) items.AddRange(_knownItems());
        return RuleFieldCatalog.Fields(items);
    }

    private static void SetWidth(CustomUIElement control, float width)
    {
        var layout = control.root.GetComponent<LayoutElement>() ?? control.root.AddComponent<LayoutElement>();
        // Outranks a text's own preferred width (TMP layout priority 1), so long text wraps or is cut instead.
        layout.layoutPriority = 2;
        layout.minWidth = layout.preferredWidth = width;
        layout.flexibleWidth = 0f;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(4f, 4f);
        rect.offsetMax = new Vector2(-4f, -4f);
    }

    private static string NumberText(PartitionValue? value) =>
        value == null ? string.Empty : value.Number.ToString(CultureInfo.InvariantCulture);

    private static PartitionValue? ParseNumber(string? text) =>
        long.TryParse(text?.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? PartitionValue.Of(number)
            : null;

    private static int IndexOf<T>(IReadOnlyList<T> list, T value)
    {
        for (var index = 0; index < list.Count; index++)
            if (EqualityComparer<T>.Default.Equals(list[index], value)) return index;
        return -1;
    }
}
