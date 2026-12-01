using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class ExportStockTests
{
    private static readonly ItemKey RedApple = ItemKey.Of("apple", "color", "red");
    private static readonly ItemKey GreenApple = ItemKey.Of("apple", "color", "green");
    private static readonly ItemKey Pear = new("pear");

    private static ExportStock Stock(params (ItemKey Key, long Units)[] entries)
    {
        var counter = new KeyCounter();
        foreach (var (key, units) in entries) counter.Add(key, units);
        return new ExportStock(counter);
    }

    [Test]
    public void KeysAreGroupedByItemId()
    {
        var stock = Stock((Pear, 2), (RedApple, 3), (GreenApple, 4));

        Assert.That(stock.KeysWithId("apple"), Is.EquivalentTo(new[] { RedApple, GreenApple }));
        Assert.That(stock.KeysWithId("plum"), Is.Empty);
        Assert.That(stock.UnitsOfId("apple"), Is.EqualTo(7));
        Assert.That(stock.UnitsOf(GreenApple), Is.EqualTo(4));
    }

    [Test]
    public void AllKeys_HaveAFixedOrder()
    {
        var first = Stock((Pear, 1), (RedApple, 1), (GreenApple, 1)).AllKeys;
        var second = Stock((GreenApple, 1), (Pear, 1), (RedApple, 1)).AllKeys;

        Assert.That(first, Is.EqualTo(second));
        Assert.That(first, Is.EqualTo(first.OrderBy(key => key).ToArray()));
    }

    [Test]
    public void Take_BooksTheUnitsForTheRestOfTheRun()
    {
        var stock = Stock((RedApple, 3), (GreenApple, 4));

        stock.Take(RedApple, 2);
        stock.Take(GreenApple, 10);

        Assert.That((stock.UnitsOf(RedApple), stock.UnitsOf(GreenApple), stock.UnitsOfId("apple")), Is.EqualTo((1L, 0L, 1L)));
    }

    [Test]
    public void EmptyKeys_AreLeftOut()
    {
        var counter = new KeyCounter();
        counter.Add(Pear, 0);

        Assert.That(new ExportStock(counter).AllKeys, Is.Empty);
    }

    [Test]
    public void UnknownKeys_HaveNoUnits()
    {
        var stock = Stock((Pear, 2));

        stock.Take(RedApple, 1);

        Assert.That((stock.UnitsOf(RedApple), stock.UnitsOfId("apple")), Is.EqualTo((0L, 0L)));
    }
}
