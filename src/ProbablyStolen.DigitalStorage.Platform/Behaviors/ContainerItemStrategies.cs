using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Platform.Behaviors;

/// <summary>
/// The container strategies of this session, one per key type. A key type joins container transfers by registering a
/// strategy; items never do, because an item is stored whole rather than poured.
/// </summary>
internal static class ContainerItemStrategies
{
    private static readonly List<IContainerItemStrategy> Strategies = new();

    /// <summary>Registers a strategy; the same strategy again is ignored.</summary>
    /// <exception cref="InvalidOperationException">Another strategy already handles the key type.</exception>
    /// <exception cref="ArgumentException">The strategy is for items.</exception>
    internal static void Register(IContainerItemStrategy strategy)
    {
        if (strategy == null) throw new ArgumentNullException(nameof(strategy));
        if (ReferenceEquals(strategy.KeyType, KeyType.Items()))
            throw new ArgumentException("Items are stored whole and have no container strategy.", nameof(strategy));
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

    /// <summary>Gets whether containers can exchange the key's type with the network.</summary>
    internal static bool IsKeySupported(Key? key) => key != null && IsTypeSupported(key.GetKeyType());

    /// <summary>Gets the key types with a strategy, in registration order.</summary>
    internal static IReadOnlyList<KeyType> GetSupportedKeyTypes()
    {
        var types = new List<KeyType>(Strategies.Count);
        foreach (var strategy in Strategies) types.Add(strategy.KeyType);
        return types;
    }

    /// <summary>Gets the strategy of a key type, or null.</summary>
    internal static IContainerItemStrategy? Find(KeyType type)
    {
        if (type == null) throw new ArgumentNullException(nameof(type));
        foreach (var strategy in Strategies)
            if (ReferenceEquals(strategy.KeyType, type)) return strategy;
        return null;
    }

    /// <summary>Gets the strategy of a key type with its contents and context types, or null.</summary>
    /// <exception cref="InvalidOperationException">The key type's strategy works with other types.</exception>
    internal static IContainerItemStrategy<TContents, TContext>? Find<TContents, TContext>(KeyType type)
        where TContents : class
        where TContext : class => Find(type) switch
        {
            null => null,
            IContainerItemStrategy<TContents, TContext> typed => typed,
            var other => throw new InvalidOperationException($"The container strategy of {type.Id} " +
                $"({other.GetType().Name}) does not hold {typeof(TContents).Name} through {typeof(TContext).Name}."),
        };
}
