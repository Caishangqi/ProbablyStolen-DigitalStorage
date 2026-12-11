using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Applies stored quantity limits while the advanced logistics module sits in the bus's module bay. Without the module
/// the limits stay stored but do not apply.
/// </summary>
internal sealed class AdvancedLogisticsPolicyProvider : IBusQuantityPolicyProvider
{
    /// <summary>The item identifier of the advanced logistics module.</summary>
    internal const string ModuleId = "digital_storage.module_advanced_logistics";

    private readonly AdvancedLogisticsConfigStore _store;

    internal AdvancedLogisticsPolicyProvider(AdvancedLogisticsConfigStore store) =>
        _store = store ?? throw new ArgumentNullException(nameof(store));

    /// <summary>Gets whether a bus has the module installed.</summary>
    internal static bool IsInstalled(GameItem bus) =>
        MachineHelper.GetModuleInv(bus)?.childItems.Any(item => item?.identifier == ModuleId) == true;

    /// <inheritdoc />
    public IBusQuantityPolicySource PoliciesOf(GameItem bus)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (!IsInstalled(bus)) return BusQuantityPolicySource.Unlimited;
        var read = _store.Read(bus);
        return read.Status switch
        {
            AdvancedLogisticsReadStatus.Ok => BusQuantityPolicySource.Of(read.Config!),
            AdvancedLogisticsReadStatus.Missing => BusQuantityPolicySource.Unlimited,
            _ => BusQuantityPolicySource.Unreadable,
        };
    }
}
