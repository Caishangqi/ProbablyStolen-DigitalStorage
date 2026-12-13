using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>What happened to a liquid write.</summary>
public enum FluidWriteOutcome
{
    /// <summary>The write was read back equal to the request.</summary>
    Written = 0,

    /// <summary>The endpoint refused before changing anything.</summary>
    Refused = 1,

    /// <summary>The read back differs from the request; the endpoint's state is not known.</summary>
    Mismatch = 2
}

/// <summary>One native liquid container, a player container or an internal bucket, seen as core values.</summary>
public interface IFluidEndpoint
{
    /// <summary>Reads the components in microlitres, the temperature and the labels.</summary>
    FluidMixture Read();

    /// <summary>Gets the capacity in microlitres.</summary>
    long GetCapacity();

    /// <summary>Writes the whole contents, then reads them back and compares.</summary>
    FluidWriteOutcome Write(FluidMixture next);
}
