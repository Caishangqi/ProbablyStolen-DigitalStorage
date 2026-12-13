using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>
/// Decides which player containers of one key type the terminal may pour from and fill, and how that sounds. The
/// amounts move through the <see cref="ContainerItemContext"/> it opens, so the transfer service keeps the accounting.
/// </summary>
internal interface IContainerItemStrategy
{
    /// <summary>Gets the key type the containers hold.</summary>
    KeyType KeyType { get; }

    /// <summary>Gets the contents of a container this strategy can handle, or null for any other item.</summary>
    FluidMixture? GetContainedStack(GameItem item);

    /// <summary>Opens the player's container for a transfer, or returns null with the reason it cannot take part.</summary>
    ContainerItemContext? FindCarriedContext(GameItem item, out ContainerRefusal refusal);

    /// <summary>Plays the sound of the container being filled from the network.</summary>
    void PlayFillSound(GameItem item);

    /// <summary>Plays the sound of the container being poured into the network.</summary>
    void PlayEmptySound(GameItem item);
}
