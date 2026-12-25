using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Native;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>A page that edits a list of fluid conditions and stores every edit.</summary>
internal interface IFluidConditionHost : IFluidConditionModel
{
    /// <summary>Updates what the page shows around the list, such as the condition count and its message.</summary>
    void ShowAround(FluidConditionState state);
}

/// <summary>
/// The condition list shared by the fluid cell partition and the fluid rules of a bus, laid out like the item rule page:
/// one card per condition with its liquid, operator and shares, then the add, copy-shares and sample buttons, and a
/// warning when no batch can match. The page draws the panel and title around it. Edits go to a
/// <see cref="FluidConditionPresenter"/>; only the controls of added and removed conditions are created and destroyed.
/// </summary>
internal sealed class FluidConditionPanel : IFluidConditionView
{
    private const float Gap = 4f;
    private const int VisibleCards = 4;
    private static readonly Color WarningFill = new(1f, 0.78f, 0.1f, 0.28f);
    private readonly TerminalWindowHost _window;
    private readonly SubScreen _page;
    private readonly IFluidConditionHost _host;
    private readonly FluidConditionPresenter _presenter;
    private PopupDropdown? _dropdown;
    private UiListView<RowId, FluidConditionRow, FluidConditionRowView>? _list;
    private UiButton? _copy;
    private UiRegion? _warning;
    private float _width;
    private bool _showSample;
    private float? _returnOffset;

    internal FluidConditionPanel(TerminalWindowHost window, SubScreen page, IFluidConditionHost host)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _page = page ?? throw new ArgumentNullException(nameof(page));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _presenter = new FluidConditionPresenter(host, this);
    }

    internal bool IsOpen => _dropdown?.IsOpen == true;

    /// <summary>Takes over what the player had scrolled to and opened on the page this one replaces.</summary>
    internal void Continue(FluidConditionPanel previous) =>
        (_returnOffset, _showSample) = (previous._list?.ScrollOffset, previous._showSample);

    internal void Build(UiComposition builder, float width, string emptyNote)
    {
        _width = width;
        _dropdown ??= new PopupDropdown(_window.CustomWindow, _window.Text,
            (label, query) => label.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0);
        var state = _presenter.Read();
        BuildList(builder, state, emptyNote);
        BuildButtons(builder, state);
        _warning = UiRegion.Add(builder, _page, "fluid_condition_warning", BuildWarning);
        if (_showSample && state.Sample != null)
            RulePageParts.BuildSampleTable(builder, width, FluidConditionText.SampleShares(state.Sample), string.Empty);

        // The shared dropdown closes on a press outside it only when its page asks every frame.
        var dropdown = _dropdown;
        builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>()
            .Initialize(() => dropdown.CloseOnOutsidePress(), hidden: () => dropdown.Close());
    }

    /// <summary>Puts the condition list back where it was before the page was rebuilt.</summary>
    internal void RestoreScroll()
    {
        if (_returnOffset is { } offset) _list?.ScrollBackTo(offset);
    }

    /// <summary>Closes an open list; false when none was open.</summary>
    internal bool Close()
    {
        if (_dropdown?.IsOpen != true) return false;
        _dropdown.Close();
        return true;
    }

    internal void Dispose()
    {
        _dropdown?.Close();
        _dropdown = null;
    }

    void IFluidConditionView.Render(FluidConditionState state) => _page.Update("fluid_conditions", () =>
    {
        _list?.SetItems(state.Rows);
        _copy?.SetInteractable(state.OfferedShares.Count > 0);
        _warning?.Request();
        _host.ShowAround(state);
    });

    void IFluidConditionView.ScrollTo(RowId id) => _list?.ScrollTo(id);

    void IFluidConditionView.RebuildPage() => _page.RefreshContent();

    internal static void Note(UiText label, float width)
    {
        label.Text.fontSize = 14f;
        TerminalControls.Wrap(label, width);
    }

    private void BuildList(UiComposition builder, FluidConditionState state, string emptyNote)
    {
        const float cardHeight = RuleCardWidgets.ControlHeight + 2 * RuleCardWidgets.CardPadding;
        var width = _width - 2 * RuleCardWidgets.ListPadding;
        RuleCardWidgets.BeginListBox(builder, Gap, _width);
        var view = builder.BeginScroll(VisibleCards * (cardHeight + Gap) - Gap);
        var note = builder.AddLabel(emptyNote);
        Note(note, width);
        builder.End();
        builder.End();
        _list = new UiListView<RowId, FluidConditionRow, FluidConditionRowView>(view, width, cardHeight, Gap, VisibleCards,
            note.Rect, row => row.Id, parent => new FluidConditionRowView(_window, _presenter, OpenList, Liquids, parent, Gap),
            (card, row) => card.Bind(row), card => card.Unbind());
        _list.SetItems(state.Rows);
    }

    private void BuildButtons(UiComposition builder, FluidConditionState state)
    {
        var text = _window.Text;
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(builder.CurrentContainer.gameObject, _width);
        UiButton? add = null;
        add = UiIconButton.AddIcon(builder, _window.ButtonIcons, ButtonIcons.Add, false, () => OpenLiquidPicker(add!),
            RuleCardWidgets.ControlHeight);
        TerminalTooltipPresenter.SetButtonText(add, text.Get("fluid_partition_add_condition"));
        if (state.Sample != null)
        {
            _copy = UiIconButton.AddIcon(builder, _window.ButtonIcons, "button_copy", false, () => OpenSharePicker(_copy!),
                RuleCardWidgets.ControlHeight);
            _copy.SetInteractable(state.OfferedShares.Count > 0);
            TerminalTooltipPresenter.SetButtonText(_copy, text.Get("fluid_partition_copy_shares_tip"));
            builder.AddFlexibleSpace();
            var table = UiIconButton.AddIcon(builder, _window.ButtonIcons, ButtonIcons.SampleAttributes, _showSample, () =>
            {
                if (!_presenter.CanEdit) return;
                _showSample = !_showSample;
                _page.RefreshContent();
            }, RuleCardWidgets.ControlHeight);
            TerminalTooltipPresenter.SetButtonText(table, text.Get("partition_sample_attributes"));
        }

        builder.End();
    }

    // Only a warning: the rule is saved as typed.
    private void BuildWarning(UiComposition builder)
    {
        var issues = _presenter.State.Issues;
        if (issues.Count == 0) return;
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        var strip = builder.CurrentContainer.gameObject;
        RuleCardWidgets.Fill(strip, WarningFill);
        if (strip.GetComponent<HorizontalLayoutGroup>() is { } row)
            row.padding = new RectOffset((int)RuleCardWidgets.CardPadding, (int)RuleCardWidgets.CardPadding,
                (int)RuleCardWidgets.CardPadding, (int)RuleCardWidgets.CardPadding);
        RuleCardWidgets.FixWidth(strip, _width);
        var label = builder.AddLabel(_window.Text.Get("fluid_partition_infeasible"));
        Note(label, _width - 2 * RuleCardWidgets.CardPadding);
        TerminalTooltipPresenter.SetText(label, string.Join("\n", FluidConditionText.Issues(_window.Text, issues)));
        builder.End();
    }

    private void OpenLiquidPicker(UiButton anchor) => OpenList(anchor, dropdown =>
    {
        var text = _window.Text;
        var liquids = Liquids();
        var options = liquids.Select(key =>
        {
            var name = NativeLiquid.DisplayName(key);
            return new DropdownOption(name, searchLabel: name + " " + key.LiquidId);
        }).ToList();
        dropdown.OpenChecklist(anchor, options, liquids.Select(_ => false).ToList(),
            count => text.Get("fluid_partition_add_liquids_confirm", count),
            chosen => _presenter.Add(chosen.Select(index => new FluidCondition(liquids[index], PartitionOperator.Contains)).ToArray()),
            new PopupDropdownSettings(searchPlaceholder: text.Get("fluid_partition_search")));
    });

    private void OpenSharePicker(UiButton anchor) => OpenList(anchor, dropdown =>
    {
        var text = _window.Text;
        var offered = _presenter.State.OfferedShares;
        dropdown.OpenChecklist(anchor, offered.Select(share => new DropdownOption(FluidConditionText.Describe(text, share))).ToList(),
            offered.Select(_ => true).ToList(), count => text.Get("partition_copy_details_confirm", count),
            chosen => _presenter.Add(chosen.Select(index => offered[index]).ToArray()),
            new PopupDropdownSettings(searchPlaceholder: text.Get("fluid_partition_search")));
    });

    private void OpenList(UiButton field, Action<PopupDropdown> open)
    {
        if (_dropdown is not { } dropdown || !_presenter.CanEdit) return;
        if (dropdown.IsOpenFor(field)) dropdown.Close();
        else open(dropdown);
    }

    // Includes liquids of saved conditions that the game no longer registers.
    private IReadOnlyList<FluidKey> Liquids() => NativeLiquid.Known()
        .Concat(_presenter.State.Rows.Select(row => row.Condition.Key))
        .Distinct()
        .OrderBy(NativeLiquid.DisplayName, StringComparer.CurrentCultureIgnoreCase)
        .ToArray();
}
