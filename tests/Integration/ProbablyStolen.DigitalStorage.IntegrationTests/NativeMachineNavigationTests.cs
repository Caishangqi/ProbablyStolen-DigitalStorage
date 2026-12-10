using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class NativeMachineNavigationTests
{
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Close_OnlyRequestedNonEvictionBackReturnsToParent(bool requested, bool allowBack)
    {
        var navigation = new NativeMachineNavigation();
        var calls = new List<string>();
        if (requested) navigation.RequestBack();
        void Hidden() => navigation.Hidden(() => { calls.Add("cleanup"); Hidden(); }, () => calls.Add("close"));

        var handled = navigation.HandleBack(allowBack, () => { calls.Add("back"); Hidden(); return true; },
            () => calls.Add("remember"), () => throw new InvalidOperationException("A successful return must not restore."));
        if (!handled)
        {
            calls.Add("native memory");
            Hidden();
        }
        Hidden();

        Assert.That(handled, Is.EqualTo(requested && allowBack));
        Assert.That(calls, Is.EqualTo(handled ? new[] { "back", "remember" } : new[] { "native memory", "cleanup", "close" }));
    }

    [Test]
    public void Close_FailedBackRestoresWindowAndMemoryCommitsOnlyOnRetry()
    {
        var navigation = new NativeMachineNavigation();
        var memory = (Position: 10, Tabs: 0);
        var window = (Position: 55, Tabs: 2, Focused: true);
        var original = window;
        var succeeds = false;
        var remembered = 0;
        bool Close()
        {
            navigation.RequestBack();
            return navigation.HandleBack(true, () => { window = (20, 0, false); return succeeds; },
                () => { remembered++; memory = (original.Position, original.Tabs); }, () => window = original);
        }

        Assert.That(Close(), Is.True);
        Assert.That(window, Is.EqualTo(original));
        Assert.That(memory, Is.EqualTo((10, 0)));
        Assert.That(remembered, Is.Zero);
        succeeds = true;
        Assert.That(Close(), Is.True);
        Assert.That(window, Is.EqualTo((20, 0, false)));
        Assert.That(memory, Is.EqualTo((55, 2)));
        Assert.That(remembered, Is.EqualTo(1));
    }
}
