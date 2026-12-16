using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.Extensions;

/// <summary>Builds pipelines with stages already attached to the storage view.</summary>
internal static class TestPipelines
{
    /// <summary>Attaches stages named by their order in the list.</summary>
    internal static StoragePresentationPipeline Of(params IStorageStage[] stages) =>
        Named(stages.Select((stage, index) => ("s" + index, stage)));

    /// <summary>Attaches stages named by their order in the list, with tooltip panels.</summary>
    internal static StoragePresentationPipeline WithPanels(IEnumerable<TooltipPanelDefinition> panels,
        params IStorageStage[] stages) =>
        Named(stages.Select((stage, index) => ("s" + index, stage)), panels);

    /// <summary>Attaches named stages with optional panels and log.</summary>
    internal static StoragePresentationPipeline Named(IEnumerable<(string Id, IStorageStage Stage)> stages,
        IEnumerable<TooltipPanelDefinition>? panels = null, Action<string>? log = null,
        IEnumerable<TooltipBadgeDefinition>? badges = null)
    {
        var pipeline = new StoragePresentationPipeline(
            stages.Select(pair => StorageStages.Shared(pair.Id, UiActionScope.AllViews, pair.Stage)),
            panels ?? Array.Empty<TooltipPanelDefinition>(), badges ?? Array.Empty<TooltipBadgeDefinition>(), SameView, log ?? (_ => { }));
        pipeline.Attach(TerminalRegistry.StorageTerminalName);
        return pipeline;
    }

    /// <summary>Covers a view by name only, as a registry without derived views does.</summary>
    internal static bool SameView(UiActionScope scope, string terminalName) =>
        scope.ScreenId == null && (scope.ViewId == null || scope.ViewId == terminalName);
}
