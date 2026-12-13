namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Wheel steps for a fluid drag amount, matching the unit the slot label shows: 1 µL below 1 mL, 1 mL below 1 L,
/// and 0.01 L from 1 L.
/// </summary>
public static class FluidAmountSteps
{
    /// <summary>Gets the step for a request of <paramref name="current"/> microlitres.</summary>
    public static long StepOf(long current) => current < 1_000 ? 1 : current < 1_000_000 ? 1_000 : 10_000;
}
