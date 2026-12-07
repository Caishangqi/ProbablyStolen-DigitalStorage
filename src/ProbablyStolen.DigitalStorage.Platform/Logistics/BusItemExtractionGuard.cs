using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Checks whether a root item in a target inventory may leave its slot for digital storage. Enforces native ownership,
/// pin state, and native removal/lock callbacks before handing the item to storage admission.
/// </summary>
internal static class BusItemExtractionGuard
{
    /// <summary>Returns the localization key refusing extraction of <paramref name="root"/>, or null when allowed.</summary>
    internal static string? Refusal(GameItem root)
    {
        if (SourceRefusal(root) is { } refusal) return refusal;
        return root.MaxNumRemove() < root.unitCount ? "bus_refuse_locked" : null;
    }

    internal static string? SourceRefusal(GameItem root)
    {
        if (!GeneralHelper.IsItemOwned(root)) return "bus_refuse_not_owned";
        if (ItemPinHelper.IsPinned(root)) return "bus_refuse_pinned";
        if (!root.MayRemove()) return "bus_refuse_locked";
        return NetworkStoreAdmission.SourceRefusal(root);
    }

    internal static string? DetachedRefusal(GameItem root)
    {
        if (ItemPinHelper.IsPinned(root)) return "bus_refuse_pinned";
        // MayRemove requires a parent inventory, but a detached item can still carry the native lock tag.
        if (GeneralHelper.IsItemLocked(root)) return "bus_refuse_locked";
        return NetworkStoreAdmission.SourceRefusal(root);
    }
}
