using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class GridPowerTooltipPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.GridPowerTooltip, GamePatchTier.Enhancement,
        new GamePatch("MachineryHelper.CreatePowerInsufficientTooltip",
            () => AccessTools.Method(typeof(MachineryHelper), "CreatePowerInsufficientTooltip",
                new[] { typeof(RichTextBuilder), typeof(GameItem), typeof(int) }),
            prefix: AccessTools.Method(typeof(GridPowerTooltipPatch), nameof(Prefix))));

    // GridNetworkTooltipPresenter reads the connected grid through the energy service.
    internal static bool Prefix(GameItem machine) => !NativeNetworkScanner.IsNetworkMachine(machine);
}
