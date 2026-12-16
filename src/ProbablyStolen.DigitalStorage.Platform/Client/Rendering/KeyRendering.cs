using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rendering;

/// <summary>
/// The renderers of this session, one per key type. Items are drawn from the stored game item they stand for; any
/// other key type joins the terminal grid by registering a renderer. An entry no renderer draws keeps an empty picture
/// and still shows its name and amount.
/// </summary>
internal static class KeyRendering
{
    private static readonly Dictionary<KeyType, IKeyRenderer> Renderers = new();

    /// <summary>Registers the renderer of a key type; the same renderer again is ignored.</summary>
    /// <exception cref="InvalidOperationException">Another renderer already draws the key type.</exception>
    internal static void Register(KeyType type, IKeyRenderer renderer)
    {
        if (type == null) throw new ArgumentNullException(nameof(type));
        if (renderer == null) throw new ArgumentNullException(nameof(renderer));
        if (Renderers.TryGetValue(type, out var existing))
        {
            if (ReferenceEquals(existing, renderer)) return;
            throw new InvalidOperationException($"Key type {type.Id} already has a renderer.");
        }
        Renderers.Add(type, renderer);
    }

    /// <summary>Removes the renderer of a key type.</summary>
    internal static bool Remove(KeyType type) => Renderers.Remove(type ?? throw new ArgumentNullException(nameof(type)));

    /// <summary>Gets the renderer of the key's type, or null.</summary>
    internal static IKeyRenderer? Get(Key key) =>
        Renderers.TryGetValue((key ?? throw new ArgumentNullException(nameof(key))).GetKeyType(), out var renderer)
            ? renderer
            : null;

    /// <summary>Gets the picture of an entry from the renderer of its key type, or an empty picture.</summary>
    internal static ItemPicture Picture(TerminalEntry entry)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));
        return Get(entry.Key)?.Picture(entry) ?? new ItemPicture(null, null);
    }
}
