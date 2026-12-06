using System;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;

namespace ProbablyStolen.DigitalStorage.Api.Storage;

/// <summary>Transfers a whole root into the same direct grid slot selected by the caller.</summary>
internal interface IDirectWholeRootExtraction
{
    // Authorization receives true after detach and the second native slot search. Restored verifies the original source slot.
    DirectRootOutcome ExtractWholeRoot(GameItem root, int units, GameGridInventory destination, SlotMarker slot,
        Actionable mode, IActionSource source, Func<bool, bool> stillAuthorized, Func<GameItem, bool> canMerge,
        Func<GameItem, bool> acceptPlaced, bool budgeted, Func<bool> sameContents, out Func<bool>? restored);
}

internal enum DirectRootOutcome
{
    Refused,
    Moved,
    Uncertain
}
