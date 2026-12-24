using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class AdvancedLogisticsStoreTests
{
    private static readonly AdvancedLogisticsConfig Ceiling =
        AdvancedLogisticsConfig.Of(new[] { new AdvancedLogisticsNode("r", targetCeiling: QuantityLimit.Of(5)) });

    // The rule "r" with a target ceiling of 5, as versions up to 1.4.7 saved it.
    private const string PreviousText = "v1\nrule\tcg==\t-\t5\t-\t-";

    private static (AdvancedLogisticsConfigStore Store, List<GameItem> Changed) NewStore()
    {
        var changed = new List<GameItem>();
        return (new AdvancedLogisticsConfigStore(changed.Add), changed);
    }

    private static GameItem Bus(bool installed)
    {
        var bus = new GameItem("digital_storage.import_bus");
        if (!installed) return bus;
        var modules = new GameGridInventory();
        modules.Place(new GameItem(AdvancedLogisticsPolicyProvider.ModuleId));
        bus.ModuleInventory = modules;
        return bus;
    }

    [Test]
    public void BusWithoutTag_ReadsAsNoLimits()
    {
        var (store, _) = NewStore();

        var read = store.Read(Bus(installed: true));

        Assert.That(read, Is.EqualTo(AdvancedLogisticsConfig.Empty));
    }

    [Test]
    public void Commit_WritesReadsBackAndWakesTheBusOnce()
    {
        var (store, changed) = NewStore();
        var bus = Bus(installed: true);

        Assert.That(store.TryCommit(bus, Ceiling), Is.True);
        Assert.That(store.TryCommit(bus, Ceiling), Is.True, "Committing the stored limits again changes nothing.");

        Assert.That(bus.state.GetTag(AdvancedLogisticsConfigStore.Tag).GetString(), Is.EqualTo(AdvancedLogisticsCodec.Encode(Ceiling)));
        Assert.That(store.Read(bus), Is.EqualTo(Ceiling));
        Assert.That(changed, Is.EqualTo(new[] { bus }));
    }

    [Test]
    public void EmptyLimits_KeepTheTagSoEarlierLimitsDoNotReturn()
    {
        var (store, changed) = NewStore();
        var bus = Bus(installed: true);
        bus.ModifyTag(AdvancedLogisticsConfigStore.PreviousTag, tag => tag.SetString(PreviousText).Enable());
        Assert.That(store.Read(bus).Count, Is.EqualTo(1), "limits of an earlier version are read");

        Assert.That(store.TryCommit(bus, AdvancedLogisticsConfig.Empty), Is.True);

        Assert.That(store.Read(bus), Is.EqualTo(AdvancedLogisticsConfig.Empty));
        Assert.That(bus.GetTagReadonly(AdvancedLogisticsConfigStore.PreviousTag).GetString(), Is.EqualTo(PreviousText));
        Assert.That(changed, Has.Count.EqualTo(1));
    }

    [Test]
    public void UnreadableRecord_IsKeptAndBlocksOnlyItsOwnRule()
    {
        var (store, _) = NewStore();
        var bus = Bus(installed: true);
        var both = Ceiling.With(new AdvancedLogisticsNode("other", sourceFloor: QuantityLimit.Of(2)));
        var lines = AdvancedLogisticsCodec.Encode(both).Split('\n');
        var damaged = System.Array.FindIndex(lines, line => line.StartsWith("cg==\t", System.StringComparison.Ordinal));
        lines[damaged] = "cg==\titem.limits\t9\tfrom-a-later-version";
        bus.ModifyTag(AdvancedLogisticsConfigStore.Tag, tag => tag.SetString(string.Join("\n", lines)).Enable());

        var read = store.Read(bus);
        var policies = new AdvancedLogisticsPolicyProvider(store).PoliciesOf(bus);
        Assert.That(read.IsUnread("r"), Is.True);
        Assert.That(policies.PolicyOf("r").IsBlocked, Is.True);
        Assert.That(policies.PolicyOf("other").IsBlocked, Is.False);

        Assert.That(store.TryCommit(bus, read.With(new AdvancedLogisticsNode("other", targetCeiling: QuantityLimit.Of(9)))), Is.True);
        Assert.That(bus.GetTagReadonly(AdvancedLogisticsConfigStore.Tag).GetString(), Does.Contain(lines[damaged]));
    }

    [Test]
    public void Provider_AppliesLimitsOnlyWhileTheModuleIsInstalled()
    {
        var (store, _) = NewStore();
        var provider = new AdvancedLogisticsPolicyProvider(store);
        var installed = Bus(installed: true);
        var bare = Bus(installed: false);
        store.TryCommit(installed, Ceiling);
        store.TryCommit(bare, Ceiling);

        Assert.That(provider.PoliciesOf(installed).PolicyOf("r").TargetCeiling, Is.EqualTo(5));
        Assert.That(provider.PoliciesOf(bare).PolicyOf("r"), Is.EqualTo(BusQuantityPolicy.Unlimited), "Stored limits stay but do not apply.");
        Assert.That(store.Read(bare), Is.EqualTo(Ceiling));
    }

    [Test]
    public void Facade_CountsRootUnitsOfOneItemIdInANativeGrid()
    {
        var grid = new GameGridInventory();
        grid.Place(new GameItem("apple") { unitCount = 3 });
        grid.Place(new GameItem("apple") { unitCount = 2 });
        grid.Place(new GameItem("pear") { unitCount = 7 });

        var facade = new ExternalStorageFacade(new InventoryPolicies(), Log());

        Assert.That(facade.UnitsOf(grid, "apple"), Is.EqualTo(5));
        Assert.That(facade.UnitsOf(grid, "plum"), Is.EqualTo(0));
    }

    private static CategoryLog Log()
    {
        var categories = new LogCategories();
        var category = categories.Register("log_bus_test", null, "bus test", LogVerbosity.Warning, true);
        categories.Freeze();
        return new CategoryLog(new DiagnosticLogger(categories, _ => new LogCategorySettings(true, LogVerbosity.Warning),
            (_, line) => Assert.Fail(line)), category);
    }
}
