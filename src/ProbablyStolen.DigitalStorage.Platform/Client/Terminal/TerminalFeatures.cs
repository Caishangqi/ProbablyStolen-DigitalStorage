using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Diagnostics;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.MoreFunctions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.TerminalStyle;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Stacking;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>
/// Registers the built-in terminal features once, at mod start. Each feature joins through its own <c>Register</c>,
/// the same path module features take; the platform supplies only the view and page factories, which receive the
/// <see cref="TerminalWindowHost"/> as the context's window handle.
/// </summary>
internal static class TerminalFeatures
{
    /// <summary>The attribute readers storage projectors may ask for.</summary>
    internal static IReadOnlyList<IEntryAttributeCapture> AttributeCaptures { get; } = new IEntryAttributeCapture[]
    {
        new StackingAttributeCapture()
    };

    internal static TerminalRegistry Create(IConfigManager config, Action<string> log, Func<bool> identityLogEnabled,
        Func<bool> keepOpen, Action<bool> setKeepOpen, Func<ExtractionPriority> extraction,
        Action<ExtractionPriority> setExtraction)
    {
        var registry = new TerminalRegistry(config, log);
        Func<object, object> storageView = window => ((TerminalWindowHost)window).CreateStorageView();
        StorageTerminalFeature.Register(registry, storageView);
        registry.AddStorageStage(StorageStages.Shared(UnverifiedEntryTooltip.ContributorId,
            TerminalActionScope.View(TerminalRegistry.StorageTerminalName),
            new UnverifiedEntryTooltip(StorageIdentityDiagnostics.Instance)));
        ModulesFeature.Register(registry, window => new TerminalModulesScreen((TerminalWindowHost)window));
        TerminalStyleFeature.Register(registry);
        MoreFunctionsFeature.RegisterActions(registry, window => new DisplaySettingsScreen((TerminalWindowHost)window),
            extraction, setExtraction, keepOpen, setKeepOpen);
        StackingFeature.Register(registry, new StackingPlatform(), log, identityLogEnabled,
            StorageIdentityDiagnostics.Instance);
        // The category view is the storage view; its column and filter come from the category stage.
        CategoryTerminalFeature.Register(registry, storageView, host => new CategoryStage(host),
            window => new CategoryConfigScreen((TerminalWindowHost)window));
        DiagnosticsFeature.Register(registry, window => new DiagnosticTerminalView((TerminalWindowHost)window),
            window => new DiagnosticScreen((TerminalWindowHost)window), log);
        return registry;
    }

    internal static void RegisterContent(RegistryRegistration registration)
    {
        var id = TerminalActionGroupDefinition.MoreFunctionsId;
        DeferredRegister<TerminalActionGroupDefinition>.Create(registration, DigitalStorageRegistries.TerminalActionGroup, id.Namespace)
            .Register(id.Path, () => MoreFunctionsFeature.Definition);
    }

    internal static void Complete(TerminalRegistry registry, DigitalStorageContentService content)
    {
        var moreFunctionsId = TerminalActionGroupDefinition.MoreFunctionsId;
        var moreFunctions = MoreFunctionsFeature.Definition;
        if (!content.IsUnavailable)
        {
            // Bootstrap verifies the submitting mod before publishing contributions with its namespace.
            var groups = content.GetRegistry<TerminalActionGroupDefinition>(DigitalStorageRegistries.TerminalActionGroup.EntryId);
            foreach (var entry in groups.Entries)
            {
                if (entry.Key == moreFunctionsId) moreFunctions = entry.Value;
                else TerminalContent.AddGroup(registry, entry.Key, entry.Value, ModHelper.IsModRunning);
            }
            var actions = content.GetRegistry<TerminalActionDefinition>(DigitalStorageRegistries.TerminalAction.EntryId);
            foreach (var entry in actions.Entries)
                TerminalContent.AddAction(registry, entry.Key, entry.Value, ModHelper.IsModRunning);
        }

        TerminalContent.AddGroup(registry, moreFunctionsId, moreFunctions, _ => true, MoreFunctionsFeature.Appearance);
        registry.Freeze();
    }
}
