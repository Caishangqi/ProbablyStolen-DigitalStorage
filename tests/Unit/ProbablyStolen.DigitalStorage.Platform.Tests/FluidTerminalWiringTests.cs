using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Client.Rendering;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
internal sealed class FluidTerminalWiringTests
{
    [Test]
    public void ReasonKey_NamesEveryOutcomeAndReason()
    {
        foreach (var outcome in Enum.GetValues(typeof(FluidTransferOutcome)).Cast<FluidTransferOutcome>())
        foreach (var reason in Enum.GetValues(typeof(FluidStoreReason)).Cast<FluidStoreReason>())
            Assert.That(FluidDropHint.ReasonKey(outcome, reason), Does.StartWith("fluid_reason_"));
    }

    [TestCase(FluidTransferOutcome.Rejected, FluidStoreReason.Mismatch, "fluid_reason_mismatch")]
    [TestCase(FluidTransferOutcome.Moved, FluidStoreReason.DistributionQuota, "fluid_reason_distribution_quota")]
    [TestCase(FluidTransferOutcome.Rejected, FluidStoreReason.TargetFull, "fluid_reason_target_full")]
    [TestCase(FluidTransferOutcome.Replan, FluidStoreReason.None, "fluid_reason_replan")]
    [TestCase(FluidTransferOutcome.Uncertain, FluidStoreReason.None, "fluid_reason_uncertain")]
    [TestCase(FluidTransferOutcome.Duplicate, FluidStoreReason.None, "fluid_reason_busy")]
    public void ReasonKey_SaysWhyNothingMoved(FluidTransferOutcome outcome, FluidStoreReason reason, string expected) =>
        Assert.That(FluidDropHint.ReasonKey(outcome, reason), Is.EqualTo(expected));

    [Test]
    public void RefusalKey_GivesEachRefusalItsOwnText()
    {
        var keys = Enum.GetValues(typeof(ContainerRefusal)).Cast<ContainerRefusal>()
            .Where(refusal => refusal != ContainerRefusal.None).Select(FluidDropHint.RefusalKey).ToArray();
        Assert.That(keys, Is.Unique);
        Assert.That(keys, Has.All.StartWith("fluid_container_"));
    }

    [TestCase(0x123ABC, "digital_storage.fluid#123ABC")]
    [TestCase(0x0, "digital_storage.fluid#000000")]
    [TestCase(0x7FFFFFFF, "digital_storage.fluid#FFFFFF")]
    public void SpriteKey_CarriesTheDisplayColor(int rgb, string expected) =>
        Assert.That(FluidKeyRenderer.SpriteKeyOf(rgb), Is.EqualTo(expected));

    [Test]
    public void KeyRendering_LeavesAnUndrawnKeyWithoutAPicture()
    {
        KeyRendering.Remove(KeyType.Fluids());
        var entry = new TerminalEntry(new FluidBucketKey(1, 0), 5, "water", FluidKeyRenderer.SpriteKeyOf(0));
        var picture = KeyRendering.Picture(entry);
        Assert.That(picture.Layers, Is.Null);
        Assert.That(picture.Fallback, Is.Null);
    }

    [Test]
    public void KeyRendering_AsksTheRendererOfTheKeyType()
    {
        var renderer = new StubRenderer();
        KeyRendering.Register(KeyType.Fluids(), renderer);
        try
        {
            var entry = new TerminalEntry(new FluidBucketKey(2, 3), 5, "water", FluidKeyRenderer.SpriteKeyOf(0));
            Assert.That(KeyRendering.Picture(entry), Is.SameAs(renderer.Drawn));
            Assert.That(KeyRendering.Get(new FluidBucketKey(4, 0)), Is.SameAs(renderer));
        }
        finally
        {
            KeyRendering.Remove(KeyType.Fluids());
        }
    }

    [Test]
    public void KeyRendering_IgnoresTheSameRendererAndRefusesASecondOneForTheType()
    {
        var renderer = new StubRenderer();
        KeyRendering.Register(KeyType.Fluids(), renderer);
        try
        {
            KeyRendering.Register(KeyType.Fluids(), renderer);
            Assert.Throws<InvalidOperationException>(new Action(() => KeyRendering.Register(KeyType.Fluids(), new StubRenderer())));
        }
        finally
        {
            KeyRendering.Remove(KeyType.Fluids());
        }
    }

    private sealed class StubRenderer : IKeyRenderer
    {
        internal ItemPicture Drawn { get; } = new(null, null);

        public ItemPicture Picture(TerminalEntry entry) => Drawn;
    }
}
