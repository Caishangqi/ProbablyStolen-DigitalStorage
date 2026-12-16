namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>Why a player's item cannot exchange contents with the network.</summary>
internal enum ContainerRefusal
{
    /// <summary>The container can take part.</summary>
    None = 0,

    /// <summary>The item holds nothing the network stores.</summary>
    NotContainer = 1,

    /// <summary>The player does not own the container, so the game would not let them pour it either.</summary>
    NotOwned = 2,

    /// <summary>A wine bottle, whose purity the game tracks by its own rules.</summary>
    Wine = 3,

    /// <summary>A dropper, which draws where other containers pour.</summary>
    Dropper = 4,

    /// <summary>A pipette, which the game does not set up as a liquid container.</summary>
    Pipette = 5,

    /// <summary>The container was destroyed, moved or changed since it was opened.</summary>
    Gone = 6,
}
