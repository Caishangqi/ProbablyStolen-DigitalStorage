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

    Action CaptureGeometry();

    void WarnRedraw(string warning);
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
    private const float RulePicturePixels = UiMetricsSnapshot.BaseSlotPixels;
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
    private RectTransform? _diagnosticsHost;
    private RectTransform? _diagnostics;
    private float _retryDiagnosticsAt;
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
        _diagnosticsHost = _diagnostics = null;
        _diagnosticsRequestedFrame = null;
        _retryDiagnosticsAt = 0f;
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
    internal void Build(UiComposition builder, RuleDraft rule, ItemAttributeSet? sample, ItemKey? displayKey,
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
        var view = builder.BeginScroll(VisibleCards * (cardHeight + Gap) - Gap);
        var cardWidth = ConfigureListScroll(view, innerWidth, Gap, rule.Rows.Count > VisibleCards);
        _scroll = view.Scroll;
        for (var index = 0; index < rule.Rows.Count; index++) BuildCard(builder, rule, index, cardWidth);
        builder.End();
        builder.End();

        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        FixWidth(builder.CurrentContainer.gameObject, _bodyWidth);
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, _icons, ButtonIcons.Add, false,
            () => OpenFieldPicker(add!, -1), ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, _text.Get("partition_add_condition"));
        if (_displayKey != null)
        {
            UiButton? copy = null;
            copy = UiIconButton.AddIcon(builder, _icons, "button_copy", false, () => OpenDetailPicker(copy!), ControlHeight);
            TerminalTooltipPresenter.SetButtonText(copy, _text.Get("partition_copy_details_tip"));
        }
        builder.AddFlexibleSpace();
        var sampleButton = UiIconButton.AddIcon(builder, _icons, ButtonIcons.SampleAttributes, ShowSample, () =>
        {
            if (_host.IsRendering) return;
            ShowSample = !ShowSample;
            _host.Refresh();
        }, ControlHeight);
        TerminalTooltipPresenter.SetButtonText(sampleButton, _text.Get("partition_sample_attributes"));
        builder.End();

        _diagnosticsHost = builder.CurrentContainer;
        _diagnostics = builder.BeginColumn(Gap);
        _diagnostics.gameObject.AddComponent<LayoutElement>();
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
    internal static float WidthFor(float bodyWidth) => Mathf.Max(bodyWidth, TerminalWindowMetrics.GetGridWidth(UiMetricsSnapshot.Default) + 36f);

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

    private void BuildHeader(UiComposition builder, RuleDraft rule, ItemPicture? picture)
    {
        builder.BeginRow(6f, TextAnchor.MiddleLeft);
        AddRulePicture(builder.CurrentContainer, picture);

        var nameInput = builder.AddInput(_text.Get("partition_rule_name"), rule.Name ?? string.Empty, value =>
        {
            if (_host.IsRendering || !ReferenceEquals(_host.Detail, rule)) return;
            rule.Name = value;
            _host.Save();
            // A failed save leaves the detail page; redraw so later edits never reach a discarded copy.
            if (_host.Detail == null) _host.Rerender();
        });
        SetSize(nameInput, _bodyWidth - 6f - RulePicturePixels, ControlHeight);
        InputEllipsis.Attach(nameInput);
        builder.End();
    }

    private void AddRulePicture(Transform parent, ItemPicture? picture)
    {
        var slot = UiComponentFactory.CreateImage("partition_rule_picture").Image;
        slot.transform.SetParent(parent, false);
        slot.sprite = MachineryStyle.Cell;
        slot.type = Image.Type.Sliced;
        slot.pixelsPerUnitMultiplier = 0.5f;
        slot.raycastTarget = false;
        var layout = slot.gameObject.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = layout.minHeight = layout.preferredHeight = RulePicturePixels;
        var icon = UiComponentFactory.CreateImage("partition_rule_icon").Image;
        icon.transform.SetParent(slot.transform, false);
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        Stretch(icon.rectTransform);
        var view = UiComponentFactory.CreateRect("partition_rule_view");
        view.SetParent(slot.transform, false);
        Stretch(view);
        _layers.Clear();
        _pictures.Show(view, _layers, icon, picture, true);

        var highlight = UiComponentFactory.CreateImage("partition_rule_drop").Image;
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

    private void BuildCard(UiComposition builder, RuleDraft rule, int index, float width)
    {
        var row = rule.Rows[index];
        var drawnOperator = row.Operator;
        bool IsCurrent() => !_host.IsRendering && ReferenceEquals(_host.Detail, rule) &&
            index < rule.Rows.Count && ReferenceEquals(rule.Rows[index], row) && row.Operator == drawnOperator;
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
        UiButton? field = null;
        field = PopupDropdown.AddField(builder, fieldName, Mathf.Min(FieldWidth, available), () => { if (IsCurrent()) OpenFieldPicker(field!, index); });
        TerminalTooltipPresenter.SetButtonText(field, fieldName);

        var operators = row.Field.Operators;
        var operatorLabels = operators.Select(op => new DropdownOption(_text.Get(row.Field.Kind == PartitionFieldKind.Bool
            ? (op == PartitionOperator.Is ? "partition_op_yes" : "partition_op_no")
            : "partition_op_" + op.ToString().ToLowerInvariant()))).ToList();
        var currentOperator = Math.Max(0, IndexOf(operators, row.Operator));
        UiButton? op = null;
        if (operatorLabels.Count > 0)
            op = PopupDropdown.AddField(builder, operatorLabels[currentOperator].Label, OperatorWidth, () =>
            Toggle(op!, operatorLabels, currentOperator, choice =>
            {
                if (!IsCurrent()) return;
                rule.SetOperator(index, operators[choice]);
                _host.Save();
                _host.Refresh();
            }));

        switch (row.Field.Kind)
        {
            case PartitionFieldKind.Enum:
                var values = row.Field.EnumValues!;
                AddChoice(builder, rule, index, values.Select(value => _text.EnumText(row.Field, value)).ToList(), values,
                    row.Target?.Text, IsCurrent);
                break;
            case PartitionFieldKind.TypeSet:
                AddTypeChoice(builder, rule, index, row.Target, IsCurrent);
                break;
            case PartitionFieldKind.Number:
                UiInput? lower = null;
                lower = builder.AddInput(_text.Get("partition_value_placeholder"), NumberText(row.Target), value =>
                {
                    if (!IsCurrent()) return;
                    rule.SetTarget(index, ParseNumber(value));
                    CommitValue(lower, NumberText(rule.Rows[index].Target));
                });
                SetSize(lower, range ? RangeWidth : NumberWidth, ControlHeight);
                InputEllipsis.Attach(lower);
                if (range)
                {
                    var separator = builder.AddLabel("–");
                    SetSize(separator, RangeSeparatorWidth, ControlHeight);
                    if (separator.Text != null) separator.Text.alignment = TextAlignmentOptions.Center;
                    UiInput? upper = null;
                    upper = builder.AddInput(_text.Get("partition_upper_placeholder"), NumberText(row.Upper), value =>
                    {
                        if (!IsCurrent()) return;
                        rule.SetUpper(index, ParseNumber(value));
                        CommitValue(upper, NumberText(rule.Rows[index].Upper));
                    });
                    SetSize(upper, RangeWidth, ControlHeight);
                    InputEllipsis.Attach(upper);
                }
                if (row.Field.UnitKey != null)
                {
                    var unitLabel = builder.AddLabel(_text.Get(row.Field.UnitKey));
                    SetSize(unitLabel, UnitWidth, ControlHeight);
                    Ellipsis(unitLabel);
                    EllipsisHint.Attach(unitLabel, _text.Get(row.Field.UnitKey));
                }
                break;
            case PartitionFieldKind.ItemId:
            case PartitionFieldKind.Text:
                UiInput? id = null;
                id = builder.AddInput(_text.Get("partition_value_placeholder"), row.Target?.Text ?? string.Empty, value =>
                {
                    if (!IsCurrent()) return;
                    rule.SetTarget(index, string.IsNullOrWhiteSpace(value) ? null : PartitionValue.Of(value.Trim()));
                    CommitValue(id, rule.Rows[index].Target?.Text ?? string.Empty);
                });
                SetSize(id, ValueWidth, ControlHeight);
                InputEllipsis.Attach(id);
                break;
        }

        builder.AddFlexibleSpace();
        var delete = UiIconButton.AddIcon(builder, _icons, "button_delete", false, () =>
        {
            if (!IsCurrent()) return;
            rule.Remove(index);
            _host.Save();
            _host.Refresh();
        }, ControlHeight);
        TerminalTooltipPresenter.SetButtonText(delete, _text.Get("partition_remove_condition_tip"));
        builder.End();
    }

    /// <summary>A value chosen from a list; the first entry asks the player to choose and clears the value.</summary>
    private void AddChoice(UiComposition builder, RuleDraft rule, int index, IReadOnlyList<string> labels,
        IReadOnlyList<string> values, string? current, Func<bool> isCurrent)
    {
        var options = new List<DropdownOption> { new(_text.Get("partition_choose")) };
        options.AddRange(labels.Select((label, i) => new DropdownOption(TooltipLiteralText.ForRichText(label),
            searchLabel: label + " " + values[i])));
        var selected = current == null ? 0 : Math.Max(0, IndexOf(values, current) + 1);
        UiButton? field = null;
        field = PopupDropdown.AddField(builder, options[selected].Label, ValueWidth, () =>
            Toggle(field!, options, selected, choice =>
            {
                if (!isCurrent()) return;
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
    private void AddTypeChoice(UiComposition builder, RuleDraft rule, int index, PartitionValue? current, Func<bool> isCurrent)
    {
        var chosen = current?.Texts ?? Array.Empty<string>();
        var types = RuleText.TypeChoices(chosen, _sample);
        var label = TooltipLiteralText.ForRichText(current == null ? _text.Get("partition_choose") : _text.TypeNames(current));
        UiButton? field = null;
        field = PopupDropdown.AddField(builder, label, ValueWidth, () =>
        {
            var dropdown = _host.Dropdown;
            if (dropdown == null || !_host.IsActive || !isCurrent()) return;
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
                    if (!isCurrent()) return;
                    rule.SetTarget(index, ticked.Count == 0 ? null : PartitionValue.OfAny(ticked.Select(choice => types[choice])));
                    _host.Save();
                    _host.Refresh();
                }, settings: new PopupDropdownSettings(searchPlaceholder: _text.Get("partition_search_value")));
        });
        TerminalTooltipPresenter.SetButtonText(field, label);
    }

    /// <summary>
    /// Opens the sample's details as a list of ticks, with the ones players tell items apart by already ticked;
    /// confirming adds the ticked conditions the rule does not have yet.
    /// </summary>
    private void OpenDetailPicker(UiButton anchor)
    {
        var detail = _host.Detail;
        var dropdown = _host.Dropdown;
        if (detail == null || dropdown == null || !_host.IsActive || _host.IsRendering || _displayKey == null) return;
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
                if (!ReferenceEquals(edited, detail) || _host.IsRendering || chosen.Count == 0) return;
                edited.AddConditions(chosen.Select(index => offered[index].Condition));
                _host.Save();
                _host.Refresh();
            }, settings: new PopupDropdownSettings(searchPlaceholder: _text.Get("partition_search"),
                searchHintKey: "partition_attribute_search_tip"));
    }

    /// <summary>Opens the field list for a condition, or for a new condition when <paramref name="row"/> is -1.</summary>
    private void OpenFieldPicker(UiButton anchor, int row)
    {
        var fields = MenuFields(includeKnown: true).ToList();
        var options = fields.Select(field =>
        {
            var name = _text.FieldName(field);
            return new DropdownOption(TooltipLiteralText.ForRichText(name),
                TooltipLiteralText.ForRichText(_text.SampleText(field, _sample)), name + " " + field.Id);
        }).ToList();
        var detail = _host.Detail;
        if (detail == null || (row >= 0 && row >= detail.Rows.Count)) return;
        var condition = row < 0 ? null : detail.Rows[row];
        var current = condition == null ? -1 : fields.FindIndex(field => field.Id == condition.Field.Id);
        Toggle(anchor, options, current, choice =>
        {
            var edited = _host.Detail;
            if (!ReferenceEquals(edited, detail) || _host.IsRendering ||
                (condition != null && (row >= detail.Rows.Count || !ReferenceEquals(detail.Rows[row], condition)))) return;
            var id = fields[choice].Id;
            if (row < 0) detail.AddCondition(id);
            else detail.ChangeField(row, id);
            _host.Save();
            _host.Refresh();
        }, settings: new PopupDropdownSettings(searchPlaceholder: _text.Get("partition_search"),
            searchHintKey: "partition_attribute_search_tip"));
    }

    private void Toggle(UiButton field, IReadOnlyList<DropdownOption> options, int selected, Action<int> choose,
        PopupDropdownSettings? settings = null)
    {
        var dropdown = _host.Dropdown;
        if (dropdown == null || !_host.IsActive || _host.IsRendering) return;
        if (dropdown.IsOpenFor(field)) dropdown.Close();
        else dropdown.Open(field, options, selected, choose, settings: settings);
    }

    private void CommitValue(UiInput? input, string stored)
    {
        if (_host.IsRendering) return;
        input?.Input?.SetTextWithoutNotify(stored);
        _host.Save();
        if (_host.Detail == null) _host.Rerender();
        else _diagnosticsRequestedFrame = Time.frameCount;
    }

    private void Tick()
    {
        var dropdown = _host.Dropdown;
        dropdown?.CloseOnOutsidePress();
        if (_diagnosticsRequestedFrame is not { } requested || requested == Time.frameCount || dropdown?.IsOpen == true ||
            Time.unscaledTime < _retryDiagnosticsAt) return;

        var host = _diagnosticsHost;
        var previous = _diagnostics;
        if (host == null || previous == null || _host.IsRendering || !_host.IsActive ||
            _host.Detail is not { } detail || _host.Window is not { } window ||
            UiPointerPress.Attach(window.root).Blocks(window.ContentRoot)) return;

        var size = DiagnosticsSize(previous);
        RectTransform? next = null;
        if (UiStaging.TryReplace(host, previous, "rule_diagnostics", candidate =>
        {
            next = candidate;
            RenderDiagnostics(new UiComposition(window, candidate), detail);
        }, () =>
        {
            var measured = DiagnosticsSize(next!);
            if (!Mathf.Approximately(size.x, measured.x) || !Mathf.Approximately(size.y, measured.y)) _host.FitContent();
        }, candidate => _diagnostics = candidate, _host.WarnRedraw, _host.CaptureGeometry()))
            _diagnosticsRequestedFrame = null;
        else _retryDiagnosticsAt = Time.unscaledTime + 0.25f;
    }

    private static Vector2 DiagnosticsSize(RectTransform root) => root.gameObject.activeSelf
        ? new Vector2(LayoutUtility.GetPreferredWidth(root), LayoutUtility.GetPreferredHeight(root)) : Vector2.zero;

    private void RenderDiagnostics(UiComposition builder, RuleDraft rule)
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

    private void AddWrapped(UiComposition builder, string text, Color color)
    {
        var label = builder.AddLabel(text);
        SetWidth(label, _bodyWidth - 20f);
        if (label.Text == null) return;
        label.Text.color = color;
        label.Text.enableWordWrapping = true;
    }

    /// <summary>
    /// Lists the sample's attributes. A sample with many tags would make the window very tall, so beyond a few rows
    /// the table scrolls with the mouse wheel.
    /// </summary>
    private void BuildSampleTable(UiComposition builder)
    {
        var fields = MenuFields(includeKnown: false).ToList();
        // The attributes are a readout, so they sit in an intake like the condition list.
        MachinerySection.BeginIntake(builder, _bodyWidth, SampleGap);
        var width = MachinerySection.IntakeInner(_bodyWidth);
        if (fields.Count > SampleRowsBeforeScroll)
        {
            var view = builder.BeginScroll(SampleRowsBeforeScroll * (SampleRowHeight + SampleGap) - SampleGap);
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
            var nameLabel = builder.AddLabel(name);
            SetWidth(nameLabel, nameWidth);
            Ellipsis(nameLabel);
            TerminalTooltipPresenter.SetText(nameLabel, name);
            var valueLabel = builder.AddLabel(shownValue);
            SetWidth(valueLabel, width - nameWidth - 24f);
            Ellipsis(valueLabel);
            TerminalTooltipPresenter.SetText(valueLabel, shownValue);
            if (valueLabel.Text != null)
                valueLabel.Text.color = value.Length == 0 ? MachineryStyle.BUTTON_TEXT_DISABLED : MachineryStyle.VALUE_TEXT;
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

    private static void SetWidth(UiControl control, float width)
    {
        var layout = control.Root.GetComponent<LayoutElement>() ?? control.Root.AddComponent<LayoutElement>();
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
