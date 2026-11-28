using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Compat.DsStocking;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class DsStockingTargetsTests
{
    [TestCase(8)]
    [TestCase(9)]
    public void PutUp_SelectsTheUniqueSupportedShapeAmongOverloads(int arity)
    {
        var methods = DsStockingTargets.StockerMethods().Where(method => method.GetParameters().Length == arity).ToArray();

        var target = DsStockingTargets.PutUp(methods);

        Assert.That(target, Is.Not.Null);
        Assert.That(target!.GetParameters()[4].ParameterType, Is.EqualTo(typeof(long)));
        Assert.That(target.GetParameters()[arity - 1].IsOut, Is.True);
    }

    [Test]
    public void PutUp_RejectsAmbiguityAndChangedShapes()
    {
        var methods = DsStockingTargets.StockerMethods();
        var changed = methods.Where(method => method.GetParameters()[4].ParameterType == typeof(int) ||
            !method.GetParameters().Last().IsOut).ToArray();

        Assert.That(DsStockingTargets.PutUp(methods), Is.Null);
        Assert.That(changed, Has.Length.EqualTo(2));
        Assert.That(DsStockingTargets.PutUp(changed), Is.Null);
    }

    [Test]
    public void TransferCall_RejectsARetainedOverloadWhenTheRunCallsADifferentOne()
    {
        var methods = DsStockingTargets.StockerMethods().Where(method => method.GetParameters().Length == 8).ToArray();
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
