using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusSlotAppearanceTests
{
    private static readonly BusSpriteReference Base = new(BusSpriteKind.Atlas, "items", "apple");

    [Test]
    public void RoundTrip_PreservesOrderedLayersGeometryFlipAndTint()
    {
        var layers = new[] { Layer(Base), Layer(new BusSpriteReference(BusSpriteKind.Mod, "mod", "ribbon"), flip: true) };
        var original = BusSlotAppearance.Create(layers, Base)!;
        layers[1] = layers[0];

        var decoded = BusSlotAppearance.Decode(original.Field)!;

        Assert.That(decoded.Fallback, Is.EqualTo(Base));
        Assert.That(decoded.Layers, Is.EqualTo(new[] { Layer(Base), Layer(new BusSpriteReference(BusSpriteKind.Mod, "mod", "ribbon"), flip: true) }));
        Assert.That(decoded.Layers[1].FlipX, Is.True);
        Assert.That(decoded.Layers[1].FlipY, Is.False);
    }

    [Test]
    public void Create_RejectsExcessLayersAndOversizedEncodedField()
    {
        var layer = Layer(Base);
        Assert.That(BusSlotAppearance.Create(Enumerable.Repeat(layer, 32)), Is.Not.Null);
        Assert.That(BusSlotAppearance.Create(Enumerable.Repeat(layer, 33)), Is.Null);
        var longLayer = Layer(new BusSpriteReference(BusSpriteKind.Mod, new string('a', 500), new string('b', 500)));
        Assert.That(BusSlotAppearance.Create(Enumerable.Repeat(longLayer, 32)), Is.Null);
    }

    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    [TestCase(0f)]
    [TestCase(-1f)]
    [TestCase(65536f)]
    public void Create_RejectsUnsafeSize(float width) => Assert.That(BusSlotAppearance.Create(new[] { Layer(Base, width: width) }), Is.Null);

    [Test]
    public void Create_RejectsMissingOrUnknownReferences()
    {
        Assert.That(BusSlotAppearance.Create(new[] { Layer(default) }), Is.Null);
        Assert.That(BusSlotAppearance.Create(new[] { Layer(new BusSpriteReference((BusSpriteKind)99, "items", "apple")) }), Is.Null);
    }

    private static BusAppearanceLayer Layer(BusSpriteReference sprite, bool flip = false, float width = 16f) =>
        new(sprite, -1.5f, 5.25f, width, 8f, 270f, flip, false, 1f, 0.5f, 0.25f, 0.75f);
}
