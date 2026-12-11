using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>Gives a bus the quantity limits of its item rules for one run.</summary>
internal interface IBusQuantityPolicyProvider
{
    /// <summary>Gets the limits in effect on a bus; a bus without limits gets an unlimited source.</summary>
    IBusQuantityPolicySource PoliciesOf(GameItem bus);
}
