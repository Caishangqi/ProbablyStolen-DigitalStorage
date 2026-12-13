using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class FluidAmountFormatTests
{
    [TestCase(0L, "0 µL")]
    [TestCase(250L, "250 µL")]
    [TestCase(999L, "999 µL")]
    [TestCase(1_000L, "1 mL")]
    [TestCase(999_900L, "999 mL")]
    [TestCase(999_999L, "999 mL")]
    [TestCase(1_000_000L, "1 L")]
    [TestCase(1_250_000L, "1.25 L")]
    [TestCase(1_259_999L, "1.25 L")]
    [TestCase(1_500_000L, "1.5 L")]
    [TestCase(120_000_000L, "120 L")]
    public void Slot_SwitchesUnitByVolume(long amount, string expected)
    {
        Assert.That(KeyType.Fluids().FormatAmount(amount, AmountFormat.Slot), Is.EqualTo(expected));
        Assert.That(KeyType.Fluids().FormatAmount(amount, AmountFormat.SlotLargeFont), Is.EqualTo(expected));
    }

    [TestCase(999L, "999 µL")]
    [TestCase(999_900L, "999.9 mL")]
    [TestCase(1_234_567L, "1.234567 L")]
    [TestCase(2_000_000_000L, "2000 L")]
    public void Full_KeepsEveryDigit(long amount, string expected)
    {
        Assert.That(KeyType.Fluids().FormatAmount(amount, AmountFormat.Full), Is.EqualTo(expected));
    }

    [Test]
    public void Format_RejectsNegativeAmounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => KeyType.Fluids().FormatAmount(-1, AmountFormat.Slot)));
    }

    [Test]
    public void Items_FormatAsWholeCounts()
    {
        Assert.That(KeyType.Items().FormatAmount(1234, AmountFormat.Slot), Is.EqualTo("1234"));
    }
}
