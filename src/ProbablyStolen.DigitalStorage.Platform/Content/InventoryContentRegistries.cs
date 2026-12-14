using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal static class InventoryContentRegistries
{
    private static readonly RegistryManager.Declaration[] InventoryDeclarations =
    {
        Declare(DigitalStorageRegistries.InventoryScope),
        Declare(DigitalStorageRegistries.InventoryStackWatch),
        Declare(DigitalStorageRegistries.InventoryTargetPolicy),
        Declare(DigitalStorageRegistries.InventoryTransferPolicy),
        Declare(DigitalStorageRegistries.InventoryLedger),
    };

    private static RegistryManager.Declaration Declare<T>(ResourceKey<Registry<T>> key) =>
        new(key.EntryId, typeof(T), id => new Registry<T>(id));

    internal static IEnumerable<RegistryManager.Declaration> Declarations() => InventoryDeclarations;

    internal static bool Contains(Identifier id) => InventoryDeclarations.Any(declaration => declaration.Id == id);

    internal static bool IsOwned(RegisterEvent.PendingEntry entry, string owner, string? pluginUid) => pluginUid != null &&
        entry.EntryId.Namespace == owner && (entry.Value is not InventoryScope scope || scope.PluginUid == pluginUid);

    internal static bool HasValidScopes(string owner,
        IEnumerable<(string? PluginUid, IReadOnlyList<RegisterEvent.PendingEntry> Entries)> batches)
    {
        var entries = batches.SelectMany(batch => batch.Entries.Where(entry => Contains(entry.RegistryId))
            .Select(entry => (batch.PluginUid, Entry: entry))).ToArray();
        var scopes = entries.Where(item => item.Entry.RegistryId == DigitalStorageRegistries.InventoryScope.EntryId)
            .Select(item => (item.PluginUid, item.Entry.EntryId)).ToHashSet();
        return entries.All(item => IsOwned(item.Entry, owner, item.PluginUid) && scopes.Contains((item.PluginUid, item.Entry.EntryId)));
    }

    internal static void Freeze(RegistryManager manager, InventoryPolicies policies, IReadOnlyList<KeyValuePair<Identifier, InventoryScope>> protection) =>
        policies.Freeze(protection, manager.Get<InventoryTargetPolicy>(DigitalStorageRegistries.InventoryTargetPolicy.EntryId),
            manager.Get<InventoryTransferPolicy>(DigitalStorageRegistries.InventoryTransferPolicy.EntryId),
            manager.Get<InventoryLedger>(DigitalStorageRegistries.InventoryLedger.EntryId),
            manager.Get<InventoryStackWatch>(DigitalStorageRegistries.InventoryStackWatch.EntryId));
}
