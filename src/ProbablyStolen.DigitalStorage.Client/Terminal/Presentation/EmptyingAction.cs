using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>What pouring the carried container would offer, shown before the player lets go.</summary>
public sealed class EmptyingAction
{
    /// <summary>Creates an action.</summary>
    public EmptyingAction(string descriptionKey, FluidMixture what, long maxAmount)
    {
        DescriptionKey = string.IsNullOrEmpty(descriptionKey)
            ? throw new ArgumentException("A description key is required.", nameof(descriptionKey))
            : descriptionKey;
        What = what ?? throw new ArgumentNullException(nameof(what));
        MaxAmount = maxAmount >= 0 && maxAmount <= what.Total
            ? maxAmount
            : throw new ArgumentOutOfRangeException(nameof(maxAmount), maxAmount, "The amount must fit the contents.");
    }

    /// <summary>Gets the key naming the container.</summary>
    public string DescriptionKey { get; }

    /// <summary>Gets the container's contents.</summary>
    public FluidMixture What { get; }

    /// <summary>Gets the most microlitres the container can give.</summary>
    public long MaxAmount { get; }
}
