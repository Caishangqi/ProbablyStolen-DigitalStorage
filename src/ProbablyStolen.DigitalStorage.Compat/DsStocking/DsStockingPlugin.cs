using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.DsStocking;

/// <summary>
/// Lets one-click stocking of DS Stocking Helper take goods from online digital networks in the store. DS Stocking
/// Helper keeps choosing the goods with its own rules and budget; network goods join only the candidates of a stocking
/// run, and every unit leaves or returns through the public storage API.
/// </summary>
[IntegrationPlugin]
public sealed class DsStockingPlugin : IntegrationPlugin, IIntegrationVersionPolicy
{
    private IIntegrationOption<bool>? _stacks;

    /// <inheritdoc />
    public override string PluginUid => "digital_storage:ds_stocking";

    /// <inheritdoc />
    public override string RequiredModId => DsStockingTargets.ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => DsStockingTargets.VerifiedVersions;

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_dsstocking_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_dsstocking_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_dsstocking_tooltip";

    /// <inheritdoc />
    public override void RegisterSettings(IIntegrationConfig config)
    {
        _stacks = config.DefineBool("stacks", true, "integration_dsstocking_stacks", "integration_dsstocking_stacks_desc");
        DsStockingPatches.OfferStacks = () => _stacks?.Value ?? true;
    }

    // The shared switch follows the player across versions. The patch targets determine compatibility.
    bool IIntegrationVersionPolicy.SupportsVersion(string version) => true;

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        if (!VerifiedVersions.Contains(registration.DetectedModVersion))
            registration.Log.Warning("ds_stocking_version_unverified", "This version of DS Stocking Helper is awaiting in-game verification.");

        var stocker = DsStockingTargets.StockerMethods();
        var sources = DsStockingTargets.SourcesMethods();
        var notify = DsStockingTargets.RunAndNotify(stocker);
        var run = DsStockingTargets.Run(stocker);
        var putUp = DsStockingTargets.PutUp(stocker);
        var sendBack = DsStockingTargets.SendBack(stocker);
        var putBack = DsStockingTargets.PutBack(stocker);
        if (notify == null || run == null || putUp == null || sendBack == null || putBack == null)
        {
            registration.Fail("a stocking method is missing, incompatible or ambiguous");
            return;
        }

        var runCalls = PatchProcessor.ReadMethodBody(run).ToArray();
        if (!DsStockingTargets.CallsExpectedOverload(PatchProcessor.ReadMethodBody(notify), run) ||
            !DsStockingTargets.CallsExpectedOverload(runCalls, putUp) ||
            !DsStockingTargets.CallsExpectedOverload(PatchProcessor.ReadMethodBody(putUp), sendBack) ||
            !DsStockingTargets.CallsExpectedOverload(PatchProcessor.ReadMethodBody(sendBack), putBack))
        {
            registration.Fail("the stocking calls do not match the resolved methods");
            return;
        }

        if (!DsStockingTargets.TryMachineWorkingReason(sources, out var machineWorkingReason))
        {
            registration.Fail("the machine working slot check is incompatible or ambiguous");
            return;
        }

        if (!DsStockingTargets.TryRunBarter(stocker, out var barter) ||
            (barter != null && !DsStockingTargets.CallsExpectedOverload(runCalls, barter)))
        {
            registration.Fail("the barter entry is incompatible or ambiguous");
            return;
        }

        var maxSellUnits = DsStockingTargets.MaxSellUnits();
        var candidateType = putUp.GetParameters()[0].ParameterType;
        var merchantWaterCandidates = DsStockingTargets.MerchantWaterCandidates(stocker, candidateType);
        if (DsStockingTargets.HasMethod(stocker, "AppendMerchantWaterCandidates") && merchantWaterCandidates == null)
        {
            registration.Fail("merchant_water_candidate_method_mismatch");
            return;
        }

        var reserves = DsStockingTargets.ApplyReserves(stocker, candidateType);
        if ((maxSellUnits != null || DsStockingTargets.HasMethod(stocker, "ApplyReserves")) &&
            (maxSellUnits is not { IsStatic: false, IsInitOnly: false } || maxSellUnits.FieldType != typeof(int) ||
             maxSellUnits.DeclaringType != candidateType || reserves == null ||
             !DsStockingTargets.CallsExpectedOverload(runCalls, reserves)))
        {
            registration.Fail("the stock reserve method or field is incompatible or missing");
            return;
        }

        if (DsStockingPatches.Resolve(sources, barter, putUp, maxSellUnits, merchantWaterCandidates) is { } reason)
        {
            registration.Fail(reason);
            return;
        }

        if (!DsStockingPatches.ResolvePurchaseScan(runCalls))
        {
            registration.Fail("purchase_scan_mismatch");
            return;
        }

        if (barter != null && !HasBarterCalls(barter))
        {
            registration.Fail("the barter scan or transfer call is incompatible or missing");
            return;
        }

        registration.Patch(run, prefix: DsStockingPatches.RunPrefixMethod, finalizer: DsStockingPatches.RunFinalizerMethod,
            transpiler: DsStockingPatches.AddNetworkGoodsToScanMethod);
        registration.Patch(putUp, transpiler: DsStockingPatches.RedirectTransfersMethod);
        registration.Patch(sendBack, transpiler: DsStockingPatches.RedirectTransfersMethod);
        registration.Patch(putBack, prefix: DsStockingPatches.PutBackPrefixMethod);
        if (DsStockingPatches.WaterPreparation is { } waterPreparation)
            registration.Patch(waterPreparation, prefix: DsStockingPatches.WaterPreparationPrefixMethod,
                finalizer: DsStockingPatches.WaterPreparationFinalizerMethod);
        if (machineWorkingReason != null)
            registration.Patch(machineWorkingReason, prefix: DsStockingPatches.MachineWorkingReasonPrefixMethod);
        if (reserves != null)
        {
            registration.Patch(reserves, transpiler: DsStockingPatches.RespectWholeStacksInReservesMethod);
            registration.Verify(() => DsStockingPatches.RewrittenIn(reserves).Calls != 1
                ? "the stock reserve allocation was not found exactly once" : null);
        }
        if (barter != null)
        {
            registration.Patch(barter, transpiler: DsStockingPatches.AddNetworkGoodsToScanMethod);
            registration.Verify(() => DsStockingPatches.RewrittenIn(barter) != (1, 1)
                ? "the barter scan and transfer calls were not each found exactly once" : null);
        }
        // Network goods without a rewritten transfer would move natively off cell pages.
        registration.Verify(() => DsStockingPatches.RewrittenIn(run).Scans != 1
            ? "the stocking scan call was not found exactly once" : null);
        registration.Verify(() => DsStockingPatches.RewrittenIn(putUp).Calls == 0
            ? "the stocking transfer call was not found" : null);
        registration.Verify(() => DsStockingPatches.RewrittenIn(sendBack).Calls == 0
            ? "the budget rollback transfer call was not found" : null);
        DsStockingBridge.Attach(registration.Runtime, registration.Log);
    }

    private static bool HasBarterCalls(MethodInfo barter)
    {
        var calls = PatchProcessor.ReadMethodBody(barter).ToArray();
        return DsStockingPatches.FoundScan is { } scan && DsStockingTargets.CallsExpectedOverload(calls, scan) &&
            DsStockingPatches.HasTransfers(calls);
    }

    /// <inheritdoc />
    public override void OnRuntimeUnavailable() => DsStockingBridge.Attach(null);

    /// <inheritdoc />
    public override void OnRuntimeAvailable(IDigitalStorageRuntime runtime) => DsStockingBridge.Attach(runtime);
}
