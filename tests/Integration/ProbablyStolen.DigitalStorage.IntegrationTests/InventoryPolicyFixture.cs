using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class InventoryPolicyFixture : IContentRegistrationBatch
{
    public RegistryRegistration Registries { get; }

    private InventoryPolicyFixture(RegistryManager manager) => Registries = new RegistryRegistration(manager);

    internal static void Freeze(InventoryPolicies policies, Action<IContentRegistrationBatch> register,
        string owner = "test", string? pluginUid = null)
    {
        using var staged = new RegistryManager();
        var declarations = InventoryContentRegistries.Declarations().ToArray();
        var entries = Stage(staged, register);
        if (pluginUid != null)
            Assert.That(InventoryContentRegistries.HasValidScopes(owner, new[] { (PluginUid: (string?)pluginUid, Entries: entries) }), Is.True);

        // These frozen registries live as long as this test's runtime catalog.
        var published = new RegistryManager();
        published.PublishStaged(declarations, entries);
        InventoryContentRegistries.Freeze(published, policies, published.Get<InventoryScope>(DigitalStorageRegistries.InventoryScope.EntryId).Entries);
    }

    internal static IReadOnlyList<RegisterEvent.PendingEntry> Stage(RegistryManager manager,
        Action<IContentRegistrationBatch> register)
    {
        var batch = new InventoryPolicyFixture(manager);
        register(batch);
        batch.Registries.Close();
        manager.StageDeclarations();
        return manager.StageEntries(InventoryContentRegistries.Declarations().ToDictionary(entry => entry.Id, entry => entry.ValueType));
    }

    internal static void Register(IContentRegistrationBatch batch, string path, InventoryScope scope,
        Func<IInventoryTargetPolicy>? target = null, Func<IInventoryTransferPolicy>? transfer = null,
        Func<IInventoryLedger>? ledger = null, string modId = "test", bool watchStacks = false)
    {
        DeferredRegister<InventoryScope>.Create(batch.Registries, DigitalStorageRegistries.InventoryScope, modId)
            .Register(path, () => scope);
        if (watchStacks) RegisterStackWatch(batch, modId, path);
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
    internal static void RegisterStackWatch(IContentRegistrationBatch batch, string modId, string path) =>
        DeferredRegister<InventoryStackWatch>.Create(batch.Registries, DigitalStorageRegistries.InventoryStackWatch, modId)
            .Register(path, () => new InventoryStackWatch());
}
