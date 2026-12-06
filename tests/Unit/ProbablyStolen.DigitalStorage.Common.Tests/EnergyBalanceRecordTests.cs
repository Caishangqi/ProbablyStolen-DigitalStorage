using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class EnergyBalanceRecordTests
{
    [Test]
    public void RoundTripsForTheOwner()
    {
        var text = EnergyBalanceRecord.Encode(42, 100);

        Assert.That(text, Is.EqualTo("1,42,100"));
        Assert.That(EnergyBalanceRecord.TryDecode(text, 42, out var amount), Is.True);
        Assert.That(amount, Is.EqualTo(100));
    }

    [Test]
    public void CopyWithAnotherIdReadsEmptyNotUnavailable()
    {
        Assert.That(EnergyBalanceRecord.TryDecode("1,42,100", 43, out var amount), Is.True);
        Assert.That(amount, Is.Zero);
    }

    [Test]
    public void OwnerZeroNeverOwnsEnergy()
    {
        Assert.That(EnergyBalanceRecord.TryDecode("1,0,100", 0, out var amount), Is.True);
        Assert.That(amount, Is.Zero);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("2,42,100")]
    [TestCase("1,42")]
    [TestCase("1,42,100,5")]
    [TestCase("1,42,-5")]
    [TestCase("1,042,100")]
    [TestCase("1,42,+100")]
    [TestCase("1, 42,100")]
    [TestCase("1,42,2147483648")]
    [TestCase("1,42,1e3")]
    public void MalformedTextIsUnavailable(string? text)
    {
        Assert.That(EnergyBalanceRecord.TryDecode(text, 42, out var amount), Is.False);
        Assert.That(amount, Is.Zero);
    }

    [Test]
    public void OverlongTextIsUnavailable()
    {
        var text = "1,42," + new string('9', EnergyBalanceRecord.MaximumLength);

        Assert.That(EnergyBalanceRecord.TryDecode(text, 42, out _), Is.False);
    }

    [Test]
    public void EncodeRefusesAmountsOutsideTheNativeRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => EnergyBalanceRecord.Encode(1, -1)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => EnergyBalanceRecord.Encode(1, (long)int.MaxValue + 1)));
        Assert.That(EnergyBalanceRecord.Encode(1, int.MaxValue), Is.EqualTo("1,1,2147483647"));
    }
}
