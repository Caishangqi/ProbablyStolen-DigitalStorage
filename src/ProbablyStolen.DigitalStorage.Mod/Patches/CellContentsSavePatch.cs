using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Brings each cell's contents record up to date before the game encodes item trees: <c>PlayerStore.SaveGame</c>
/// writes the save slot (at the end of a day and for a new game), and <c>SaveManager.Save</c> keeps the in-memory
/// snapshot taken when the ship starts a transit. Either way the saved items carry records that match the pages saved
/// with them. Without this group no record is written and cells are read as before.
/// </summary>
internal static class CellContentsSavePatch
{
    internal static GamePatchGroup Group() => new(GameFeature.CellContentsRecord, GamePatchTier.Enhancement,
        new GamePatch("PlayerStore.SaveGame",
            () => AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.SaveGame), System.Type.EmptyTypes),
            prefix: AccessTools.Method(typeof(CellContentsSavePatch), nameof(SavePrefix))),
        new GamePatch("SaveManager.Save",
            () => AccessTools.Method(typeof(SaveManager), nameof(SaveManager.Save), System.Type.EmptyTypes),
            prefix: AccessTools.Method(typeof(CellContentsSavePatch), nameof(SavePrefix))));

    private static void SavePrefix() => CellContentsTag.BeforeSave();
}
