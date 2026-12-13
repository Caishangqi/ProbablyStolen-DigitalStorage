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
/// The rule slot grid of a fluid cell. Each cell shows its slot as a droplet in the slot's color. Every accepted change
/// is written to the cell at once and read back; after a failed write the editor no longer matches the cell, so it
/// stops saving until the cell is opened again, and nothing is retried. A cell that fails its check, or whose buckets
/// cannot be read, opens read-only with a warning, since a slot may only lose its recipe while its bucket is known to
/// be empty.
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
    private bool _saveFailed;

    internal FluidPartitionBoard(PartitionWindow window, ModText text, GameItem cell, CategoryLog log)
    {
        _window = window;
        _text = text;
        _cell = cell;
        _log = log.Sink(LogVerbosity.Warning, "fluid_partition_window");
        Pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(_ => null), _log, "fluid_partition");
        Editor = TryOpenEditor(cell, text);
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
        : _saveFailed ? _text.Get("fluid_partition_save_failed")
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

    // An empty bucket shows its recipe's color, so a new slot already looks like the liquid it takes.
    private int ColorOf(FluidRuleSlot rule)
    {
        var stored = Editor!.StoredIn(rule.SlotId);
        var shown = stored.IsEmpty
            ? FluidMixture.Of(rule.BaseRecipe.Select(key => new KeyValuePair<FluidKey, long>(key, 1)))
            : stored;
        return FluidColor.Resolve(rule, NativeLiquid.ColorParts(shown));
    }

    public RichTextBuilder TipAt(int slot)
    {
        var rule = Editor?.At(slot) ?? throw new ArgumentException("No rule slot at this cell.", nameof(slot));
        var tip = new RichTextBuilder(40).Title(rule.PartitionName)
            .Detail(string.Join(", ", rule.BaseRecipe.Select(NativeLiquid.DisplayName)));
        if (Editor.HoldsLiquid(rule.SlotId))
            tip.Status(_text.Get("fluid_partition_stored", FluidDropHint.Format(Editor.StoredIn(rule.SlotId).Total)));
        return tip;
    }

    public int LandingSlot(int slot) => Editor == null || _saveFailed ? -1 : Editor.LandingSlot(slot);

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
        if (Editor?.At(slot) is not { } rule) return;
        Editor.Select(rule.SlotId);
        MessageKey = null;
        _slotScreen = new FluidSlotScreen(this);
        if (_window.PushScreen(_slotScreen)) return;
        _slotScreen = null;
        Editor.Select(null);
    }

    public void Reopen()
    {
        if (_slotScreen == null) return;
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
        if (Editor == null || !_window.SessionActive) return false;
        if (_saveFailed)
        {
            Refuse("fluid_partition_save_failed");
            return false;
        }

        var outcome = edit(Editor);
        var saved = outcome == FluidEditorOutcome.Done && Save();
        MessageKey = outcome != FluidEditorOutcome.Done ? OutcomeKey(outcome)
            : saved ? "fluid_partition_saved" : "fluid_partition_save_failed";
        return saved;
    }

    /// <summary>Notes a refused change on the slot page.</summary>
    internal void Refuse(string key) => MessageKey = key;

    /// <summary>Reads a dragged container as a sample; null when it holds no readable liquid.</summary>
    internal static FluidMixture? ReadSample(GameItem item) =>
        NativeLiquid.HasUnknownLiquid(item) ? null : ContainerItemStrategies.GetContainedStack(item);

    private PartitionChange Change(Func<FluidPartitionEditor, PartitionChange> edit)
    {
        if (Editor == null || !_window.SessionActive) return PartitionChange.Refused("fluid_partition_unreadable");
        if (_saveFailed) return PartitionChange.Refused("fluid_partition_save_failed");
        var change = edit(Editor);
        if (!change.Changed || Save()) return change;
        return change.Saying("fluid_partition_save_failed");
    }

    private static PartitionChange Added(FluidEditorOutcome outcome, int position) =>
        outcome == FluidEditorOutcome.Done ? PartitionChange.Done(position) : PartitionChange.Refused(OutcomeKey(outcome));

    private static PartitionChange Removed(int removed, int kept)
    {
        var change = removed > 0 ? PartitionChange.Done() : PartitionChange.None;
        return kept > 0 ? change.Saying("fluid_partition_kept", kept) : change;
    }

    private bool Save()
    {
        var config = Editor!.Config;
        try
        {
            FluidCellTags.WritePartition(_cell, config);
            var saved = FluidCellTags.TryReadPartition(_cell, config.Capacity, out var read) && read != null &&
                FluidPartitionCodec.Format(read) == FluidPartitionCodec.Format(config);
            if (!saved) _log("The fluid rule slots did not read back as written.");
            else CellPartitionEvents.Raise(_cell);
            _saveFailed = !saved;
            return saved;
        }
        catch (Exception error)
        {
            _log($"The fluid rule slots could not be written ({error.GetType().Name}).");
            _saveFailed = true;
            return false;
        }
        finally
        {
            FluidCellTokens.Touch();
        }
    }

    private static string OutcomeKey(FluidEditorOutcome outcome) => outcome switch
    {
        FluidEditorOutcome.NoSlot => "fluid_partition_no_slot",
        FluidEditorOutcome.EmptySample => "fluid_partition_empty_sample",
        FluidEditorOutcome.Full => "fluid_partition_full",
        FluidEditorOutcome.HoldsLiquid => "fluid_partition_holds_liquid",
        _ => "fluid_partition_invalid",
    };

    private static FluidPartitionEditor? TryOpenEditor(GameItem cell, ModText text)
    {
        if (CellFamily.Fluids.TierOfCell(cell.identifier) is not { } tier || FluidCellRestore.Check(cell) != null ||
            CellHealth.Get(cell).Status != CellHealthStatus.Available ||
            !FluidCellTags.TryReadPartition(cell, FluidCellUsage.Of(tier).RuleSlots, out var config) || config == null ||
            !FluidCellTags.TryReadBindings(cell, out var binding) || binding == null)
            return null;
        var buckets = new Dictionary<int, FluidMixture>();
        foreach (var slot in config.Slots)
        {
            if (binding.PageOf(slot.SlotId) is not { } page) continue;
            if (FluidBucketPort.BucketOn(cell, page) is not { } bucket || NativeLiquid.HasUnknownLiquid(bucket)) return null;
            buckets[slot.SlotId] = NativeLiquid.Read(bucket);
        }

        return new FluidPartitionEditor(config,
            slotId => buckets.TryGetValue(slotId, out var contents) ? contents : FluidMixture.Empty,
            key => text.Get("fluid_partition_default_name", NativeLiquid.DisplayName(key)), Columns);
    }
}
