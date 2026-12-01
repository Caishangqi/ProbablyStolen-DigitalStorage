using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusConfigTests
{
    [Test]
    public void Empty_UsesDefaultScheduling()
    {
        Assert.That(BusConfig.Empty.Scheduling, Is.EqualTo(BusSchedulingMode.Default));
        Assert.That(BusConfig.Of(new[] { BusSlotConfig.New(0) }).Scheduling, Is.EqualTo(BusSchedulingMode.Default));
    }

    [Test]
    public void SlotEdits_KeepScheduling()
    {
        var config = BusConfig.Of(new[] { BusSlotConfig.New(0) }, BusSchedulingMode.RoundRobin);

        Assert.That(config.With(BusSlotConfig.New(3)).Scheduling, Is.EqualTo(BusSchedulingMode.RoundRobin));
        Assert.That(config.Without(0).Scheduling, Is.EqualTo(BusSchedulingMode.RoundRobin));
    }

    [Test]
    public void WithScheduling_KeepsSlots()
    {
        var config = BusConfig.Of(new[] { BusSlotConfig.New(0), BusSlotConfig.New(5) });

        var changed = config.With(BusSchedulingMode.Random);

        Assert.That(changed.Scheduling, Is.EqualTo(BusSchedulingMode.Random));
        Assert.That(changed.Count, Is.EqualTo(2));
        Assert.That(config.With(BusSchedulingMode.Default), Is.SameAs(config));
    }

    [Test]
    public void UndefinedScheduling_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusConfig.Of(Array.Empty<BusSlotConfig>(), (BusSchedulingMode)7)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusConfig.Empty.With((BusSchedulingMode)7)));
    }
}
