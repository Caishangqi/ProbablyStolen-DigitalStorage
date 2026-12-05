using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class TerminalActionScopeTests
{
    [Test]
    public void Scopes_CompareByKindAndName()
    {
        Assert.That(TerminalActionScope.View("storage"), Is.EqualTo(TerminalActionScope.View("storage")));
        Assert.That(TerminalActionScope.View("storage").GetHashCode(), Is.EqualTo(TerminalActionScope.View("storage").GetHashCode()));
        Assert.That(TerminalActionScope.View("storage"), Is.Not.EqualTo(TerminalActionScope.Screen("storage")));
        Assert.That(TerminalActionScope.View("storage"), Is.Not.EqualTo(TerminalActionScope.View("Storage")));
        Assert.That(TerminalActionScope.AllViews, Is.Not.EqualTo(TerminalActionScope.View("storage")));
    }

    [Test]
    public void IsAllViews_HoldsOnlyForTheSharedScope()
    {
        Assert.That(TerminalActionScope.AllViews.IsAllViews, Is.True);
        Assert.That(TerminalActionScope.View("storage").IsAllViews, Is.False);
        Assert.That(TerminalActionScope.Screen("editor").IsAllViews, Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void Factories_RejectBlankNames(string? name)
    {
        Assert.Throws<ArgumentException>(new Action(() => TerminalActionScope.View(name!)));
        Assert.Throws<ArgumentException>(new Action(() => TerminalActionScope.Screen(name!)));
    }
}
