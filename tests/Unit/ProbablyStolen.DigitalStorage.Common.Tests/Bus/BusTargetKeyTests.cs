using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusTargetKeyTests
{
    [TestCase("store:main")]
    [TestCase("store:back")]
    [TestCase("store:showcase")]
    [TestCase("store:hidden")]
    [TestCase("store:hireling")]
    [TestCase("store:afterhour_ground")]
    [TestCase("store:afterhour_left")]
    [TestCase("store:afterhour_backpack")]
    [TestCase("store:afterhour_right")]
    [TestCase("item:1:0")]
    [TestCase("item:2147483647:12")]
    [TestCase("fixture:-101:0")]
    [TestCase("fixture:-103:2")]
    [TestCase("inv:eWV4aWFveWFuZy5JbnRlcmlvckV4cGFuc2lvbi5Db21tYW5kUmVzb3VyY2VzLkludGFrZQ")]
    [TestCase("session:0123456789abcdef:1")]
    [TestCase("session:fedcba9876543210:9223372036854775807")]
    public void ValidText_RoundTrips(string text)
    {
        Assert.That(BusTargetKey.TryParse(text, out var key), Is.True);
        Assert.That(key.ToText(), Is.EqualTo(text));
    }

    [Test]
    public void Factories_ProduceTheExpectedTextAndEquality()
    {
        var named = BusTargetKey.NamedInventory("mod:custom_slot/1");
        var session = BusTargetKey.SessionInventory("0123456789abcdef", 7);

        Assert.That(BusTargetKey.Store(StoreGrid.Showcase).ToText(), Is.EqualTo("store:showcase"));
        Assert.That(BusTargetKey.Store(StoreGrid.Hidden).ToText(), Is.EqualTo("store:hidden"));
        Assert.That(BusTargetKey.Item(42, 3).ToText(), Is.EqualTo("item:42:3"));
        Assert.That(BusTargetKey.Fixture(-102, 0).ToText(), Is.EqualTo("fixture:-102:0"));
        Assert.That(BusTargetKey.TryParse(named.ToText(), out var reparsedNamed), Is.True);
        Assert.That(reparsedNamed, Is.EqualTo(named));
        Assert.That(reparsedNamed.InventoryId, Is.EqualTo("mod:custom_slot/1"));
        Assert.That(session.ToText(), Is.EqualTo("session:0123456789abcdef:7"));
        Assert.That(BusTargetKey.TryParse(session.ToText(), out var reparsedSession), Is.True);
        Assert.That(reparsedSession, Is.EqualTo(session));
        Assert.That(BusTargetKey.Item(42, 3), Is.EqualTo(BusTargetKey.Item(42, 3)));
        Assert.That(BusTargetKey.Item(42, 3) == BusTargetKey.Item(42, 4), Is.False);
        Assert.That(BusTargetKey.Item(101, 0) == BusTargetKey.Fixture(-101, 0), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("store:front")]
    [TestCase("STORE:main")]
    [TestCase("item:0:0")]
    [TestCase("item:-5:0")]
    [TestCase("item:5:-1")]
    [TestCase("item:5")]
    [TestCase("item:5:1:2")]
    [TestCase("item:05:1")]
    [TestCase("item: 5:1")]
    [TestCase("item:+5:1")]
    [TestCase("item:99999999999:1")]
    [TestCase("fixture:0:0")]
    [TestCase("fixture:5:0")]
    [TestCase("fixture:-0:0")]
    [TestCase("fixture:-05:0")]
    [TestCase("fixture:-101:-1")]
    [TestCase("fixture:-2147483648:0")]
    [TestCase("inv:")]
    [TestCase("inv:===")]
    [TestCase("inv:IA")]
    [TestCase("inv:YWJj=")]
    [TestCase("inv:a+b")]
    [TestCase("session:short:1")]
    [TestCase("session:0123456789ABCDEF:1")]
    [TestCase("session:0123456789abcdef:0")]
    [TestCase("session:0123456789abcdef:01")]
    [TestCase("session:0123456789abcdef:-1")]
    [TestCase("box:5:1")]
    public void InvalidText_IsRejected(string? text)
    {
        Assert.That(BusTargetKey.TryParse(text, out _), Is.False);
    }

    [Test]
    public void LegacyV1Parser_AcceptsOnlyLegacyKeys()
    {
        Assert.That(BusTargetKey.TryParseLegacyV1("store:main", out _), Is.True);
        Assert.That(BusTargetKey.TryParseLegacyV1("item:12:0", out _), Is.True);
        Assert.That(BusTargetKey.TryParseLegacyV1("store:hidden", out _), Is.False);
        Assert.That(BusTargetKey.TryParseLegacyV1("fixture:-101:0", out _), Is.False);
        Assert.That(BusTargetKey.TryParseLegacyV1("session:0123456789abcdef:1", out _), Is.False);
    }

    [Test]
    public void Factories_RejectOutOfRangeInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Item(0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Item(-101, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Item(1, -1)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Fixture(0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Fixture(1, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Fixture(int.MinValue, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Fixture(-101, -1)));
        Assert.Throws<ArgumentException>(new Action(() => BusTargetKey.NamedInventory("")));
        Assert.Throws<ArgumentException>(new Action(() => BusTargetKey.NamedInventory("   ")));
        Assert.Throws<ArgumentException>(new Action(() => BusTargetKey.SessionInventory("0123", 1)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.SessionInventory("0123456789abcdef", 0)));
    }
}
