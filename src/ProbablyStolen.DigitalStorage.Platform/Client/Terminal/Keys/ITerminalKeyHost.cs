using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;

/// <summary>What a storage view lends the key handlers of its key types: its grid, its drag visuals and its status line.</summary>
internal interface ITerminalKeyHost
{
    /// <summary>Gets the mod's text.</summary>
    ModText Text { get; }

    /// <summary>Gets the view's menu, which sends transfers.</summary>
    StorageMenu Menu { get; }

    /// <summary>Gets the camera of the view's canvas, or null for an overlay canvas.</summary>
    Camera? EventCamera { get; }

    /// <summary>Gets the picture that follows the pointer during a drag, or null before the body is built.</summary>
    DragGhostView? Ghost { get; }

    /// <summary>Gets the amount badge beside the pointer during a drag, or null before the body is built.</summary>
    DragAmountBadgeView? AmountBadge { get; }

    /// <summary>Gets whether the view takes pointer input on its content now.</summary>
    bool AcceptsInput();

    /// <summary>Gets whether the view may run a transfer now.</summary>
    bool AcceptsCommit();

    /// <summary>Gets the shown group under the pointer with its slot, or null when the pointer is not over a filled slot.</summary>
    DisplayEntry? GroupAt(Vector3 pointer, out int slotIndex);

    /// <summary>Outlines one slot; a negative index removes the outline.</summary>
    void StrokeSlot(int slotIndex);

    /// <summary>Hides the grid's own slot tooltips, so a hint beside the pointer stands alone.</summary>
    void HideGridTooltips();

    /// <summary>Gets the picture of a shown key, or null before it is drawn.</summary>
    ItemPicture? Picture(Key key);

    /// <summary>
    /// Highlights in blue the background of every visible native item <paramref name="accepts"/> takes, as an item drag
    /// does for the slots it may drop into.
    /// </summary>
    void ShowCandidateTargets(Func<GameItemElement, bool> accepts);

    /// <summary>
    /// Marks the item under the pointer: green when the drop would succeed, red when it would not, blue while unknown.
    /// A null item removes the mark.
    /// </summary>
    void HoverCandidateTarget(GameItemElement? item, bool? accepted);

    /// <summary>Removes the candidate highlights and the hover mark.</summary>
    void HideCandidateTargets();

    /// <summary>Shows the outcome of an operation on the status line, with the arguments of its text.</summary>
    void ShowResult(string textKey, params object[] args);
}
