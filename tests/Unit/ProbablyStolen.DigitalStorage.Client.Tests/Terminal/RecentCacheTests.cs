using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests;

[TestFixture]
internal sealed class RecentCacheTests
{
    [Test]
    public void Set_PastCapacity_DropsTheValueUsedLongestAgo()
    {
        var cache = new RecentCache<string, int>(2);
        cache.Set("a", 1);
        cache.Set("b", 2);
        Assert.That(cache.TryGet("a", out _), Is.True);

        cache.Set("c", 3);

        Assert.That(cache.TryGet("b", out _), Is.False, "b was used longest ago.");
        Assert.That(cache.TryGet("a", out var a) && a == 1, Is.True);
        Assert.That(cache.TryGet("c", out var c) && c == 3, Is.True);
        Assert.That(cache.Count, Is.EqualTo(2));
    }

    [Test]
    public void Set_ExistingKey_ReplacesItsValueAndCountsAsUsed()
    {
        var cache = new RecentCache<string, int>(2);
        cache.Set("a", 1);
        cache.Set("b", 2);
        cache.Set("a", 10);

        cache.Set("c", 3);

        Assert.That(cache.TryGet("a", out var a) && a == 10, Is.True);
        Assert.That(cache.TryGet("b", out _), Is.False);
    }

    [Test]
    public void RemoveAndClear_ForgetValues()
    {
        var cache = new RecentCache<string, int>(3);
        cache.Set("a", 1);
        cache.Set("b", 2);

        cache.Remove("a");
        cache.Remove("missing");
        Assert.That(cache.TryGet("a", out _), Is.False);
        Assert.That(cache.Count, Is.EqualTo(1));

        cache.Clear();
        Assert.That(cache.Count, Is.Zero);
        Assert.That((Action)(() => new RecentCache<string, int>(0)), Throws.TypeOf<ArgumentOutOfRangeException>());
    }
}
