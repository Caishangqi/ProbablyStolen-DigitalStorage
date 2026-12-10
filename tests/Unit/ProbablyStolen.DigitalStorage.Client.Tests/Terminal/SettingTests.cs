using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class SettingTests
{
    [Test]
    public void Setting_RejectsEmptyOrRepeatedValues()
    {
        Assert.Throws<ArgumentException>(new Action(() => { _ = new Setting<Shade>("s", Array.Empty<Shade>(), _ => Appearance); }));
        Assert.Throws<ArgumentException>(new Action(() => { _ = new Setting<Shade>("s", new[] { Shade.Light, Shade.Light }, _ => Appearance); }));
        Assert.Throws<ArgumentException>(new Action(() => { _ = new Setting<Shade>("", new[] { Shade.Light }, _ => Appearance); }));
    }

    [Test]
    public void NextValue_CyclesForwardAndBackwardWithWrap()
    {
        var setting = ShadeSetting();

        Assert.That(setting.NextValue(Shade.Light, backwards: false), Is.EqualTo(Shade.Medium));
        Assert.That(setting.NextValue(Shade.Light, backwards: true), Is.EqualTo(Shade.Dark));
        Assert.That(setting.NextValue(Shade.Dark, backwards: false), Is.EqualTo(Shade.Light));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void NextValue_ValueOutsideTheSettingStartsFromTheFirstValue(bool backwards)
    {
        var setting = new Setting<Shade>("two", new[] { Shade.Medium, Shade.Dark }, _ => Appearance);

        Assert.That(setting.NextValue(Shade.Light, backwards), Is.EqualTo(Shade.Medium));
    }

    [Test]
    public void RailSetting_PressWritesThenNotifies()
    {
        var config = new MemoryConfig();
        var commands = new RecordingCommands();
        var setting = ShadeSetting();
        var registry = Registry(config);
        registry.AddTerminal(Storage());
        registry.AddSetting(setting, 0, UiActionPlacement.Rail(TerminalRailSide.Left), UiActionScope.AllViews);
        registry.Freeze();
        var docks = DockModel(registry);
        var context = Context(commands: commands);

        docks.Press(TerminalRailSide.Left, context, setting.Name, backwards: false);

        Assert.That(config.GetSetting(setting), Is.EqualTo(Shade.Medium));
        Assert.That(config.Writes, Is.EqualTo(1));
        Assert.That(commands.Calls, Is.EqualTo(new[] { "setting:shade" }));
        Assert.That(Rail(docks, context, TerminalRailSide.Left).Entries.Single().Appearance.IconKey, Is.EqualTo("shade_medium"));
    }
}
