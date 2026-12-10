using System;
using System.Runtime.CompilerServices;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Keys an obstacle by its registering owner and that owner's local identifier.</summary>
internal readonly struct UiObstacleKey : IEquatable<UiObstacleKey>
{
    internal UiObstacleKey(object owner, string id)
    {
        Owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Id = string.IsNullOrWhiteSpace(id) ? throw new ArgumentException("An obstacle identifier is required.", nameof(id)) : id;
    }

    internal object Owner { get; }

    internal string Id { get; }

    public bool Equals(UiObstacleKey other) => ReferenceEquals(Owner, other.Owner) &&
        string.Equals(Id, other.Id, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is UiObstacleKey other && Equals(other);

    public override int GetHashCode() => unchecked(RuntimeHelpers.GetHashCode(Owner) * 397 ^ StringComparer.Ordinal.GetHashCode(Id));
}
