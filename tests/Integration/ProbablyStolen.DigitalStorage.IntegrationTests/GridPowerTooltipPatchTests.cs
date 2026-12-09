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
    public void NetworkMachine_UsesGridStatusInsteadOfTheLocalBatteryWarning(string id) =>
        Assert.That(GridPowerTooltipPatch.Prefix(new GameItem(id)), Is.False);

    [TestCase("vanilla.machine")]
    [TestCase("digital_storage.cell_workbench")]
    public void OtherMachine_KeepsTheNativeBatteryWarning(string id) =>
        Assert.That(GridPowerTooltipPatch.Prefix(new GameItem(id)), Is.True);
}
