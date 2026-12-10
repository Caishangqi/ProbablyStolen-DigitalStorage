using ProbablyStolen.DigitalStorage.Api.Client;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Tests.Terminal;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.Controller;

[TestFixture]
public sealed class ControllerTerminalFeatureTests
{
    [Test]
    public void Registry_ShowsModulesOnTheViewAndOnlyBackOnTheModulePage()
    {
        var registry = ControllerTerminalFeature.CreateRegistry(new MemoryConfig(), _ => { },
            context => context.Commands.PushScreen(new TestScreen(ModulesFeature.ScreenId)));
        var left = new UiDockModel(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _ => { }), _ => { });
        var overView = TerminalFixtures.Context(ControllerTerminalFeature.TerminalName);
        var onModules = TerminalFixtures.ScreenContext(ModulesFeature.ScreenId, current: ControllerTerminalFeature.TerminalName);

        Assert.That(registry.DefaultTerminal.TerminalName, Is.EqualTo(ControllerTerminalFeature.TerminalName));
        Assert.That(Rail(left, overView, TerminalRailSide.Left).Entries.Select(button => button.Id), Is.EqualTo(new[] { ModulesFeature.ActionId }));
        Assert.That(Rail(left, overView, TerminalRailSide.Left).TitleKey, Is.EqualTo(StorageTerminalFeature.LeftDockTitleKey));
        Assert.That(Rail(left, onModules, TerminalRailSide.Left).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { ControllerTerminalFeature.ModulesBackActionId }));
        Assert.That(registry.FindDock(TerminalRailSide.Right), Is.Null, "The controller window reserves no right dock.");
    }
}
