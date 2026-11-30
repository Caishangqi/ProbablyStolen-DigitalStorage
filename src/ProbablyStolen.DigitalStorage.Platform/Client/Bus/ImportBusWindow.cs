using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.ImportBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ImportBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Platform.Content;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// The import bus window, which replaces the machine's native window like the terminal's does. It holds the editing
/// draft and saves every change at once through the coordinator, which refuses to overwrite unreadable tags.
/// </summary>
internal sealed class ImportBusWindow : TerminalWindowHost, IImportBusTerminalPlatform
{
    private const string HostId = "digital_storage_import_bus";
    private readonly ImportBusCoordinator _coordinator;
    private readonly ImportBusDisplayReader _display;
    private readonly BusTargetResolver _resolver;
    private readonly MemoryTerminalStore _currentView = new();
    private readonly Dictionary<ItemKey, ItemPicture> _pictureCache = new();
    private readonly Dictionary<BusSlotAppearance, ItemPicture> _appearancePictures = new();
    private readonly CategoryLog _log;
    private GameItem? _bus;
    private ImportBusDraft? _draft;
    private ImportBusTags _draftTags;
    private ImportBusConfigState _draftState;
    private bool _subscribed;

    private ImportBusWindow(TerminalRegistry registry, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, ImportBusCoordinator coordinator, ImportBusDisplayReader display, BusTargetResolver resolver,
        CategoryLog log)
        : base(registry, text, settings, () => false, log, null, icons, slotMetrics)
    {
        _coordinator = coordinator;
        _display = display;
        _resolver = resolver;
        _log = log;
        RuleText = new RuleText(text);
        Pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(_ => null),
            log.Sink(LogVerbosity.Warning, "import_bus_picture"), "import_bus");
        OverviewActions = new OverviewDockActions(this);
        ListActions = new ListDockActions(this);
    }

    /// <summary>Creates the window of one bus with its own registry.</summary>
    internal static ImportBusWindow Create(ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, ImportBusCoordinator coordinator, ImportBusDisplayReader display, BusTargetResolver resolver,
        CategoryLog log)
    {
        ImportBusWindow? window = null;
        var platform = new DeferredPlatform(() => window!);
        var registry = ImportBusTerminalFeature.CreateRegistry((IConfigManager)settings, log.Sink(LogVerbosity.Verbose, "terminal_trace"), platform);
        window = new ImportBusWindow(registry, text, settings, icons, slotMetrics, coordinator, display, resolver, log);
        return window;
    }

    internal ImportBusCoordinator Coordinator => _coordinator;

    internal CategoryLog Log => _log;

    internal BusTargetResolver Resolver => _resolver;

    internal RuleText RuleText { get; }

    internal ItemPictureCapture Pictures { get; }

    internal GameItem Bus => _bus ?? throw new InvalidOperationException("The window is not attached.");

    /// <summary>
    /// Gets the editing draft, read from the bus on first use. The host builds the overview before
    /// <see cref="OnHostOpened"/> runs, so the draft cannot wait for that callback.
    /// </summary>
    internal ImportBusDraft Draft => _draft ??= CreateDraft();

    internal string? ConfigNotice => _draftState switch
    {
        ImportBusConfigState.LegacyReset => "bus_status_reconfigure_legacy",
        ImportBusConfigState.Unreadable => "bus_status_config_unreadable",
        _ => null
    };

    internal ImportBusOverviewView? Overview { get; set; }

    internal ImportBusSlotScreen? SlotScreen { get; set; }

    internal OverviewDockActions OverviewActions { get; }

    internal ListDockActions ListActions { get; }

    protected override string HostWindowId => HostId;
    protected override string HostTitleKey => "import_bus_name";
    protected override float HostWidth => 420f;
    protected override int HostHeight => 380;
    protected override ICurrentTerminalStore CreateCurrentTerminalStore() => _currentView;
    protected override ITerminalFeatureData CreateFeatureData() => NoTerminalFeatureData.Instance;

    internal new void Attach(GameItem bus)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        base.Attach(bus);
    }

    /// <summary>Projects the overview of the current draft and runtime state.</summary>
    internal ImportBusPanelState PanelState()
    {
        var display = _display.Read(Bus);
        return ImportBusPanelState.From(new ImportBusPanelSnapshot(_coordinator.Layout, display.ModuleCount, Draft.Config,
            !Draft.IsReadOnly, display.NetworkKey, display.Targets, display.Results));
    }

    /// <summary>Gets the slots of the stage the installed modules give, for placing copies.</summary>
    internal IReadOnlyList<(int Ordinal, int X, int Y)> CurrentSlots() =>
        _coordinator.Layout.StageFor(ImportBusItem.ModuleCount(Bus)).Slots;

    /// <summary>Gets the picture of an item key, cached for the window's life.</summary>
    internal ItemPicture? Picture(ItemKey? key)
    {
        if (key == null) return null;
        if (_pictureCache.TryGetValue(key, out var cached)) return cached;
        var summary = key.ReadSummary();
        var sprite = summary?.SpriteAtlasPath != null && summary.SpritePath != null
            ? summary.SpriteAtlasPath + "|" + summary.SpritePath : string.Empty;
        ItemPicture picture;
        try { picture = Pictures.Capture(key, sprite); }
        catch (Exception error) { picture = Pictures.Failed(key, sprite, error); }
        _pictureCache[key] = picture;
        return picture;
    }

    internal void CacheSample(ItemKey key, ItemPicture? picture)
    {
        if (picture != null) _pictureCache[key] = picture;
    }

    internal ItemPicture? SlotPicture(ImportBusSlotConfig slot)
    {
        if (slot.Appearance is { } appearance)
        {
            if (!_appearancePictures.TryGetValue(appearance, out var picture))
                _appearancePictures[appearance] = picture = BusAppearancePictures.Load(appearance, Placeholder());
            return picture;
        }
        if (slot.HasCustomAppearance) return new ItemPicture(null, Placeholder());
        foreach (var rule in slot.ItemRules)
            if (rule.DisplayKey != null) return Picture(rule.DisplayKey);
        return null;
    }

    private Sprite Placeholder() => Icons.Get(ButtonIcons.Placeholder);

    private ImportBusDraft CreateDraft()
    {
        var read = _coordinator.ReadConfig(Bus, out _draftTags);
        _draftState = read.State;
        var draft = new ImportBusDraft(read.Config, !read.Usable, CurrentSlots, () => Guid.NewGuid().ToString("N"));
        draft.Changed += Save;
        if (!read.Usable)
            _log.Warning("import_bus_config_unreadable", $"Import bus configuration is unreadable ({read.Failure}); the panel is read-only.");
        return draft;
    }

    protected override void OnHostOpened()
    {
        if (_subscribed) return;
        _coordinator.Changed += OnBusChanged;
        _subscribed = true;
        // Target states are only updated when a slot runs; running them now corrects links that changed meanwhile, such
        // as a target grid the game replaced.
        if (_bus != null) _coordinator.MarkAll(_bus);
    }

    protected override void OnHostClosed(bool actualClose)
    {
        if (_subscribed)
        {
            _coordinator.Changed -= OnBusChanged;
            _subscribed = false;
        }

        if (!actualClose) return;
        if (_draft != null) _draft.Changed -= Save;
        _draft = null;
        _appearancePictures.Clear();
        _pictureCache.Clear();
        SlotScreen = null;
    }

    protected override void OnHostShown() => Overview?.Fit();

    private void Save()
    {
        if (_draft == null || _bus == null) return;
        if (_coordinator.Save(_bus, _draftTags, _draft.Config))
        {
            _draftState = _coordinator.ReadConfig(_bus, out _draftTags).State;
            Overview?.Refresh();
            SlotScreen?.RefreshConfigNotice();
            return;
        }

        // The stored tags changed or cannot be written; show what is stored instead of a copy that was not saved.
        _log.Warning("import_bus_save_failed", "Import bus configuration was not saved.");
        var read = _coordinator.ReadConfig(_bus, out _draftTags);
        _draftState = read.State;
        if (_draft.IsReadOnly == read.Usable)
        {
            var ordinal = _draft.EditingOrdinal;
            _draft.Changed -= Save;
            _draft = CreateDraft();
            if (ordinal >= 0) _draft.Open(ordinal);
        }
        else _draft.Rebase(read.Config);
        Overview?.Refresh();
        Overview?.ShowMessage("bus_save_failed");
        SlotScreen?.ShowMessage("bus_save_failed");
        SlotScreen?.Redraw();
    }

    private void OnBusChanged(GameItem bus)
    {
        if (!ReferenceEquals(bus, _bus)) return;
        Overview?.Refresh();
        SlotScreen?.RefreshTargetHint();
    }

    // IImportBusTerminalPlatform

    object IImportBusTerminalPlatform.CreateView(object window) => new ImportBusOverviewView(this);

    ITerminalScreen IImportBusTerminalPlatform.CreateModulesScreen(object window) => new TerminalModulesScreen(this);

    PartitionMode? IImportBusTerminalPlatform.ReadMode(TerminalContext context) =>
        _draft is { IsReadOnly: false, Editing: { } slot } ? slot.Mode : null;

    void IImportBusTerminalPlatform.ToggleMode(TerminalContext context)
    {
        if (_draft != null && _draft.ToggleMode()) SlotScreen?.Redraw();
    }

    void IImportBusTerminalPlatform.AddGlobalRule(TerminalContext context) => SlotScreen?.AddGlobalRule();

    ISlotDockActions IImportBusTerminalPlatform.Overview => OverviewActions;

    ISlotDockActions IImportBusTerminalPlatform.List => ListActions;

    /// <summary>Opens a slot's configuration page.</summary>
    internal void OpenSlot(int ordinal)
    {
        Draft.Open(ordinal);
        var screen = new ImportBusSlotScreen(this);
        SlotScreen = screen;
        PushScreen(screen);
    }

    internal sealed class OverviewDockActions : ISlotDockActions
    {
        private readonly ImportBusWindow _owner;
        internal OverviewDockActions(ImportBusWindow owner) => _owner = owner;
        public int SelectedCount(TerminalContext context) => _owner.Overview?.SelectedCount ?? 0;
        public void Configure(TerminalContext context) => _owner.Overview?.ConfigureSelected();
        public void Delete(TerminalContext context) => _owner.Overview?.DeleteSelected();
        public void Duplicate(TerminalContext context) => _owner.Overview?.DuplicateSelected();
        public void ClearLink(TerminalContext context) => _owner.Overview?.ClearLinksSelected();
    }

    internal sealed class ListDockActions : ISlotDockActions
    {
        private readonly ImportBusWindow _owner;
        internal ListDockActions(ImportBusWindow owner) => _owner = owner;
        public int SelectedCount(TerminalContext context) => _owner.SlotScreen?.SelectedCount ?? 0;
        public void Configure(TerminalContext context) => _owner.SlotScreen?.ConfigureSelected();
        public void Delete(TerminalContext context) => _owner.SlotScreen?.DeleteSelected();
        public void Duplicate(TerminalContext context) => _owner.SlotScreen?.DuplicateSelected();
        public void ClearLink(TerminalContext context)
        {
        }
    }

    /// <summary>Lets the registry be built before the window that answers its callbacks exists.</summary>
    private sealed class DeferredPlatform : IImportBusTerminalPlatform
    {
        private readonly Func<IImportBusTerminalPlatform> _window;
        internal DeferredPlatform(Func<IImportBusTerminalPlatform> window) => _window = window;
        public object CreateView(object window) => _window().CreateView(window);
        public ITerminalScreen CreateModulesScreen(object window) => _window().CreateModulesScreen(window);
        public PartitionMode? ReadMode(TerminalContext context) => _window().ReadMode(context);
        public void ToggleMode(TerminalContext context) => _window().ToggleMode(context);
        public void AddGlobalRule(TerminalContext context) => _window().AddGlobalRule(context);
        public ISlotDockActions Overview => new Forward(() => _window().Overview);
        public ISlotDockActions List => new Forward(() => _window().List);

        private sealed class Forward : ISlotDockActions
        {
            private readonly Func<ISlotDockActions> _target;
            internal Forward(Func<ISlotDockActions> target) => _target = target;
            public int SelectedCount(TerminalContext context) => _target().SelectedCount(context);
            public void Configure(TerminalContext context) => _target().Configure(context);
            public void Delete(TerminalContext context) => _target().Delete(context);
            public void Duplicate(TerminalContext context) => _target().Duplicate(context);
            public void ClearLink(TerminalContext context) => _target().ClearLink(context);
        }
    }
}
