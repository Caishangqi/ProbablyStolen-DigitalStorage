using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Content;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// The import bus window, which replaces the machine's native window like the terminal's does. It holds the editing
/// draft and saves every change through the bus part.
/// </summary>
internal sealed class IOBusWindow : TerminalWindowHost, IIOBusTerminalPlatform
{
    private readonly IOBusDefinition _definition;
    private readonly BusTickManagerService _service;
    private readonly IOBusDisplayReader _display;
    private readonly BusTargetResolver _resolver;
    private readonly IBusRuleExtension? _ruleExtension;
    private readonly MemoryTerminalStore _currentView = new();
    private readonly Dictionary<ItemKey, ItemPicture> _pictureCache = new();
    private readonly Dictionary<BusSlotAppearance, ItemPicture> _appearancePictures = new();
    private readonly Dictionary<int, ItemPicture> _fluidPictures = new();
    private readonly CategoryLog _log;
    private GameItem? _bus;
    private BusDraft? _draft;
    private BusTags _draftTags;
    private BusConfigState _draftState;
    private int _draftUnread;
    private bool _subscribed;

    private IOBusWindow(IOBusDefinition definition, TerminalRegistry registry, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        UiMetricsService slotMetrics, BusTickManagerService service, IOBusDisplayReader display, BusTargetResolver resolver,
        IBusRuleExtension? ruleExtension, CategoryLog log)
        : base(registry, text, settings, () => false, log, null, icons, slotMetrics)
    {
        _definition = definition;
        _service = service;
        _display = display;
        _resolver = resolver;
        _ruleExtension = ruleExtension;
        _log = log;
        RuleText = new RuleText(text);
        Pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(_ => null),
            log.Sink(LogVerbosity.Warning, "import_bus_picture"), "import_bus");
        OverviewActions = new OverviewDockActions(this);
        ListActions = new ListDockActions(this);
    }

    /// <summary>Creates the window of one bus with its own registry.</summary>
    internal static IOBusWindow Create(IOBusDefinition definition, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        UiMetricsService slotMetrics, BusTickManagerService service, IOBusDisplayReader display, BusTargetResolver resolver,
        IBusRuleExtension? ruleExtension, CategoryLog log)
    {
        if (definition == null) throw new ArgumentNullException(nameof(definition));
        IOBusWindow? window = null;
        var platform = new DeferredPlatform(() => window!);
        var registry = IOBusTerminalFeature.CreateRegistry((IConfigManager)settings, log.Sink(LogVerbosity.Verbose, "terminal_trace"), platform,
            definition.Kind, extended => ruleExtension?.Register(extended));
        window = new IOBusWindow(definition, registry, text, settings, icons, slotMetrics, service, display, resolver, ruleExtension, log);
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
        BusConfigState.RecoveryNeeded => Part.RecoverySaveFailed(_draftTags)
            ? "bus_status_config_recovery_failed" : "bus_status_config_recovery_pending",
        BusConfigState.Readable when _draftUnread > 0 => "bus_status_settings_unread",
        _ => null
    };

    internal IOBusOverviewView? Overview { get; set; }

    internal IOBusSlotScreen? SlotScreen { get; set; }

    internal OverviewDockActions OverviewActions { get; }

    internal ListDockActions ListActions { get; }

    internal IOBusKind Kind => _definition.Kind;

    internal Func<string, string?>? RuleBadges() => _ruleExtension?.RuleBadges(this);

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
        if (slot.Content == BusSlotContent.Fluids) return slot.FluidRules.Count == 0 ? null : FluidPicture(slot.FluidRules[0]);
        foreach (var rule in slot.ItemRules)
            if (RulePicture(rule) is { } picture) return picture;
        return null;
    }

    /// <summary>
    /// Draws a fluid rule as the terminal draws a bucket: the droplet in the sample's mixed color, or in the mix of the
    /// liquids the rule names.
    /// </summary>
    internal ItemPicture FluidPicture(BusFluidRule rule)
    {
        var rgb = rule.SampleRgb ?? ColorOf(FluidMixture.Of(rule.ListedLiquids.Select(key => new KeyValuePair<FluidKey, long>(key, 1))));
        if (!_fluidPictures.TryGetValue(rgb, out var picture))
            _fluidPictures[rgb] = picture = FluidKeyRenderer.Picture(ButtonIcons.Overlay, rgb);
        return picture;
    }

    internal static int ColorOf(FluidMixture liquid) => FluidColor.Mix(NativeLiquid.ColorParts(liquid));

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
        BusDraft? draft = null;
        draft = new BusDraft(Kind, read.Config, false, CurrentSlots, () => Guid.NewGuid().ToString("N"),
            (config, copies) => ReferenceEquals(_draft, draft) && Save(config, copies));
        draft.Changed += RefreshAfterSave;
        if (read.Config.UnreadCount > 0)
            _log.Warning("bus_settings_unread", $"{read.Config.UnreadCount} saved bus settings could not be read; they are kept as they are.");
        return draft;
    }

    // Settings that could not be read travel with the draft and are written back unchanged until the player discards them.
    private BusReadResult Track(BusReadResult read)
    {
        _draftState = read.State;
        _draftUnread = read.Config.UnreadCount;
        return read;
    }

    protected override void OnHostOpened()
    {
        if (_subscribed) return;
        _service.Changed += OnBusChanged;
        _subscribed = true;
        // Target states are only updated when a slot runs; running them now corrects links that changed meanwhile, such
        // as a target grid the game replaced.
        if (_bus != null)
        {
            _service.MarkAll(_bus);
            Part.RetryConfigRecovery();
        }
    }

    protected override void OnHostClosed(bool actualClose)
    {
        if (_subscribed)
        {
            _service.Changed -= OnBusChanged;
            _subscribed = false;
        }

        if (!actualClose) return;
        if (_draft != null) _draft.Changed -= RefreshAfterSave;
        _draft = null;
        _appearancePictures.Clear();
        _pictureCache.Clear();
        _fluidPictures.Clear();
        SlotScreen = null;
    }

    private bool Save(BusConfig config, IReadOnlyList<(string Source, string Copy)> copies)
    {
        if (_draft == null || _bus == null) return false;
        var part = Part;
        var saved = copies.Count != 0 && _ruleExtension != null
            ? _ruleExtension.SaveCopies(part, _draftTags, config, copies)
            : part.Save(_draftTags, config);
        if (saved)
        {
            var written = Track(part.ReadConfig(out _draftTags));
            if (copies.Count == 0 && written.State == BusConfigState.Readable) _ruleExtension?.RulesSaved(_bus, written.Config);
            return true;
        }

        _log.Warning("import_bus_save_failed", "Bus configuration was not saved.");
        var read = Track(part.ReadConfig(out _draftTags));
        _draft.Rebase(read.Config);
        Overview?.Refresh();
        Overview?.ShowMessage("bus_save_failed");
        SlotScreen?.ShowMessage("bus_save_failed");
        SlotScreen?.Redraw();
        return false;
    }

    private void RefreshAfterSave()
    {
        Overview?.Refresh();
        SlotScreen?.RefreshConfigNotice();
    }

    private void OnBusChanged(GameItem bus)
    {
        if (!ReferenceEquals(bus, _bus)) return;
        var tagsChanged = false;
        if (_draft != null)
        {
            var read = Track(Part.ReadConfig(out var tags));
            tagsChanged = !_draftTags.Equals(tags);
            if (tagsChanged)
            {
                _draftTags = tags;
                _draft.Rebase(read.Config);
            }
        }
        Overview?.Refresh();
        if (tagsChanged) SlotScreen?.Redraw();
        else
        {
            SlotScreen?.RefreshConfigNotice();
            SlotScreen?.RefreshTargetHint();
        }
    }

    // IIOBusTerminalPlatform

    object IIOBusTerminalPlatform.CreateView(object window) => new IOBusOverviewView(this);

    void IIOBusTerminalPlatform.OpenModules(TerminalContext context) => context.Commands.PushScreen(NativeMachinePage.Modules());

    PartitionMode? IIOBusTerminalPlatform.ReadMode(TerminalContext context) =>
        _draft is { IsReadOnly: false, Editing: { } slot } ? slot.Mode : null;

    void IIOBusTerminalPlatform.ToggleMode(TerminalContext context)
    {
        if (_draft != null && _draft.ToggleMode()) SlotScreen?.Redraw();
    }

    BusSlotSwitch? IIOBusTerminalPlatform.ReadSwitch(TerminalContext context) => _draft is not { IsReadOnly: false } draft ? null
        : CurrentScreen is IOBusSlotScreen ? draft.Editing is { } slot ? BusSlotSwitch.Of(new[] { slot }) : null
        : Overview?.SelectedSwitch;

    void IIOBusTerminalPlatform.PressSwitch(TerminalContext context)
    {
        if (CurrentScreen is IOBusSlotScreen page) page.PressSwitch();
        else Overview?.PressSwitch();
    }

    BusSchedulingMode? IIOBusTerminalPlatform.ReadScheduling(TerminalContext context) =>
        _draft is { IsReadOnly: false } draft ? draft.Config.Scheduling : null;

    void IIOBusTerminalPlatform.CycleScheduling(TerminalContext context)
    {
        if (_draft != null && _draft.SetScheduling(IOBusTerminalFeature.NextScheduling(_draft.Config.Scheduling, Kind)))
            Overview?.Refresh();
    }

    bool IIOBusTerminalPlatform.EditsFluids(TerminalContext context) => _draft?.EditsFluids == true;

    void IIOBusTerminalPlatform.AddRule(TerminalContext context) => SlotScreen?.AddRule();

    ISlotDockActions IIOBusTerminalPlatform.Overview => OverviewActions;

    ISlotDockActions IIOBusTerminalPlatform.List => ListActions;

    /// <summary>Opens a slot's configuration page.</summary>
    internal void OpenSlot(int ordinal)
    {
        Draft.Open(ordinal);
        var screen = new IOBusSlotScreen(this);
        if (!PushScreen(screen)) Draft.Close();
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
        public int SelectedCount(TerminalContext context) => (_owner.CurrentScreen as IOBusSlotScreen)?.SelectedCount ?? 0;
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
        private readonly Func<IOBusWindow> _window;
        internal DeferredPlatform(Func<IOBusWindow> window) => _window = window;
        private IIOBusTerminalPlatform Bus => _window();
        public object CreateView(object window) => Bus.CreateView(window);
        public void OpenModules(TerminalContext context) => Bus.OpenModules(context);
        public PartitionMode? ReadMode(TerminalContext context) => Bus.ReadMode(context);
        public void ToggleMode(TerminalContext context) => Bus.ToggleMode(context);
        public BusSlotSwitch? ReadSwitch(TerminalContext context) => Bus.ReadSwitch(context);
        public void PressSwitch(TerminalContext context) => Bus.PressSwitch(context);
        public BusSchedulingMode? ReadScheduling(TerminalContext context) => Bus.ReadScheduling(context);
        public void CycleScheduling(TerminalContext context) => Bus.CycleScheduling(context);
        public bool EditsFluids(TerminalContext context) => Bus.EditsFluids(context);
        public void AddRule(TerminalContext context) => Bus.AddRule(context);
        public ISlotDockActions Overview => new Forward(() => Bus.Overview);
        public ISlotDockActions List => new Forward(() => Bus.List);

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
