using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

internal static class GridPowerTooltipPatch
{
    internal static GamePatchGroup Group() => new(GameFeature.GridPowerTooltip, GamePatchTier.Enhancement,
        new GamePatch("MachineryHelper.CreateMachineryTooltip",
            () => AccessTools.Method(typeof(MachineryHelper), nameof(MachineryHelper.CreateMachineryTooltip),
                new[] { typeof(RichTextBuilder), typeof(GameItem) }),
            prefix: AccessTools.Method(typeof(GridPowerTooltipPatch), nameof(Prefix))));

    // The native lines compare one machine's own draw with its own battery slot. Network machines share one supply, so
    // GridNetworkTooltipPresenter shows the energy and draw of the whole grid instead.
    // Module bonuses are the only other native lines of the section that apply to these machines.
    internal static bool Prefix(RichTextBuilder builder, GameItem item)
    {
        if (!NativeNetworkScanner.IsNetworkMachine(item)) return true;
        MachineryHelper.AddTooltipModuleBonus(builder, item);
        return false;
    }
}
