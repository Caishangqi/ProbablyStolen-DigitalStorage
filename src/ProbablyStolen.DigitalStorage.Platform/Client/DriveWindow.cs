using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Drive;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Priority;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class DriveWindow
{
    private readonly ModText _text;
    private readonly ITerminalViewSettings _settings;
    private readonly ButtonIcons _icons;
    private readonly UiMetricsService _metrics;
    private readonly CategoryLog _log;

    internal DriveWindow(ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        UiMetricsService metrics, CategoryLog log) => (_text, _settings, _icons, _metrics, _log) = (text, settings, icons, metrics, log);

    internal static bool HasLiveOwner(GameItem drive) => drive is GameItemElement element && !element.IsDestroyed() &&
        drive.contentWindow is { } window && window.parentItems.Contains(drive);

    internal void Attach(GameItem drive)
    {
        var window = (MachinePixelWindow)drive.contentWindow;
        var diagnostic = _log.Sink(LogVerbosity.Verbose, "terminal_trace");
        var registry = DriveTerminalFeature.CreateRegistry((IConfigManager)_settings, diagnostic,
            context => context.Commands.PushScreen(NativeMachinePage.Modules()),
            context => context.Commands.PushScreen(new NativeMachinePage(PriorityFeature.ScreenId, PriorityPanel.Role)));
        var priority = PriorityPanel.Of(drive);
        window.ModUiDisabled += () => priority?.Detach();
        _ = new NativeMachineHomeHost(drive, registry, _text, _icons, _metrics, diagnostic, this,
            () => window.Present(panel => panel.role == MachineContentWindow.CellsPanelRole ||
                panel.role == "power" && MachineHelper.GetBatterySlot(drive)?.childItem != null));
    }
}
