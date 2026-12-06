namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>Which directions energy may flow through a power storage.</summary>
public enum AccessRestriction
{
    /// <summary>Energy can neither enter nor leave.</summary>
    NoAccess = 0,

    /// <summary>The network may only take energy out.</summary>
    Read = 1,

    /// <summary>The network may only put energy in.</summary>
    Write = 2,

    /// <summary>Energy may flow both ways.</summary>
    ReadWrite = 3
}

/// <summary>Reads the directions an <see cref="AccessRestriction"/> allows.</summary>
public static class AccessRestrictionExtensions
{
    /// <summary>Gets whether the network may take energy out.</summary>
    public static bool IsAllowExtraction(this AccessRestriction restriction) =>
        restriction is AccessRestriction.Read or AccessRestriction.ReadWrite;

    /// <summary>Gets whether the network may put energy in.</summary>
    public static bool IsAllowInsertion(this AccessRestriction restriction) =>
        restriction is AccessRestriction.Write or AccessRestriction.ReadWrite;
}
