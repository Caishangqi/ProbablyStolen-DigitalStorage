using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Client.Initialization;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Common.Domain.Recipes;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Initialization;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Client.Bridge;
using ProbablyStolen.DigitalStorage.Platform.Client.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.AdvancedLogistics;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine.SceneManagement;

namespace ProbablyStolen.DigitalStorage.Platform.Composition;

/// <summary>Owns native content registration and resource checks for one mod lifecycle.</summary>
public sealed class PlatformComposition : IDisposable
{
    private readonly ButtonIcons _buttonIcons;
    private readonly UiMetricsService _slotMetrics;
    // Only for the startup and shutdown status lines, which players need in every report.
    private readonly ModLog _log;
    private readonly PlatformLogs _logs;
    private readonly StartupStatusPresenter _statusPresenter;
    private readonly string _modId;
    private readonly ItemAppearance _appearance;
    private readonly TooltipComposition _tooltip;
    private IDisposable? _cellLoreLayoutChanges;
    private readonly StorageContentRegistration _content;
    private readonly ItemContentService _itemContent;
    private readonly CellWorkbenchItem _workbench;
    private readonly NativeItemWindows _nativeWindows;
    private readonly CellHealth _health;
    private readonly CellRecovery _recovery;
    private readonly StorageEventBus _events;
    private readonly StoredItemEvents _storedItems;
    private readonly StoredItemWindows _storedItemWindows;
    private StoredItemChangePipeline? _storedChanges;
    private IDisposable? _storedTagChanges;
    private NativeItemTagHooks? _itemTagHooks;
    private IDisposable? _nightPassHooks;
    private StoredCycleRunner? _cycleRunner;
    private IDisposable? _busNightWindows;
    private KeyValuePair<string, StoredCycleAction>[] _cycleActions = Array.Empty<KeyValuePair<string, StoredCycleAction>>();
    private IReadOnlyList<StoredScanScopeResult> _scanScopes = Array.Empty<StoredScanScopeResult>();
    private readonly DigitalStorageSettings _settings;
    private readonly StorageVendors _vendors;
    private readonly StorageManualItem _manual;
    private readonly DigitalStorageNetwork _network;
    private readonly NetworkSprites[] _networkSprites;
    private readonly NativeCustomerCatalog _customers;
    private readonly TerminalSearchComposition _search;
    private readonly ItemTypeBackfill _typeBackfill;
    private readonly DigitalStorageContentService _contentApi;
    private readonly TerminalRegistry _terminalRegistry;
    private readonly DigitalStorageRuntime _runtime;
    private readonly GridNetworkPowerCoordinator _networkPower;
    private readonly IoPortCoordinator _ioPortCoordinator;
    private IoPortFrameDriver? _ioPortFrames;
    private readonly BusTickManagerService _buses;
    private BusFrameDriver? _busFrames;
    private readonly NetworkLinkHighlighter _linkHighlighter;
    private IDisposable? _busHooks;
    private IDisposable? _energyHooks;
    private IDisposable? _chargeHooks;
    private readonly CompatibilityDiagnostics _compatibility;
    private readonly IntegrationDecorationCatalog _decorations;
    private readonly InventoryPolicies _inventoryPolicies;
    private IntegrationHost? _integrations;
    private IDisposable? _moduleBayHooks;
    private bool _runtimeExposed;

    private IDisposable? _localeRegistration;
    private readonly PinyinLifecycleCoordinator _pinyinLifecycle;
    private bool _assetsReady;
    private bool _isEnabled;
    private bool _isDisposed;

    private PlatformComposition(ModLog log, PlatformLogs logs, StartupStatusPresenter statusPresenter, string modId,
        TooltipComposition tooltip, ItemAppearance appearance,
        StorageContentRegistration content, ItemContentService itemContent, CellHealth health, CellRecovery recovery, StorageEventBus events,
        DigitalStorageSettings settings, StorageVendors vendors, StorageManualItem manual, DigitalStorageNetwork network, NetworkSprites[] networkSprites,
        NativeCustomerCatalog customers,
        TerminalSearchComposition search, CellWorkbenchItem workbench, NativeItemWindows nativeWindows,
        DigitalStorageContentService contentApi, TerminalRegistry terminalRegistry, DigitalStorageRuntime runtime,
        GridNetworkPowerCoordinator networkPower, IoPortCoordinator ioPortCoordinator,
        BusTickManagerService buses, ButtonIcons buttonIcons, UiMetricsService slotMetrics, CompatibilityDiagnostics compatibility,
        IntegrationDecorationCatalog decorations, InventoryPolicies inventoryPolicies, StoredItemEvents storedItems,
        NetworkLinkHighlighter linkHighlighter)
    {
        _linkHighlighter = linkHighlighter ?? throw new ArgumentNullException(nameof(linkHighlighter));
        _slotMetrics = slotMetrics ?? throw new ArgumentNullException(nameof(slotMetrics));
        _compatibility = compatibility;
        _decorations = decorations ?? throw new ArgumentNullException(nameof(decorations));
        _inventoryPolicies = inventoryPolicies;
        _buttonIcons = buttonIcons;
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _networkPower = networkPower ?? throw new ArgumentNullException(nameof(networkPower));
        _ioPortCoordinator = ioPortCoordinator ?? throw new ArgumentNullException(nameof(ioPortCoordinator));
        _buses = buses ?? throw new ArgumentNullException(nameof(buses));
        _contentApi = contentApi ?? throw new ArgumentNullException(nameof(contentApi));
        _terminalRegistry = terminalRegistry;
        _events = events;
        _storedItems = storedItems;
        _storedItemWindows = new StoredItemWindows(events,
            error => logs.Ui.Warning("stored_item_window_failed", $"An item window could not close ({error.GetType().Name})."));
        _settings = settings;
        _vendors = vendors;
        _manual = manual;
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _networkSprites = networkSprites ?? throw new ArgumentNullException(nameof(networkSprites));
        _customers = customers ?? throw new ArgumentNullException(nameof(customers));
        _search = search ?? throw new ArgumentNullException(nameof(search));
        _typeBackfill = new ItemTypeBackfill(logs.Storage);
        PlatformLogs.Activate(logs);
        _log = log;
        _logs = logs;
        _statusPresenter = statusPresenter;
        _modId = modId;
        _tooltip = tooltip;
        _appearance = appearance;
        _content = content;
        _itemContent = itemContent;
        _workbench = workbench;
        _nativeWindows = nativeWindows;
        _health = health;
        _recovery = recovery;
        _pinyinLifecycle = new PinyinLifecycleCoordinator(
            locale => _settings.GetSearchConfiguration(locale, _logs.Ui.Sink(LogVerbosity.Error, "search_config_invalid")),
            _search.Update, _search.Service.Configuration.PinyinEnabled);
    }

    /// <summary>Gets the public API entry; valid until the composition is disposed.</summary>
    public IDigitalStorageRuntime Runtime => _runtime;

    /// <summary>
    /// Discovers the integration plugins among <paramref name="pluginTypes"/> and keeps those whose mod is enabled.
    /// Call once from the mod's Init, before <see cref="Enable"/>, passing <c>typeof(T).Assembly.GetTypes()</c> of the
    /// plugin assembly.
    /// </summary>
    /// <exception cref="InvalidOperationException">Integrations were already attached or the composition is enabled.</exception>
    public void AttachIntegrations(IEnumerable<Type> pluginTypes)
    {
        ThrowIfDisposed();
        if (_integrations != null || _isEnabled) throw new InvalidOperationException("Attach integrations once, before enabling.");
        var plugins = IntegrationHost.Discover(pluginTypes ?? throw new ArgumentNullException(nameof(pluginTypes)), _compatibility.Report);
        _integrations = new IntegrationHost(plugins, new NativeIntegrationEnvironment(),
            new HarmonyIntegrationPatcher(_modId), _settings, _runtime, _compatibility.Report, _decorations,
            _buttonIcons.HasOverlay, _contentApi.RegisterPluginBatch, _compatibility.PluginLog, _inventoryPolicies);
        _integrations.Initialize();
    }

    /// <summary>Creates the startup composition from the loader manifest.</summary>
    /// <param name="manifest">The manifest supplied by the game loader.</param>
    /// <returns>An initialized platform composition.</returns>
    /// <exception cref="ArgumentNullException">The manifest is null.</exception>
    /// <exception cref="InvalidOperationException">The manifest identity is invalid.</exception>
    public static PlatformComposition Create(ModManifest manifest) => Create(manifest, null);

    /// <summary>Creates a composition with explicit search addon registrations, before any terminal is opened.</summary>
    /// <param name="manifest">The loader manifest.</param>
    /// <param name="registerSearchAddons">Registers matchers, detached document fields and prefixes for this lifecycle.</param>
    /// <returns>An initialized platform composition.</returns>
    public static PlatformComposition Create(ModManifest manifest, Action<SearchMatcherRegistry>? registerSearchAddons)
    {
        if (manifest is null)
        {
            throw new ArgumentNullException(nameof(manifest));
        }

        var log = new ModLog(manifest);
        CellPageRestore.SetModId(manifest.ID);
        if (!ModuleIdentity.TryCreate(manifest.ID, manifest.Name, out var identity, out var error))
        {
            var message = error ?? "The module identity is invalid.";
            log.Error(message);
            throw new InvalidOperationException(message);
        }

        var statusPresenter = new StartupStatusPresenter(identity!);
        var text = new ModText(identity!);
        var categories = new BuiltinLogCategories();
        var networkPowerSettings = new DigitalStorageSettings(identity!.Id, text, categories.Registry);
        var diagnosticLogger = new DiagnosticLogger(categories.Registry, networkPowerSettings.GetLogSettings,
            (level, message) =>
            {
                if (level == LogVerbosity.Error) log.Error(message);
                else if (level == LogVerbosity.Warning) log.Warning(message);
                else log.Log(message);
            });
        var logs = new PlatformLogs(diagnosticLogger, categories);
        var buttonIcons = new ButtonIcons(logs.Ui.Sink(LogVerbosity.Error, "button_icons_failed"));
        KeyRendering.Register(KeyType.Fluids(), new FluidKeyRenderer(buttonIcons.Overlay));
        var appearance = new ItemAppearance(identity!);
        var componentDefinition = new StorageComponent();
        var recipe = new StorageCellDisassemblyRecipe(componentDefinition);
        var inventory = new DriveCellInventory(recipe);
        var slotMetrics = new UiMetricsService(networkPowerSettings,
            logs.Ui.Sink(LogVerbosity.Warning, "slot_metrics"), () =>
            {
                var canvas = RenderHandler.current?.windowRoot?.rectTransform.GetComponentInParent<UnityEngine.Canvas>();
                return (LetterboxManager.GameAreaWidth, LetterboxManager.GameAreaHeight, canvas == null ? 0f : canvas.scaleFactor);
            }, () => UnityEngine.Time.unscaledTime);
        var compatibility = new CompatibilityDiagnostics(diagnosticLogger, categories.Comp);
        var decorations = new IntegrationDecorationCatalog(notificationFailed: compatibility.ReportDecorationNotificationFailure);
        var diagnostics = new StorageDiagnostics(logs.Content.Sink(LogVerbosity.Error, "content_failure"), () => false);
        var cellDiagnostics = new CellDiagnostics(diagnosticLogger, categories.Storage);
        var search = new TerminalSearchComposition(identity.Id, text,
            networkPowerSettings.GetSearchConfiguration(null, logs.Ui.Sink(LogVerbosity.Error, "search_config_invalid")),
            logs.Ui.Sink(LogVerbosity.Error, "search_failed"), registerSearchAddons);
        var networkScanner = new NativeNetworkScanner(networkPowerSettings,
            logs.Network.Sink(LogVerbosity.Error, "network_scan_failed"),
            drive => NativeCellResolver.Get(drive));
        var cellHealth = new CellHealth(text, cellDiagnostics);
        StorageCells.AddCellHandler(FluidCellHandler.Instance);
        CellHealth.AddRecordAudit(FluidCellRestore.Audit);
        ContainerItemStrategies.Register(FluidContainerItemStrategy.Instance);
        var recovery = new CellRecovery(new ICellRecoveryStrategy[]
        {
            new ShapeRecoveryStrategy(cellDiagnostics)
        });
        var inventoryPolicies = new InventoryPolicies();
        var transferDiagnostics = new TransferDiagnostics(diagnosticLogger, categories.Transfer);
        var eventBus = new StorageEventBus(logs.Network.Sink(LogVerbosity.Error, "event_handler_failed"));
        var networkEvents = new NativeNetworkEvents(eventBus);
        void Schedule(Action action) => ModHelper.RunOnMainThread(identity.Id, action);
        var storedItems = new StoredItemEvents(eventBus, Schedule,
            error => logs.Storage.Warning("stored_item_event_failed", $"An intake event could not be delivered ({error.GetType().Name})."));
        var networkPower = new GridNetworkPowerCoordinator(networkScanner, logs.Transfer.Sink(LogVerbosity.Info, "store_rejected"),
            cellDiagnostics, () => networkPowerSettings.GetPowerUsage(Common.Domain.Network.GridNodeKind.Controller),
            networkPowerSettings.GetControllerEnergyCapacity,
            logs.Network.Sink(LogVerbosity.Error, "energy_ledger_failed"), networkEvents,
            Schedule, inventoryPolicies, storedItems);
        networkPower.Storage.AddEntrySource(networkPower.Storage.FluidEntrySource);
        var cellLore = new CellLoreCache(eventBus, routine => ModHelper.StartCoroutine(identity.Id, routine) != null,
            () => UnityEngine.Time.frameCount,
            error => logs.Ui.Warning("cell_lore_refresh_failed", $"Cell tooltip summary could not be refreshed ({error.GetType().Name})."));
        // Entry names and search text depend on the language and settings; both changes are posted as ConfigChanged.
        eventBus.Subscribe<NetworkChanged>(change =>
        {
            if (change.Reason is NetworkChangeReason.ConfigChanged or NetworkChangeReason.ItemMetadataChanged) networkPower.Storage.ForgetEntryTexts();
        });
        var contentApi = new DigitalStorageContentService(logs.Content.Sink(LogVerbosity.Warning, "content_api"), diagnostics);
        var nativeWindows = new NativeItemWindows();
        var windows = new MachineContentWindow(text, networkPower, networkEvents, nativeWindows);
        var contentSynchronization = new ItemContentSynchronization(ItemContentDefinitions.All, key => text.Get(key),
            logs.Content.Sink(LogVerbosity.Error, "item_content_failed"),
            (state, price) => ItemValueAdjustment.Adjust(state, price, contentApi.MaximumStage));
        var itemContent = new ItemContentService(contentSynchronization, () =>
        {
            search.Service.UpdateConfiguration(search.Service.Configuration);
            PartitionWindow.InvalidateSamples();
            eventBus.Post(new NetworkChanged(NetworkChangeReason.ItemMetadataChanged));
        }, logs.Content.Sink(LogVerbosity.Error, "item_content_failed"), diagnostics);
        var component = new StorageComponentFactory(appearance, componentDefinition, recipe);
        var cell = new BasicStorageCell(CellFamily.Items, text, appearance, recipe, logs.Storage,
            networkPowerSettings.GetShowCellPages, itemContent.Changed);
        var housing = new MaterialItem(cell);
        var fluidCell = new BasicStorageCell(CellFamily.Fluids, text, appearance, recipe, logs.Storage,
            networkPowerSettings.GetShowCellPages, itemContent.Changed);
        var drive = new DriveItem(appearance, windows, inventory, networkEvents, text,
            () => new DriveWindow(text, networkPowerSettings, buttonIcons, slotMetrics, logs.Ui));
        var controller = new ControllerItem(appearance, windows, text,
            () => new ControllerWindow(text, networkPowerSettings, buttonIcons, slotMetrics, networkPower,
                networkEvents, logs.Ui));
        var terminalRegistry = TerminalFeatures.Create(networkPowerSettings, logs.Ui.Sink(LogVerbosity.Verbose, "terminal_trace"),
            networkPowerSettings.GetItemIdentityLog, networkPowerSettings.GetTerminalKeepOpen,
            networkPowerSettings.SetTerminalKeepOpen, () => networkPowerSettings.ExtractionPreference,
            value => networkPowerSettings.ExtractionPreference = value);
        var terminal = new TerminalItem(text, appearance, windows, networkPower,
            networkPowerSettings.GetItemIdentityLog, logs, networkEvents,
            search.Service,
            networkPowerSettings, terminalRegistry, networkPowerSettings.GetTerminalTestView, buttonIcons, slotMetrics,
            transferDiagnostics,
            compatibility, decorations, identity.Id, networkPowerSettings.DragBadge.Read);
        var workbench = new CellWorkbenchItem(text, appearance,
            target => PartitionWindow.Open(text, target, networkPowerSettings, search.Service, logs.Ui,
                buttonIcons, slotMetrics),
            PartitionWindow.CloseFor,
            logs.Ui.Sink(LogVerbosity.Warning, "workbench_failed"), nativeWindows, eventBus, cellLore);
        var modules = new CellModuleFactory(appearance, itemContent.Changed, text, logs.Content.Sink(LogVerbosity.Error, "module_failed"));
        itemContent.SetModulePresenter(modules.Present);
        var goods = new StorageGoods(modules);
        var networkSprites = new[]
        {
            new NetworkSprites(NetworkSprites.DigitalSheet, logs.Content),
            new NetworkSprites(NetworkSprites.LogisticsSheet, logs.Content),
            new NetworkSprites(NetworkSprites.FluidSheet, logs.Content),
        };
        var customers = new NativeCustomerCatalog(logs.Content);
        var coordinator = new IoPortCoordinator(networkScanner, networkPower.Storage, transferDiagnostics, networkEvents,
            networkPowerSettings, () => UnityEngine.Time.frameCount, networkPower.CreateTransferEnergyPort);
        var busTargets = new BusTargetResolver(text, () => UnityEngine.Time.frameCount, inventoryPolicies,
            FluidContainerItemStrategy.Instance);
        var linkHighlighter = new NetworkLinkHighlighter(networkScanner, error => logs.Ui.Warning("network_link_highlight_failed",
            $"The other end of a network link could not be highlighted ({error.GetType().Name})."));
        var tooltip = new TooltipComposition(networkScanner, networkPower, text, cellLore, workbench.FindUsage,
            logs.Ui.Sink(LogVerbosity.Error, "tooltip_failed"), busTargets.ContainerPath,
            () => new IoPortTooltipContributor(text, networkPowerSettings, coordinator.ReadDisplay), () => linkHighlighter);
        var ioPort = new IoPortItem(appearance, windows,
            _ => new IoPortWindow(text, networkPowerSettings, buttonIcons, slotMetrics, coordinator, logs.Ui),
            coordinator, text);
        networkPower.Storage.InventorySourceTransferred += () =>
        {
            networkEvents.PostTransferRetry();
            networkEvents.Post(NetworkChangeReason.ContentsChanged);
        };
        var buses = new BusTickManagerService(networkPower, networkScanner, busTargets, BuiltinBusLayouts.Create(),
            logs.Transfer, networkEvents, eventBus, new FluidBusStrategy(networkPower.Storage, logs.Transfer),
            readExportBusDayBatchSize: networkPowerSettings.GetExportBusDayBatchSize);
        var quantityRules = new AdvancedLogisticsConfigStore(buses.MarkAll);
        buses.RegisterQuantityPolicies(new AdvancedLogisticsPolicyProvider(quantityRules));
        var advancedLogistics = new AdvancedLogisticsPlatform(quantityRules,
            new AdvancedLogisticsRuleChanges(quantityRules, logs.Transfer, logs.Ui));
        var busDisplay = new IOBusDisplayReader(buses, networkPower, networkScanner);
        var importBus = new IOBusItem(IOBusDefinition.Import, appearance, windows, text, buses,
            _ => IOBusWindow.Create(IOBusDefinition.Import, text, networkPowerSettings, buttonIcons, slotMetrics, buses, busDisplay, busTargets,
                advancedLogistics, logs.Ui));
        var exportBus = new IOBusItem(IOBusDefinition.Export, appearance, windows, text, buses,
            _ => IOBusWindow.Create(IOBusDefinition.Export, text, networkPowerSettings, buttonIcons, slotMetrics, buses, busDisplay, busTargets,
                advancedLogistics, logs.Ui));
        var bridgeServices = new NetworkBridgeServices(networkScanner, networkPower, networkEvents, busTargets.ContainerPath);
        var manual = new StorageManualItem(identity!.Id, appearance, text, logs.Ui, buttonIcons);
        var content = new StorageContentRegistration(terminal, drive, cell, controller, component, housing,
            new FluidCellHousing(fluidCell), fluidCell, new FluidBucketItem(text), workbench, modules, new TerminalModuleFactory(appearance), ioPort, importBus, exportBus, new BusModuleFactory(appearance),
            new NetworkBridgeItem(appearance, networkPower, networkEvents,
                () => NetworkBridgeWindow.Create(text, networkPowerSettings, buttonIcons, slotMetrics, bridgeServices, logs.Ui)), manual,
            itemContent, logs.Content);
        var manualDistribution = new ManualDistribution(content.OwnsManualFactory, manual.CanDistribute,
            () =>
            {
                if (!PlayerStore.Instance.TryAddDirectSellingItemToTable(StorageManualItem.ItemId))
                    logs.Content.Info("manual_offer_unplaced", "The game did not accept the manual on the selling counter.");
            }, StorageGoods.GrantManual,
            key => StoreUIManager.Instance?.Notify(text.Get(key)),
            (eventName, error) => logs.Content.Error(eventName, $"Manual distribution failed: {error.GetType().Name}."));
        var composition = new PlatformComposition(log, logs, statusPresenter, identity.Id,
            tooltip, appearance, content, itemContent, cellHealth, recovery, eventBus,
            networkPowerSettings, new StorageVendors(text, logs.Content, goods, customers, manualDistribution), manual,
            new DigitalStorageNetwork(identity.Id, text, goods, logs.Content,
                new DigitalLogisticsNetwork(identity.Id, text, goods, logs.Content), manualDistribution), networkSprites,
            customers, search, workbench, nativeWindows,
            contentApi, terminalRegistry,
            new DigitalStorageRuntime(networkPower, networkScanner, logs.Comp.Sink(LogVerbosity.Warning, "public_api")), networkPower, coordinator, buses,
            buttonIcons,
            slotMetrics, compatibility, decorations, inventoryPolicies, storedItems, linkHighlighter);
        NetworkBridgeMenu.Text = text;
        composition._energyHooks = EnergyCycleHooks.Attach(networkPower.OnServicePricing, () =>
        {
            coordinator.SuspendForNight();
            networkPower.BeginNight();
        }, () =>
        {
            networkPower.EndNight();
            networkPower.Storage.CleanUpPages();
        }, networkPower.ReportHookFailure);
        composition._chargeHooks = EnergyChargeHooks.Attach(networkPower.OnSlotChargeChanged, networkPower.ReportHookFailure);
        log.Log(statusPresenter.Present(ModuleStartupPhase.Initialized));
        return composition;
    }

    // Runs once the registries freeze, before any game loads, so every scan of the session sees the same scopes.
    private void InstallScanScopes(global::ProbablyStolen.DigitalStorage.Api.Registries.IReadOnlyRegistry<StoredScanScope> registry)
    {
        // The game's own scopes come first, so another mod's declaration on the same method cannot change their kind.
        var results = StoredScanScopeInstaller.Install(registry.Entries
            .OrderBy(entry => entry.Key.Namespace == _modId ? 0 : 1)
            .Select(entry => new KeyValuePair<string, StoredScanScope>(entry.Key.ToString(), entry.Value)), new HarmonyGamePatchApplier(_modId));
        _scanScopes = results;
        foreach (var result in results.Where(result => result.Conflicts))
            _logs.Comp.Warning("stored_scan_scope_conflict",
                $"Scan scope {result.Id} on {result.Scope.Target} asks for {result.Scope.Kind}; {result.DuplicateOf!.Id} already puts {result.DuplicateOf.Scope.Kind} on it.");
        foreach (var result in results.Where(result => !result.Applied && result.DuplicateOf == null))
            _logs.Comp.Warning("stored_scan_scope_unbound", result.Found
                ? $"Scan scope {result.Id} on {result.Scope.Target} could not be applied ({result.Error?.GetType().Name}); stored items stay visible to it."
                : $"Scan scope {result.Id} found no method {result.Scope.Target}; stored items stay visible to it.");
    }

    /// <summary>Groups this mod's logging controls in an already constructed native settings window.</summary>
    public void GroupLogSettings(LoadedMod? mod, CustomUIWindow? window)
    {
        if (_isEnabled && mod?.Manifest?.ID == "digital_storage" && window is { IsAlive: true })
            _settings.GroupLogSettings(window);
    }

    /// <summary>Records the enabled state once for this composition.</summary>
    /// <exception cref="ObjectDisposedException">The composition has been disposed.</exception>
    public void Enable()
    {
        ThrowIfDisposed();
        if (_isEnabled)
        {
            return;
        }

        _contentApi.RegisterBuiltinBatch(batch =>
        {
            BuiltinModuleBays.Register(batch.Registries);
            BuiltinStoredItemCycle.Register(batch.Registries);
            _vendors.RegisterCustomers(batch.Registries);
            TerminalFeatures.RegisterContent(batch.Registries);
        });
        _contentApi.AddBakeCallback(DigitalStorageRegistries.Customer, _customers.Bind);
        _contentApi.AddBakeCallback(DigitalStorageRegistries.VolatileItemFeature, registry =>
            VolatileFeatureRules.Publish(new VolatileFeatureRules(registry.Entries.Select(entry => entry.Value.IdentifierPrefix))));
        _contentApi.AddBakeCallback(DigitalStorageRegistries.StoredCycleFlowRule, registry =>
            StoredCellCycle.Publish(registry.Entries.Select(entry => (entry.Key.ToString(), entry.Value.Flows))));
        _contentApi.AddBakeCallback(DigitalStorageRegistries.StoredCycleAction, registry =>
        {
            _cycleActions = registry.Entries
                .Select(entry => new KeyValuePair<string, StoredCycleAction>(entry.Key.ToString(), entry.Value)).ToArray();
            _cycleRunner?.Publish(_cycleActions);
        });
        _contentApi.AddBakeCallback(DigitalStorageRegistries.StoredScanScope, InstallScanScopes);
        CellChangeEvents.Bus = _events;
        _isEnabled = true;
        try
        {
            _moduleBayHooks = ModuleBayExpansionHooks.Attach(_contentApi);
            _tooltip.Enable(() => _buttonIcons.Frame("window_frame", 4), _slotMetrics);
            _cellLoreLayoutChanges = _contentApi.SubscribeLayoutChanged((item, _) =>
            {
                _tooltip.CellLore.Invalidate(item);
                if (item.parentInventory?.GetParentItem()?.contentWindow is CellWorkbenchPixelWindow workbench &&
                    workbench.VisibleModuleBay is { } bay && ReferenceEquals(CellUpgradeInventory.Bay(item), bay))
                    workbench.RefreshLayout();
            });
            _content.Enable();
            _manual.Enable();
            _vendors.Enable();
            _network.Enable();
            _localeRegistration = LocaleSelectionBridge.RegisterSettled(OnLocaleConfirmed,
                _logs.Ui.Sink(LogVerbosity.Error, "locale_failed"));
            ModHook.OnModAssetsLoaded += OnAssetsLoaded;
            ModHook.OnModConfigApplied += OnConfigApplied;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            ApplyIdentitySettings();
            // First, so every item of the game is read with the same choice.
            ModHook.OnGameLoadedInit += ApplyIdentitySettings;
            ModHook.OnNewGameStarted += ApplyIdentitySettingsForNewGame;
            ModHook.OnGameLoadedInit += _ioPortCoordinator.EndRun;
            ModHook.OnGameLoadedInit += _networkPower.EndRun;
            ModHook.OnGameLoadedInit += _buses.Clear;
            ModHook.OnGameLoadedInit += _itemContent.BeginLoad;
            ModHook.OnGameLoadedInit += ResetCellPresentation;
            ModHook.OnNewGameStarted += ResetCellPresentationForNewGame;
            ModHook.OnNewGameStarted += _itemContent.NewGame;
            ModHook.OnNewGameStarted += OnIoPortNewGameStarted;
            ModHook.OnNewGameStarted += OnBusNewGameStarted;
            ModHook.OnGameLoadedInit += CloseSessionWindows;
        ModHook.OnGameLoadedNormal += OnGameLoaded;
            // Order matters: audit the restored pages before backfilling item types.
            ModHook.OnGameLoadedLate += _health.Run;
            ModHook.OnGameLoadedLate += _typeBackfill.Run;
            ModHook.OnGameLoadedLate += _recovery.Run;
            ModHook.OnGameLoadedLate += PreparseCellContents;
            ModHook.OnGameLoadedLate += _itemContent.FinishLoad;
            ModHook.OnGameLoadedLate += _networkPower.OnGameLoaded;
            ModHook.OnGameLoadedLate += StartIoPortRun;
            ModHook.OnGameLoadedLate += _buses.QueuePostLoad;
            ModHook.OnGameLoadedLate += _buses.NotifyTargetsMayRecover;
            ModHook.OnWakingUpLate += _buses.NotifyTargetsMayRecover;
            ModHook.OnReturningStoreLate += _buses.NotifyTargetsMayRecover;
            ModHook.OnWakingUpLate += _networkPower.ResumeRefills;
            ModHook.OnReturningStoreLate += _networkPower.ResumeRefills;
            ModHook.OnShutterOpenedLate += _networkPower.ResumeRefills;
            ModHook.OnNetworkUpgradeUnlocked += OnNetworkUpgradeUnlocked;
            _ioPortFrames = IoPortFrameDriver.Create(_ioPortCoordinator.OnFrame,
                error => _logs.Transfer.Error("io_port_frame_failed", $"IO Port frame step failed ({error.GetType().Name})."));
            _busFrames = BusFrameDriver.Create(OnBusFrame,
                error => _logs.Transfer.Error("import_bus_frame_failed", $"Import bus frame step failed ({error.GetType().Name})."));
            _busHooks = IOBusHooks.Attach(_buses);
            _storedChanges = new StoredItemChangePipeline(StoredItemLocator.Locate, () => SaveManager.IsDecoding,
                check => ModHelper.RunOnMainThread(_modId, check), StoredRootReconciler.ForCells(),
                CellPages.NotifyContentsChanged, () => _events.Post(new TransferRetry()));
            StoredItemChangePipeline.Activate(_storedChanges);
            _storedTagChanges = _events.Subscribe<ItemTagsChanged>(_storedChanges.OnItemTagsChanged);
            _itemTagHooks = NativeItemTagHooks.Attach(_events, () => SaveManager.IsDecoding || StoredItemChangePipeline.IsSilenced);
            ModHook.OnGameLoadedInit += _storedChanges.OnGameLoading;
            ModHook.OnGameLoadedInit += _itemTagHooks.Reset;
            ModHook.OnNewGameStarted += OnStoredChangesNewGameStarted;
            _nightPassHooks = NightPassHooks.Attach(_events);
            _cycleRunner = new StoredCycleRunner(_events, () => StoredScans.FrozenOwned(PlayerStore.Instance),
                item => StoredItemChangePipeline.Report(item, restorable: false), StoredItemChangePipeline.ReconcileAll,
                (action, error) => _logs.Storage.Warning(action.Length == 0 ? "stored_cycle_failed" : "stored_cycle_action_failed",
                    action.Length == 0
                        ? $"Stored items could not go through the night ({error.GetType().Name})."
                        : $"Nightly change {action} failed on a stored item ({error.GetType().Name})."));
            _cycleRunner.Publish(_cycleActions);
            _busNightWindows = _events.Subscribe<HopperWindowFinished>(window => _buses.OnNightWindow(window.Window));
            ExposeRuntime(_runtime);
            ExposeUiService(_tooltip.Service);
            ExposeContent(_contentApi);
            // Subscribed before the integrations, so a plugin ending a stopped run finds no cells of the previous game.
            ModHook.OnGameLoadedInit += _runtime.OnGameLoading;
            if (_integrations != null)
            {
                ModHook.OnGameLoadedInit += _integrations.OnGameLoaded;
                ModHook.OnNewGameStarted += OnIntegrationNewGameStarted;
                ModLoader.OnTrustRefreshed += _integrations.OnDependenciesChanged;
                _integrations.Enable();
            }

            _log.Log(_statusPresenter.Present(ModuleStartupPhase.Enabled));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Releases resources owned by this composition.</summary>
    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        if (_isEnabled)
        {
            _log.Log(_statusPresenter.Present(ModuleStartupPhase.Disabled));
        }

        _isEnabled = false;
        _isDisposed = true;
        _nativeWindows.CloseAll(disabling: true);
        PartitionWindow.CloseCurrent();
        _cellLoreLayoutChanges?.Dispose();
        _cellLoreLayoutChanges = null;
        _tooltip.Dispose();
        _linkHighlighter.Dispose();
        NetworkBridgeMenu.Text = null;
        _workbench.Detach();
        ModHook.OnModAssetsLoaded -= OnAssetsLoaded;
        _localeRegistration?.Dispose();
        _localeRegistration = null;
        ModHook.OnModConfigApplied -= OnConfigApplied;
        SceneManager.sceneUnloaded -= OnSceneUnloaded;
        ModHook.OnGameLoadedInit -= ApplyIdentitySettings;
        ModHook.OnNewGameStarted -= ApplyIdentitySettingsForNewGame;
        ModHook.OnGameLoadedInit -= _ioPortCoordinator.EndRun;
        ModHook.OnGameLoadedInit -= _networkPower.EndRun;
        ModHook.OnGameLoadedInit -= _buses.Clear;
        ModHook.OnGameLoadedInit -= _itemContent.BeginLoad;
        ModHook.OnGameLoadedInit -= ResetCellPresentation;
        ModHook.OnNewGameStarted -= ResetCellPresentationForNewGame;
        ModHook.OnNewGameStarted -= _itemContent.NewGame;
        ModHook.OnNewGameStarted -= OnIoPortNewGameStarted;
        ModHook.OnNewGameStarted -= OnBusNewGameStarted;
        ModHook.OnGameLoadedInit -= CloseSessionWindows;
        ModHook.OnGameLoadedNormal -= OnGameLoaded;
        ModHook.OnGameLoadedLate -= _health.Run;
        _health.Detach();
        ModHook.OnGameLoadedLate -= _typeBackfill.Run;
        ModHook.OnGameLoadedLate -= _recovery.Run;
        ModHook.OnGameLoadedLate -= PreparseCellContents;
        ModHook.OnGameLoadedLate -= _itemContent.FinishLoad;
        ModHook.OnGameLoadedLate -= _networkPower.OnGameLoaded;
        ModHook.OnGameLoadedLate -= StartIoPortRun;
        ModHook.OnGameLoadedLate -= _buses.QueuePostLoad;
        ModHook.OnGameLoadedLate -= _buses.NotifyTargetsMayRecover;
        ModHook.OnWakingUpLate -= _buses.NotifyTargetsMayRecover;
        ModHook.OnReturningStoreLate -= _buses.NotifyTargetsMayRecover;
        ModHook.OnWakingUpLate -= _networkPower.ResumeRefills;
        ModHook.OnReturningStoreLate -= _networkPower.ResumeRefills;
        ModHook.OnShutterOpenedLate -= _networkPower.ResumeRefills;
        ModHook.OnNetworkUpgradeUnlocked -= OnNetworkUpgradeUnlocked;
        _ioPortFrames?.Destroy();
        _ioPortFrames = null;
        _busFrames?.Destroy();
        _busFrames = null;
        _busHooks?.Dispose();
        _energyHooks?.Dispose();
        _energyHooks = null;
        _chargeHooks?.Dispose();
        _chargeHooks = null;
        _networkPower.CloseRefills();
        _busHooks = null;
        _buses.Dispose();
        _buttonIcons.Dispose();
        ModHook.OnGameLoadedInit -= _runtime.OnGameLoading;
        if (_integrations != null)
        {
            ModHook.OnGameLoadedInit -= _integrations.OnGameLoaded;
            ModHook.OnNewGameStarted -= OnIntegrationNewGameStarted;
            ModLoader.OnTrustRefreshed -= _integrations.OnDependenciesChanged;
            _integrations.Dispose();
        }
        _settings.ClearIntegrationUiStates();

        if (_runtimeExposed) ExposeRuntime(null);
        ExposeUiService(null);
        ExposeContent(null);
        _moduleBayHooks?.Dispose();
        _moduleBayHooks = null;
        _busNightWindows?.Dispose();
        _busNightWindows = null;
        _cycleRunner?.Dispose();
        _cycleRunner = null;
        _nightPassHooks?.Dispose();
        _nightPassHooks = null;
        if (_itemTagHooks != null)
        {
            ModHook.OnGameLoadedInit -= _itemTagHooks.Reset;
            _itemTagHooks.Dispose();
            _itemTagHooks = null;
        }
        _storedTagChanges?.Dispose();
        _storedTagChanges = null;
        if (_storedChanges != null)
        {
            ModHook.OnGameLoadedInit -= _storedChanges.OnGameLoading;
            ModHook.OnNewGameStarted -= OnStoredChangesNewGameStarted;
            _storedChanges.Close();
            _storedChanges = null;
        }
        _contentApi.Dispose();
        VolatileFeatureRules.Reset();
        StoredCellCycle.Reset();
        StoredScanScopeInstaller.Remove(_scanScopes, new HarmonyGamePatchApplier(_modId));
        _scanScopes = Array.Empty<StoredScanScopeResult>();
        StoredRootKeys.Clear();
        CellContentsTag.Clear();
        TerminalPictures.Clear();
        if (PlatformLogs.Current == _logs) PlatformLogs.Activate(null);
        _vendors.Dispose();
        _network.Dispose();
        _manual.Dispose();
        foreach (var sprites in _networkSprites) sprites.Dispose();
        _customers.Dispose();
        _content.Dispose();
        _itemContent.Dispose();
        _ioPortCoordinator.Dispose();
        _storedItems.Dispose();
        _storedItemWindows.Dispose();
        _runtime.OnGameLoading();
        if (CellChangeEvents.Bus == _events) CellChangeEvents.Bus = null;
        _events.Dispose();
        _search.Dispose();
    }

    // Other mods that list this one as a prerequisite look the runtime up under its key; a stopped mod withdraws it.
    private void ExposeRuntime(IDigitalStorageRuntime? runtime)
    {
        try
        {
            ModHelper.Expose(_modId, DigitalStorageRuntimeKeys.RuntimeServiceKey, runtime);
            _runtimeExposed = runtime != null;
        }
        catch (Exception error)
        {
            _logs.Comp.Warning("public_api_exposure_failed", $"the public API could not be {(runtime == null ? "withdrawn" : "exposed")} " +
                $"({error.GetType().Name}: {error.Message}).");
        }
    }

    private void OnIoPortNewGameStarted(string scenarioId)
    {
        _storedItems.Reset();
        StartIoPortRun();
    }

    private void OnStoredChangesNewGameStarted(string scenarioId)
    {
        _storedChanges?.OnGameLoading();
        _itemTagHooks?.Reset();
    }

    private void OnBusNewGameStarted(string scenarioId) => _buses.ResetSession();

    private void OnBusFrame()
    {
        // Before the buses, so a bus does not run on a network that was just separated.
        _networkPower.UpdateLinks();
        _buses.OnFrame();
        _linkHighlighter.OnFrame();
    }

    private void OnNetworkUpgradeUnlocked(string upgradeId) => _buses.NotifyTargetsMayRecover();

    private void ApplyIdentitySettings() => StorageService.SetMergeUnreadable(_settings.GetMergeUnreadable());

    private void ApplyIdentitySettingsForNewGame(string scenarioId) => ApplyIdentitySettings();

    private void PreparseCellContents()
    {
        if (!_isEnabled || _isDisposed || SaveManager.IsDecoding || EmporiumEntry.Instance == null ||
            !_settings.GetPreparseOnLoad())
            return;
        CellContentsTag.Preparse(StoredScans.Everything(EmporiumEntry.Instance).Where(item => CellPages.Tabs(item) != null).Distinct(),
            _modId, static (modId, work) => ModHelper.RunInBackground(modId, work));
    }

    private void StartIoPortRun()
    {
        if (!_isEnabled || _isDisposed || !PlayerStore.HasInstance || EmporiumEntry.Instance == null)
        {
            _ioPortCoordinator.EndRun();
            return;
        }

        _ioPortCoordinator.StartRun(PlayerStore.Instance, StoreStation.Instance);
    }

    private void CloseSessionWindows()
    {
        _nativeWindows.CloseAll();
        PartitionWindow.CloseCurrent();
    }

    private void OnGameLoaded()
    {
        _storedItems.Reset();
        CloseSessionWindows();
    }

    private void OnIntegrationNewGameStarted(string scenarioId)
    {
        _runtime.OnGameLoading();
        _integrations?.OnNewGameStarted(scenarioId);
    }

    private void ResetCellPresentationForNewGame(string _) => ResetCellPresentation();

    private void ResetCellPresentation()
    {
        _tooltip.CellLore.Reset();
        FluidCellTokens.Reset();
    }

    private void OnSceneUnloaded(Scene scene)
    {
        if (scene.name != "InventoryScene") return;
        _linkHighlighter.Hide();
        CloseSessionWindows();
        _storedItems.Reset();
        _runtime.OnGameLoading();
        _ioPortCoordinator.EndRun();
        _networkPower.EndRun();
        _itemContent.EndGame();
        ResetCellPresentation();
        CellContentsTag.Clear();
        TerminalPictures.Clear();
        _integrations?.OnGameUnloaded();
    }

    private void OnLocaleConfirmed(string? locale, bool settled)
    {
        if (!_isEnabled || _isDisposed) return;
        _pinyinLifecycle.OnLocaleChanged(locale, settled);
        if (!settled) return;
        _itemContent.RefreshLocale();
        _manual.RefreshLocale();
        if (_assetsReady) _settings.RefreshSectionNames();
        _events.Post(new NetworkChanged(NetworkChangeReason.ConfigChanged));
    }

    private void OnConfigApplied(string modId)
    {
        if (_isEnabled && string.Equals(modId, _modId, StringComparison.Ordinal))
        {
            if (_assetsReady) _settings.RefreshSectionNames();
            _integrations?.OnSettingsApplied();
            if (_settings.ReadBuiltInChanges())
            {
                // The native panel has already applied and saved its values. Refresh the open layouts from those values.
                _slotMetrics.Refresh();
                _pinyinLifecycle.OnConfigApplied();
                _logs.Ui.Info("config_applied", "configuration applied; open network views refresh now.");
                _events.Post(new NetworkChanged(NetworkChangeReason.ConfigChanged));
            }
        }
    }

    private void OnAssetsLoaded(LoadedMod mod)
    {
        if (!_isEnabled || _assetsReady || mod == null || mod.Manifest.ID != _modId)
        {
            return;
        }

        _buttonIcons.Load(mod);
        // Every mod is listed now. The integration host also needs our loaded textures for registration.
        try
        {
            _integrations?.OnModsLoaded();
        }
        catch (Exception error)
        {
            _logs.Comp.Warning("integrations_unavailable", $"mod integrations could not register ({error.GetType().Name}: {error.Message}).");
        }

        foreach (var sprites in _networkSprites) sprites.Load(mod);
        FreezeContentRegistries();
        TerminalFeatures.Complete(_terminalRegistry, _contentApi);
        _assetsReady = true;
        _search.MarkAssetsReady();
        _settings.RefreshSectionNames();
        ValidateResources();
    }

    private void FreezeContentRegistries()
    {
        try
        {
            _contentApi.Bootstrap(builtin: true);
            _logs.Content.Info("registries_frozen", "content.v2 registries frozen.");
        }
        catch (Exception error)
        {
            _logs.Content.Error("registries_unavailable", $"content registries are unavailable ({error.GetType().Name}: {error.Message}).");
        }
        _contentApi.FreezeInventoryPolicies(_inventoryPolicies);
    }

    private void ExposeUiService(IUiExtensionService? service)
    {
        try
        {
            ModHelper.Expose(_modId, UiExtensionServiceKeys.ServiceKey, service);
        }
        catch (Exception error)
        {
            _logs.Comp.Warning("ui_api_exposure_failed", $"the UI extension service could not be {(service == null ? "withdrawn" : "exposed")} ({error.GetType().Name}: {error.Message}).");
        }
    }
    private void ExposeContent(IDigitalStorageContentApi? content)
    {
        try
        {
            ModHelper.Expose(_modId, DigitalStorageContentKeys.ContentServiceKey, content);
        }
        catch (Exception error)
        {
            _logs.Comp.Warning("content_api_exposure_failed", $"content.v1 could not be {(content == null ? "withdrawn" : "exposed")} ({error.GetType().Name}: {error.Message}).");
        }
    }
    private void ValidateResources()
    {
        try
        {
            _appearance.EnsureReady(TerminalItem.SpriteKey);
            _appearance.EnsureReady(DriveItem.SpriteKey);
            _appearance.EnsureReady(ControllerItem.SpriteKey);
            _appearance.EnsureReady(IoPortItem.SpriteKey);
            _appearance.EnsureReady(IOBusDefinition.Import.SpriteKey);
            _appearance.EnsureReady(IOBusDefinition.Export.SpriteKey);
            _appearance.EnsureReady(NetworkBridgeItem.SpriteKey);
            _appearance.EnsureReady(NetworkBridgeItem.OverlaySpriteKey);
            _appearance.EnsureReady(BusModuleFactory.SlotExpansionSprite);
            _appearance.EnsureReady(BusModuleFactory.AdvancedLogisticsSprite);
            _appearance.EnsureReady(MaterialItem.SpriteKey);
            _appearance.EnsureReady(FluidCellHousing.SpriteKey);
            foreach (var tier in StorageTier.All)
            {
                _appearance.EnsureReady("item_storage_cell_" + tier.Name);
                _appearance.EnsureReady(BasicStorageCell.SpriteOf(CellFamily.Fluids, tier));
                _appearance.EnsureReady("cell_component_" + tier.Name);
            }
        }
        catch (Exception error)
        {
            _logs.Content.Error("content_resources_unavailable", $"content resources are unavailable ({error.GetType().Name}: {error.Message}).");
        }
    }

    private void ThrowIfDisposed()
    {
        if (_isDisposed)
        {
            throw new ObjectDisposedException(nameof(PlatformComposition));
        }
    }
}
