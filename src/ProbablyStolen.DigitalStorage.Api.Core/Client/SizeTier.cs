namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>A size a player chose for item slots or for dock buttons; each step adds 8 design units.</summary>
public enum SizeTier
{
    /// <summary>40 design units, the default size.</summary>
    Default = 0,

    /// <summary>48 design units.</summary>
    Small = 1,

    /// <summary>56 design units.</summary>
    Medium = 2,

    /// <summary>64 design units.</summary>
    Large = 3
}
