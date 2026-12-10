using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

[TestFixture]
internal sealed class UiStagingTests
{
    [TestCase("build")]
    [TestCase("measure")]
    [TestCase("fit")]
    [TestCase("publish")]
    public void TryReplace_FailureKeepsActiveTreeAndAllowsRetry(string failure)
    {
        var host = UiComponentFactory.CreateRect("host");
        var (previous, visible) = UiStaging.CreateColumn(host, "old");
        var oldLayout = previous.GetComponent<LayoutElement>()!;
        oldLayout.ignoreLayout = false;
        visible.Show();
        var oldGroup = previous.GetComponent<CanvasGroup>()!;
        var current = previous;
        var width = 50;
        var warnings = new List<string>();
        RectTransform? rejected = null;

        var success = UiStaging.TryReplace(host, previous, "rows", candidate =>
        {
            rejected = candidate;
            Assert.That(candidate.GetComponent<CanvasGroup>()!.blocksRaycasts, Is.False);
            Assert.That(current, Is.SameAs(previous));
            if (failure == "build") throw new InvalidOperationException(failure);
            candidate.FailMeasurement = failure == "measure";
        }, () =>
        {
            Assert.That(oldLayout.ignoreLayout, Is.True);
            Assert.That(oldGroup.alpha, Is.EqualTo(1f));
            width = 120;
            if (failure == "fit") throw new InvalidOperationException(failure);
        }, candidate =>
        {
            if (failure == "publish") throw new InvalidOperationException(failure);
            current = candidate;
        }, warnings.Add, () => width = 50);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.False);
            Assert.That(rejected!.gameObject.Destroyed, Is.True);
            Assert.That(current, Is.SameAs(previous));
            Assert.That(oldLayout.ignoreLayout, Is.False);
            Assert.That(previous.gameObject.activeSelf, Is.True);
            Assert.That(oldGroup.blocksRaycasts, Is.True);
            Assert.That(width, Is.EqualTo(50));
            Assert.That(warnings.Single(), Does.Contain(failure));
        }

        success = UiStaging.TryReplace(host, previous, "rows", _ => { }, () => width = 120,
            candidate => current = candidate, warnings.Add);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.True);
            Assert.That(width, Is.EqualTo(120));
            Assert.That(current, Is.Not.SameAs(previous));
            Assert.That(current.gameObject.activeSelf, Is.True);
            Assert.That(current.GetComponent<LayoutElement>()!.ignoreLayout, Is.False);
            Assert.That(previous.gameObject.Destroyed, Is.True);
        }
    }
}
