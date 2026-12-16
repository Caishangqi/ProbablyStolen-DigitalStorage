using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ExtractDestination;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The terminal and partition editor view a player last chose, shared by every terminal, cell and save; setting a
/// value saves it.
/// </summary>
internal interface ITerminalViewSettings
{
    TerminalSortOrder SortOrder { get; set; }

    TerminalSortDirection SortDirection { get; set; }

    TerminalSize Size { get; set; }

    bool HideOperationHints { get; }

    /// <summary>Gets which parts of the fluid badge and panel the player turned on.</summary>
    FluidTooltipOptions FluidTooltip { get; }

    TerminalSize PartitionSize { get; set; }

    ExtractionPreference ExtractionPreference { get; set; }

    SizeTier SlotSize { get; set; }

    IconMarginTier IconMargin { get; set; }

    SizeTier DockButtonSize { get; set; }
}
