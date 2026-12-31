using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;
#if !DIGITAL_STORAGE_INTEGRATION_TESTS
using ProbablyStolen.DigitalStorage.Api.Client;
using UnityEngine;
#endif

namespace ProbablyStolen.DigitalStorage.Platform.Composition;

internal sealed class TooltipComposition : IDisposable
{
    private readonly RegistryManager _registries = new();
    private readonly NativeNetworkScanner _scanner;
    internal CellLoreCache CellLore { get; }
    private readonly ModText _text;
    private readonly Action<string> _reportError;
    private readonly HashSet<Identifier> _reportedFailures = new();
    private NativeTooltipDispatcher? _dispatcher;
#if !DIGITAL_STORAGE_INTEGRATION_TESTS
    private UiExtensionService? _service;
    private readonly Func<GameItem, CellStatusSnapshot?> _findWorkbenchUsage;
#endif
    private GridNetworkTooltipPresenter? _networkPresenter;
    private IDisposable? _moduleProjection;
    private bool _subscribed;
    private bool _disposed;

    internal TooltipComposition(NativeNetworkScanner scanner, GridNetworkPowerCoordinator power,
        ModText text, CellLoreCache cellLore, Func<GameItem, CellStatusSnapshot?> findWorkbenchUsage, Action<string> reportError,
        Func<GameItem, string> describeLocation, Func<INativeTooltipContributor>? createIoPortLines = null,
        Func<INativeTooltipContributor>? createLinkHighlight = null)
    {
#if !DIGITAL_STORAGE_INTEGRATION_TESTS
        _findWorkbenchUsage = findWorkbenchUsage;
#endif
        _scanner = scanner;
        CellLore = cellLore;
        _text = text;
        _reportError = reportError;
        var contributorsId = ContributorsId;
        var detailsId = DetailsId;
        _registries.NewRegistry += e =>
        {
            e.Create<INativeTooltipContributor>(contributorsId);
            e.Create<INetworkTooltipDetail>(detailsId);
        };
        var details = DeferredRegister<INetworkTooltipDetail>.Create(_registries, detailsId);
        details.Register("controller", () => new ControllerTooltipDetail(text, power.GetEnergyService));
        details.Register("network_link", () => new NetworkLinkTooltipDetail(text, scanner.FindBridge, describeLocation));
        details.Register("drive", () => new DriveTooltipDetail(text));
        var contributors = DeferredRegister<INativeTooltipContributor>.Create(_registries, contributorsId);
        contributors.Register("cell", () => new CellTooltipContributor(CellLore, text));
        contributors.Register("module", () => new ModuleTooltipContributor(text, findWorkbenchUsage));
        contributors.Register("network", () => _networkPresenter = new GridNetworkTooltipPresenter(
            power, text, Array.Empty<INetworkTooltipDetail>(), ReportFailure));
        if (createIoPortLines != null) contributors.Register("io_port", createIoPortLines);
        if (createLinkHighlight != null) contributors.Register("network_link_highlight", createLinkHighlight);
    }

#if !DIGITAL_STORAGE_INTEGRATION_TESTS
    internal IUiExtensionService Service => _service ?? throw new InvalidOperationException("Tooltip composition is not enabled.");

    internal void Enable(Func<Sprite?> rgbFrame, UiMetricsService metrics)
#else
    internal void Enable()
#endif
    {
        if (_disposed) throw new ObjectDisposedException(nameof(TooltipComposition));
        if (_dispatcher != null) return;
        try
        {
            _registries.CreateRegistries();
            _registries.RegisterEntries();
            _registries.Freeze();
            _networkPresenter!.SetDetails(_registries.Get<INetworkTooltipDetail>(DetailsId)
                .RegistrationEntries.Select(entry => entry.Value).ToArray());
            _dispatcher = new NativeTooltipDispatcher(_scanner,
                _registries.Get<INativeTooltipContributor>(ContributorsId)
                    .RegistrationEntries.Select(entry => entry.Value).ToArray(), ReportFailure);
#if !DIGITAL_STORAGE_INTEGRATION_TESTS
            var tooltips = new NativeTooltipService(rgbFrame, _reportError);
            _service = new UiExtensionService(metrics, tooltips);
            TerminalTooltipPresenter.SetService(tooltips);
            ModuleChangeTooltipPresenter.FindWorkbenchStatus = _findWorkbenchUsage;
            ModuleChangeTooltipPresenter.Text = _text;
#endif
            CellLore.Enable();
            _moduleProjection = TypeLimitModuleTooltipBridge.Register(_text, _reportError);
            _subscribed = true;
            ModHook.OnCreateTooltipLate += _dispatcher.OnCreateTooltipLate;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CellLore.Dispose();
        var dispatcher = _dispatcher;
        if (dispatcher != null) dispatcher.Disable();
        if (_subscribed && dispatcher != null)
        {
            try { ModHook.OnCreateTooltipLate -= dispatcher.OnCreateTooltipLate; }
            catch (Exception) { }
            _subscribed = false;
        }
        _dispatcher = null;
#if !DIGITAL_STORAGE_INTEGRATION_TESTS
        _service?.Dispose();
        _service = null;
        TerminalTooltipPresenter.SetService(null);
        ModuleChangeTooltipPresenter.FindWorkbenchStatus = null;
        ModuleChangeTooltipPresenter.Text = null;
#endif
        _moduleProjection?.Dispose();
        _moduleProjection = null;
        _registries.Dispose();
    }

    private void ReportFailure(Identifier identity, Exception error)
    {
        if (!_reportedFailures.Add(identity)) return;
        try
        {
            _reportError($"Digital Storage: native tooltip handler {identity} failed ({error.GetType().Name}).");
        }
        catch (Exception) { }
    }

    private static readonly Identifier ContributorsId = new("digital_storage", "native_tooltip_contributors");
    private static readonly Identifier DetailsId = new("digital_storage", "network_tooltip_details");
}
