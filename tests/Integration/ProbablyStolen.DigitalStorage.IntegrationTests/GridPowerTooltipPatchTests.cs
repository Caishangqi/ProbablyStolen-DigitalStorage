using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Mod.Patches;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class GridPowerTooltipPatchTests
{
    [TestCase(ControllerItem.ItemId)]
    [TestCase(DriveItem.ItemId)]
    [TestCase(TerminalItem.ItemId)]
    [TestCase(IoPortItem.ItemId)]
    [TestCase(IOBusDefinition.ImportItemId)]
    [TestCase(IOBusDefinition.ExportItemId)]
    public void NetworkMachine_ShowsGridEnergyInsteadOfItsOwnDrawAndBattery(string id)
    {
        var builder = new RichTextBuilder();

        Assert.That(GridPowerTooltipPatch.Prefix(builder, new GameItem(id)), Is.False);
        Assert.That(builder.Lines, Is.EqualTo(new[] { "module_bonus" }));
    }

    [TestCase("vanilla.machine")]
    [TestCase("digital_storage.cell_workbench")]
    public void OtherMachine_KeepsTheNativeEnergyLines(string id)
    {
        var builder = new RichTextBuilder();

        Assert.That(GridPowerTooltipPatch.Prefix(builder, new GameItem(id)), Is.True);
        Assert.That(builder.Lines, Is.Empty);
    }
}
