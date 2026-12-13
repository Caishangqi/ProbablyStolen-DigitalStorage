using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The partition grid of an item cell. Grid changes save immediately; rule page edits save when valid. The rule limit
/// follows module changes while the editor is open.
/// </summary>
internal sealed class ItemPartitionBoard : IPartitionBoard, IRuleDetailHost
{
    private const int Columns = TerminalWindowMetrics.Columns;
    private readonly PartitionWindow _window;
    private readonly ModText _text;
    private readonly GameItem _cell;
    private readonly CellView? _sampleView;
    private readonly Action<string> _log;
    private readonly PartitionDraft _draft;
    private readonly PartitionReadResult _opened;
    private readonly Dictionary<ItemKey, ItemPicture> _pictureCache = new();
    private readonly RuleText _ruleText;
    private RuleDetailPanel _rulePanel;
    private (PartitionConfig Baseline, ILookup<string, PartitionWarning> Warnings)? _warnings;
    private PartitionRuleScreen? _ruleScreen;
    private PartitionRuleScreen? _buildingRuleScreen;
    private RuleDraft? _detail;
    private ItemAttributeSet? _detailSample;
    private int _detailSlot = -1;
    private bool _moduleSubscription;

    internal ItemPartitionBoard(PartitionWindow window, ModText text, GameItem cell, ButtonIcons icons, CategoryLog log)
    {
        _window = window;
        _text = text;
        _cell = cell;
        _log = log.Sink(LogVerbosity.Warning, "partition_window");
        try
        {
            _sampleView = BasicCellHandler.Instance.LoadView(cell, CellWriteState.ExtractOnly);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            _sampleView = null;
        }
        _opened = new CellPartitionTags(cell).Capture().Interpret();
        _draft = new PartitionDraft(_opened.Config, CellTypeLimitSource.ReadOrBase(cell).PartitionRuleLimit, Columns,
            () => Guid.NewGuid().ToString("N"));
        Pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(FindInCell), _log, "partition");
        _ruleText = new RuleText(text);
        _rulePanel = new RuleDetailPanel(_ruleText, icons, Pictures, this);
        _draft.Changed += Save;
    }

    /// <summary>Gets the window the board is shown in.</summary>
    internal PartitionWindow Window => _window;

    public string WindowId => "digital_storage_partition";

    public string TitleKey => "partition_title";

    public ItemPictureCapture Pictures { get; }

    public int Capacity => _draft.Capacity;

    public bool CanAdd => _draft.CanAdd;

    public object Revision => _draft.Baseline;

    public SubScreen? SlotScreen => _detail != null ? _ruleScreen : null;

    public (string Key, object[] Args)? OpeningMessage =>
        _opened.Repaired ? ("partition_repaired", new object[] { _opened.DroppedRules }) : null;

    internal PartitionMode Mode => _draft.Mode;

    internal void ToggleMode()
    {
        if (_window.SessionActive) _draft.ToggleMode();
    }

    public string CountText() => _text.Get("partition_status", _draft.Rules.Count, _draft.RuleLimit);

    public string? IdleNote() => _draft.Rules.Count == 0 ? _text.Get("partition_empty_list_note") : null;

    public string? IdAt(int slot) => _draft.At(slot)?.RuleId;

    public ItemPicture? PictureAt(int slot) => Picture(_draft.At(slot)?.DisplayKey);

    public RichTextBuilder TipAt(int slot)
    {
        var rule = _draft.At(slot) ?? throw new ArgumentException("No rule at this slot.", nameof(slot));
        var tip = new RichTextBuilder(40).Title(rule.Name ?? _ruleText.Summary(rule));
        foreach (var warning in Warnings()[rule.RuleId])
            tip.Warning(_text.Get("partition_warning_" + warning.Kind.ToString().ToLowerInvariant()));
        return tip;
    }

    // Every change saves and replaces the baseline, so the warnings of one baseline hold for a whole grid redraw.
    private ILookup<string, PartitionWarning> Warnings()
    {
        if (_warnings is { } cached && ReferenceEquals(cached.Baseline, _draft.Baseline)) return cached.Warnings;
        var warnings = PartitionLint.Check(_draft.Rules).ToLookup(warning => warning.RuleId);
        _warnings = (_draft.Baseline, warnings);
        return warnings;
    }

    public int LandingSlot(int slot) => _draft.LandingSlot(slot);

    public PartitionChange Move(int from, int to) => _draft.Move(from, to) ? PartitionChange.Done() : PartitionChange.None;

    public PartitionChange Delete(IReadOnlyList<int> slots) =>
        _draft.RemoveMany(slots) ? PartitionChange.Done() : PartitionChange.None;

    public PartitionChange Duplicate(int slot) => Added(_draft.Duplicate(slot));

    public PartitionChange Clear()
    {
        _draft.Clear();
        return PartitionChange.Done();
    }

    public Func<int, bool, PartitionChange> ReadDropped(GameItem item)
    {
        var key = StorageService.Identify(item);
        if (key == null || !key.IsCanonical) return (_, _) => PartitionChange.Refused("partition_sample_unsupported");
        var picture = Pictures.Capture(item);
        return (slot, detailed) => AddItem(key, picture, item, slot, detailed);
    }

    public int PreviewItem(ItemKey key, int slot, bool detailed) => _draft.PreviewSample(key, slot, detailed).Slot;

    public PartitionChange AddItem(ItemKey key, ItemPicture? picture, GameItem? item, int slot, bool detailed)
    {
        if (picture != null) _pictureCache[key] = picture;
        return Added(_draft.AddSample(key, slot, detailed));
    }

    public int PreviewFluid(int slot) => -1;

    public PartitionChange AddFluid(FluidMixture sample, int slot) => PartitionChange.Refused("partition_sample_unsupported");

    private PartitionChange Added(DraftAddResult result) => result.Status switch
    {
        DraftAddStatus.Added => PartitionChange.Done(result.Slot),
        DraftAddStatus.Duplicate => PartitionChange.Refused("partition_duplicate_found").Showing(result.Slot),
        _ => PartitionChange.Refused("partition_full", _draft.RuleLimit),
    };

    public void Configure(int slot)
    {
        var rule = _draft.At(slot);
        if (rule == null) return;
        var previous = (_detailSlot, _detailSample, _detail, _ruleScreen);
        _detailSlot = slot;
        _detailSample = rule.DisplayKey == null ? null : CanonicalAttributeSource.Instance.Read(rule.DisplayKey);
        _detail = new RuleDraft(rule, _detailSample);
        _ruleScreen = new PartitionRuleScreen(this);
        if (!_window.PushScreen(_ruleScreen))
            (_detailSlot, _detailSample, _detail, _ruleScreen) = previous;
    }

    public void Reopen()
    {
        if (_detail == null) return;
        _ruleScreen = new PartitionRuleScreen(this);
        _window.PushScreen(_ruleScreen);
    }

    public void Subscribe()
    {
        if (_moduleSubscription) return;
        CellUpgradeInventory.ModulesChanged += OnModulesChanged;
        _moduleSubscription = true;
    }

    public void Closed()
    {
        if (_moduleSubscription)
        {
            CellUpgradeInventory.ModulesChanged -= OnModulesChanged;
            _moduleSubscription = false;
        }
        _ruleScreen = null;
        _detail = null;
    }

    /// <summary>Keeps the rule page's rows and values but drops sample data that may be stale.</summary>
    internal void InvalidateSamples()
    {
        // The open RuleDraft may contain invalid or incomplete edits that have not been applied to the cell. Keep those
        // rows and values, while ensuring any future row uses no stale sample data.
        _detailSample = null;
        _detail?.ClearSample();
    }

    /// <summary>
    /// Saves each draft change with revision validation and one atomic state replacement. Failed changes are reverted
    /// in both editor views.
    /// </summary>
    private void Save()
    {
        if (!_window.SessionActive) return;
        var store = new CellPartitionTags(_cell);
        var result = PartitionCommit.Apply(store, _draft.ToConfig(), _draft.Baseline.Revision);
        switch (result.Status)
        {
            case PartitionCommitStatus.Applied:
                _draft.MarkSaved(result.Applied!);
                store.NotifyCommitted(_log);
                return;
            case PartitionCommitStatus.Conflict:
                Reload("partition_conflict");
                return;
            case PartitionCommitStatus.Invalid:
                Revert("partition_invalid_draft");
                return;
            default:
                Revert("partition_failed");
                return;
        }
    }

    /// <summary>Shows the stored partition again after a failed save; the previous configuration is still in force.</summary>
    private void Revert(string messageKey)
    {
        _draft.Rebase(_draft.Baseline);
        LeaveDetail();
        _window.Message(messageKey);
    }

    /// <summary>Takes the partition stored on the cell, which changed outside this editor.</summary>
    private void Reload(string messageKey)
    {
        _draft.Rebase(new CellPartitionTags(_cell).Capture().Interpret().Config);
        LeaveDetail();
        _window.Message(messageKey);
    }

    private void LeaveDetail()
    {
        var wasInDetail = _detail != null && _ruleScreen != null && _window.IsTopScreen(_ruleScreen);
        ResetDetail();
        if (wasInDetail) _window.PopScreen();
    }

    private void ResetDetail()
    {
        _detail = null;
        _detailSample = null;
    }

    private void OnModulesChanged(GameItem cell)
    {
        if (!_window.SessionActive || !ReferenceEquals(cell, _cell)) return;
        int limit;
        try { limit = CellTypeLimitSource.ReadOrBase(_cell).PartitionRuleLimit; }
        catch (ArgumentException) { return; }
        if (limit == _draft.RuleLimit || limit < 1) return;
        _draft.SetRuleLimit(limit);
        if (_detail == null) _window.Render();
        else _window.RefreshStatus();
    }

    /// <summary>
    /// Saves the edited rule when it is valid and differs from the stored one; an invalid rule keeps the last valid
    /// version on the cell until it is fixed.
    /// </summary>
    private void SaveDetail()
    {
        if (_detail == null || !_window.SessionActive || _detail.Validate() != null) return;
        var edited = _detail.Complete();
        var stored = _draft.Rules.FirstOrDefault(rule => rule.RuleId == edited.RuleId);
        if (stored == null) return;
        if (PartitionRuleCodec.Encode(new[] { edited.With(slot: stored.Slot) }) == PartitionRuleCodec.Encode(new[] { stored })) return;
        _draft.Replace(edited);
    }

    internal void ReturnFromRuleScreen()
    {
        _ruleScreen = null;
        ResetDetail();
        _rulePanel.Reset();
    }

    internal bool HandleRuleScreenBack()
    {
        if (Dropdown?.IsOpen == true)
        {
            Dropdown.Close();
            return true;
        }

        _window.PopScreen();
        return true;
    }

    internal RuleDetailPanel CreateRulePanel() => new(_ruleText, _window.ButtonIcons, Pictures, this);

    internal PopupDropdown CreateRuleDropdown() => new(_window.CustomWindow, _text, _window.Search.MatchesText);

    internal void PublishRuleScreen(PartitionRuleScreen screen, RuleDetailPanel panel) => (_ruleScreen, _rulePanel) = (screen, panel);

    internal bool BuildRuleScreen(UiComposition builder, PartitionRuleScreen screen, RuleDetailPanel panel)
    {
        if (_detail == null) return false;
        _buildingRuleScreen = screen;
        try
        {
            var width = RuleDetailPanel.WidthFor(_window.BodyWidth);
            var key = _draft.At(_detailSlot)?.DisplayKey;
            MachinerySection.BeginPanel(builder, _text.Get("partition_rule_title"), width);
            panel.Build(builder, _detail, _detailSample, key, Picture(key), width);
            builder.End();
            return true;
        }
        finally { _buildingRuleScreen = null; }
    }

    private PopupDropdown? Dropdown => _buildingRuleScreen?.Dropdown ?? _ruleScreen?.Dropdown ?? _window.OverviewDropdown;

    private ItemPicture? Picture(ItemKey? key)
    {
        if (key == null) return null;
        if (_pictureCache.TryGetValue(key, out var cached)) return cached;
        var picture = CapturePicture(key);
        _pictureCache[key] = picture;
        return picture;
    }

    private ItemPicture CapturePicture(ItemKey key)
    {
        var summary = key.ReadSummary();
        var sprite = summary?.SpriteAtlasPath != null && summary.SpritePath != null
            ? summary.SpriteAtlasPath + "|" + summary.SpritePath
            : string.Empty;
        try { return Pictures.Capture(key, sprite); }
        catch (Exception error) { return Pictures.Failed(key, sprite, error); }
    }

    private GameItem? FindInCell(ItemKey key)
    {
        if (_sampleView == null) return null;
        var pages = CellPages.Pages(_cell);
        for (var index = 0; index < pages.Count && index < _sampleView.Pages.Count; index++)
        {
            if (_sampleView.Pages[index].IsProtected) continue;
            foreach (var root in pages[index].childItems)
                if (Equals(StorageService.Identify(root), key)) return root;
        }

        return null;
    }

    RuleDraft? IRuleDetailHost.Detail => _detail;

    bool IRuleDetailHost.IsActive => _window.SessionActive;

    bool IRuleDetailHost.IsRendering => _window.IsRendering || _ruleScreen == null || !_window.IsTopScreen(_ruleScreen);

    CustomUIWindow? IRuleDetailHost.Window => _window.ShownWindow;

    PopupDropdown? IRuleDetailHost.Dropdown => Dropdown;

    void IRuleDetailHost.Save() => SaveDetail();

    void IRuleDetailHost.Refresh() => _window.Render();

    void IRuleDetailHost.Rerender() => _window.Render();

    Action IRuleDetailHost.CaptureGeometry() => _window.CaptureGeometry();

    void IRuleDetailHost.WarnRedraw(string warning) => _window.WriteWarning(warning);

    void IRuleDetailHost.FitContent()
    {
        if (_ruleScreen is { } screen) _window.FitSubScreenContent(screen);
    }
}
