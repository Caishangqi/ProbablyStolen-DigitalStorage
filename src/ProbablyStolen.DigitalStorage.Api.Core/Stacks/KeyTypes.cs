using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>The built-in key types in display order: items, then fluids. Other mods cannot add types.</summary>
public static class KeyTypes
{
    private static readonly KeyType[] All = { ItemKeys.Instance, FluidKeys.Instance };

    /// <summary>Gets the type with <paramref name="id"/>, or null when there is none.</summary>
    public static KeyType? Get(string? id)
    {
        foreach (var type in All)
            if (type.Id == id) return type;
        return null;
    }

    /// <summary>Gets all types in display order.</summary>
    public static IReadOnlyList<KeyType> GetAll() => All;
}
