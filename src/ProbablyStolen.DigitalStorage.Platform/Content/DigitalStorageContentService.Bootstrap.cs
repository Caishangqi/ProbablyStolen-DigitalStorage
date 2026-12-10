using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed partial class DigitalStorageContentService
{
    internal void Bootstrap(bool builtin, Func<Assembly, string?>? resolveExternalOwner = null)
    {
        EnsureOpen();
        _bootstrapStarted = true;
        try
        {
            VerifySubmissions(resolveExternalOwner ?? ResolveRunningOwner);
            var batches = _batches.OrderBy(batch => batch.Owner == BuiltinOwner ? 0 : 1)
                .ThenBy(batch => batch.Owner, StringComparer.Ordinal).ToArray();
            RunOwners(batches, batch => batch.Declarations.AddRange(batch.Manager.StageDeclarations()));
            ValidateDeclarations(batches);
            var types = RegistryTypes(batches);
            RunOwners(batches, batch => batch.Entries.AddRange(batch.Manager.StageEntries(types)));
            // Trusted declarations still protect their targets if validation rejects the owner's capabilities.
            _inventoryProtection = Live(batches).SelectMany(batch => batch.Entries
                .Where(entry => entry.RegistryId == DigitalStorageRegistries.InventoryScope.EntryId && InventoryEntryOwned(entry, batch))
                .Select(entry => new KeyValuePair<Identifier, InventoryScope>(entry.EntryId, (InventoryScope)entry.Value))).ToArray();
            ValidateCandidates(batches);
            var accepted = Live(batches).ToArray();
            if (builtin) ValidateBuiltinContent(accepted);
            _manager.PublishStaged(BuiltinDeclarations().Concat(accepted.SelectMany(batch => batch.Declarations)),
                accepted.SelectMany(batch => batch.Entries));
            foreach (var batch in accepted) batch.Manager.ReleaseStagedEntries();
            _unavailable = !builtin && accepted.Length == 0;
            var definitions = _manager.Get<ModuleBayDefinition>(Identifier.Parse(DefinitionRegistryId));
            var bindings = _unavailable ? null : _manager.Get<ModuleBayBinding>(Identifier.Parse(BindingRegistryId)).Entries
                .ToDictionary(entry => entry.Value.NativeItemId, entry => (entry.Value, definitions.GetRequired(entry.Value.DefinitionId)),
                    StringComparer.Ordinal);
            _frozen = true;
            _bindingsByItem = bindings;
        }
        catch
        {
            _unavailable = true;
            _bindingsByItem = null;
            _manager.Dispose();
            foreach (var batch in _batches) batch.Dispose();
            throw;
        }

        if (_unavailable) return;
        foreach (var bake in _bakeCallbacks)
        {
            try { bake(); }
            catch (Exception error) { _diagnostic($"Digital Storage: a registry bake callback failed ({error.GetType().Name}: {error.Message})."); }
        }
    }

    private void VerifySubmissions(Func<Assembly, string?> resolveOwner)
    {
        var owners = new Dictionary<Assembly, string?>();
        bool Matches(Assembly assembly, string claimedOwner)
        {
            if (!owners.TryGetValue(assembly, out var owner))
                owners.Add(assembly, owner = resolveOwner(assembly));
            return string.Equals(owner, claimedOwner, StringComparison.Ordinal);
        }

        foreach (var batch in _batches.ToArray())
        {
            if (batch.Submitter == null || Matches(batch.Submitter, batch.Owner)) continue;
            batch.Dispose();
            _batches.Remove(batch);
            _diagnostic($"Digital Storage: content submission for {batch.Owner} did not match an enabled mod.");
        }

        foreach (var (assembly, owner) in _failedSubmissions)
            if (Matches(assembly, owner))
                Exclude(owner, new InvalidOperationException("A registration callback failed."));
        _failedSubmissions.Clear();
    }

    private static string? ResolveRunningOwner(Assembly assembly)
    {
        var owner = ModLoader.ModIdOfAssembly(assembly);
        return owner != null && ModHelper.IsModRunning(owner) ? owner : null;
    }

    private IEnumerable<Batch> Live(IEnumerable<Batch> batches) => batches.Where(batch => !_invalidOwners.Contains(batch.Owner));

    private void RunOwners(IEnumerable<Batch> batches, Action<Batch> action)
    {
        foreach (var group in Live(batches).GroupBy(batch => batch.Owner, StringComparer.Ordinal).ToArray())
            try { foreach (var batch in group) action(batch); }
            catch (Exception error) { Exclude(group.Key, error); }
    }

    private void Exclude(string owner, Exception error)
    {
        if (_invalidOwners.Contains(owner)) return;
        InvalidateOwner(owner);
        _diagnostic($"Digital Storage: content from {owner} was excluded ({error.GetType().Name}: {error.Message}).");
    }

    private static RegistryManager.Declaration Declaration<T>(ResourceKey<Registry<T>> key) =>
        new(key.EntryId, typeof(T), id => new Registry<T>(id));

    private static IEnumerable<RegistryManager.Declaration> BuiltinDeclarations()
    {
        yield return Declaration(DigitalStorageRegistries.ModuleBayDefinition);
        yield return Declaration(DigitalStorageRegistries.ModuleBayBinding);
        yield return Declaration(DigitalStorageRegistries.ModuleBayProvider);
        yield return Declaration(DigitalStorageRegistries.Customer);
        yield return Declaration(DigitalStorageRegistries.VolatileItemFeature);
        yield return Declaration(DigitalStorageRegistries.StoredScanScope);
        yield return Declaration(DigitalStorageRegistries.StoredCycleAction);
        yield return Declaration(DigitalStorageRegistries.StoredCycleFlowRule);
        yield return Declaration(DigitalStorageRegistries.UiTerminalActionGroup);
        yield return Declaration(DigitalStorageRegistries.UiTerminalAction);
        yield return Declaration(DigitalStorageRegistries.InventoryScope);
        yield return Declaration(DigitalStorageRegistries.InventoryTargetPolicy);
        yield return Declaration(DigitalStorageRegistries.InventoryTransferPolicy);
        yield return Declaration(DigitalStorageRegistries.InventoryLedger);
    }

    private Dictionary<Identifier, Type> RegistryTypes(IEnumerable<Batch> batches) => BuiltinDeclarations()
        .Concat(Live(batches).SelectMany(batch => batch.Declarations)).ToDictionary(value => value.Id, value => value.ValueType);

    private void ValidateDeclarations(IEnumerable<Batch> batches)
    {
        foreach (var group in Live(batches).GroupBy(batch => batch.Owner, StringComparer.Ordinal).ToArray())
        {
            var declarations = group.SelectMany(batch => batch.Declarations).ToArray();
            if (declarations.Any(value => value.Id.Namespace != group.Key || IsBuiltinRegistry(value.Id))
                || declarations.GroupBy(value => value.Id).Any(values => values.Count() > 1))
                Exclude(group.Key, new InvalidOperationException("A registry must be declared once in its owner's namespace."));
        }
    }

    private void ValidateCandidates(Batch[] batches)
    {
        int previous;
        do
        {
            previous = _invalidOwners.Count;
            var types = RegistryTypes(batches);
            var used = new HashSet<(Identifier Registry, Identifier Entry)>();
            var boundItems = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in Live(batches).GroupBy(batch => batch.Owner, StringComparer.Ordinal).ToArray())
            {
                var keys = new HashSet<(Identifier Registry, Identifier Entry)>();
                var entries = group.SelectMany(batch => batch.Entries).ToArray();
                var error = entries.FirstOrDefault(entry =>
                    !types.TryGetValue(entry.RegistryId, out var type) || type != entry.ValueType
                    || !keys.Add((entry.RegistryId, entry.EntryId)) || used.Contains((entry.RegistryId, entry.EntryId))
                    || !EntryIdentityMatches(entry, group.Key));
                var invalidInventory = group.Any(batch => batch.Entries.Any(entry => IsInventoryRegistry(entry.RegistryId) &&
                    (!InventoryEntryOwned(entry, batch) || entry.RegistryId != DigitalStorageRegistries.InventoryScope.EntryId &&
                        !group.Any(other => other.PluginUid == batch.PluginUid && other.Entries.Any(scope =>
                            scope.RegistryId == DigitalStorageRegistries.InventoryScope.EntryId && scope.EntryId == entry.EntryId)))));
                var terminalIds = entries.Where(entry => entry.RegistryId == DigitalStorageRegistries.UiTerminalActionGroup.EntryId
                    || entry.RegistryId == DigitalStorageRegistries.UiTerminalAction.EntryId).Select(entry => entry.EntryId);
                var invalidTerminalId = UiActionRegistrationValidator.InvalidId(terminalIds, group.Key);
                // A native item has one module bay, and binding entry ids do not name the item, so check it directly.
                var items = group.SelectMany(batch => batch.Values<ModuleBayBinding>(BindingRegistryId)).Select(binding => binding.NativeItemId).ToArray();
                if (invalidInventory)
                    Exclude(group.Key, new InvalidOperationException("Inventory capabilities must match a scope registered by the same plugin."));
                else if (invalidTerminalId.HasValue)
                    Exclude(group.Key, new InvalidOperationException("Terminal action and group ids must be unique and owned by the batch: " + invalidTerminalId));
                else if (error == null && (items.Distinct(StringComparer.Ordinal).Count() != items.Length || items.Any(boundItems.Contains)))
                    Exclude(group.Key, new InvalidOperationException("A native item has more than one module bay binding."));
                else if (error != null) Exclude(group.Key, new InvalidOperationException("Duplicate, unavailable, or inconsistent registry entry: " + error.EntryId));
                else
                {
                    used.UnionWith(keys);
                    boundItems.UnionWith(items);
                }
            }
            var live = Live(batches).ToArray();
            var definitions = live.SelectMany(batch => batch.Values<ModuleBayDefinition>(DefinitionRegistryId)).ToDictionary(value => value.Id);
            var providers = live.SelectMany(batch => batch.Values<IModuleBayProvider>(ProviderRegistryId)).Select(value => value.Id).ToHashSet();
            var groups = live.SelectMany(batch => batch.Entries)
                .Where(entry => entry.RegistryId == DigitalStorageRegistries.UiTerminalActionGroup.EntryId)
                .Select(entry => entry.EntryId).ToHashSet();
            foreach (var group in live.GroupBy(batch => batch.Owner, StringComparer.Ordinal))
            {
                var invalidBinding = group.SelectMany(batch => batch.Values<ModuleBayBinding>(BindingRegistryId)).FirstOrDefault(binding =>
                    !definitions.TryGetValue(binding.DefinitionId, out var definition) || !providers.Contains(binding.ProviderId)
                    || binding.MaximumStage.HasValue && binding.MaximumStage.Value >= definition.Stages.Count);
                if (invalidBinding != null)
                    Exclude(group.Key, new InvalidOperationException("Unresolved content reference in owner: " + group.Key));
                else
                {
                    var actions = group.SelectMany(batch => batch.Entries)
                        .Where(entry => entry.RegistryId == DigitalStorageRegistries.UiTerminalAction.EntryId)
                        .Select(entry => (UiActionDefinition)entry.Value);
                    if (UiActionRegistrationValidator.UnknownGroup(actions, groups) is { } unknownGroup)
                        Exclude(group.Key, new InvalidOperationException("Unknown terminal action group: " + unknownGroup));
                }
            }
        } while (previous != _invalidOwners.Count);
    }

    private static bool IsInventoryRegistry(Identifier id) => id == DigitalStorageRegistries.InventoryScope.EntryId ||
        id == DigitalStorageRegistries.InventoryTargetPolicy.EntryId || id == DigitalStorageRegistries.InventoryTransferPolicy.EntryId ||
        id == DigitalStorageRegistries.InventoryLedger.EntryId;

    private static bool InventoryEntryOwned(RegisterEvent.PendingEntry entry, Batch batch) => batch.PluginUid != null &&
        entry.EntryId.Namespace == batch.Owner && (entry.Value is not InventoryScope scope || scope.PluginUid == batch.PluginUid);

    /// <summary>
    /// Definitions and providers carry their own id, which must be their entry id. A customer becomes a game-wide
    /// catalog id, so one mod cannot register customers in another's namespace. Rules that change how every stored item
    /// behaves belong to the mod that contributes them, so one mod cannot speak for another.
    /// </summary>
    private static bool EntryIdentityMatches(RegisterEvent.PendingEntry entry, string owner) =>
        entry.RegistryId == Identifier.Parse(DefinitionRegistryId) ? entry.Value is ModuleBayDefinition definition && entry.EntryId == definition.Id
        : entry.RegistryId == Identifier.Parse(ProviderRegistryId) ? entry.Value is IModuleBayProvider provider && entry.EntryId == provider.Id
        : entry.RegistryId == Identifier.Parse(CustomerRegistryId) ? entry.Value is CustomerDefinition && entry.EntryId.Namespace == owner
        : entry.RegistryId == Identifier.Parse(VolatileFeatureRegistryId) ? entry.Value is VolatileItemFeature && entry.EntryId.Namespace == owner
        : entry.RegistryId == DigitalStorageRegistries.StoredScanScope.EntryId ? entry.Value is StoredScanScope && entry.EntryId.Namespace == owner
        : entry.RegistryId == DigitalStorageRegistries.StoredCycleAction.EntryId ? entry.Value is StoredCycleAction && entry.EntryId.Namespace == owner
        : entry.RegistryId == DigitalStorageRegistries.StoredCycleFlowRule.EntryId ? entry.Value is StoredCycleFlowRule && entry.EntryId.Namespace == owner
        : entry.RegistryId != Identifier.Parse(BindingRegistryId) || entry.Value is ModuleBayBinding;
}
