using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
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
/// draft and saves every change at once through the bus part, which refuses to overwrite unreadable tags.
/// </summary>
internal sealed class IOBusWindow : TerminalWindowHost, IIOBusTerminalPlatform
{
    private readonly IOBusDefinition _definition;
    private readonly BusTickManagerService _service;
    private readonly IOBusDisplayReader _display;
    private readonly BusTargetResolver _resolver;
    private readonly MemoryTerminalStore _currentView = new();
    private readonly Dictionary<ItemKey, ItemPicture> _pictureCache = new();
    private readonly Dictionary<BusSlotAppearance, ItemPicture> _appearancePictures = new();
    private readonly CategoryLog _log;
    private GameItem? _bus;
    private BusDraft? _draft;
    private BusTags _draftTags;
    private BusConfigState _draftState;
    private int _draftDroppedRules;
    private bool _subscribed;

    private IOBusWindow(IOBusDefinition definition, TerminalRegistry registry, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, BusTickManagerService service, IOBusDisplayReader display, BusTargetResolver resolver,
        CategoryLog log)
        : base(registry, text, settings, () => false, log, null, icons, slotMetrics)
    {
        _definition = definition;
        _service = service;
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
    internal static IOBusWindow Create(IOBusDefinition definition, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, BusTickManagerService service, IOBusDisplayReader display, BusTargetResolver resolver,
        CategoryLog log)
    {
        if (definition == null) throw new ArgumentNullException(nameof(definition));
        IOBusWindow? window = null;
        var platform = new DeferredPlatform(() => window!);
        var registry = IOBusTerminalFeature.CreateRegistry((IConfigManager)settings, log.Sink(LogVerbosity.Verbose, "terminal_trace"), platform,
            definition.Kind);
        window = new IOBusWindow(definition, registry, text, settings, icons, slotMetrics, service, display, resolver, log);
        return window;
    }

    /// <summary>Gets the runtime part of the attached bus.</summary>
    internal IOBusPart Part => _service.Find(Bus) ?? throw new InvalidOperationException("The bus is no longer tracked.");

    internal CategoryLog Log => _log;

    internal BusTargetResolver Resolver => _resolver;

    internal RuleText RuleText { get; }

    internal ItemPictureCapture Pictures { get; }

    internal GameItem Bus => _bus ?? throw new InvalidOperationException("The window is not attached.");

    /// <summary>
    /// Gets the editing draft, read from the bus on first use. The host builds the overview before
    /// <see cref="OnHostOpened"/> runs, so the draft cannot wait for that callback.
    /// </summary>
    internal BusDraft Draft => _draft ??= CreateDraft();

    internal string? ConfigNotice => _draftState switch
    {
        BusConfigState.LegacyReset => "bus_status_reconfigure_legacy",
        BusConfigState.Unreadable => "bus_status_config_unreadable",
        BusConfigState.Readable when _draftDroppedRules > 0 => "bus_status_rules_dropped",
        _ => null
    };

    internal IOBusOverviewView? Overview { get; set; }

    internal IOBusSlotScreen? SlotScreen { get; set; }

    internal OverviewDockActions OverviewActions { get; }

    internal ListDockActions ListActions { get; }

    /// <summary>Gets which way the bus moves items.</summary>
    internal IOBusKind Kind => _definition.Kind;

    protected override string HostWindowId => "digital_storage_" + _definition.SpriteKey;
    protected override string HostTitleKey => _definition.NameKey;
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
    internal BusPanelState PanelState()
    {
        var display = _display.Read(Part);
        return BusPanelState.From(new BusPanelSnapshot(Draft.Kind, _service.Layout, display.ModuleCount, Draft.Config,
            !Draft.IsReadOnly, display.NetworkKey, display.Targets, display.Results, display.LoopSlots));
    }

    /// <summary>Gets the slots of the stage the installed modules give, for placing copies.</summary>
    internal IReadOnlyList<(int Ordinal, int X, int Y)> CurrentSlots() =>
        _service.Layout.StageFor(BusModuleFactory.SlotExpansionCount(Bus)).Slots;

    internal ItemPicture? RulePicture(PartitionRule rule) => rule.Icon is { } icon ? IconPicture(icon)
        : rule.DisplayKey is { } key ? Picture(key, Placeholder()) : null;

    private ItemPicture Picture(ItemKey key, Sprite placeholder)
    {
        if (_pictureCache.TryGetValue(key, out var cached)) return cached;
        var summary = key.ReadSummary();
        var sprite = summary?.SpriteAtlasPath != null && summary.SpritePath != null
            ? summary.SpriteAtlasPath + "|" + summary.SpritePath : string.Empty;
        ItemPicture picture;
        try { picture = Pictures.Capture(key, sprite); }
        catch (Exception error) { picture = Pictures.Failed(key, sprite, error); }
        if (picture.Fallback == null) picture = new ItemPicture(picture.Layers, placeholder);
        _pictureCache[key] = picture;
        return picture;
    }

    internal ItemPicture? SlotPicture(BusSlotConfig slot)
    {
        if (slot.Appearance is { } appearance) return IconPicture(appearance);
        if (slot.HasCustomAppearance) return new ItemPicture(null, Placeholder());
        foreach (var rule in slot.ItemRules)
            if (RulePicture(rule) is { } picture) return picture;
        return null;
    }

    private ItemPicture IconPicture(BusSlotAppearance icon)
    {
        if (!_appearancePictures.TryGetValue(icon, out var picture))
            _appearancePictures[icon] = picture = BusAppearancePictures.Load(icon, Placeholder());
        return picture;
    }

    private Sprite Placeholder() => Icons.Get(ButtonIcons.Placeholder);

    private BusDraft CreateDraft()
    {
        var read = Track(Part.ReadConfig(out _draftTags));
        var draft = new BusDraft(Kind, read.Config, !read.Usable, CurrentSlots, () => Guid.NewGuid().ToString("N"));
        draft.Changed += Save;
        if (!read.Usable)
            _log.Warning("import_bus_config_unreadable", $"Import bus configuration is unreadable ({read.Failure}); the panel is read-only.");
        else if (read.DroppedRules > 0)
            _log.Warning("bus_rules_dropped", $"{read.DroppedRules} stored bus rules could not be used and were left out.");
        return draft;
    }

    // Rules that could not be used stay out of the draft, so the next save stores the list without them.
    private BusReadResult Track(BusReadResult read)
    {
        _draftState = read.State;
        _draftDroppedRules = read.DroppedRules;
        return read;
    }

    protected override void OnHostOpened()
    {
        if (_subscribed) return;
        _service.Changed += OnBusChanged;
        _subscribed = true;
        // Target states are only updated when a slot runs; running them now corrects links that changed meanwhile, such
        // as a target grid the game replaced.
        if (_bus != null) _service.MarkAll(_bus);
    }

    protected override void OnHostClosed(bool actualClose)
    {
        if (_subscribed)
        {
            _service.Changed -= OnBusChanged;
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
        if (Part.Save(_draftTags, _draft.Config))
        {
            Track(Part.ReadConfig(out _draftTags));
            Overview?.Refresh();
            SlotScreen?.RefreshConfigNotice();
            return;
        }

        // The stored tags changed or cannot be written; show what is stored instead of a copy that was not saved.
        _log.Warning("import_bus_save_failed", "Import bus configuration was not saved.");
        var read = Track(Part.ReadConfig(out _draftTags));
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

    // IIOBusTerminalPlatform

    object IIOBusTerminalPlatform.CreateView(object window) => new IOBusOverviewView(this);

    ITerminalScreen IIOBusTerminalPlatform.CreateModulesScreen(object window) => new TerminalModulesScreen(this);

    PartitionMode? IIOBusTerminalPlatform.ReadMode(TerminalContext context) =>
        _draft is { IsReadOnly: false, Editing: { } slot } ? slot.Mode : null;

    void IIOBusTerminalPlatform.ToggleMode(TerminalContext context)
    {
        if (_draft != null && _draft.ToggleMode()) SlotScreen?.Redraw();
    }

    BusSchedulingMode? IIOBusTerminalPlatform.ReadScheduling(TerminalContext context) =>
        Kind == IOBusKind.Export && _draft is { IsReadOnly: false } draft ? draft.Config.Scheduling : null;

    void IIOBusTerminalPlatform.CycleScheduling(TerminalContext context)
    {
        if (_draft != null && _draft.SetScheduling(IOBusTerminalFeature.NextScheduling(_draft.Config.Scheduling)))
            Overview?.Refresh();
    }

    void IIOBusTerminalPlatform.AddGlobalRule(TerminalContext context) => SlotScreen?.AddGlobalRule();

    ISlotDockActions IIOBusTerminalPlatform.Overview => OverviewActions;

    ISlotDockActions IIOBusTerminalPlatform.List => ListActions;

    /// <summary>Opens a slot's configuration page.</summary>
    internal void OpenSlot(int ordinal)
    {
        Draft.Open(ordinal);
        var screen = new IOBusSlotScreen(this);
        SlotScreen = screen;
        PushScreen(screen);
    }

    internal sealed class OverviewDockActions : ISlotDockActions
    {
        private readonly IOBusWindow _owner;
        internal OverviewDockActions(IOBusWindow owner) => _owner = owner;
        public int SelectedCount(TerminalContext context) => _owner.Overview?.SelectedCount ?? 0;
        public void Configure(TerminalContext context) => _owner.Overview?.ConfigureSelected();
        public void Delete(TerminalContext context) => _owner.Overview?.DeleteSelected();
        public void Duplicate(TerminalContext context) => _owner.Overview?.DuplicateSelected();
        public void ClearLink(TerminalContext context) => _owner.Overview?.ClearLinksSelected();
    }

    internal sealed class ListDockActions : ISlotDockActions
    {
        private readonly IOBusWindow _owner;
        internal ListDockActions(IOBusWindow owner) => _owner = owner;
        public int SelectedCount(TerminalContext context) => _owner.SlotScreen?.SelectedCount ?? 0;
        public void Configure(TerminalContext context) => _owner.SlotScreen?.ConfigureSelected();
        public void Delete(TerminalContext context) => _owner.SlotScreen?.DeleteSelected();
        public void Duplicate(TerminalContext context) => _owner.SlotScreen?.DuplicateSelected();
        public void ClearLink(TerminalContext context)
        {
        }
    }

    /// <summary>Lets the registry be built before the window that answers its callbacks exists.</summary>
    private sealed class DeferredPlatform : IIOBusTerminalPlatform
    {
        private readonly Func<IIOBusTerminalPlatform> _window;
        internal DeferredPlatform(Func<IIOBusTerminalPlatform> window) => _window = window;
        public object CreateView(object window) => _window().CreateView(window);
        public ITerminalScreen CreateModulesScreen(object window) => _window().CreateModulesScreen(window);
        public PartitionMode? ReadMode(TerminalContext context) => _window().ReadMode(context);
        public void ToggleMode(TerminalContext context) => _window().ToggleMode(context);
        public BusSchedulingMode? ReadScheduling(TerminalContext context) => _window().ReadScheduling(context);
        public void CycleScheduling(TerminalContext context) => _window().CycleScheduling(context);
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
