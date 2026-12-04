using System;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class HopperInterfaceWindow : MachinePanelWindow
{
    private readonly MemoryTerminalStore _current = new();
    internal Action? BeforeOpen;

    private HopperInterfaceWindow(TerminalRegistry registry, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService metrics, CategoryLog log) : base(registry, text, settings, icons, metrics, log) { }

    internal static HopperInterfaceWindow Create(ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService metrics, CategoryLog log)
    {
        const string name = "hopper_interface";
        var registry = new TerminalRegistry((IConfigManager)settings, log.Sink(LogVerbosity.Verbose, "terminal_trace"), name);
        registry.AddDock(DockSide.Left, StorageTerminalFeature.LeftDockTitleKey);
        registry.AddTerminal(new TerminalDefinition(name, 0, "hopper_interface_name", _ => true,
            owner => ((HopperInterfaceWindow)owner).CreatePanelView()));
        ModulesFeature.Register(registry, owner => new TerminalModulesScreen((HopperInterfaceWindow)owner));
        ScreenBackButton.Register(registry, ModulesFeature.ScreenId, StorageTerminalFeature.RightDockTitleKey);
        registry.Freeze();
        return new HopperInterfaceWindow(registry, text, settings, icons, metrics, log);
    }

    protected override string PanelRole => HopperInterfacePorts.Role;
    protected override string HostWindowId => "digital_storage_hopper_interface";
    protected override string HostTitleKey => "hopper_interface_name";
    protected override float HostWidth => 360f;
    protected override int HostHeight => 280;
    protected override ICurrentTerminalStore CreateCurrentTerminalStore() => _current;
    protected override ITerminalFeatureData CreateFeatureData() => NoTerminalFeatureData.Instance;

    internal override void Open()
    {
        BeforeOpen?.Invoke();
        base.Open();
    }
}
