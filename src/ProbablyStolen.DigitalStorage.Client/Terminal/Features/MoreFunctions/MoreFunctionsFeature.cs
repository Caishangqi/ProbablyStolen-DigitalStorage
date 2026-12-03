using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.KeepOpen;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.MoreFunctions;

internal static class MoreFunctionsFeature
{
    internal const string IconKey = "button_functions";

    internal static TerminalActionPlacement Placement { get; } = TerminalActionPlacement.Group(TerminalActionGroupDefinition.MoreFunctionsId);

    internal static TerminalActionGroupDefinition Definition { get; } = new(TerminalRailSide.Left,
        TerminalActionScope.View(TerminalRegistry.StorageTerminalName), 15,
        _ => new TerminalActionAppearance(TerminalActionIcon.Functions, "More functions"));

    internal static ButtonAppearance Appearance { get; } = new(IconKey, "terminal_button_functions_tip");

    internal static void RegisterActions(TerminalRegistry registry, Func<object, ITerminalScreen> createDisplaySettings,
        Func<ExtractionPriority> getExtraction, Action<ExtractionPriority> setExtraction,
        Func<bool> getKeepOpen, Action<bool> setKeepOpen)
    {
        DisplaySettingsFeature.Register(registry, 12, createDisplaySettings, Placement);
        ExtractDestinationFeature.Register(registry, getExtraction, setExtraction, Placement);
        KeepOpenFeature.Register(registry, getKeepOpen, setKeepOpen, Placement);
    }
}
