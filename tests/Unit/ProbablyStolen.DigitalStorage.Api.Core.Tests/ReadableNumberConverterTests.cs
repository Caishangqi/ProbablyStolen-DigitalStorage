using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class ReadableNumberConverterTests
{
    [TestCase(0L, 4, "0")]
    [TestCase(9999L, 4, "9999")]
    [TestCase(10_000L, 4, "10K")]
    [TestCase(12_345L, 4, "12K")]
    [TestCase(999_999L, 4, "999K")]
    [TestCase(1_000_000L, 4, "1M")]
    [TestCase(1_550_000L, 4, "1.5M")]
    [TestCase(25_923_000L, 4, "25M")]
    [TestCase(1_000L, 3, "1K")]
    [TestCase(1_999L, 3, "1K")]
    [TestCase(999L, 3, "999")]
    [TestCase(long.MaxValue, 4, "9.2E")]
    public void Whole_ShortensWithSuffixesAndCutsDigits(long number, int width, string expected)
    {
        Assert.That(ReadableNumberConverter.Format(number, width), Is.EqualTo(expected));
    }

    [TestCase("12.3456", 4, "12.3")]
    [TestCase("1.5", 4, "1.5")]
    [TestCase("1.999", 4, "1.99")]
    [TestCase("0.25", 4, ".25")]
    [TestCase("999.9", 4, "~999")]
    [TestCase("12.05", 4, "~12")]
    [TestCase("1540", 4, "1540")]
    [TestCase("1540.5", 4, "1540")]
    [TestCase("25923.4", 4, "25K")]
    [TestCase("99.5", 3, "~99")]
    [TestCase("7", 4, "7")]
    public void Fraction_KeepsTheDigitsThatFit(string number, int width, string expected)
    {
        Assert.That(ReadableNumberConverter.Format(decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture), width),
            Is.EqualTo(expected));
    }

    [Test]
    public void Format_RejectsNegativeNumbersAndNarrowWidths()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => ReadableNumberConverter.Format(-1L, 4)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => ReadableNumberConverter.Format(-0.5m, 4)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => ReadableNumberConverter.Format(1L, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => ReadableNumberConverter.Format(1m, 2)));
    }
}
