using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Decides whether a root may enter a network at all, before any cell is asked. Every store path, terminal or API,
/// simulated or performed, goes through this rule.
/// </summary>
internal static class StoreAdmission
{
    internal const string ModItemPrefix = "digital_storage.";
    internal const string UnsupportedKey = "terminal_storage_unsupported_item";
    internal const string NotOwnedKey = "terminal_storage_reject_not_owned";

    /// <summary>Returns the rejection text key, or null when the root may be stored.</summary>
    internal static string? Refusal(GameItem item)
    {
        if (!IsStorable(item)) return UnsupportedKey;
        // The player's own inventories only take owned roots; goods still on a customer's counter are unowned until
        // bought, so a network that took them would skip the sale.
        return GeneralHelper.IsItemOwned(item) ? null : NotOwnedKey;
    }

    /// <summary>
    /// Rejects mod items and containers holding them to prevent nesting the network inside its own storage.
    /// Standalone terminal upgrades are safe to store as ordinary items.
    /// </summary>
    private static bool IsStorable(GameItem item)
    {
        if (IsModItem(item))
            return !IsExcludedModItem(item) && !GraphUtils.FindAllChildrenType<GameItem>(item).Any();

        return !GraphUtils.FindAllChildrenType<GameItem>(item).Any(IsModItem);
    }

    internal static bool IsExcludedModItem(GameItem item) => IsModItem(item) &&
        item.identifier is not (StackingModule.ModuleId or CategoryTerminalModule.ModuleId);

    internal static bool IsModItem(GameItem item) =>
        item.identifier?.StartsWith(ModItemPrefix, StringComparison.Ordinal) == true;
}
