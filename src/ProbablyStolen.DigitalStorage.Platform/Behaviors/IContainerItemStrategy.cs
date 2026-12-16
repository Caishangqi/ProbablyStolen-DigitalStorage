using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>
/// Decides which player containers of one key type the terminal may pour from and fill, and how that sounds. What a
/// container holds and how it is opened depend on the key type; see
/// <see cref="IContainerItemStrategy{TContents,TContext}"/>.
/// </summary>
internal interface IContainerItemStrategy
{
    /// <summary>Gets the key type the containers hold.</summary>
    KeyType KeyType { get; }

    /// <summary>Gets why the item cannot take part, or <see cref="ContainerRefusal.None"/>.</summary>
    ContainerRefusal Judge(GameItem item);

    /// <summary>Plays the sound of the container being filled from the network.</summary>
    void PlayFillSound(GameItem item);

    /// <summary>Plays the sound of the container being poured into the network.</summary>
    void PlayEmptySound(GameItem item);
}

/// <summary>
/// The contents side of a container strategy. The amounts move through the <typeparamref name="TContext"/> it opens, so
/// the transfer service of the key type keeps the accounting.
/// </summary>
/// <typeparam name="TContents">What one container holds.</typeparam>
/// <typeparam name="TContext">The opened container the transfer service writes through.</typeparam>
internal interface IContainerItemStrategy<TContents, TContext> : IContainerItemStrategy
    where TContents : class
    where TContext : class
{
    /// <summary>Gets the contents of a container this strategy can handle, or null for any other item.</summary>
    TContents? GetContainedStack(GameItem item);

    /// <summary>Opens the player's container for a transfer, or returns null with the reason it cannot take part.</summary>
    TContext? FindCarriedContext(GameItem item, out ContainerRefusal refusal);
}
