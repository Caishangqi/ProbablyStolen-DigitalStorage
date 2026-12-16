using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>A side-effect-free prediction of a container's receive rules and their settlement token.</summary>
public sealed class FluidReceivePreview
{
    /// <summary>Creates a predicted receive result.</summary>
    public FluidReceivePreview(FluidMixture received, string stateToken)
    {
        Received = received;
        StateToken = stateToken ?? throw new System.ArgumentNullException(nameof(stateToken));
    }

    /// <summary>Gets the contents the receiver will retain after applying native receive rules.</summary>
    public FluidMixture Received { get; }

    /// <summary>Gets an endpoint-owned token used to reject stale previews.</summary>
    public string StateToken { get; }
}

/// <summary>An endpoint that applies additional receiver-side effects when accepting liquid.</summary>
public interface IFluidReceiveEndpoint
{
    /// <summary>Predicts receiver-side changes without mutating the endpoint.</summary>
    FluidReceivePreview PreviewReceive(FluidMixture incoming);

    /// <summary>Applies the effects predicted by <paramref name="preview"/> after the transfer is confirmed.</summary>
    bool ApplyReceive(FluidMixture incoming, FluidReceivePreview preview);
}
