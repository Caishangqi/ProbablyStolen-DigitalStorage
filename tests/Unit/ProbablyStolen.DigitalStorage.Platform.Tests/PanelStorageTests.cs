using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

internal sealed class PanelStorageTests
{
    // Shop Assist wraps the module panel to add its own button.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void ModuleBay_IsFoundHoweverOftenItsPanelContentIsWrapped(int wrappers)
    {
        var battery = Native<GameSlotInventory>();
        var bay = Native<GameGridInventory>();
        bay.identifier = "bay";
        var machine = Machine(("power", Intake(battery)), ("module", Wrap(Intake(bay), wrappers)));

        Assert.That(MachineHelper.GetModuleInv(machine), Is.SameAs(bay));
        Assert.That(MachineHelper.GetBatterySlot(machine), Is.SameAs(battery));
        Assert.That(PanelStorage.Find<GameGridInventory>(machine, "module", "bay"), Is.SameAs(bay));
    }

    [Test]
    public void Find_ReturnsNullForAnotherRoleIdentifierTypeOrItem()
    {
        var bay = Native<GameGridInventory>();
        bay.identifier = "bay";
        var machine = Machine(("module", Intake(bay)));

        Assert.That(PanelStorage.Find<GameGridInventory>(machine, "power", "bay"), Is.Null);
        Assert.That(PanelStorage.Find<GameGridInventory>(machine, "module", "other"), Is.Null);
        Assert.That(PanelStorage.Find<GameSlotInventory>(machine, "module", "bay"), Is.Null);
        Assert.That(PanelStorage.Find<GameGridInventory>(Native<GameItemElement>(), "module", "bay"), Is.Null);
    }

    private static GameItem Machine(params (string Role, PixelElement Content)[] contents)
    {
        var panels = new List<MachineryPanel>();
        foreach (var (role, content) in contents)
        {
            var panel = Native<MachineryPanel>();
            panel.role = role;
            SetProperty(panel, nameof(MachineryPanel.content), content);
            panels.Add(panel);
        }

        var row = Native<MachineryPanelRow>();
        Set(row, "panels", panels);
        var window = Native<PixelWindow>();
        SetProperty(window, nameof(PixelWindow.childElement), row);
        GameItem machine = Native<GameItemElement>();
        typeof(GameItem).GetProperty(nameof(GameItem.contentWindow))!.SetValue(machine, window);
        return machine;
    }

    private static PixelElement Intake(PixelElement inventory)
    {
        var intake = Native<MachineryIntake>();
        SetProperty(intake, nameof(MachineryIntake.content), inventory);
        return intake;
    }

    private static PixelElement Wrap(PixelElement content, int wrappers)
    {
        for (var index = 0; index < wrappers; index++)
        {
            var stack = Native<MachineryStack>();
            Set(stack, "children", new List<PixelElement> { content, Native<MachineryButton>() });
            content = stack;
        }

        return content;
    }

    private static T Native<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void Set<T>(T target, string field, object value) =>
        typeof(T).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static void SetProperty<T>(T target, string property, object value) =>
        typeof(T).GetProperty(property)!.SetValue(target, value);
}
