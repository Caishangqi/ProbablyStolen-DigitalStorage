using System.Runtime.CompilerServices;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

public sealed class HopperInterfaceTests
{
    [TestCase(0, 4)]
    [TestCase(1, 6)]
    [TestCase(2, 8)]
    [TestCase(3, 10)]
    [TestCase(4, 12)]
    [TestCase(5, 12)]
    public void EachEffectiveSlotModuleAddsTwoPairs(int modules, int pairs)
    {
        Assert.That(HopperInterfaceItem.ActivePairs(modules), Is.EqualTo(pairs));
        Assert.That(HopperInterfacePorts.BufferColumns(pairs), Is.EqualTo(8 + 2 * System.Math.Min(modules, 4)));
        Assert.That(HopperInterfacePorts.Rows, Is.EqualTo(10));
    }

    [TestCase(HopperHelper.INTAKE_TAG)]
    [TestCase(HopperHelper.OUTLET_TAG)]
    public void ReopeningAnExpansionRestoresRoutingAndKeepsExportOff(string role)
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
        HopperInterfacePorts.SetRoutingTags(state, role, true);
        Assert.That(state.IsTag(role), Is.True);
        Assert.That(state.IsTag(HopperInterfaceItem.EnabledTag), Is.False);
        Assert.That(state.GetTag(HopperHelper.FILTER_STRING).GetString(), Is.EqualTo("apple"));
        Assert.That(state.GetTag(HopperHelper.LINK_INT).GetInt(), Is.EqualTo(37));
        Assert.That(state.GetTag(HopperHelper.KEEP_INT).GetInt(), Is.EqualTo(3));
    }

    [TestCase(null, HopperHelper.FILTER_ALLOW, "apple", false)]
    [TestCase(false, HopperHelper.FILTER_ALLOW, "apple", false)]
    [TestCase(true, HopperHelper.FILTER_ALL, "apple", false)]
    [TestCase(true, HopperHelper.FILTER_BLOCK, "apple", false)]
    [TestCase(true, HopperHelper.FILTER_ALLOW, "", false)]
    [TestCase(true, HopperHelper.FILTER_ALLOW, "intake_hopper;outlet_hopper", false)]
    [TestCase(true, HopperHelper.FILTER_ALLOW, "apple;outlet_hopper", true)]
    public void ExportRequiresExplicitEnableAndANonemptyNativeAllowlist(bool? enabled, int mode, string list, bool exports)
    {
        var intake = (GameItemElement)RuntimeHelpers.GetUninitializedObject(typeof(GameItemElement));
        intake.modifiedState = new TagSystem();
        if (enabled.HasValue)
            intake.modifiedState.GetTag("digital_storage.hopper_interface.output_enabled").Enable().SetBool(enabled.Value);
        intake.modifiedState.GetTag(HopperHelper.FILTER_MODE_INT).Enable().SetInt(mode);
        intake.modifiedState.GetTag(HopperHelper.FILTER_STRING).Enable().SetString(list);
        var allowed = HopperInterfaceItem.ReadExportFilter(intake);
        if (exports) Assert.That(allowed, Is.EquivalentTo(new[] { "apple" }));
        else Assert.That(allowed, Is.Null);
    }
}
