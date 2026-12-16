using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;

/// <summary>
/// Registers one stage of the storage presentation. Each terminal window attaches the stage while a view in
/// <see cref="Scope"/> is shown and disposes it when another view is shown or the window closes.
/// </summary>
public interface IStorageStageProvider
{
    /// <summary>Gets the unique id.</summary>
    string Id { get; }

    /// <summary>Gets the views the stage runs in; a view scope covers the views derived from it. Never a screen scope.</summary>
    UiActionScope Scope { get; }

    /// <summary>Creates the stage of one window.</summary>
    IStorageStage Attach(StorageStageHost host);
}

/// <summary>What an attached stage may ask of its window's pipeline.</summary>
public sealed class StorageStageHost
{
    private readonly Action _invalidate;
    private readonly Action _invalidateFilter;

    internal StorageStageHost(Action<string> diagnostic, Action invalidate, Action invalidateFilter)
    {
        Diagnostic = diagnostic;
        _invalidate = invalidate;
        _invalidateFilter = invalidateFilter;
    }

    /// <summary>Gets the window's diagnostic sink.</summary>
    public Action<string> Diagnostic { get; }

    /// <summary>Asks the view to group, mark and describe its entries again.</summary>
    public void Invalidate() => _invalidate();

    /// <summary>Asks the view to filter again; groups are kept where they stay listed.</summary>
    public void InvalidateFilter() => _invalidateFilter();
}

/// <summary>
/// One stage of a window's storage presentation. A stage does its work through the capability interfaces it
/// implements, only while <see cref="IsActive"/> holds.
/// </summary>
public interface IStorageStage : IDisposable
{
    /// <summary>Whether the stage runs in this terminal now, for example with its module installed.</summary>
    bool IsActive(TerminalContext context);
}

/// <summary>Hides stored entries before they are grouped; an entry shows when every active filter lists it.</summary>
public interface IEntryFilterStage : IStorageStage
{
    /// <summary>
    /// Creates the filter for the current state, or null to list every entry. Called on the main thread; each call
    /// returns a new filter that one other thread may use while the stage keeps changing.
    /// </summary>
    Func<TerminalEntry, bool>? CreateFilter(TerminalContext context);
}

/// <summary>
/// Groups the listed entries into display groups. At most one projection may be active; the storage view uses the
/// identity projection otherwise.
/// </summary>
public interface IProjectionStage : IStorageStage
{
    /// <summary>Gets the derived attribute names the projection reads; the platform reads them only while it is active.</summary>
    IReadOnlyCollection<string> RequiredAttributes { get; }

    /// <summary>Proposes groups; every entry must appear in exactly one group of its own item definition.</summary>
    IReadOnlyList<ProjectedGroup> Project(IReadOnlyList<TerminalEntry> entries, TerminalContext context,
        EntryAttributes attributes);
}

/// <summary>Lays tinted overlay images over slots, the storage view counterpart of an item decorator.</summary>
public interface ISlotDecorationStage : IStorageStage
{
    /// <summary>Gets the order; overlays of a lower order are drawn first, below the others.</summary>
    int Order { get; }

    /// <summary>Adds the overlays of one slot.</summary>
    void Decorate(DisplayEntry entry, TerminalContext context, SlotDecorationSink sink);
}

/// <summary>
/// Adds lines to registered tooltip panels next to the native tooltip of a slot. The native tooltip itself is never
/// replaced.
/// </summary>
public interface ITooltipStage : IStorageStage
{
    /// <summary>Gets the order of the added lines.</summary>
    int Order { get; }

    /// <summary>Adds the lines of one slot.</summary>
    void Contribute(DisplayEntry entry, TerminalContext context, EntryAttributes attributes, EntryTooltipSink sink);
}

/// <summary>Adds tooltip lines that depend on the terminal's retained slot selection.</summary>
public interface ISelectionTooltipStage : IStorageStage
{
    /// <summary>Adds lines for the hovered slot and selected display groups.</summary>
    void ContributeSelection(DisplayEntry entry, IReadOnlyList<DisplayEntry> selection, TerminalContext context,
        EntryAttributes attributes, EntryTooltipSink sink);
}

/// <summary>
/// Keeps what the player chose in a stage across a rebuild of the window, which detaches and attaches every stage.
/// </summary>
public interface IStoredStage : IStorageStage
{
    /// <summary>Captures the state to give back after the rebuild, or null.</summary>
    object? StoreState();

    /// <summary>Applies a state from <see cref="StoreState"/> of the same provider.</summary>
    void RestoreState(object? state);
}

/// <summary>Providers for stages that hold nothing per window.</summary>
public static class StorageStages
{
    /// <summary>
    /// Gets a provider that gives every window the same stage. Disposing it when a window lets it go must leave it usable.
    /// </summary>
    public static IStorageStageProvider Shared(string id, UiActionScope scope, IStorageStage stage) =>
        new SharedProvider(id, scope, stage);

    private sealed class SharedProvider : IStorageStageProvider
    {
        private readonly IStorageStage _stage;

        internal SharedProvider(string id, UiActionScope scope, IStorageStage stage)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentException("A stage id is required.", nameof(id));
            Id = id;
            Scope = scope ?? throw new ArgumentNullException(nameof(scope));
            _stage = stage ?? throw new ArgumentNullException(nameof(stage));
        }

        public string Id { get; }

        public UiActionScope Scope { get; }

        public IStorageStage Attach(StorageStageHost host) => _stage;
    }
}

/// <summary>Reads and writes small named values stored on the terminal item itself.</summary>
public interface ITerminalFeatureData
{
    /// <summary>Reads a value, or null when the terminal has none.</summary>
    string? Read(string key);

    /// <summary>Writes a value or clears it with an empty string. Returns false when the terminal is no longer writable.</summary>
    bool TryWrite(string key, string value);
}

/// <summary>Feature data of a window without a terminal item: nothing is stored.</summary>
public sealed class NoTerminalFeatureData : ITerminalFeatureData
{
    /// <summary>Gets the shared instance.</summary>
    public static NoTerminalFeatureData Instance { get; } = new();

    /// <inheritdoc />
    public string? Read(string key) => null;

    /// <inheritdoc />
    public bool TryWrite(string key, string value) => false;
}

/// <summary>Named numbers read from stored items for an active projector, detached from game objects.</summary>
public sealed class EntryAttributes
{
    private static readonly IReadOnlyDictionary<string, long> None = new Dictionary<string, long>();
    private readonly IReadOnlyDictionary<Key, IReadOnlyDictionary<string, long>> _values;

    /// <summary>Creates attributes.</summary>
    public EntryAttributes(IReadOnlyDictionary<Key, IReadOnlyDictionary<string, long>> values) =>
        _values = values ?? throw new ArgumentNullException(nameof(values));

    /// <summary>Gets attributes with no values.</summary>
    public static EntryAttributes Empty { get; } = new(new Dictionary<Key, IReadOnlyDictionary<string, long>>());

    /// <summary>Gets the values read for one entry; empty when none were read.</summary>
    public IReadOnlyDictionary<string, long> For(Key key) =>
        key != null && _values.TryGetValue(key, out var values) ? values : None;
}

/// <summary>Collects the overlays one slot receives, bottom first.</summary>
public sealed class SlotDecorationSink
{
    private readonly List<SlotDecoration> _items = new();

    internal IReadOnlyList<SlotDecoration> Items => _items;

    /// <summary>Adds an overlay above the ones added before.</summary>
    public void Add(string overlayKey, int tintRgb) => _items.Add(new SlotDecoration(overlayKey, tintRgb));
}

/// <summary>Collects the lines one tooltip receives.</summary>
public sealed class EntryTooltipSink
{
    private readonly List<TooltipLine> _lines = new();
    private readonly List<string> _badges = new();

    internal IReadOnlyList<TooltipLine> Lines => _lines;

    internal IReadOnlyList<string> Badges => _badges;

    /// <summary>Shows a registered badge above the native tooltip; a badge named twice is shown once.</summary>
    public void Badge(string badgeId) =>
        _badges.Add(string.IsNullOrEmpty(badgeId) ? throw new ArgumentException("A badge id is required.", nameof(badgeId)) : badgeId);

    /// <summary>Adds a line to its panel.</summary>
    public void Append(TooltipLine line) => _lines.Add(line ?? throw new ArgumentNullException(nameof(line)));

    /// <summary>Adds a title line.</summary>
    public void Title(string panelId, string textKey, params object[] args) =>
        Append(new TooltipLine(panelId, TooltipRole.Title, textKey, args));

    /// <summary>Adds a caption line.</summary>
    public void Label(string panelId, string textKey, params object[] args) =>
        Append(new TooltipLine(panelId, TooltipRole.Label, textKey, args));

    /// <summary>Adds a content line.</summary>
    public void Body(string panelId, string textKey, params object[] args) =>
        Append(new TooltipLine(panelId, TooltipRole.Body, textKey, args));

    /// <summary>Adds a line the player should notice, such as a rule no liquid can meet.</summary>
    public void Caution(string panelId, string textKey, params object[] args) =>
        Append(new TooltipLine(panelId, TooltipRole.Caution, textKey, args));
}
