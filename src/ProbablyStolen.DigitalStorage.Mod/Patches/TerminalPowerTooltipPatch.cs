using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class TerminalPowerTooltipPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.TerminalPowerTooltip, GamePatchTier.Enhancement,
        new GamePatch("MachineryHelper.CreatePowerInsufficientTooltip",
            () => AccessTools.Method(typeof(MachineryHelper), "CreatePowerInsufficientTooltip",
                new[] { typeof(RichTextBuilder), typeof(GameItem), typeof(int) }),
            prefix: AccessTools.Method(typeof(TerminalPowerTooltipPatch), nameof(Prefix))));

    // The terminal's network status already accounts for the controller's buffer and power source.
    internal static bool Prefix(GameItem machine) => machine.identifier != "digital_storage.storage_terminal";
}
