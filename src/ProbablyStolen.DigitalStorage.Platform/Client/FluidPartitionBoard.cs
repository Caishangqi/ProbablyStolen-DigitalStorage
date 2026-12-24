using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The rule slot grid of a fluid cell. Saved rules must read back before the edit becomes the displayed revision.
/// Encoding refusal keeps the previous rules editable. An invalidated or uncertain editor closes.
/// </summary>
internal sealed class FluidPartitionBoard : IPartitionBoard
{
    private const int Columns = TerminalWindowMetrics.Columns;
    private readonly PartitionWindow _window;
    private readonly ModText _text;
    private readonly GameItem _cell;
    private readonly Action<string> _log;
    private readonly object _unreadable = new();
    private readonly Dictionary<int, ItemPicture> _pictures = new();
    private FluidSlotScreen? _slotScreen;
    private string? _savedText;
    private long _savedVersion;

    internal FluidPartitionBoard(PartitionWindow window, ModText text, GameItem cell, CategoryLog log)
    {
        _window = window;
        _text = text;
        _cell = cell;
        _log = log.Sink(LogVerbosity.Warning, "fluid_partition_window");
        Pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(_ => null), _log, "fluid_partition");
        Editor = TryOpenEditor(cell, text);
        _savedText = FluidCellTags.PartitionText(cell);
        _savedVersion = BasicCellHandler.Instance.Version(cell);
    }

    /// <summary>Gets the window the board is shown in.</summary>
    internal PartitionWindow Window => _window;

    /// <summary>Gets the editor, or null when the cell cannot be edited safely.</summary>
    internal FluidPartitionEditor? Editor { get; }

    /// <summary>Gets the key of the last slot page change's outcome, or null.</summary>
    internal string? MessageKey { get; private set; }

    public string WindowId => "digital_storage_fluid_partition";

    public string TitleKey => "fluid_partition_title";

    public ItemPictureCapture Pictures { get; }

    public int Capacity => Editor?.Capacity ?? 0;

    public bool CanAdd => Editor?.CanAdd == true;

    public object Revision => (object?)Editor?.Config ?? _unreadable;

    public SubScreen? SlotScreen => _slotScreen;

    public (string Key, object[] Args)? OpeningMessage =>
        Editor == null ? ("fluid_partition_unreadable", Array.Empty<object>()) : null;

    public string CountText() => Editor is { } editor ? _text.Get("fluid_partition_used", editor.Used, editor.Capacity) : string.Empty;

    public string? IdleNote() =>
        Editor == null ? _text.Get("fluid_partition_unreadable")
        : Editor.Used == 0 ? _text.Get("fluid_partition_empty")
        : null;

    public string? IdAt(int slot) => Editor?.At(slot)?.SlotId.ToString(CultureInfo.InvariantCulture);

    public ItemPicture? PictureAt(int slot)
    {
        if (Editor?.At(slot) is not { } rule) return null;
        var rgb = ColorOf(rule);
        if (_pictures.TryGetValue(rgb, out var cached)) return cached;
        var picture = FluidKeyRenderer.Picture(_window.ButtonIcons.Overlay, rgb);
        _pictures[rgb] = picture;
        return picture;
    }

    // An empty bucket shows the color of the liquids its conditions name, so a new slot already looks like what it takes.
    private int ColorOf(FluidRuleSlot rule)
    {
        var stored = Editor!.StoredIn(rule.SlotId);
        var shown = stored.IsEmpty
            ? FluidMixture.Of(rule.ListedLiquids.Select(key => new KeyValuePair<FluidKey, long>(key, 1)))
            : stored;
        return FluidColor.Resolve(rule, NativeLiquid.ColorParts(shown));
    }

    public RichTextBuilder TipAt(int slot)
    {
        var rule = Editor?.At(slot) ?? throw new ArgumentException("No rule slot at this cell.", nameof(slot));
        var tip = new RichTextBuilder(40).Title(rule.PartitionName);
        if (rule.IsDamaged) tip.Detail(_text.Get("fluid_partition_damaged"));
        else if (rule.IsPartitioned)
            foreach (var condition in rule.Conditions) tip.Detail(FluidConditionText.Describe(_text, condition));
        else tip.Detail(_text.Get("fluid_partition_any"));
        if (Editor.HoldsLiquid(rule.SlotId))
            tip.Status(_text.Get("fluid_partition_stored", FluidDropHint.Format(Editor.StoredIn(rule.SlotId).Total)));
        return tip;
    }

    public int LandingSlot(int slot) => Editor?.LandingSlot(slot) ?? -1;

    public PartitionChange Move(int from, int to) =>
        Change(editor => editor.Move(from, to) ? PartitionChange.Done() : PartitionChange.None);

    public PartitionChange Delete(IReadOnlyList<int> slots) => Change(editor =>
    {
        var kept = editor.RemoveMany(slots, out var removed);
        return Removed(removed, kept);
    });

    public PartitionChange Duplicate(int slot) => Change(editor => Added(editor.Duplicate(slot, out var position), position));

    public PartitionChange Clear() => Change(editor =>
    {
        var kept = editor.Clear(out var removed);
        return Removed(removed, kept);
    });

    public Func<int, bool, PartitionChange> ReadDropped(GameItem item)
    {
        var sample = ReadSample(item);
        if (sample == null) return (_, _) => PartitionChange.Refused("fluid_partition_not_container");
        return (slot, _) => AddFluid(sample, slot);
    }

    // A stored container is only known by its key while it is held; whether it holds liquid is read on release.
    public int PreviewItem(ItemKey key, int slot, bool detailed) => LandingSlot(slot);

    public PartitionChange AddItem(ItemKey key, ItemPicture? picture, GameItem? item, int slot, bool detailed) =>
        item != null && ReadSample(item) is { IsEmpty: false } sample
            ? AddFluid(sample, slot)
            : PartitionChange.Refused("fluid_partition_not_container");

    public int PreviewFluid(int slot) => LandingSlot(slot);

    public PartitionChange AddFluid(FluidMixture sample, int slot) =>
        Change(editor => Added(editor.AddSample(sample, slot, out var position), position));

    public void Configure(int slot)
    {
        if (!CanEdit() || Editor!.At(slot) is not { } rule) return;
        Editor.Select(rule.SlotId);
        MessageKey = null;
        _slotScreen = new FluidSlotScreen(this);
        if (_window.PushScreen(_slotScreen)) return;
        _slotScreen = null;
        Editor.Select(null);
    }

    public void Reopen()
    {
        if (_slotScreen == null || !CanEdit()) return;
        _slotScreen = new FluidSlotScreen(this);
        _window.PushScreen(_slotScreen);
    }

    public void Subscribe()
    {
    }

    public void Closed() => _slotScreen = null;

    /// <summary>Takes the page now shown for the selected slot, after a layout change rebuilt it.</summary>
    internal void PublishSlotScreen(FluidSlotScreen screen) => _slotScreen = screen;

    /// <summary>Forgets the slot page after the player left it.</summary>
    internal void ReturnFromSlotScreen()
    {
        _slotScreen = null;
        MessageKey = null;
        Editor?.Select(null);
    }

    /// <summary>
    /// Runs a slot page change and, when it applies, writes the rule slots to the cell and reads them back. Returns
    /// whether the change applied and was saved.
    /// </summary>
    internal bool Apply(Func<FluidPartitionEditor, FluidEditorOutcome> edit)
    {
        if (!CanEdit()) return false;
        var outcome = FluidEditorOutcome.NoSlot;
        var saved = Commit(() => (outcome = edit(Editor!)) == FluidEditorOutcome.Done, out var refusal);
        MessageKey = outcome != FluidEditorOutcome.Done ? OutcomeKey(outcome)
            : saved ? "fluid_partition_saved" : refusal;
        return saved;
    }

    /// <summary>Notes a refused change on the slot page.</summary>
    internal void Refuse(string key) => MessageKey = key;

    /// <summary>Reads a dragged container as a sample; null when it holds no readable liquid.</summary>
    internal static FluidMixture? ReadSample(GameItem item) => NativeLiquid.HasUnknownLiquid(item)
        ? null
        : ContainerItemStrategies.Find<FluidMixture, FluidContainerContext>(KeyType.Fluids())?.GetContainedStack(item);

    private PartitionChange Change(Func<FluidPartitionEditor, PartitionChange> edit)
    {
        if (Editor == null || !_window.SessionActive) return PartitionChange.Refused("fluid_partition_unreadable");
        if (!CanEdit()) return PartitionChange.Refused("fluid_partition_save_failed");
        var change = PartitionChange.None;
        var saved = Commit(() => (change = edit(Editor)).Changed, out var refusal);
        return !change.Changed || saved ? change : PartitionChange.Refused(refusal);
    }

    private bool CanEdit()
    {
        if (Editor == null || !_window.SessionActive) return false;
        if (_savedVersion == BasicCellHandler.Instance.Version(_cell) &&
            string.Equals(_savedText, FluidCellTags.PartitionText(_cell), StringComparison.Ordinal)) return true;
        _window.Close();
        return false;
    }

    private bool Commit(Func<bool> edit, out string refusal)
    {
        var outcome = SaveOutcome.Saved;
        var saved = Editor!.TryCommitEdit(edit, config => (outcome = Save(config)) == SaveOutcome.Saved);
        refusal = outcome == SaveOutcome.EncodingRefused ? "fluid_partition_encoding_refused" : "fluid_partition_save_failed";
        if (outcome is SaveOutcome.Stale or SaveOutcome.Uncertain)
        {
            if (outcome == SaveOutcome.Uncertain)
                CellHealth.Set(_cell, new CellHealthState(CellHealthStatus.Protected, CellUnavailableReason.RecordInvalid));
            _window.Close();
        }
        return saved;
    }

    private static PartitionChange Added(FluidEditorOutcome outcome, int position) =>
        outcome == FluidEditorOutcome.Done ? PartitionChange.Done(position) : PartitionChange.Refused(OutcomeKey(outcome));

    private static PartitionChange Removed(int removed, int kept)
    {
        var change = removed > 0 ? PartitionChange.Done() : PartitionChange.None;
        return kept > 0 ? change.Saying("fluid_partition_kept", kept) : change;
    }

    private SaveOutcome Save(FluidPartitionConfig config)
    {
        var writeStarted = false;
        try
        {
            if (_savedVersion != BasicCellHandler.Instance.Version(_cell) ||
                !string.Equals(_savedText, FluidCellTags.PartitionText(_cell), StringComparison.Ordinal) ||
                !BasicCellHandler.IsAssembled(_cell, CellFamily.Fluids) || CellHealth.Get(_cell).Status != CellHealthStatus.Available ||
                CellTypeLimitSource.ReadOrBase(_cell).PartitionRuleLimit != config.Capacity ||
                FluidCellRestore.Check(_cell) != null || !FluidCellTags.TryReadBindings(_cell, out var bindings) ||
                bindings!.SlotPages.Any(pair => config.Find(pair.Key) == null)) return SaveOutcome.Stale;
            if (!FluidPartitionCodec.TryFormat(config, out var text)) return SaveOutcome.EncodingRefused;
            if (string.Equals(_savedText, text, StringComparison.Ordinal)) return SaveOutcome.Saved;

            writeStarted = true;
            if (!FluidCellTags.TryWritePartition(_cell, config))
            {
                _log("The fluid rule slots did not read back as written.");
                return SaveOutcome.Uncertain;
            }
            _savedText = text;
            CellChangeEvents.Partition(_cell);
            _savedVersion = BasicCellHandler.Instance.Version(_cell);
            return SaveOutcome.Saved;
        }
        catch (Exception error)
        {
            _log($"The fluid rule slots could not be written ({error.GetType().Name}).");
            return writeStarted ? SaveOutcome.Uncertain : SaveOutcome.Stale;
        }
    }

    private enum SaveOutcome
    {
        Saved,
        EncodingRefused,
        Stale,
        Uncertain
    }

    private static string OutcomeKey(FluidEditorOutcome outcome) => outcome switch
    {
        FluidEditorOutcome.NoSlot => "fluid_partition_no_slot",
        FluidEditorOutcome.EmptySample => "fluid_partition_empty_sample",
        FluidEditorOutcome.Full => "fluid_partition_full",
        FluidEditorOutcome.HoldsLiquid => "fluid_partition_holds_liquid",
        FluidEditorOutcome.Damaged => "fluid_partition_damaged",
        _ => "fluid_partition_invalid",
    };

    private static FluidPartitionEditor? TryOpenEditor(GameItem cell, ModText text)
    {
        if (!BasicCellHandler.IsAssembled(cell, CellFamily.Fluids) || FluidCellRestore.Check(cell) != null ||
            CellHealth.Get(cell).Status != CellHealthStatus.Available ||
            !FluidCellTags.TryReadPartition(cell, CellTypeLimitSource.ReadOrBase(cell).PartitionRuleLimit, out var config) || config == null ||
            !FluidCellTags.TryReadBindings(cell, out var binding) || binding == null)
            return null;
        var buckets = new Dictionary<int, FluidMixture>();
        foreach (var slot in config.Slots)
        {
            var held = new List<FluidMixture>();
            foreach (var page in binding.PagesOf(slot.SlotId))
            {
                if (FluidBucketPort.BucketOn(cell, page) is not { } bucket || NativeLiquid.HasUnknownLiquid(bucket)) return null;
                held.Add(NativeLiquid.Read(bucket));
            }

            if (held.Count > 0) buckets[slot.SlotId] = FluidBucketSplit.Combine(held);
        }

        return new FluidPartitionEditor(config,
            slotId => buckets.TryGetValue(slotId, out var contents) ? contents : FluidMixture.Empty,
            key => text.Get("fluid_partition_default_name", NativeLiquid.DisplayName(key)), Columns);
    }
}
