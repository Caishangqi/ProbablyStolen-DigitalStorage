using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Compares native objects by reference; game types may override equality.</summary>
internal sealed class ReferenceEquality<T> : IEqualityComparer<T> where T : class
{
    internal static readonly ReferenceEquality<T> Instance = new();

    public bool Equals(T? left, T? right) => ReferenceEquals(left, right);

    public int GetHashCode(T value) => RuntimeHelpers.GetHashCode(value);
}
