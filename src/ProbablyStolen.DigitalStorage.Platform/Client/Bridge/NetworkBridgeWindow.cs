using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.NetworkBridge;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bridge;

internal sealed class NetworkBridgeServices
{
    internal NetworkBridgeServices(NativeNetworkScanner scanner, GridNetworkPowerCoordinator power, NativeNetworkEvents events,
        Func<GameItem, string> describeLocation)
    {
        Scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        Power = power ?? throw new ArgumentNullException(nameof(power));
        Events = events ?? throw new ArgumentNullException(nameof(events));
        DescribeLocation = describeLocation ?? throw new ArgumentNullException(nameof(describeLocation));
    }

    internal NativeNetworkScanner Scanner { get; }
    internal GridNetworkPowerCoordinator Power { get; }
    internal NativeNetworkEvents Events { get; }
    internal Func<GameItem, string> DescribeLocation { get; }
}

/// <summary>
/// The window of a network bridge: its link, color and the state of the network it joins. It rereads the network only
/// after a change signal or a write to the bridge's own tags.
/// </summary>
internal sealed class NetworkBridgeWindow : TerminalWindowHost, INetworkBridgeTerminalPlatform
{
    private readonly NetworkBridgeServices _services;
    private readonly MemoryTerminalStore _currentView = new();
    private GameItem? _bridge;
    private IDisposable? _networkSubscription;
    private IDisposable? _tagSubscription;

    private NetworkBridgeWindow(TerminalRegistry registry, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        UiMetricsService slotMetrics, NetworkBridgeServices services, CategoryLog log)
        : base(registry, text, settings, () => false, log, () => Array.Empty<string>(), icons, slotMetrics) =>
        _services = services;

    internal static NetworkBridgeWindow Create(ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        UiMetricsService slotMetrics, NetworkBridgeServices services, CategoryLog log)
    {
        NetworkBridgeWindow? window = null;
        var registry = NetworkBridgeTerminalFeature.CreateRegistry((IConfigManager)settings,
            log.Sink(LogVerbosity.Verbose, "terminal_trace"), new DeferredPlatform(() => window!));
        window = new NetworkBridgeWindow(registry, text, settings, icons, slotMetrics, services, log);
        return window;
    }

    internal GameItem Bridge => _bridge ?? throw new InvalidOperationException("The window is not attached.");

    internal NetworkBridgeView? View { get; set; }

    internal long TopologyRevision => _services.Scanner.TopologyRevision;

    internal bool CanEdit => NativeNetworkScanner.CanAccessGrid(Bridge) && GeneralHelper.IsItemOwned(Bridge);

    internal bool HasLink => NetworkBridgeItem.GetLinkTarget(Bridge, out _) != NetworkBridgeItem.LinkRecord.None;

    internal StackingMarker Color => NetworkBridgeItem.GetColor(Bridge);

    /// <summary>Gets the linked controller wherever it is, or null.</summary>
    internal GameItem? LinkedController => _services.Scanner.FindBridge(Bridge)?.Controller;

    protected override string HostWindowId => "digital_storage_network_bridge";
    protected override string HostTitleKey => NetworkBridgeItem.NameKey;
    protected override float HostWidth => 420f;
    protected override int HostHeight => 320;
    protected override ICurrentTerminalStore CreateCurrentTerminalStore() => _currentView;
    protected override ITerminalFeatureData CreateFeatureData() => NoTerminalFeatureData.Instance;

    internal new void Attach(GameItem bridge)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        base.Attach(bridge);
    }

    internal bool CanLink(GameItem? controller) =>
        controller != null && CanEdit && NetworkBridgeItem.LinkableHandler.Instance.CanLink(Bridge, controller);

    internal void Link(GameItem controller) => NetworkBridgeItem.LinkableHandler.Instance.Link(Bridge, controller);

    internal void Unlink()
    {
        if (CanEdit) NetworkBridgeItem.LinkableHandler.Instance.Unlink(Bridge);
    }

    internal void SetColor(StackingMarker color)
    {
        if (CanEdit) NetworkBridgeItem.SetColor(Bridge, color);
    }

    internal NetworkBridgeReading Read()
    {
        var bridge = _services.Scanner.FindBridge(Bridge);
        var record = NetworkBridgeItem.GetLinkTarget(Bridge, out var target);
        NetworkReading? network = null;
        try { network = _services.Power.ReadNetwork(Bridge); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            WriteWarning($"network_bridge read=failed error={error.GetType().Name}: {error.Message}");
        }

        return new NetworkBridgeReading
        {
            // A bridge that was never placed is not tracked yet, but its saved link can still be shown.
            Status = bridge?.Status ?? record switch
            {
                NetworkBridgeItem.LinkRecord.None => NetworkBridgeStatus.Unlinked,
                NetworkBridgeItem.LinkRecord.Unreadable => NetworkBridgeStatus.Unreadable,
                _ => NetworkBridgeStatus.Unreachable
            },
            LinkTarget = target,
            BridgeLocation = _services.DescribeLocation(Bridge),
            ControllerLocation = bridge?.Controller is { } controller ? _services.DescribeLocation(controller) : null,
            Network = network?.Status,
            ControllerIds = network == null ? Array.Empty<int>() : network.Grid.Nodes
                .Where(node => node.Kind == GridNodeKind.Controller).Select(node => network.Snapshot.FindMachine(node).uniqueId).ToArray()
        };
    }

    protected override void OnHostOpened()
    {
        _networkSubscription ??= _services.Events.Subscribe(change =>
        {
            if (change.Reason is not (NetworkChangeReason.CellInserted or NetworkChangeReason.CellRemoved or
                NetworkChangeReason.ContentsChanged or NetworkChangeReason.ItemMetadataChanged)) View?.MarkStale();
        });
        _tagSubscription ??= _services.Events.SubscribeCellChange<ItemTagsChanged>(change =>
        {
            if (ReferenceEquals(change.Item, _bridge)) View?.MarkStale();
        });
    }

    protected override void OnHostClosed(bool actualClose)
    {
        _networkSubscription?.Dispose();
        _tagSubscription?.Dispose();
        _networkSubscription = _tagSubscription = null;
    }

    object INetworkBridgeTerminalPlatform.CreateView(object window) => new NetworkBridgeView(this);

    bool INetworkBridgeTerminalPlatform.CanUnlink(TerminalContext context) => CanEdit && HasLink;

    void INetworkBridgeTerminalPlatform.Unlink(TerminalContext context) => View?.Unlink();

    /// <summary>Lets the registry be built before the window that answers its callbacks exists.</summary>
    private sealed class DeferredPlatform : INetworkBridgeTerminalPlatform
    {
        private readonly Func<INetworkBridgeTerminalPlatform> _window;
        internal DeferredPlatform(Func<INetworkBridgeTerminalPlatform> window) => _window = window;
        public object CreateView(object window) => _window().CreateView(window);
        public bool CanUnlink(TerminalContext context) => _window().CanUnlink(context);
        public void Unlink(TerminalContext context) => _window().Unlink(context);
    }
}
