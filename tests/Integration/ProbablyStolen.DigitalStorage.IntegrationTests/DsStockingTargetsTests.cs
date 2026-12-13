using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Compat.DsStocking;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class DsStockingTargetsTests
{
    private static IReadOnlyList<MethodInfo> StockerOverloads() => AccessTools.GetDeclaredMethods(typeof(global::DsStocking.StockerOverloads));

    [TestCase(8)]
    [TestCase(9)]
    public void PutUp_SelectsTheUniqueSupportedShapeAmongOverloads(int arity)
    {
        var methods = StockerOverloads().Where(method => method.GetParameters().Length == arity).ToArray();

        var target = DsStockingTargets.PutUp(methods);

        Assert.That(target, Is.Not.Null);
        Assert.That(target!.GetParameters()[4].ParameterType, Is.EqualTo(typeof(long)));
        Assert.That(target.GetParameters()[arity - 1].IsOut, Is.True);
    }

    [Test]
    public void PutUp_RejectsAmbiguityAndChangedShapes()
    {
        var methods = StockerOverloads();
        var changed = methods.Where(method => method.GetParameters()[4].ParameterType == typeof(int) ||
            !method.GetParameters().Last().IsOut).ToArray();

        Assert.That(DsStockingTargets.PutUp(methods), Is.Null);
        Assert.That(changed, Has.Length.EqualTo(2));
        Assert.That(DsStockingTargets.PutUp(changed), Is.Null);
    }

    [Test]
    public void TransferCall_RejectsARetainedOverloadWhenTheRunCallsADifferentOne()
    {
        var methods = StockerOverloads().Where(method => method.GetParameters().Length == 8).ToArray();
        var target = DsStockingTargets.PutUp(methods)!;
        var other = methods.Single(method => !method.Equals(target));
        var expected = new KeyValuePair<OpCode, object>(OpCodes.Call, target);
        var changed = new KeyValuePair<OpCode, object>(OpCodes.Call, other);

        Assert.That(DsStockingTargets.CallsExpectedOverload(new[] { expected }, target), Is.True);
        Assert.That(DsStockingTargets.CallsExpectedOverload(new[] { changed }, target), Is.False);
        Assert.That(DsStockingTargets.CallsExpectedOverload(new[] { expected, changed }, target), Is.False);
    }

    [Test]
    public void Collect_RequiresTheExactConstructedCandidateList()
    {
        var methods = DsStockingTargets.SourcesMethods();
        var found = DsStockingTargets.FoundConstructor()!.DeclaringType!;

        Assert.That(DsStockingTargets.Collect(methods, found)?.ReturnType.GetGenericArguments()[0], Is.EqualTo(found));
        Assert.That(DsStockingTargets.Collect(methods, typeof(GameItem)), Is.Null);
    }

    [Test]
    public void MerchantWaterCandidates_ResolvesTheExactCandidateBuilderShape()
    {
        var methods = DsStockingTargets.StockerMethods();
        var candidate = typeof(global::DsStocking.Stocker.Candidate);

        var target = DsStockingTargets.MerchantWaterCandidates(methods, candidate);

        Assert.That(target, Is.Not.Null);
        Assert.That(DsStockingTargets.MerchantWaterCandidates(methods, typeof(global::DsStocking.Found)), Is.Null);
    }

    [Test]
    public void PurchaseScan_RecognizesRefillHelpersOnlyAfterWaterPreparationAndPlacement()
    {
        var stocker = DsStockingTargets.StockerMethods();
        var collect = DsStockingTargets.Collect(DsStockingTargets.SourcesMethods(), typeof(global::DsStocking.Found))!;
        var putUp = DsStockingTargets.PutUp(stocker)!;
        var water = AccessTools.Method(typeof(global::DsStocking.WaterChain), nameof(global::DsStocking.WaterChain.TryPrepare))!;
        var helper = DsStockingTargets.MerchantWaterCandidates(stocker, typeof(global::DsStocking.Stocker.Candidate))!;
        var helperCalls = new[] { collect };

        var expected = new[] { collect, putUp, water, helper };
        Assert.That(DsStockingTargets.TryPurchaseScan(expected, collect, putUp, helper, helperCalls,
            out var scan, out var waterTarget), Is.True);
        Assert.That(scan, Is.Zero);
        Assert.That(waterTarget, Is.EqualTo(water));

        foreach (var invalid in new[]
        {
            new[] { collect, water, putUp, helper },
            new[] { collect, putUp, helper, water },
            new[] { collect, putUp, water, helper, collect }
        })
        {
            Assert.That(DsStockingTargets.TryPurchaseScan(invalid, collect, putUp, helper, helperCalls,
                out _, out _), Is.False);
        }

        Assert.That(DsStockingTargets.TryPurchaseScan(expected, collect, putUp, helper,
            Array.Empty<MethodInfo>(), out _, out _), Is.False);
        Assert.That(DsStockingTargets.TryPurchaseScan(expected, collect, putUp, helper,
            new[] { collect, collect }, out _, out _), Is.False);
    }

    [Test]
    public void Barter_AbsentIsOptionalButAssignableParametersDoNotMatch()
    {
        var methods = DsStockingTargets.StockerMethods();
        var incompatible = methods.Where(method => method.Name == "RunBarter" && method.GetParameters()[0].ParameterType == typeof(object)).ToArray();

        Assert.That(DsStockingTargets.TryRunBarter(Array.Empty<MethodInfo>(), out var absent), Is.True);
        Assert.That(absent, Is.Null);
        Assert.That(DsStockingTargets.TryRunBarter(incompatible, out _), Is.False);
        Assert.That(DsStockingTargets.TryRunBarter(methods, out var target), Is.True);
        Assert.That(target?.GetParameters()[0].ParameterType, Is.EqualTo(typeof(StoreClient)));
    }

    [Test]
    public void SourceRules_AbsentGroupsAreOptionalButIncompleteGroupsAreRejected()
    {
        var rules = DsStockingTargets.KeepRulesMethods();
        var sources = DsStockingTargets.SourcesMethods();
        var partialWhitelist = rules.Where(method => method.Name != "ContainerWhitelisted").ToArray();
        var partialSlots = sources.Where(method => method.Name != "AssignSlotKeys").ToArray();

        Assert.That(DsStockingSourceRules.Resolve(Array.Empty<MethodInfo>(), Array.Empty<MethodInfo>(), out _), Is.Null);
        Assert.That(DsStockingSourceRules.Resolve(sources, partialWhitelist, out _), Does.Contain("whitelist"));
        Assert.That(DsStockingSourceRules.Resolve(partialSlots, rules, out _), Does.Contain("slot"));
    }

    [Test]
    public void MachineWorkingReason_ToleratesAbsenceButRejectsAnIncompatibleNamedMethod()
    {
        var methods = DsStockingTargets.SourcesMethods();
        var changed = methods.Where(method => method.ReturnType == typeof(bool)).ToArray();

        Assert.That(DsStockingTargets.TryMachineWorkingReason(Array.Empty<MethodInfo>(), out var absent), Is.True);
        Assert.That(absent, Is.Null);
        Assert.That(DsStockingTargets.TryMachineWorkingReason(changed, out var invalid), Is.False);
        Assert.That(invalid, Is.Null);
        Assert.That(DsStockingTargets.TryMachineWorkingReason(methods, out var target), Is.True);
        Assert.That(target?.GetParameters().Single().ParameterType, Is.EqualTo(typeof(GameItem)));
    }
}
