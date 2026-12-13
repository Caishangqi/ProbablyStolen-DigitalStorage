using System;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>An amount of one key, in the key's base unit.</summary>
public sealed class GenericStack : IEquatable<GenericStack>
{
    /// <summary>Creates a stack.</summary>
    public GenericStack(Key what, long amount)
    {
        What = what ?? throw new ArgumentNullException(nameof(what));
        Amount = amount;
    }

    /// <summary>Gets the key.</summary>
    public Key What { get; }

    /// <summary>Gets the amount in the key's base unit.</summary>
    public long Amount { get; }

    /// <inheritdoc />
    public bool Equals(GenericStack? other) => other != null && Amount == other.Amount && What.Equals(other.What);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as GenericStack);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(What, Amount);
}
