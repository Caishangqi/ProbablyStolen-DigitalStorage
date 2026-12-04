using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Drive;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The drive window, which replaces the machine's native window like the storage terminal's does: the left dock holds
/// the module and priority pages, and the body shows the native cell bays.
/// </summary>
internal sealed class DriveWindow : MachinePanelWindow
{
    private const string HostId = "digital_storage_drive";
    private readonly MemoryTerminalStore _currentView = new();

    private DriveWindow(TerminalRegistry registry, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, CategoryLog log)
        : base(registry, text, settings, icons, slotMetrics, log)
    {
    }

    protected override string PanelRole => MachineContentWindow.CellsPanelRole;
    internal override string PanelLogName => "drive_cells";

    /// <summary>Creates the window of one drive with its own registry.</summary>
    internal static DriveWindow Create(ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, CategoryLog log)
    {
        var registry = DriveTerminalFeature.CreateRegistry((IConfigManager)settings, log.Sink(LogVerbosity.Verbose, "terminal_trace"),
            owner => ((DriveWindow)owner).CreatePanelView(),
            owner => new TerminalModulesScreen((DriveWindow)owner),
            owner => new DrivePriorityScreen((DriveWindow)owner));
        return new DriveWindow(registry, text, settings, icons, slotMetrics, log);
    }

    protected override string HostWindowId => HostId;
    protected override string HostTitleKey => "drive_name";
    protected override float HostWidth => 360f;
    protected override int HostHeight => 200;
    protected override ICurrentTerminalStore CreateCurrentTerminalStore() => _currentView;
    protected override ITerminalFeatureData CreateFeatureData() => NoTerminalFeatureData.Instance;

    internal static bool HasLiveOwner(GameItem drive) => drive is GameItemElement element && !element.IsDestroyed() &&
        drive.contentWindow is { } window && window.parentItems.Contains(drive);

    internal override void Open()
    {
        if (HasLiveOwner(Terminal)) base.Open();
    }

    protected override bool SessionIsCurrent() => base.SessionIsCurrent() && HasLiveOwner(Terminal);

    protected override void OnHostShown()
    {
        base.OnHostShown();
        CustomWindow.root.AddComponent<TerminalInventoryRefreshHandler>().Initialize(() => IsCurrentSession());
    }
}
