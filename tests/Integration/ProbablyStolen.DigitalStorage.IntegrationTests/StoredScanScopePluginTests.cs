using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Compat.AgriExpansion;
using ProbablyStolen.DigitalStorage.Compat.BiggerModuleSpace;
using ProbablyStolen.DigitalStorage.Compat.BrewingExpansion;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class StoredScanScopePluginTests
{
    [Test]
    public void BrewingExpansion_DeclaresItsMachineConnectionScans()
    {
        var scopes = Register(new BrewingExpansionPlugin());

        Assert.That(scopes.Keys, Is.EqualTo(new[]
        {
            "brewing_expansion:machine_connections_owned", "brewing_expansion:transfer_cable_use"
        }));
        Assert.That(scopes["brewing_expansion:transfer_cable_use"].Target, Is.EqualTo("BrewingExpansion.Formal.TransferCable.Use"));
        Assert.That(scopes.Values.Select(scope => scope.Kind), Is.All.EqualTo(StoredScanKind.Simulation));
    }

    [Test]
    public void AgriExpansion_DeclaresEveryAuditedScan()
    {
        var scopes = Register(new AgriExpansionPlugin());

        Assert.That(scopes, Has.Count.EqualTo(19));
        Assert.That(scopes.Keys, Is.All.StartsWith("agri_expansion:"));
        Assert.That(scopes.Values.Select(scope => scope.Target), Is.All.StartsWith("AgriExpansion."));
        Assert.That(scopes.Values.Select(scope => scope.Target), Is.Unique);
        Assert.That(scopes["agri_expansion:delivery_machine_view_refresh"].Target, Is.EqualTo("AgriExpansion.AgriDeliveryMachine+View.Refresh"));
        Assert.That(scopes.Values.Select(scope => scope.Kind), Is.All.EqualTo(StoredScanKind.Simulation));
    }

    [Test]
    public void BiggerModuleSpace_DeclaresItsBayReapply()
    {
        var scopes = Register(new BiggerModuleSpacePlugin());

        Assert.That(scopes.Keys, Is.EqualTo(new[] { "sdjybn.biggermodulespace:reapply_to_placed_machines" }));
        Assert.That(scopes.Values.Single().Kind, Is.EqualTo(StoredScanKind.Simulation));
    }

    [Test]
    public void Declarations_WithoutTheirMod_ResolveToNothing()
    {
        var scopes = Register(new BrewingExpansionPlugin())
            .Concat(Register(new AgriExpansionPlugin()))
            .Concat(Register(new BiggerModuleSpacePlugin()));

        Assert.That(scopes.Select(scope => scope.Value.Resolve()), Is.All.Null);
    }

    private static SortedDictionary<string, StoredScanScope> Register(IntegrationPlugin plugin)
    {
        using var manager = new RegistryManager();
        var registryId = DigitalStorageRegistries.StoredScanScope.EntryId;
        manager.NewRegistry += e => e.Create<StoredScanScope>(registryId);
        plugin.RegisterContent(new Batch(new RegistryRegistration(manager)));
        manager.CreateRegistries();
        manager.RegisterEntries();
        var scopes = new SortedDictionary<string, StoredScanScope>(System.StringComparer.Ordinal);
        foreach (var entry in manager.Get<StoredScanScope>(registryId).Entries) scopes.Add(entry.Key.ToString(), entry.Value);
        return scopes;
    }

    private sealed class Batch : IContentRegistrationBatch
    {
        internal Batch(RegistryRegistration registries) => Registries = registries;

        public RegistryRegistration Registries { get; }
    }
}
