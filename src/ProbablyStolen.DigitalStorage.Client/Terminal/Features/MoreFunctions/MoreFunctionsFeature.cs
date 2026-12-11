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

    internal static UiActionPlacement Placement { get; } = UiActionPlacement.Group(UiActionGroupDefinition.MoreFunctionsId);

    internal static UiActionGroupDefinition Definition { get; } = new(TerminalRailSide.Left,
        UiActionScope.View(TerminalRegistry.StorageTerminalName), 15,
        _ => new UiActionState(UiActionIcon.Functions, "More functions"));

    internal static UiActionAppearance Appearance { get; } = new(IconKey, "terminal_button_functions_tip");

    internal static void RegisterActions(TerminalRegistry registry, Func<object, ITerminalScreen> createDisplaySettings,
        Func<ExtractionPreference> getExtraction, Action<ExtractionPreference> setExtraction,
        Func<bool> getKeepOpen, Action<bool> setKeepOpen)
    {
        DisplaySettingsFeature.Register(registry, 12, createDisplaySettings, Placement);
        ExtractDestinationFeature.Register(registry, getExtraction, setExtraction, Placement);
        KeepOpenFeature.Register(registry, getKeepOpen, setKeepOpen, Placement);
    }
}
