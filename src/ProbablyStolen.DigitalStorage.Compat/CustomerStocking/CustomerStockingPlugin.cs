using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.CustomerStocking;

/// <summary>
/// Lets one-click stocking of the Customer Stocking mod take goods from online digital networks in its scan range.
/// Customer Stocking keeps choosing the goods with its own filters and budget; the network only becomes visible to its
/// scan during a stocking run, and every unit leaves or returns through the public storage API.
/// </summary>
[IntegrationPlugin]
public sealed class CustomerStockingPlugin : IntegrationPlugin, IIntegrationVersionPolicy
{
    /// <inheritdoc />
    public override string PluginUid => "digital_storage:customerstocking";

    /// <inheritdoc />
    public override string RequiredModId => StockingTargets.ModId;

    /// <inheritdoc />
    public override IReadOnlyCollection<string> VerifiedVersions => StockingTargets.VerifiedVersions;

    /// <inheritdoc />
    public override string SettingSectionKey => "integration_customerstocking_section";

    /// <inheritdoc />
    public override string SettingLabelKey => "integration_customerstocking_label";

    /// <inheritdoc />
    public override string SettingTooltipKey => "integration_customerstocking_tooltip";

    bool IIntegrationVersionPolicy.SupportsVersion(string version) => true;

    /// <inheritdoc />
    public override bool CanEnableByDefault() => true;

    /// <inheritdoc />
    public override void Register(IIntegrationRegistration registration)
    {
        if (!VerifiedVersions.Contains(registration.DetectedModVersion))
            registration.Log.Warning("customerstocking_version_unverified", "This Customer Stocking version has not been verified in game. Checking its stocking bindings.");

        var targets = StockingTargets.Resolve(out var failure);
        if (targets == null)
        {
            if (registration is IPatchBindingRegistration binding) binding.FailBinding(failure);
            else registration.Fail(failure);
            return;
        }

        registration.Patch(targets.Run, prefix: StockingPatches.RunPrefixMethod, finalizer: StockingPatches.RunFinalizerMethod);
        registration.Patch(targets.Scan, prefix: StockingPatches.ScanPrefixMethod, finalizer: StockingPatches.ScanFinalizerMethod);
        registration.Patch(targets.Place, transpiler: StockingPatches.RedirectTransfersMethod);
        registration.Patch(targets.Restore, transpiler: StockingPatches.RedirectTransfersMethod);
        var transfers = StockingPatches.TransferChecks(targets.Place, targets.Restore);
        registration.Verify(transfers);
        StockingBridge.Attach(registration.Runtime, registration.Log);
    }

    /// <inheritdoc />
    public override void OnRuntimeUnavailable() => StockingBridge.EndRun();

    /// <inheritdoc />
    public override void OnRuntimeAvailable(IDigitalStorageRuntime runtime) => StockingBridge.Attach(runtime);
}
