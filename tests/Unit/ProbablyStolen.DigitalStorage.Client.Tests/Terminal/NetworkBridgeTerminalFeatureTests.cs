using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.NetworkBridge;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class NetworkBridgeTerminalFeatureTests
{
    [Test]
    public void UnlinkButton_IsOnTheRightDockOnlyWhileThereIsALinkToRemove()
    {
        var log = new List<string>();
        var platform = new FakePlatform { Linked = true };
        var registry = NetworkBridgeTerminalFeature.CreateRegistry(new MemoryConfig(), log.Add, platform);
        var docks = new UiDockModel(registry, new UniversalTerminalHandler(registry, new MemoryStore(), log.Add), log.Add);
        var context = Context(NetworkBridgeTerminalFeature.TerminalName);

        var button = Rail(docks, context, TerminalRailSide.Right).Entries.Single();
        Assert.That(button.Id, Is.EqualTo(NetworkBridgeTerminalFeature.UnlinkActionId));
        Assert.That(button.Appearance.IconKey, Is.EqualTo(SlotDockActions.ClearLinkIcon));
        Assert.That(registry.FindDock(TerminalRailSide.Left), Is.Null, "The bridge window reserves no left dock.");

        docks.Press(TerminalRailSide.Right, context, button.Id, false);
        Assert.That(platform.Linked, Is.False);
        Assert.That(Rail(docks, context, TerminalRailSide.Right).Entries, Is.Empty);
        Assert.That(log, Is.Empty);
    }

    private sealed class FakePlatform : INetworkBridgeTerminalPlatform
    {
        internal bool Linked { get; set; }

        public object CreateView(object window) => new();

        public bool CanUnlink(TerminalContext context) => Linked;

        public void Unlink(TerminalContext context) => Linked = false;
    }
}
