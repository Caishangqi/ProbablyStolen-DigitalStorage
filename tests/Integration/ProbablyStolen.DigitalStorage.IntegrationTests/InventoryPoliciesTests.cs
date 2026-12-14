using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class InventoryPoliciesTests
{
    [Test]
    public void Classify_OverlappingProtectionDeniesBeforeEitherPolicyRuns()
    {
        var policies = new InventoryPolicies();
        var inventory = new GameGridInventory { Owner = new GameItem("machine") };
        var calls = 0;
        var target = new Policy(() => { calls++; return InventoryTargetDecision.Native; });
        InventoryPolicyFixture.Freeze(policies, batch =>
        {
            InventoryPolicyFixture.Register(batch, "type", new InventoryScope("first", inventoryTypeNames: new[]
            {
                typeof(GameGridInventory).FullName!
            }), () => target, watchStacks: true);
            InventoryPolicyFixture.Register(batch, "owner", new InventoryScope("second", owningItemIds: new[] { "machine" }), () => target);
        });
        policies.Activate("first", () => true);
        Assert.That(policies.Classify(inventory, InventoryUse.BusExport).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        policies.Activate("second", () => true);
        Assert.That(policies.Classify(inventory, InventoryUse.BusExport).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(policies.Classify(inventory, InventoryUse.BusExport).WatchesStacks, Is.False);
        Assert.That(calls, Is.Zero);
    }

    [Test]
    public void Classify_ManagedInputRequiresItsLedgerButNativePlacementDoesNot()
    {
        var policies = new InventoryPolicies();
        var inventory = new GameGridInventory();
        var target = new InventoryTarget(inventory, InventoryUse.BusImport);
        InventoryPolicyFixture.Freeze(policies, batch => InventoryPolicyFixture.Register(batch, "stock", new InventoryScope("stock",
            inventoryTypeNames: new[] { typeof(GameGridInventory).FullName! }, requiresLedger: true),
            () => new Policy(() => InventoryTargetDecision.Managed), () => target));
        policies.Activate("stock", () => true);
        Assert.That(policies.Classify(inventory, InventoryUse.BusImport).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(policies.Classify(inventory, InventoryUse.TerminalStore).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(policies.Classify(inventory, InventoryUse.BusExport).Decision, Is.EqualTo(InventoryTargetDecision.Managed));
    }

    [Test]
    public void Classify_TargetFaultWithdrawsActivationButKeepsProtection()
    {
        var policies = new InventoryPolicies();
        var calls = 0;
        string? reason = null;
        policies.Bind((_, code, _) => reason = code);
        InventoryPolicyFixture.Freeze(policies, batch => InventoryPolicyFixture.Register(batch, "stock", new InventoryScope("stock",
            inventoryTypeNames: new[] { typeof(GameGridInventory).FullName! }), () => new Policy(() =>
            {
                calls++;
                throw new InvalidOperationException();
            })));
        policies.Activate("stock", () => true);
        var inventory = new GameGridInventory();
        Assert.That(policies.Classify(inventory, InventoryUse.BusImport).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(reason, Is.EqualTo("inventory_target_policy_failed"));
        Assert.That(policies.Classify(inventory, InventoryUse.BusExport).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(calls, Is.EqualTo(1));
    }

    private sealed class Policy : IInventoryTargetPolicy
    {
        private readonly Func<InventoryTargetDecision> _decide;
        internal Policy(Func<InventoryTargetDecision> decide) => _decide = decide;
        public InventoryTargetDecision Classify(GameInventory inventory, InventoryUse use) => _decide();
    }
}
