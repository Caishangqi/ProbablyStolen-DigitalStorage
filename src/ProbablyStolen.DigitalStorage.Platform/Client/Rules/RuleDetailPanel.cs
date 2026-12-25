using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using UnityEngine;
using UnityEngine.UI;
using static ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets.RuleCardWidgets;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rules;

/// <summary>What a page that shows a rule detail panel provides to it.</summary>
internal interface IRuleDetailHost : IRuleDetailModel
{
    /// <summary>Gets the page's shared dropdown.</summary>
    PopupDropdown? Dropdown { get; }

    /// <summary>Rebuilds the page, or the one shown after a save left it.</summary>
    void RebuildPage();
}

/// <summary>
/// The rule detail page: header with picture and name, condition cards, the add-condition, copy-details and
/// sample-attribute buttons, and the sample attribute table. Edits go to a <see cref="RuleDetailPresenter"/>, which has
/// the panel show the rule again; only the controls of added and removed conditions are created and destroyed.
/// </summary>
internal sealed class RuleDetailPanel : IRuleDetailView, IConditionRowHost
{
    private const float Gap = 3f;
    private const int VisibleCards = 4;
    private readonly SubScreen _page;
    private readonly RuleText _text;
    private readonly ButtonIcons _icons;
    private readonly ItemPictureCapture _pictures;
    private readonly IRuleDetailHost _host;
    private RuleDetailPresenter? _presenter;
    private RuleHeader? _header;
    private UiText? _count;
    private UiListView<RowId, ConditionRow, ConditionRowView>? _list;
    private UiRegion? _diagnostics;
    private ItemAttributeSet? _sample;
    private ItemKey? _displayKey;
    private Func<IReadOnlyList<ItemKey>>? _knownItems;
    private float _bodyWidth;

    /// <param name="page">The page the panel is part of.</param>
    /// <param name="text">The rule texts.</param>
    /// <param name="icons">The button icons.</param>
    /// <param name="pictures">Captures the sample picture.</param>
    /// <param name="host">Stores the rule and rebuilds the page.</param>
    internal RuleDetailPanel(SubScreen page, RuleText text, ButtonIcons icons, ItemPictureCapture pictures, IRuleDetailHost host)
    {
        _page = page ?? throw new ArgumentNullException(nameof(page));
        _text = text ?? throw new ArgumentNullException(nameof(text));
        _icons = icons ?? throw new ArgumentNullException(nameof(icons));
        _pictures = pictures ?? throw new ArgumentNullException(nameof(pictures));
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>
    /// Gets the hidden native border around the rule picture, the slot a dropped sample fills; pages that take samples
    /// show it while an item is dragged. Null before the build.
    /// </summary>
    internal Image? SampleHighlight => _header?.Highlight;

    /// <summary>Gets or sets whether the sample attribute table is shown.</summary>
    internal bool ShowSample { get; set; }

    /// <summary>Gets how far the condition list is scrolled from its top, for keeping it when the page is rebuilt.</summary>
    internal float ScrollOffset => _list?.ScrollOffset ?? 0f;

    RuleText IConditionRowHost.Text => _text;

    ButtonIcons IConditionRowHost.Icons => _icons;

    RuleDetailPresenter IConditionRowHost.Presenter => _presenter!;

    ItemAttributeSet? IConditionRowHost.Sample => _sample;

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
        var presenter = _presenter = new RuleDetailPresenter(_host, this, rule);
        _sample = sample;
        _displayKey = displayKey;
        _knownItems = knownItems;
        _bodyWidth = WidthFor(bodyWidth);
        _header = RulePageParts.BuildHeader(builder, _pictures, picture, _text.Get("partition_rule_name"), rule.Name, _bodyWidth,
            value => presenter.Rename(value));
        _count = PageTitle.Add(builder, _text.Get("partition_all_conditions"), _bodyWidth, CountText(rule));
        BuildList(builder, rule);
        BuildButtons(builder);
        _diagnostics = UiRegion.Add(builder, _page, "rule_diagnostics", BuildDiagnostics);
        if (ShowSample) BuildSampleTable(builder);

        // The shared dropdown closes on a press outside it only when its page asks every frame.
        var dropdown = _host.Dropdown;
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>()
            .Initialize(() => dropdown?.CloseOnOutsidePress(), hidden: () => dropdown?.Close());
    }

    /// <summary>Gets the width the panel takes for a page body: never narrower than the default page.</summary>
    internal static float WidthFor(float bodyWidth) => Mathf.Max(bodyWidth, TerminalWindowMetrics.GetGridWidth(UiMetricsSnapshot.Default) + 36f);

    /// <summary>Scrolls the condition list back to an offset from its top after the page was rebuilt.</summary>
    internal void RestoreScroll(float offset) => _list?.ScrollBackTo(offset);

    void IRuleDetailView.Render() => _page.Update("rule_conditions", () =>
    {
        var rule = _presenter!.Rule;
        _header?.ShowName(rule.Name);
        _count?.SetText(CountText(rule));
        _list?.SetItems(rule.Rows);
        _diagnostics?.Request();
    });

    void IRuleDetailView.ScrollTo(RowId id) => _list?.ScrollTo(id);

    void IRuleDetailView.RebuildPage() => _host.RebuildPage();

    void IConditionRowHost.OpenList(UiButton field, Action<PopupDropdown> open) => OpenList(field, open);

    void IConditionRowHost.OpenFields(UiButton field, RowId id)
    {
        if (_presenter?.Find(id) is not { } row) return;
        OpenFields(field, row.Field.Id, chosen => _presenter.ChangeField(id, chosen));
    }

    private string CountText(RuleDraft rule) => _text.Get("partition_condition_count", rule.Rows.Count);

    private void BuildList(UiComposition builder, RuleDraft rule)
    {
        const float cardHeight = ControlHeight + 2 * CardPadding;
        BeginListBox(builder, Gap, _bodyWidth);
        var view = builder.BeginScroll(VisibleCards * (cardHeight + Gap) - Gap);
        builder.End();
        builder.End();
        _list = new UiListView<RowId, ConditionRow, ConditionRowView>(view, _bodyWidth - 2 * ListPadding, cardHeight, Gap,
            VisibleCards, null, row => row.Id, parent => new ConditionRowView(this, _page.CustomWindow, parent, Gap),
            (card, row) => card.Bind(row), card => card.Unbind());
        _list.SetItems(rule.Rows);
    }

    private void BuildButtons(UiComposition builder)
    {
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        FixWidth(builder.CurrentContainer.gameObject, _bodyWidth);
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, _icons, ButtonIcons.Add, false,
            () => OpenFields(add!, null, chosen => _presenter!.AddCondition(chosen)), ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, _text.Get("partition_add_condition"));
        if (_displayKey != null)
        {
            UiButton? copy = null;
            copy = UiIconButton.AddIcon(builder, _icons, "button_copy", false, () => OpenDetails(copy!), ControlHeight);
            TerminalTooltipPresenter.SetButtonText(copy, _text.Get("partition_copy_details_tip"));
        }

        builder.AddFlexibleSpace();
        var sampleButton = UiIconButton.AddIcon(builder, _icons, ButtonIcons.SampleAttributes, ShowSample, () =>
        {
            ShowSample = !ShowSample;
            _page.RefreshContent();
        }, ControlHeight);
        TerminalTooltipPresenter.SetButtonText(sampleButton, _text.Get("partition_sample_attributes"));
        builder.End();
    }

    /// <summary>
    /// Opens the sample's details as a list of ticks, with the ones players tell items apart by already ticked;
    /// confirming adds the ticked conditions the rule does not have yet.
    /// </summary>
    private void OpenDetails(UiButton anchor)
    {
        if (_displayKey == null || _presenter is not { } presenter) return;
        OpenList(anchor, dropdown =>
        {
            var offered = SampleConditions.For(_displayKey, CanonicalAttributeSource.Instance)
                .Where(entry => !presenter.Rule.Contains(entry.Condition)).ToList();
            var options = offered.Select(entry =>
            {
                var label = _text.ConditionLabel(entry.Condition);
                return new DropdownOption(TooltipLiteralText.ForRichText(label), searchLabel: label + " " + entry.Condition.FieldId);
            }).ToList();
            dropdown.OpenChecklist(anchor, options, offered.Select(entry => entry.Suggested).ToList(),
                count => _text.Get("partition_copy_details_confirm", count),
                chosen => presenter.AddConditions(chosen.Select(index => offered[index].Condition).ToList()),
                settings: SearchFields());
        });
    }

    /// <summary>Opens the field list, with the field a condition tests now selected.</summary>
    private void OpenFields(UiButton anchor, string? current, Action<string> choose) => OpenList(anchor, dropdown =>
    {
        var fields = MenuFields(includeKnown: true).ToList();
        var options = fields.Select(field =>
        {
            var name = _text.FieldName(field);
            return new DropdownOption(TooltipLiteralText.ForRichText(name),
                TooltipLiteralText.ForRichText(_text.SampleText(field, _sample)), name + " " + field.Id);
        }).ToList();
        dropdown.Open(anchor, options, fields.FindIndex(field => field.Id == current), choice => choose(fields[choice].Id),
            settings: SearchFields());
    });

    private PopupDropdownSettings SearchFields() => new(searchPlaceholder: _text.Get("partition_search"),
        searchHintKey: "partition_attribute_search_tip");

    private void OpenList(UiButton field, Action<PopupDropdown> open)
    {
        if (_host.Dropdown is not { } dropdown || _presenter?.CanEdit != true) return;
        if (dropdown.IsOpenFor(field)) dropdown.Close();
        else open(dropdown);
    }

    private void BuildDiagnostics(UiComposition builder)
    {
        var presenter = _presenter!;
        var issue = presenter.Rule.Validate();
        var warnings = presenter.Rule.Lint().ToArray();
        if (presenter.MessageKey == null && issue == null && warnings.Length == 0) return;
        BeginNoticeBox(builder);
        if (presenter.MessageKey is { } message) AddWrapped(builder, _text.Get(message), MachineryStyle.PROGRESS_FILL_DANGER);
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
        // Outranks the text's own preferred width, so long text wraps instead of widening the page.
        FixWidth(label.Root, _bodyWidth - 20f);
        label.Text.color = color;
        label.Text.enableWordWrapping = true;
    }

    private void BuildSampleTable(UiComposition builder) => RulePageParts.BuildSampleTable(builder, _bodyWidth,
        MenuFields(includeKnown: false).Select(field => (_text.FieldName(field), _text.SampleText(field, _sample))).ToList(),
        _text.Get("partition_unknown_value"));

    // The sample's fields, and with includeKnown also those of the page's known items, after the fixed fields.
    private IReadOnlyList<PartitionField> MenuFields(bool includeKnown)
    {
        var items = new List<ItemKey?> { _displayKey };
        if (includeKnown && _knownItems != null) items.AddRange(_knownItems());
        return RuleFieldCatalog.Fields(items);
    }
}
