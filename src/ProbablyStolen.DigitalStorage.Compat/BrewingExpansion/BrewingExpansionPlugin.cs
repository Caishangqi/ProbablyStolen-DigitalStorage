using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.BrewingExpansion;

/// <summary>Counts manuals in owned cells when Brewing Expansion checks whether to place a copy on the counter.</summary>
[IntegrationPlugin]
public sealed class BrewingExpansionPlugin : IntegrationPlugin, IIntegrationVersionPolicy
{
    private const string AuditedVersion = "3.6.8.7";
    private static readonly MethodInfo? FindAllItems = AccessTools.Method(typeof(PlayerStore), nameof(PlayerStore.FindAllItem),
        new[] { typeof(bool) });
    private static readonly MethodInfo AnyItem = ((Func<IEnumerable<GameItem>, Func<GameItem, bool>, bool>)Enumerable.Any).Method;
    private static readonly MethodInfo CheckManual = ((Func<PlayerStore, bool, Func<GameItem, bool>, bool>)HasManual).Method;


    /// <inheritdoc />
    public override string PluginUid => "digital_storage:brewing_expansion";

    /// <inheritdoc />
    public override string RequiredModId => "brewing_expansion";

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => Array.Empty<string>();

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_brewing_expansion_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_brewing_expansion_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_brewing_expansion_tooltip";

    bool IIntegrationVersionPolicy.SupportsVersion(string version) => true;

    /// <inheritdoc />
    public override bool CanEnableByDefault() => true;

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        if (registration.DetectedModVersion != AuditedVersion)
            registration.Log.Warning("brewing_expansion_version_unverified", "Probing Brewing Expansion's manual checks on an unaudited version.");

        var delivery = AccessTools.Method("BrewingExpansion.Formal.BrewingManualDelivery:Deliver", Type.EmptyTypes);
        var restore = AccessTools.Method("BrewingExpansion.Formal.CertificateCounterSave:RestoreCounter", new[] { typeof(bool) });
        if (!Matches(delivery) || !Matches(restore) || delivery!.DeclaringType!.Assembly != restore!.DeclaringType!.Assembly)
        {
            const string failure = "Brewing Expansion's delivery and counter restore must each have one owned-manual check.";
            if (registration is IPatchBindingRegistration binding) binding.FailBinding(failure);
            else registration.Fail(failure);
            return;
        }

        var transpiler = AccessTools.Method(typeof(BrewingExpansionPlugin), nameof(Rewrite));
        registration.Patch(delivery, transpiler: transpiler);
        registration.Patch(restore, transpiler: transpiler);
    }

    private static bool Matches(MethodInfo? method) => method is { IsStatic: true } && method.ReturnType == typeof(void) &&
        FindCheck(PatchProcessor.GetOriginalInstructions(method), method) >= 0;

    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var body = instructions.ToList();
        var start = FindCheck(body, __originalMethod);
        if (start < 0) throw new InvalidOperationException("Brewing Expansion's owned-manual check changed during patching.");

        // Leave the store and owned flag on the stack until the captured predicate has been constructed.
        body[start] = new CodeInstruction(body[start]) { opcode = OpCodes.Nop, operand = null };
        var end = start + 4;
        body[end] = new CodeInstruction(body[end]) { opcode = OpCodes.Call, operand = CheckManual };
        return body;
    }

    private static int FindCheck(IReadOnlyList<CodeInstruction> body, MethodBase owner)
    {
        if (FindAllItems == null) return -1;
        var match = -1;
        for (var index = 1; index + 4 < body.Count; index++)
        {
            if (!body[index].Calls(FindAllItems) || !body[index - 1].LoadsConstant(1) ||
                !body[index + 1].IsLdloc() || body[index + 2].opcode != OpCodes.Ldftn ||
                body[index + 2].operand is not MethodInfo predicate || predicate.DeclaringType?.DeclaringType != owner.DeclaringType ||
                predicate.ReturnType != typeof(bool) || body[index + 3].opcode != OpCodes.Newobj ||
                body[index + 3].operand is not ConstructorInfo factory || factory.DeclaringType != typeof(Func<GameItem, bool>) ||
                !body[index + 4].Calls(AnyItem)) continue;
            // Entry to the sequence must come through the native scan, with no intervening exception boundary.
            for (var step = 1; step <= 4; step++)
                if (body[index + step].labels.Count != 0 || body[index + step].blocks.Count != 0) return -1;
            if (match >= 0) return -1;
            match = index;
        }
        return match;
    }

    internal static bool HasManual(PlayerStore store, bool owned, Func<GameItem, bool> predicate) =>
        OwnedItemLookup.Any(store, owned, predicate, IsManual);

    private static bool IsManual(GameItem item) => item.identifier is "be_brewing_manual" or "be_brewing_hydroponic_guide";
}
