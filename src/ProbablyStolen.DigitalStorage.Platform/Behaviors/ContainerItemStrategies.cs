using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>
/// The container strategies of this session, one per key type. The terminal asks here, so a key type joins container
/// transfers by registering a strategy.
/// </summary>
internal static class ContainerItemStrategies
{
    private static readonly List<IContainerItemStrategy> Strategies = new();

    /// <summary>Registers a strategy; the same strategy again is ignored.</summary>
    /// <exception cref="InvalidOperationException">Another strategy already handles the key type.</exception>
    internal static void Register(IContainerItemStrategy strategy)
    {
        if (strategy == null) throw new ArgumentNullException(nameof(strategy));
        var existing = Find(strategy.KeyType);
        if (ReferenceEquals(existing, strategy)) return;
        if (existing != null)
            throw new InvalidOperationException($"Key type {strategy.KeyType.Id} already has a container strategy.");
        Strategies.Add(strategy);
    }

    /// <summary>Removes a registered strategy.</summary>
    internal static bool Remove(IContainerItemStrategy strategy) => Strategies.Remove(strategy);

    /// <summary>Gets whether containers of the key type can be poured and filled.</summary>
    internal static bool IsTypeSupported(KeyType? type) => type != null && Find(type) != null;

    /// <summary>Gets the key types with a strategy, in registration order.</summary>
    internal static IReadOnlyList<KeyType> GetSupportedKeyTypes()
    {
        var types = new List<KeyType>(Strategies.Count);
        foreach (var strategy in Strategies) types.Add(strategy.KeyType);
        return types;
    }

    /// <summary>Gets the contents of the item from the first strategy that reads it, or null.</summary>
    internal static FluidMixture? GetContainedStack(GameItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        foreach (var strategy in Strategies)
            if (strategy.GetContainedStack(item) is { } contents) return contents;
        return null;
    }

    /// <summary>Opens the player's container for the key type, or returns null with the reason.</summary>
    internal static ContainerItemContext? FindCarriedContext(KeyType type, GameItem item, out ContainerRefusal refusal)
    {
        if (type == null) throw new ArgumentNullException(nameof(type));
        if (item == null) throw new ArgumentNullException(nameof(item));
        var strategy = Find(type);
        if (strategy != null) return strategy.FindCarriedContext(item, out refusal);
        refusal = ContainerRefusal.NotContainer;
        return null;
    }

    /// <summary>
    /// Gets what pouring the item would offer, or null when no strategy accepts it or it is empty.
    /// </summary>
    internal static EmptyingAction? GetEmptyingAction(GameItem item)
    {
        if (item == null) throw new ArgumentNullException(nameof(item));
        foreach (var strategy in Strategies)
        {
            var context = strategy.FindCarriedContext(item, out _);
            if (context == null) continue;
            var contents = context.Read();
            return contents.IsEmpty ? null : new EmptyingAction(item.identifier, contents, contents.Total);
        }

        return null;
    }

    private static IContainerItemStrategy? Find(KeyType type)
    {
        foreach (var strategy in Strategies)
            if (ReferenceEquals(strategy.KeyType, type)) return strategy;
        return null;
    }
}
