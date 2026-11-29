using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusLayoutTests
{
    private static BusLayoutDefinition ImportBus() => ImportBusLayout.Create();

    [Test]
    public void ImportBus_HasExpectedSlotCountsPerStage()
    {
        Assert.That(ImportBus().Stages.Select(stage => stage.SlotCount), Is.EqualTo(new[] { 16, 20, 36, 44, 48 }));
    }

    [Test]
    public void StageZero_IsNumberedClockwiseFromTheFirstTopLeftSlot()
    {
        var slots = ImportBus().Stages[0].Slots;

        Assert.That(slots.Take(5).Select(slot => (slot.X, slot.Y)),
            Is.EqualTo(new[] { (0, -1), (1, -1), (2, -1), (3, -1), (4, 0) }));
        Assert.That((slots[15].X, slots[15].Y), Is.EqualTo((-1, 0)));
    }

    [Test]
    public void LaterStages_KeepEarlierOrdinalsAndNumberNewSlotsInnerRingFirst()
    {
        var stages = ImportBus().Stages;

        for (var index = 1; index < stages.Count; index++)
        {
            var previous = stages[index - 1].Slots;
            Assert.That(stages[index].Slots.Take(previous.Count), Is.EqualTo(previous));
        }
        Assert.That(stages[1].Slots.Skip(16).Select(slot => (slot.X, slot.Y)),
            Is.EqualTo(new[] { (-1, -1), (4, -1), (4, 4), (-1, 4) }));
        Assert.That((stages[2].Slots[20].X, stages[2].Slots[20].Y), Is.EqualTo((0, -2)));
        Assert.That(stages[4].Slots.Skip(44).Select(slot => (slot.X, slot.Y)),
            Is.EqualTo(new[] { (-2, -2), (5, -2), (5, 5), (-2, 5) }));
        Assert.That(stages[4].Slots.Select(slot => slot.Ordinal), Is.EqualTo(Enumerable.Range(0, 48)));
    }

    [Test]
    public void SameInput_ProducesSameOrdinals()
    {
        Assert.That(ImportBus().Stages[4].Slots, Is.EqualTo(ImportBus().Stages[4].Slots));
    }

    [TestCase(0, 0)]
    [TestCase(15, 0)]
    [TestCase(16, 1)]
    [TestCase(20, 2)]
    [TestCase(47, 4)]
    [TestCase(48, -1)]
    [TestCase(-1, -1)]
    public void LowestStageCovering_FindsTheFirstStageWithTheOrdinal(int ordinal, int stage)
    {
        Assert.That(ImportBus().LowestStageCovering(ordinal), Is.EqualTo(stage));
    }

    [TestCase(-1, 0)]
    [TestCase(0, 0)]
    [TestCase(3, 3)]
    [TestCase(9, 4)]
    public void StageFor_ClampsTheModuleCount(int modules, int stage)
    {
        Assert.That(ImportBus().StageFor(modules).Index, Is.EqualTo(stage));
    }

    [Test]
    public void Parse_RejectsUnknownCharactersUnevenRowsAndMissingParts()
    {
        Assert.Throws<ArgumentException>(new Action(() => BusLayoutPattern.Parse(new[] { "#I#", "#X#" })));
        Assert.Throws<ArgumentException>(new Action(() => BusLayoutPattern.Parse(new[] { "#I#", "#I" })));
        Assert.Throws<ArgumentException>(new Action(() => BusLayoutPattern.Parse(new[] { "###" })));
        Assert.Throws<ArgumentException>(new Action(() => BusLayoutPattern.Parse(new[] { ".I." })));
        Assert.Throws<ArgumentException>(new Action(() => BusLayoutPattern.Parse(Array.Empty<string>())));
    }

    [Test]
    public void Parse_RejectsAnInfoAreaThatIsNotOneRectangle()
    {
        Assert.Throws<ArgumentException>(new Action(() => BusLayoutPattern.Parse(new[] { "#II#", "#I.#" })));
        Assert.Throws<ArgumentException>(new Action(() => BusLayoutPattern.Parse(new[] { "I#I" })));
    }

    [Test]
    public void Definition_RejectsDifferentInfoSizes()
    {
        Assert.Throws<ArgumentException>(new Action(() => new BusLayoutDefinition("x", new[]
        {
            BusLayoutPattern.Parse(new[] { "#I#" }),
            BusLayoutPattern.Parse(new[] { "#II#" }),
        })));
    }

    [Test]
    public void Definition_RejectsAStageThatDropsOrDoesNotAddSlots()
    {
        Assert.Throws<ArgumentException>(new Action(() => new BusLayoutDefinition("x", new[]
        {
            BusLayoutPattern.Parse(new[] { "#I#" }),
            BusLayoutPattern.Parse(new[] { ".I##" }),
        })));
        Assert.Throws<ArgumentException>(new Action(() => new BusLayoutDefinition("x", new[]
        {
            BusLayoutPattern.Parse(new[] { "#I#" }),
            BusLayoutPattern.Parse(new[] { ".#I#." }),
        })));
    }

    [Test]
    public void Definition_AlignsStagesOnTheInfoAreaNotThePatternOrigin()
    {
        var definition = new BusLayoutDefinition("x", new[]
        {
            BusLayoutPattern.Parse(new[] { "#I" }),
            BusLayoutPattern.Parse(new[] { ".#I#" }),
        });

        Assert.That(definition.Stages[1].Slots.Select(slot => (slot.Ordinal, slot.X)), Is.EqualTo(new[] { (0, -1), (1, 1) }));
    }

    [Test]
    public void Registry_RejectsDuplicatesAndRegistrationAfterFreeze()
    {
        var registry = new BusLayoutRegistry();
        registry.Register(ImportBus());

        Assert.Throws<ArgumentException>(new Action(() => registry.Register(ImportBus())));
        registry.Freeze();
        Assert.Throws<InvalidOperationException>(new Action(() => registry.Register(new BusLayoutDefinition("other", new[] { BusLayoutPattern.Parse(new[] { "#I" }) }))));
        Assert.That(registry.TryGet(ImportBusLayout.Id, out var found), Is.True);
        Assert.That(found.MaxStage, Is.EqualTo(4));
        Assert.That(registry.TryGet("missing", out _), Is.False);
    }
}
