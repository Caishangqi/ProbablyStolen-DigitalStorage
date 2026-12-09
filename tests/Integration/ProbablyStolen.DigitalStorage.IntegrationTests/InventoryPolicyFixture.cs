using System;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class InventoryPolicyFixture : IContentRegistrationBatch
{
    public RegistryRegistration Registries { get; }

    private InventoryPolicyFixture(RegistryManager manager) => Registries = new RegistryRegistration(manager);

    internal static void Freeze(InventoryPolicies policies, Action<IContentRegistrationBatch> register)
    {
        using var manager = new RegistryManager();
        var batch = new InventoryPolicyFixture(manager);
        manager.NewRegistry += e =>
        {
            e.Create(RegistryBuilder<InventoryScope>.Create(DigitalStorageRegistries.InventoryScope.EntryId));
            e.Create(RegistryBuilder<InventoryTargetPolicy>.Create(DigitalStorageRegistries.InventoryTargetPolicy.EntryId));
            e.Create(RegistryBuilder<InventoryTransferPolicy>.Create(DigitalStorageRegistries.InventoryTransferPolicy.EntryId));
            e.Create(RegistryBuilder<InventoryLedger>.Create(DigitalStorageRegistries.InventoryLedger.EntryId));
        };
        register(batch);
        manager.CreateRegistries();
        manager.RegisterEntries();
        manager.Freeze();
        // The in-memory registries live as long as this test's runtime catalog.
        var scopes = Copy(DigitalStorageRegistries.InventoryScope);
        policies.Freeze(scopes.Entries, Copy(DigitalStorageRegistries.InventoryTargetPolicy),
            Copy(DigitalStorageRegistries.InventoryTransferPolicy), Copy(DigitalStorageRegistries.InventoryLedger));

        Registry<T> Copy<T>(ResourceKey<Registry<T>> key)
        {
            var snapshot = new Registry<T>(key.EntryId);
            foreach (var (id, entry) in manager.Get<T>(key.EntryId).Entries) snapshot.Register(id, entry);
            snapshot.Freeze();
            return snapshot;
        }
    }

    internal static void Register(IContentRegistrationBatch batch, string path, InventoryScope scope,
        Func<IInventoryTargetPolicy>? target = null, Func<IInventoryTransferPolicy>? transfer = null,
        Func<IInventoryLedger>? ledger = null, string modId = "test")
    {
        DeferredRegister<InventoryScope>.Create(batch.Registries, DigitalStorageRegistries.InventoryScope, modId)
            .Register(path, () => scope);
        if (target != null)
            DeferredRegister<InventoryTargetPolicy>.Create(batch.Registries, DigitalStorageRegistries.InventoryTargetPolicy, modId)
                .Register(path, () => new InventoryTargetPolicy(target));
        if (transfer != null)
            DeferredRegister<InventoryTransferPolicy>.Create(batch.Registries, DigitalStorageRegistries.InventoryTransferPolicy, modId)
                .Register(path, () => new InventoryTransferPolicy(transfer));
        if (ledger != null)
            DeferredRegister<InventoryLedger>.Create(batch.Registries, DigitalStorageRegistries.InventoryLedger, modId)
                .Register(path, () => new InventoryLedger(ledger));
    }
}
