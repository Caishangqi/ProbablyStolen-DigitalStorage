using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class FluidAmountFormatTests
{
    [TestCase(0L, "0", "µL")]
    [TestCase(7L, "7", "µL")]
    [TestCase(999L, "999", "µL")]
    [TestCase(1_000L, "1", "mL")]
    [TestCase(1_500L, "1.5", "mL")]
    [TestCase(250_000L, "250", "mL")]
    [TestCase(999_999L, "~999", "mL")]
    [TestCase(1_000_000L, "1", "L")]
    [TestCase(12_345_600L, "12.3", "L")]
    [TestCase(999_900_000L, "~999", "L")]
    [TestCase(1_540_000_000L, "1540", "L")]
    [TestCase(25_923_000_000L, "25K", "L")]
    public void Slot_WritesTheNumberInTheUnitOfItsVolume(long amount, string number, string unit)
    {
        Assert.That(KeyType.Fluids().FormatAmount(amount, AmountFormat.Slot), Is.EqualTo(number));
        Assert.That(KeyType.Fluids().GetUnitSymbol(amount), Is.EqualTo(unit));
        Assert.That(FluidKey.Of("water").GetUnitSymbol(amount), Is.EqualTo(unit));
    }

    [TestCase(1_500L, "1.5")]
    [TestCase(12_345_600L, "~12")]
    [TestCase(1_540_000_000L, "1K")]
    public void SlotLargeFont_KeepsThreeCharacters(long amount, string expected)
    {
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
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => KeyType.Fluids().GetUnitSymbol(-1)));
    }

    [TestCase(1234L, "1234")]
    [TestCase(12_345L, "12K")]
    [TestCase(999_999L, "999K")]
    public void Items_ShortenSlotCountsWithoutAUnit(long amount, string expected)
    {
        Assert.That(KeyType.Items().FormatAmount(amount, AmountFormat.Slot), Is.EqualTo(expected));
        Assert.That(KeyType.Items().FormatAmount(amount, AmountFormat.Full), Is.EqualTo(amount.ToString()));
        Assert.That(KeyType.Items().GetUnitSymbol(amount), Is.Empty);
    }
}
