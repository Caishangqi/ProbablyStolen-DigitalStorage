using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.KeepOpen;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

public sealed class KeepOpenFeatureTests
{
    [Test]
    public void Register_UsesSharedPreferenceForRailAppearanceAndFinalBackGuard()
    {
        var registry = Registry();
        registry.AddTerminal(Storage());
        var preference = false;
        KeepOpenFeature.Register(registry, () => preference, value => preference = value);
        registry.Freeze();
        var docks = DockModel(registry);

        var button = registry.Actions.Single(entry => entry.Id == KeepOpenFeature.ActionId);
        Assert.That(button.Scope, Is.EqualTo(UiActionScope.AllViews));
        Assert.That(button.Target.GroupId, Is.Null);
        Assert.That(Rail(docks, Context(), TerminalRailSide.Left).Entries.Single(item => item.Id == button.Id).Appearance.IconKey, Is.EqualTo("button_keep_open_off"));
        Assert.That(registry.AllowsFinalBackClose(), Is.True);

        docks.Press(TerminalRailSide.Left, Context(), button.Id, backwards: false);
        Assert.That(preference, Is.True);
        Assert.That(Rail(docks, Context(), TerminalRailSide.Left).Entries.Single(item => item.Id == button.Id).Appearance.IconKey, Is.EqualTo("button_keep_open_on"));
        Assert.That(registry.AllowsFinalBackClose(), Is.False);

        docks.Press(TerminalRailSide.Left, Context(), button.Id, backwards: false);
        Assert.That(preference, Is.False);
        Assert.That(registry.AllowsFinalBackClose(), Is.True);
    }

    [Test]
    public void Register_OnlyAddsTheGuardToTheStorageTerminalRegistry()
    {
        var storageRegistry = Registry();
        storageRegistry.AddTerminal(Storage());
        KeepOpenFeature.Register(storageRegistry, () => true, _ => { });
        storageRegistry.Freeze();

        var partitionRegistry = new TerminalRegistry(new MemoryConfig(), _ => { }, "partition");
        partitionRegistry.AddTerminal(View("partition"));
        partitionRegistry.Freeze();

        Assert.That(storageRegistry.AllowsFinalBackClose(), Is.False);
        Assert.That(partitionRegistry.AllowsFinalBackClose(), Is.True);
        Assert.That(partitionRegistry.Actions, Is.Empty);
    }

    [Test]
    public void Register_RejectsInvalidDependencies()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _ => { });
        Assert.Throws<ArgumentNullException>(new Action(() => KeepOpenFeature.Register(registry, null!, _ => { })));
        Assert.Throws<ArgumentNullException>(new Action(() => KeepOpenFeature.Register(registry, () => false, null!)));
    }
}
