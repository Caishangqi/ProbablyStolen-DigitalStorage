using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>Offers fluid storage only on builds that have the native liquid members it calls.</summary>
internal static class FluidStoragePatches
{
    internal static GamePatchGroup Group() =>
        GamePatchGroup.MembersOnly(GameFeature.FluidStorage, GamePatchTier.Core, NativeLiquid.RequiredMembers);
}
