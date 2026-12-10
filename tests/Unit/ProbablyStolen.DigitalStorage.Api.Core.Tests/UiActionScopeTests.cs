using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class UiActionScopeTests
{
    [Test]
    public void Scopes_CompareByKindAndName()
    {
        Assert.That(UiActionScope.View("storage"), Is.EqualTo(UiActionScope.View("storage")));
        Assert.That(UiActionScope.View("storage").GetHashCode(), Is.EqualTo(UiActionScope.View("storage").GetHashCode()));
        Assert.That(UiActionScope.View("storage"), Is.Not.EqualTo(UiActionScope.Screen("storage")));
        Assert.That(UiActionScope.View("storage"), Is.Not.EqualTo(UiActionScope.View("Storage")));
        Assert.That(UiActionScope.AllViews, Is.Not.EqualTo(UiActionScope.View("storage")));
    }

    [Test]
    public void IsAllViews_HoldsOnlyForTheSharedScope()
    {
        Assert.That(UiActionScope.AllViews.IsAllViews, Is.True);
        Assert.That(UiActionScope.View("storage").IsAllViews, Is.False);
        Assert.That(UiActionScope.Screen("editor").IsAllViews, Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void Factories_RejectBlankNames(string? name)
    {
        Assert.Throws<ArgumentException>(new Action(() => UiActionScope.View(name!)));
        Assert.Throws<ArgumentException>(new Action(() => UiActionScope.Screen(name!)));
    }
}
