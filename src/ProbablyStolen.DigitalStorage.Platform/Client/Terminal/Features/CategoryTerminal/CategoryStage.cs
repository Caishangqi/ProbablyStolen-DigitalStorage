using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// The category view's part of one window's storage presentation: the category column left of the grid and the filter
/// that lists only the items of a selected category. The selection lives as long as the window shows this view.
/// </summary>
internal sealed class CategoryStage : IEntryFilterStage, IStorageSidePanel, IStoredStage
{
    /// <summary>The id of the row standing for custom categories whose stored text cannot be read.</summary>
    internal const string UnreadableRowId = "unreadable";

    // The grey of disabled native text, matching the row's greyed name.
    private const int UnreadableRowColor = 0x79746E;

    private readonly StorageStageHost _host;
    private readonly CategorySelection _selection = new();
    private IReadOnlyList<TerminalCategory>? _builtIn;
    private ITerminalFeatureData? _data;
    private CategoryConfigStore? _store;
    private TerminalCategoryReadResult? _read;
    private IReadOnlyList<TerminalCategory> _categories = Array.Empty<TerminalCategory>();
    private IReadOnlyCollection<string>? _restoredSelection;
    private int _restoredScroll;
    private CategoryColumnView? _column;

    internal CategoryStage(StorageStageHost host) => _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Gets the listed categories: custom ones in creation order, then the game's types.</summary>
    internal IReadOnlyList<TerminalCategory> Categories => _categories;

    internal CategorySelection Selection => _selection;

    public int Order => 0;

    public bool IsActive(TerminalContext context) => CategoryTerminalModule.IsInstalled(context);

    public int GetWidth(UiMetricsSnapshot slots) => CategoryColumnModel.GetWidth(slots);

    public Func<TerminalEntry, bool>? CreateFilter(TerminalContext context)
    {
        Load(context.FeatureData);
        if (_selection.Selected.Count == 0) return null;
        var selected = new HashSet<string>(_selection.Selected, StringComparer.Ordinal);
        var list = new CategoryPartitionList(_categories.Where(category => selected.Contains(category.Id)));
        return entry => entry.Key is ItemKey item && list.IsListed(item);
    }

    public IStorageSidePanelView Build(UiComposition builder, ITerminalViewHost host, StorageSidePanelLayout layout)
    {
        if (host.Context is { } context) Load(context.FeatureData);
        _column = CategoryColumnView.Create(builder, (TerminalWindowHost)host, this, GetWidth(host.Metrics), layout);
        _column.ShowFrom(_restoredScroll);
        return _column;
    }

    public object? StoreState() => new State(_restoredSelection ?? _selection.Selected.ToArray(), _column?.ScrollRow ?? _restoredScroll);

    public void RestoreState(object? state)
    {
        if (state is not State kept) return;
        _restoredScroll = kept.ScrollRow;
        if (_read != null) _selection.Restore(kept.Selected);
        else _restoredSelection = kept.Selected;
    }

    public void Dispose() => _column = null;

    /// <summary>Gets the name a row shows.</summary>
    internal string DisplayName(TerminalCategory category, ModText text) => category.Id == UnreadableRowId
        ? text.Get("category_unreadable_row")
        : category.Type is { } type ? GameItemTypes.DisplayName(type) : category.Name ?? category.Id;

    /// <summary>Redraws the column, for example after it scrolled.</summary>
    internal void RefreshColumn() => _column?.Refresh();

    /// <summary>Applies a changed selection: the grid filters again and the column redraws.</summary>
    internal void SelectionChanged()
    {
        _host.InvalidateFilter();
        _column?.Refresh();
    }

    /// <summary>
    /// Reads the stored categories again, for example after the settings pages saved them, and filters again when they
    /// changed. Selected categories that are gone or no longer available are dropped.
    /// </summary>
    internal void Reload(TerminalContext? context)
    {
        if (context == null || !Load(context.FeatureData)) return;
        _host.InvalidateFilter();
        _column?.Refresh();
    }

    private bool Load(ITerminalFeatureData data)
    {
        if (!ReferenceEquals(data, _data))
        {
            _data = data;
            _store = new CategoryConfigStore(data, _host.Diagnostic);
            _read = null;
        }

        var read = _store!.Read();
        if (ReferenceEquals(read, _read)) return false;
        _read = read;
        _builtIn ??= GameItemTypes.Categories(_host.Diagnostic);
        var custom = read.Config?.Categories ?? new[] { TerminalCategory.Unreadable(UnreadableRowId, UnreadableRowId, UnreadableRowColor) };
        _categories = custom.Concat(_builtIn).ToArray();
        _selection.SetCategories(_categories);
        if (_restoredSelection != null)
        {
            _selection.Restore(_restoredSelection);
            _restoredSelection = null;
        }

        return true;
    }

    private sealed class State
    {
        internal State(IReadOnlyCollection<string> selected, int scrollRow)
        {
            Selected = selected;
            ScrollRow = scrollRow;
        }

        internal IReadOnlyCollection<string> Selected { get; }

        internal int ScrollRow { get; }
    }
}
