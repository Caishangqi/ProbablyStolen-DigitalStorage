using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class InventoryContentRegistriesTests
{
    [TestCase("test", "stock", "plugin", true)]
    [TestCase("test", "wrong-path", "plugin", false)]
    [TestCase("test", "stock", "other-plugin", false)]
    [TestCase("test", "stock", null, false)]
    [TestCase("other-mod", "stock", "plugin", false)]
    public void StackWatch_RequiresAnOwnedSameKeyScopeFromTheSamePlugin(string modId, string path, string? pluginUid, bool accepted)
    {
        using var stagedScope = new RegistryManager();
        using var stagedWatch = new RegistryManager();
        var scope = InventoryPolicyFixture.Stage(stagedScope, batch => InventoryPolicyFixture.Register(batch, "stock",
            new InventoryScope("plugin", owningItemIds: new[] { "machine" })));
        var marker = InventoryPolicyFixture.Stage(stagedWatch, batch => InventoryPolicyFixture.RegisterStackWatch(batch, modId, path));
        var batches = new (string? PluginUid, IReadOnlyList<RegisterEvent.PendingEntry> Entries)[] { ("plugin", scope), (pluginUid, marker) };

        Assert.That(DigitalStorageRegistries.InventoryStackWatch.EntryId.ToString(), Is.EqualTo("digital_storage:inventory_stack_watch"));
        Assert.That(InventoryContentRegistries.HasValidScopes("test", batches), Is.EqualTo(accepted));
    }
}
