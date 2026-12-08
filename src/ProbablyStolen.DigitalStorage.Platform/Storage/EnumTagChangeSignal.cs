using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Notices enum-keyed tag changes on stored items. The enum overloads of <c>GameItem.ModifyTag</c>, <c>EnableTag</c>
/// and <c>DisableTag</c> are generic, so they cannot be patched for every enum another mod may use. They all fetch the
/// tag from the item's own tag set through one non-generic step and then validate the item's shape state; a
/// validation right after that step on the same tag set counts as a tag change. Validation alone changes nothing the
/// stored type records.
/// </summary>
public static class EnumTagChangeSignal
{
    // A tag set fetched only for reading is never validated; dropping old entries keeps such sets from piling up.
    private const int MaxTouched = 256;
    private static readonly HashSet<TagSystem> Touched = new(ReferenceEquality<TagSystem>.Instance);

    /// <summary>Called when a tag set fetches or creates an enum-keyed tag.</summary>
    public static void TagTouched(TagSystem? tags)
    {
        if (tags == null || !StoredItemChangePipeline.IsWatching) return;
        if (Touched.Count >= MaxTouched) Touched.Clear();
        Touched.Add(tags);
    }

    /// <summary>Called after an item's shape state was validated.</summary>
    public static void ShapeStateValidated(GameItem? item)
    {
        if (Touched.Count == 0 || item?.state is not { } tags || !Touched.Remove(tags)) return;
        StoredItemChangePipeline.Report(item, restorable: false);
    }

    internal static void Reset() => Touched.Clear();
}
