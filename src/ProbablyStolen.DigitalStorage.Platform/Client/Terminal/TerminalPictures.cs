using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal;

/// <summary>
/// Pictures of stored item types, kept for the game session and shared by every terminal window, so opening a window
/// again shows its slots without redrawing a sample of each type. Main thread only.
/// <para>
/// A picture is kept under the item's full identity, which holds what the game draws from: its sprite, tags and
/// features. Only pictures copied from a live sample are kept; a sprite stand-in is captured again next time. A
/// window that sees a type's sample change forgets the type's picture, and leaving the game forgets them all.
/// </para>
/// </summary>
internal static class TerminalPictures
{
    // Several pages of a large network; a picture is a few sprite references and placements.
    internal const int Capacity = 4096;

    private static readonly RecentCache<ItemKey, ItemPicture> Kept = new(Capacity);

    internal static bool TryGet(ItemKey key, out ItemPicture picture) => Kept.TryGet(key, out picture);

    internal static void Keep(ItemKey key, ItemPicture picture)
    {
        if (picture.Layers != null) Kept.Set(key, picture);
    }

    internal static void Forget(ItemKey key) => Kept.Remove(key);

    internal static void Clear() => Kept.Clear();
}
