using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rendering;

/// <summary>
/// The renderers of key types other than items. A key type joins the terminal grid by registering a renderer; an entry
/// no renderer draws keeps an empty picture and still shows its name and amount.
/// </summary>
internal static class KeyRendering
{
    private static readonly List<IKeyRenderer> Renderers = new();

    /// <summary>Registers a renderer; the same renderer again is ignored.</summary>
    internal static void Register(IKeyRenderer renderer)
    {
        if (renderer == null) throw new ArgumentNullException(nameof(renderer));
        if (!Renderers.Contains(renderer)) Renderers.Add(renderer);
    }

    /// <summary>Gets the picture of an entry from the first renderer that draws its key.</summary>
    internal static ItemPicture Picture(TerminalEntry entry)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));
        foreach (var renderer in Renderers)
            if (renderer.Handles(entry.Key)) return renderer.Picture(entry);
        return new ItemPicture(null, null);
    }
}
