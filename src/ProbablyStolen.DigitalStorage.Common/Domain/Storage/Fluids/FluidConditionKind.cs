namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>How a rule condition tests one liquid of an incoming batch.</summary>
public enum FluidConditionKind
{
    /// <summary>The liquid must be present.</summary>
    Contains,

    /// <summary>The liquid's share of the batch must be above the threshold.</summary>
    Above,

    /// <summary>The liquid's share of the batch must be below the threshold.</summary>
    Below,
}
