using HarmonyLib;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Energy;

namespace ProbablyStolen.DigitalStorage.Mod.Patches;

/// <summary>
/// Turns the battery sprite refresh into a charge signal, so a controller battery charged by a reactor, a recharger or a
/// Probably Industrial energy network is counted by terminals, buses and IO Ports right away.
/// </summary>
internal static class ControllerChargePatch
{
    internal static GamePatchGroup Group() => new(GameFeature.ControllerChargeSignal, GamePatchTier.Enhancement,
        new GamePatch("PowerHelper.UpdateEnergyCreditSprite",
            () => AccessTools.Method(typeof(PowerHelper), nameof(PowerHelper.UpdateEnergyCreditSprite),
                new[] { typeof(GameItem) }),
            postfix: AccessTools.Method(typeof(ControllerChargePatch), nameof(Postfix))));

    private static void Postfix(GameItem item) => EnergyChargeHooks.OnSpriteUpdated(item);
}
