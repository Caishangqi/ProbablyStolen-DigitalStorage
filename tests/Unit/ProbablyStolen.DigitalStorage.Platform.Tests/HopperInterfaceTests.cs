using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

public sealed class HopperInterfaceTests
{
    [Test]
    public void PortSyncIgnoresNestedCallbacksAndRetriesFailedRestoration()
    {
        var sync = new PortSync();
        var attempts = 0;
        var reports = 0;
        void Restore()
        {
            attempts++;
            sync.Run(() => Assert.Fail("Reentered restoration"), _ => Assert.Fail());
            if (attempts < 3) throw new System.InvalidOperationException("Cannot restore yet");
        }
        for (var i = 0; i < 4; i++)
        {
            sync.Run(Restore, _ => reports++);
            Assert.That(sync.Ready, Is.EqualTo(i >= 2));
        }
        Assert.That(attempts, Is.EqualTo(3));
        Assert.That(reports, Is.EqualTo(1));
    }

    [Test]
    public void FourLivePairsKeepTheOriginalExpansionSaveIndices()
    {
        Assert.That(HopperInterfacePorts.PairCount, Is.EqualTo(4));
        Assert.That(HopperInterfacePorts.BufferColumns, Is.EqualTo(8));
        Assert.That(HopperInterfacePorts.Rows, Is.EqualTo(10));
        Assert.That(Enumerable.Range(0, 6).Select(HopperInterfacePorts.FirstLegacySlot),
            Is.EqualTo(new[] { 0, 4, 6, 8, 10, 12 }));
    }

    [TestCase(HopperHelper.INTAKE_TAG)]
    [TestCase(HopperHelper.OUTLET_TAG)]
    public void RetiringASavedPortDisablesRoutingAndPreservesItsNativeSettings(string role)
    {
        var state = new TagSystem();
        state.GetTag(HopperHelper.FILTER_STRING).Enable().SetString("apple");
        state.GetTag(HopperHelper.LINK_INT).Enable().SetInt(37);
        state.GetTag(HopperHelper.KEEP_INT).Enable().SetInt(3);
        HopperInterfacePorts.SetRoutingTags(state, role, true);
        if (role == HopperHelper.INTAKE_TAG)
            state.GetTag(HopperInterfaceItem.EnabledTag).Enable().SetBool(true);
        HopperInterfacePorts.SetRoutingTags(state, role, false);
        Assert.That(state.IsTag(role), Is.False);
        Assert.That(state.IsTag(HopperInterfaceItem.EnabledTag), Is.False);
        Assert.That(state.GetTag(HopperHelper.FILTER_STRING).GetString(), Is.EqualTo("apple"));
        Assert.That(state.GetTag(HopperHelper.LINK_INT).GetInt(), Is.EqualTo(37));
        Assert.That(state.GetTag(HopperHelper.KEEP_INT).GetInt(), Is.EqualTo(3));
    }

    [Test]
    public void ManualRunDispatchesTheRegisteredIntakeOnlyOnceUnderTheNativeGuard()
    {
        var slot = (GameSlotInventory)RuntimeHelpers.GetUninitializedObject(typeof(GameSlotInventory));
        var intake = (GameItemElement)RuntimeHelpers.GetUninitializedObject(typeof(GameItemElement));
        intake.parentInventory = slot;
        typeof(GameSlotInventory).GetField("currentItem", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(slot, intake);
        var busy = false;
        Assert.That(HopperInterfaceRoutes.TryRun(intake, ref busy, out _), Is.False);
        var calls = 0;
        HopperInterfaceRoutes.Register(slot, item =>
        {
            calls++;
            Assert.That(busy, Is.True);
            Assert.That(HopperInterfaceRoutes.TryRun(item, ref busy, out var nested), Is.True);
            Assert.That(nested, Is.Zero);
            return 7;
        });
        Assert.That(HopperInterfaceRoutes.TryRun(intake, ref busy, out var moved), Is.True);
        Assert.That(moved, Is.EqualTo(7));
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(busy, Is.False);
    }

    [TestCase(null, HopperHelper.FILTER_ALL, "", "")]
    [TestCase(false, HopperHelper.FILTER_ALL, "", "")]
    [TestCase(false, HopperHelper.FILTER_ALLOW, "apple", "")]
    [TestCase(false, HopperHelper.FILTER_BLOCK, "", "")]
    [TestCase(true, HopperHelper.FILTER_ALL, "apple", "apple;pear")]
    [TestCase(true, HopperHelper.FILTER_BLOCK, "", "apple;pear")]
    [TestCase(true, HopperHelper.FILTER_BLOCK, "apple;intake_hopper", "pear")]
    [TestCase(true, HopperHelper.FILTER_ALLOW, "", "")]
    [TestCase(true, HopperHelper.FILTER_ALLOW, "intake_hopper;outlet_hopper", "")]
    [TestCase(true, HopperHelper.FILTER_ALLOW, "apple;outlet_hopper", "apple")]
    public void OutputSwitchAndNativeFilterSelectCargo(bool? enabled, int mode, string list, string expected)
    {
        var intake = (GameItemElement)RuntimeHelpers.GetUninitializedObject(typeof(GameItemElement));
        intake.modifiedState = new TagSystem();
        if (enabled.HasValue)
            intake.modifiedState.GetTag("digital_storage.hopper_interface.output_enabled").Enable().SetBool(enabled.Value);
        intake.modifiedState.GetTag(HopperHelper.FILTER_MODE_INT).Enable().SetInt(mode);
        intake.modifiedState.GetTag(HopperHelper.FILTER_STRING).Enable().SetString(list);
        var matches = HopperInterfaceItem.ReadExportFilter(intake);
        var stock = new[] { "apple", "pear", HopperHelper.INTAKE_ID, HopperHelper.OUTLET_ID };
        Assert.That(string.Join(";", stock.Where(id => matches?.Invoke(id) == true)), Is.EqualTo(expected));
    }
}
