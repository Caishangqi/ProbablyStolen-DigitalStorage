using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

/// <summary>A storage stage that draws a column left of the search box and grid, from the search row's top to the grid's bottom.</summary>
internal interface IStorageSidePanel : IStorageStage
{
    /// <summary>Gets the order; a lower order is drawn further left.</summary>
    int Order { get; }

    /// <summary>Gets the column width for the window's slot size.</summary>
    int GetWidth(UiMetricsSnapshot slots);

    /// <summary>Builds the column; the result lives as long as the storage view that built it.</summary>
    /// <param name="builder">The builder, inside the row that holds the columns and the search box and grid.</param>
    /// <param name="host">The window the storage view is built in.</param>
    /// <param name="layout">The rows the column runs beside.</param>
    IStorageSidePanelView Build(UiComposition builder, ITerminalViewHost host, StorageSidePanelLayout layout);
}

/// <summary>The rows of the storage view a side panel runs beside, in design units measured down from its top.</summary>
internal sealed class StorageSidePanelLayout
{
    internal StorageSidePanelLayout(int searchHeight, int gridTop, int gridHeight)
    {
        SearchHeight = searchHeight;
        GridTop = gridTop;
        GridHeight = gridHeight;
    }

    /// <summary>Gets the search box height; the box starts at the panel's top.</summary>
    internal int SearchHeight { get; }

    /// <summary>Gets where the grid starts.</summary>
    internal int GridTop { get; }

    /// <summary>Gets the grid height.</summary>
    internal int GridHeight { get; }

    /// <summary>Gets the panel height: from the search box's top to the grid's bottom.</summary>
    internal int Height => GridTop + GridHeight;
}

/// <summary>The controls one storage view built for a side panel; they follow the view's lifecycle.</summary>
internal interface IStorageSidePanelView
{
    /// <summary>Starts answering input, as the storage view does.</summary>
    void Resume();

    /// <summary>Stops answering input and hides anything shown over other windows.</summary>
    void Suspend();

    /// <summary>Removes handlers; the controls go with the storage view's.</summary>
    void Dispose();
}

/// <summary>Finds the side panels a storage view lays out and the width they add to the window.</summary>
internal static class StorageSidePanels
{
    /// <summary>The space between columns and between the last column and the grid.</summary>
    internal const int Gap = 4;

    /// <summary>Gets the active side panels in drawing order, left first.</summary>
    internal static IReadOnlyList<IStorageSidePanel> Active(StoragePresentationPipeline pipeline, TerminalContext? context) =>
        pipeline.Active<IStorageSidePanel>(context).OrderBy(panel => panel.Order).ToArray();

    /// <summary>Gets the width the panels and their gaps add left of the grid; zero without panels.</summary>
    internal static int Span(IReadOnlyList<IStorageSidePanel> panels, UiMetricsSnapshot slots) =>
        panels.Sum(panel => panel.GetWidth(slots) + Gap);
}
