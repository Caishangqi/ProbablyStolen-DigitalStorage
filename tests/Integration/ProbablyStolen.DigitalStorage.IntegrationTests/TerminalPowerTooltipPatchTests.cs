using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Mod.Patches;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class TerminalPowerTooltipPatchTests
{
    [Test]
    public void Prefix_Terminal_SkipsNativeBatteryWarning() =>
        Assert.That(TerminalPowerTooltipPatch.Prefix(new GameItem(TerminalItem.ItemId)), Is.False);

    [TestCase(ControllerItem.ItemId)]
    [TestCase(DriveItem.ItemId)]
    [TestCase("vanilla.machine")]
    public void Prefix_OtherMachines_KeepNativeBatteryWarning(string id) =>
        Assert.That(TerminalPowerTooltipPatch.Prefix(new GameItem(id)), Is.True);
}
