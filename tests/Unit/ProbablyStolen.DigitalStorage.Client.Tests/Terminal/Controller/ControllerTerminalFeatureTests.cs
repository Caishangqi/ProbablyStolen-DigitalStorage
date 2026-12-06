using ProbablyStolen.DigitalStorage.Api.Client;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.Controller;

[TestFixture]
public sealed class ControllerTerminalFeatureTests
{
    [Test]
    public void Registry_ShowsModulesOnTheViewAndOnlyBackOnTheModulePage()
    {
        var registry = ControllerTerminalFeature.CreateRegistry(new MemoryConfig(), _ => { }, _ => new object(),
            _ => new TestScreen(ModulesFeature.ScreenId));
        var left = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _ => { }), _ => { })
            .Find(TerminalRailSide.Left)!;
        var overView = TerminalFixtures.Context(ControllerTerminalFeature.TerminalName);
        var onModules = TerminalFixtures.ScreenContext(ModulesFeature.ScreenId, current: ControllerTerminalFeature.TerminalName);

        Assert.That(registry.DefaultTerminal.TerminalName, Is.EqualTo(ControllerTerminalFeature.TerminalName));
        Assert.That(left.GetButtons(overView).Select(button => button.Id), Is.EqualTo(new[] { ModulesFeature.ActionId }));
        Assert.That(left.TitleKey(overView), Is.EqualTo(StorageTerminalFeature.LeftDockTitleKey));
        Assert.That(left.GetButtons(onModules).Select(button => button.Id),
            Is.EqualTo(new[] { ControllerTerminalFeature.ModulesBackActionId }));
        Assert.That(registry.FindDock(TerminalRailSide.Right), Is.Null, "The controller window reserves no right dock.");
    }
}
