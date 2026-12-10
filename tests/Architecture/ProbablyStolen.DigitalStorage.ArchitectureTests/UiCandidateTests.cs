using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

[TestFixture]
public sealed class UiCandidateTests
{
    [TestCase("RectTransform")]
    [TestCase("Image")]
    [TestCase("Button")]
    [TestCase("Toggle")]
    [TestCase("TextMeshProUGUI")]
    [TestCase("TMP_InputField")]
    [TestCase("TMP input text component")]
    [TestCase("TMP input placeholder")]
    [TestCase("ScrollRect")]
    [TestCase("ScrollRect viewport")]
    [TestCase("ScrollRect content")]
    public void Build_RequiredPartUnavailable_ReleasesOnlyCandidateAndNamesPart(string part)
    {
        var live = new Fixture();
        var candidate = new Fixture();
        var discarded = new List<Fixture>();
        var result = UiCandidate.Build("feature_control", () => candidate,
            root => UiMissingComponentException.Require(root.Component, part), discarded.Add);

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(result.Value, Is.Null);
        Assert.That(result.Error!.Code, Is.EqualTo(UiBuildErrorCode.RequiredComponentMissing));
        Assert.That(result.Error.Message, Is.EqualTo($"Cannot build 'feature_control': required {part} is missing."));
        Assert.That(discarded, Is.EqualTo(new[] { candidate }));
        Assert.That(discarded, Does.Not.Contain(live));
    }

    [Test]
    public void Build_PrefabUnavailable_ReportsFailureWithoutBindingOrDestroyingAnything()
    {
        var result = UiCandidate.Build<Fixture, Fixture>("missing_prefab", () => null,
            root => throw new AssertionException("No candidate should be bound."),
            root => throw new AssertionException("No candidate should be discarded."));

        Assert.That(result.Error!.Code, Is.EqualTo(UiBuildErrorCode.PrefabUnavailable));
        Assert.That(result.Error.Message, Does.Contain("missing_prefab"));
    }

    [Test]
    public void Build_SetupThrows_ReleasesCandidate()
    {
        var candidate = new Fixture();
        var discarded = new List<Fixture>();
        var result = UiCandidate.Build<Fixture, Fixture>("feature_control", () => candidate,
            root => throw new ArgumentException("Invalid fixture"), discarded.Add);

        Assert.That(result.Error!.Code, Is.EqualTo(UiBuildErrorCode.BuildFailed));
        Assert.That(discarded, Is.EqualTo(new[] { candidate }));
    }

    [Test]
    public void Build_OptionalArtworkUnavailable_KeepsSuccessfulCandidate()
    {
        var candidate = new Fixture();
        var result = UiCandidate.Build("feature_control", () => candidate, root => root,
            root => throw new AssertionException("Artwork is optional."));

        Assert.That(result.Value, Is.SameAs(candidate));
        Assert.That(result.Error, Is.Null);
    }

    private sealed class Fixture
    {
        public object? Component { get; }
    }
}
