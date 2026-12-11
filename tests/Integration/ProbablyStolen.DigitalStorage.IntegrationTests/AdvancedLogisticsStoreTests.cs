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

        Assert.That(read.Status, Is.EqualTo(AdvancedLogisticsReadStatus.Missing));
        Assert.That(read.Config, Is.EqualTo(AdvancedLogisticsConfig.Empty));
    }

    [Test]
    public void Commit_WritesReadsBackAndWakesTheBusOnce()
    {
        var (store, changed) = NewStore();
        var bus = Bus(installed: true);

        Assert.That(store.TryCommit(bus, Ceiling), Is.True);
        Assert.That(store.TryCommit(bus, Ceiling), Is.True, "Committing the stored limits again changes nothing.");

        Assert.That(bus.state.GetTag(AdvancedLogisticsConfigStore.Tag).GetString(), Is.EqualTo(AdvancedLogisticsCodec.Encode(Ceiling)));
        Assert.That(store.Read(bus).Config, Is.EqualTo(Ceiling));
        Assert.That(changed, Is.EqualTo(new[] { bus }));
    }

    [Test]
    public void EmptyLimits_RemoveTheTag()
    {
        var (store, changed) = NewStore();
        var bus = Bus(installed: true);
        store.TryCommit(bus, Ceiling);

        Assert.That(store.TryCommit(bus, AdvancedLogisticsConfig.Empty), Is.True);

        Assert.That(bus.IsTag(AdvancedLogisticsConfigStore.Tag), Is.False);
        Assert.That(store.Read(bus).Status, Is.EqualTo(AdvancedLogisticsReadStatus.Missing));
        Assert.That(changed, Has.Count.EqualTo(2));
    }

    [Test]
    public void UnreadableText_IsKeptAndRefusesWrites()
    {
        var (store, changed) = NewStore();
        var bus = Bus(installed: true);
        bus.ModifyTag(AdvancedLogisticsConfigStore.Tag, tag => tag.SetString("v9").Enable());

        Assert.That(store.Read(bus).Status, Is.EqualTo(AdvancedLogisticsReadStatus.Unreadable));
        Assert.That(store.TryCommit(bus, Ceiling), Is.False);
        Assert.That(store.TryCommit(bus, AdvancedLogisticsConfig.Empty), Is.False);

        Assert.That(bus.GetTagReadonly(AdvancedLogisticsConfigStore.Tag).GetString(), Is.EqualTo("v9"));
        Assert.That(changed, Is.Empty);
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
        Assert.That(store.Read(bare).Config, Is.EqualTo(Ceiling));
    }

    [Test]
    public void Provider_BlocksEveryRuleOfUnreadableLimits()
    {
        var (store, _) = NewStore();
        var bus = Bus(installed: true);
        bus.ModifyTag(AdvancedLogisticsConfigStore.Tag, tag => tag.SetString("v1\nbroken").Enable());

        Assert.That(new AdvancedLogisticsPolicyProvider(store).PoliciesOf(bus).PolicyOf("any").IsBlocked, Is.True);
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
