using System;
using ProbablyStolen.DigitalStorage.Client.Machines.IoPort;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IoPort;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class IoPortWindow
{
    internal const string InputPanelRole = "io_input";
    internal const string OutputPanelRole = "io_output";
    private const string ControlsRole = "io_controls";
    private const float RefreshInterval = 0.15f;
    private readonly ModText _text;
    private readonly ITerminalViewSettings _settings;
    private readonly ButtonIcons _icons;
    private readonly UiMetricsService _metrics;
    private readonly IoPortCoordinator _coordinator;
    private readonly CategoryLog _log;

    internal IoPortWindow(ModText text, ITerminalViewSettings settings, ButtonIcons icons, UiMetricsService metrics,
        IoPortCoordinator coordinator, CategoryLog log) =>
        (_text, _settings, _icons, _metrics, _coordinator, _log) = (text, settings, icons, metrics, coordinator, log);

    internal void Attach(GameItem machine)
    {
        var window = (MachinePixelWindow)machine.contentWindow;
        var diagnostic = _log.Sink(LogVerbosity.Verbose, "terminal_trace");
        var registry = IoPortTerminalFeature.CreateRegistry((IConfigManager)_settings, diagnostic,
            context => context.Commands.PushScreen(NativeMachinePage.Modules()),
            _ => _coordinator.ReadDisplay(machine).Settings?.CompletionMode,
            (_, mode) => Change(settings => settings.WithCompletionMode(mode)));

        void Change(Func<IoPortSettings, IoPortSettings> change)
        {
            if (window.CanUse(machine)) _coordinator.TryChangeSettings(machine, change);
        }
        var arrow = NativeControlFactory.Button(null, () => Change(settings => settings.ReverseDirection()), 62, 22);
        var start = NativeControlFactory.Button(null, () => Change(settings => settings.WithRunning(true)), 18, 18)
            .SetDescription(_text.Get("io_start"));
        var pause = NativeControlFactory.Button(null, () => Change(settings => settings.WithRunning(false)), 18, 18)
            .SetDescription(_text.Get("io_pause"));
        var cancel = NativeControlFactory.Button(null, () => { if (window.CanUse(machine)) _coordinator.Cancel(machine); }, 18, 18)
            .SetDescription(_text.Get("io_cancel"));
        var direction = NativeControlFactory.Text();
        var status = NativeControlFactory.Text();
        var percent = NativeControlFactory.Text();
        var progress = NativeControlFactory.ProgressBar();
        var controls = NativeControlFactory.Column(arrow, direction, NativeControlFactory.Row(start, pause, cancel), status, percent, progress);
        var panel = MachineHelper.Panel(null, controls, ControlsRole);
        window.Row.Add(panel);
        IoPortPanelState? previous = null;
        var iconsBound = false;
        void Refresh()
        {
            if (!window.CanUse(machine) || !_icons.Ready) return;
            if (!iconsBound)
            {
                start.SetIcon(_icons.Get(ButtonIcons.IoStart));
                pause.SetIcon(_icons.Get(ButtonIcons.IoPause));
                cancel.SetIcon(_icons.Get(ButtonIcons.IoCancel));
                iconsBound = true;
            }
            var state = IoPortPanelState.From(_coordinator.ReadDisplay(machine));
            if (previous != null && previous.SettingsKnown == state.SettingsKnown && previous.Running == state.Running &&
                previous.ArrowPointsRight == state.ArrowPointsRight && previous.Status == state.Status && previous.Progress == state.Progress) return;
            previous = state;
            arrow.SetIcon(_icons.Get(state.ArrowPointsRight ? ButtonIcons.ToRight : ButtonIcons.ToLeft));
            var directionText = state.DirectionTextKey == null ? string.Empty : _text.Get(state.DirectionTextKey);
            arrow.SetDescription(directionText);
            direction.SetText(directionText);
            Enable(arrow, state.SettingsKnown);
            Enable(start, state.SettingsKnown && !state.Running);
            Enable(pause, state.SettingsKnown && state.Running);
            Enable(cancel, state.SettingsKnown);
            status.SetText(_text.Get(state.StatusTextKey));
            percent.SetText(state.Progress is { } value ? _text.Get("io_progress", Mathf.FloorToInt((float)value * 100f)) : string.Empty);
            progress.SetValue((float)(state.Progress ?? 0));
        }

        void PrepareHome(UiBuildTransaction transaction, bool opening)
        {
            if (!opening) return;
            var priorState = previous;
            var priorIconsBound = iconsBound;
            var priorArrow = (arrow.icon, arrow.description, arrow.isDisabled);
            var priorStart = (start.icon, start.isDisabled);
            var priorPause = (pause.icon, pause.isDisabled);
            var priorCancel = (cancel.icon, cancel.isDisabled);
            var priorDirection = direction.GetText();
            var priorStatus = status.GetText();
            var priorPercent = percent.GetText();
            var priorProgress = progress.value;
            transaction.Apply(() =>
            {
                Refresh();
                window.Row.Validate();
                MachineryTitleFit.Fit(window);
                window.FixBounds();
            }, () =>
            {
                (previous, iconsBound) = (priorState, priorIconsBound);
                arrow.SetIcon(priorArrow.icon).SetDescription(priorArrow.description).SetDisabled(priorArrow.isDisabled);
                start.SetIcon(priorStart.icon).SetDisabled(priorStart.isDisabled);
                pause.SetIcon(priorPause.icon).SetDisabled(priorPause.isDisabled);
                cancel.SetIcon(priorCancel.icon).SetDisabled(priorCancel.isDisabled);
                direction.SetText(priorDirection);
                status.SetText(priorStatus);
                percent.SetText(priorPercent);
                progress.SetValue(priorProgress);
            });
        }

        var ticker = panel.handler.gameObject.AddComponent<IntervalTicker>();
        ticker.Initialize(Refresh, RefreshInterval);
        window.ModUiDisabled += () => { if (ticker != null) UnityEngine.Object.Destroy(ticker); };
        var controlsIndex = window.Row.Panels.Count - 1;
        _ = new NativeMachineHomeHost(machine, registry, _text, _icons, _metrics, diagnostic, this,
            () => window.Present(candidate => candidate.role is InputPanelRole or OutputPanelRole or ControlsRole ||
                candidate.role == "power" && MachineHelper.GetBatterySlot(machine)?.childItem != null, 0, 2, controlsIndex, 3), PrepareHome);
    }

    private static void Enable(MachineryButton button, bool enabled)
    {
        if (enabled) button.Enable();
        else button.Disable();
    }
}
