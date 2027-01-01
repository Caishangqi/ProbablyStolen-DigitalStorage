using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Drag;

/// <summary>Decides what a drag from a target button may be dropped on and what the drop does.</summary>
/// <typeparam name="TCandidate">The native element a candidate highlight covers.</typeparam>
internal interface ITargetDragRules<TCandidate> where TCandidate : class
{
    /// <summary>Gets a number that changes when the candidates have to be collected again.</summary>
    long Revision { get; }

    /// <summary>Collects the elements on screen that may be linked.</summary>
    IEnumerable<TCandidate> FindCandidates();

    /// <summary>Gets the element whose candidate highlight gives way to the pointer's, or null.</summary>
    TCandidate? CandidateAt(GameInventory? grid, GameItem? item);

    /// <summary>Marks an element as one that may be linked.</summary>
    void ShowCandidate(NativeHighlightView view, TCandidate candidate);

    /// <summary>Marks what a drop here would do and returns the line shown beside the pointer, or null for none.</summary>
    string? ShowHovered(NativeHighlightView view, GameInventory? grid, GameItem? item);

    /// <summary>Links what lies under the pointer, or tells the player why it cannot be linked.</summary>
    void Drop(GameInventory? grid, GameItem? item);
}
