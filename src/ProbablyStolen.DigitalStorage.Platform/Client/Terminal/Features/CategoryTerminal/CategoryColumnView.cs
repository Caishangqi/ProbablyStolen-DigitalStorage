using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// The category column of one storage view, in a labelled native machine box beside the search box and grid: the label
/// level with the search box, the rows on a recessed plate level with the grid, a narrow scrollbar while rows are out of
/// view and the clear button under them. The rows are built once and filled again on every change, so a row under the
/// pointer keeps its hover instead of fading in anew; only the shown rows have controls, however many categories there
/// are.
/// </summary>
internal sealed class CategoryColumnView : IStorageSidePanelView
{
    private const float Spacing = MachineryBox.LabelGap;
    private const float ScrollbarGap = 2f;
    // Right of the 3 pixel bar that marks a selected row.
    private const float TypeStripOffset = 4f;
    private readonly TerminalWindowHost _window;
    private readonly CategoryStage _stage;
    private readonly CategoryColumnModel _model;
    private readonly Row[] _rows;
    private readonly TerminalScrollbar _scrollbar;
    private readonly CustomUIElement _clear;
    private readonly CategoryColumnInput _input;
    private readonly CategoryColumnTooltip _tooltip;
    private int? _hovered;
    private bool _disposed;

    private CategoryColumnView(TerminalWindowHost window, CategoryStage stage, CategoryColumnModel model, Row[] rows,
        TerminalScrollbar scrollbar, CustomUIElement clear, CategoryColumnInput input)
    {
        _window = window;
        _stage = stage;
        _model = model;
        _rows = rows;
        _scrollbar = scrollbar;
        _clear = clear;
        _input = input;
        _tooltip = new CategoryColumnTooltip(window.Text, window.StoragePipeline.HintPanel.BorderRgb);
    }

    internal int ScrollRow => _model.ScrollRow;

    /// <summary>Builds the column beside the search box and grid, as tall as both together.</summary>
    internal static CategoryColumnView Create(CustomUIBuilder builder, TerminalWindowHost window, CategoryStage stage,
        int width, StorageSidePanelLayout layout)
    {
        var slots = window.SlotMetrics;
        var buttonHeight = CategoryColumnModel.GetRowHeight(slots);
        var innerWidth = width - 2 * MachineryBox.Padding;
        // The plate sits centred on the search box and the rows start level with the grid's top.
        var labelTop = Math.Max(0, (layout.SearchHeight - MachineryBox.LabelHeight) / 2);
        var labelRow = layout.GridTop - labelTop - (int)Spacing;
        var listHeight = Math.Max(0, layout.GridHeight - (int)Spacing - buttonHeight - MachineryBox.Padding);
        var rowsHeight = Math.Max(0, listHeight - 2 * MachineryBox.RecessInset);
        var rowHeight = CategoryColumnModel.FitRowHeight(rowsHeight, buttonHeight);
        var model = new CategoryColumnModel(rowHeight);
        model.SetLayout(rowsHeight);

        builder.BeginColumn(spacing: Spacing);
        var column = builder.CurrentContainer;
        Fix(column.gameObject, width, layout.Height);
        MachineryBox.Frame(column.gameObject, labelTop);
        // Part of the window, but neither grid content nor a window drag handle: drops, grid gestures and the grid's
        // wheel all treat the column as outside the grid.
        column.gameObject.AddComponent<TerminalContentInputShield>();
        NativeWindowLayer.BlockWindowDrag(column.gameObject);
        MachineryBox.AddLabel(column, window.Text.Get("category_column_title"), innerWidth, labelRow);

        builder.BeginRow(spacing: ScrollbarGap);
        var list = builder.CurrentContainer;
        Fix(list.gameObject, innerWidth, listHeight);
        // Rows sit on the recessed plate, a shade darker than the frame around them.
        MachineryBox.Recess(list.gameObject);
        const int inset = MachineryBox.RecessInset;
        list.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(inset, inset, inset, inset);
        builder.BeginColumn(spacing: 0f);
        var rowArea = builder.CurrentContainer;
        var rowsLayout = rowArea.gameObject.AddComponent<LayoutElement>();
        rowsLayout.minHeight = rowsLayout.preferredHeight = rowsHeight;
        rowsLayout.flexibleWidth = 1f;
        // Transparent, so the gaps between rows still take the wheel.
        var hitArea = rowArea.gameObject.AddComponent<Image>();
        hitArea.color = Color.clear;
        var rows = new Row[model.VisibleRows];
        var textStep = TerminalWindowMetrics.TextStep(slots);
        for (var index = 0; index < rows.Length; index++) rows[index] = Row.Create(builder, rowHeight, textStep);
        builder.End();
        var scrollbar = TerminalScrollbar.Create(builder.CurrentContainer, TerminalWindowMetrics.ScrollbarWidth / 2f,
            rowsHeight, rowHeight, row => ScrollFromBar(row));
        builder.End();

        builder.AddPointerButton(window.Text.Get("category_clear_selection"), () => Clear());
        var clear = builder.Last;
        TerminalControls.SetSize(clear, innerWidth, buttonHeight);
        TerminalControls.GrowText(clear, textStep);
        builder.End();

        var input = rowArea.gameObject.AddComponent<CategoryColumnInput>();
        // Answers only between the storage view's Resume and Suspend.
        input.enabled = false;
        var view = new CategoryColumnView(window, stage, model, rows, scrollbar, clear, input);
        input.Initialize(rowArea, column, model, stage.Selection, stage.SelectionChanged, view.Refresh, view.Hover);
        return view;

        // The view does not exist yet when the scrollbar and button are built, so both reach it through the stage.
        void ScrollFromBar(int row)
        {
            if (model.ScrollTo(row)) stage.RefreshColumn();
        }

        void Clear()
        {
            if (stage.Selection.Clear()) stage.SelectionChanged();
        }
    }

    /// <summary>Shows the categories from a first row, as kept while the window was open.</summary>
    internal void ShowFrom(int scrollRow)
    {
        _model.SetCount(_stage.Categories.Count);
        _model.ScrollTo(scrollRow);
        Refresh();
    }

    public void Resume()
    {
        if (_disposed) return;
        _input.enabled = true;
        _stage.Reload(_window.CurrentContext);
    }

    public void Suspend()
    {
        if (_disposed) return;
        _input.enabled = false;
        _tooltip.Hide();
        _hovered = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_input != null) _input.enabled = false;
        _tooltip.Dispose();
    }

    /// <summary>Fills the shown rows again from the stage's categories and selection.</summary>
    internal void Refresh()
    {
        if (_disposed) return;
        var categories = _stage.Categories;
        _model.SetCount(categories.Count);
        if (_scrollbar != null)
        {
            _scrollbar.gameObject.SetActive(_model.Overflows);
            _scrollbar.SetRange(_model.MaxScrollRow, _model.VisibleRows, _model.ScrollRow);
        }

        if (_clear.button != null) _clear.button.interactable = _stage.Selection.Selected.Count > 0;
        var selection = _stage.Selection;
        for (var offset = 0; offset < _rows.Length; offset++)
        {
            var index = _model.ScrollRow + offset;
            if (index < categories.Count)
                _rows[offset].Show(categories[index], _stage.DisplayName(categories[index], _window.Text),
                    selection.ShowsSelected(index));
            else
                _rows[offset].Hide();
        }
    }

    private void Hover(int? row)
    {
        if (row == _hovered && row == null) return;
        _hovered = row;
        var categories = _stage.Categories;
        if (row is { } index && index < categories.Count)
            _tooltip.Show(categories[index], _stage.DisplayName(categories[index], _window.Text));
        else
            _tooltip.Hide();
    }

    /// <summary>One built row, filled with whichever category is shown at its place.</summary>
    private sealed class Row
    {
        private readonly CustomUIElement _element;
        private readonly Image _strip;

        private Row(CustomUIElement element, Image strip)
        {
            _element = element;
            _strip = strip;
        }

        internal static Row Create(CustomUIBuilder builder, int height, int textStep)
        {
            builder.AddPointerButton(string.Empty, () => { });
            var element = builder.Last;
            ChecklistRowStyle.Apply(element, false, height);
            TerminalControls.GrowText(element, textStep);
            var strip = CategoryStripe.Add(element.root, Color.clear, TypeStripOffset, 3f);
            strip.gameObject.SetActive(false);
            return new Row(element, strip);
        }

        internal void Show(TerminalCategory category, string name, bool selected)
        {
            _element.root.SetActive(true);
            ChecklistRowStyle.SetSelected(_element, selected);
            if (_element.text != null)
            {
                _element.text.text = name;
                if (!category.IsAvailable) _element.text.color = MachineryStyle.BUTTON_TEXT_DISABLED;
            }

            var color = CategoryStripe.ColorOf(category);
            _strip.gameObject.SetActive(color.HasValue);
            if (color is { } shown) _strip.color = shown;
        }

        // A row past the last category; the column lays out from the top, so the shown rows stay in place.
        internal void Hide() => _element.root.SetActive(false);
    }

    private static void Fix(GameObject target, float width, float height)
    {
        var layout = target.GetComponent<LayoutElement>() ?? target.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = width;
        layout.minHeight = layout.preferredHeight = height;
        layout.flexibleWidth = layout.flexibleHeight = 0f;
    }
}
