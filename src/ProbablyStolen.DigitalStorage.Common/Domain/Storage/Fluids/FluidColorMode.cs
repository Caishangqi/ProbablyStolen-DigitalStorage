namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>How a fluid slot picks its display color.</summary>
public enum FluidColorMode
{
    /// <summary>Follow the liquids held, weighted the way the game colors a container.</summary>
    Auto,

    /// <summary>Use a color the player chose.</summary>
    Custom,
}
