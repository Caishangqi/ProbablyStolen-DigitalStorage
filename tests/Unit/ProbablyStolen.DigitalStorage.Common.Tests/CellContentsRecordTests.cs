using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class CellContentsRecordTests
{
    [Test]
    public void Format_ThenParse_GivesTheSameRecord()
    {
        var types = new[] { Key("bread", 1), Key("bread", 2) };
        var roots = new[]
        {
            new RootRecord(1, 0, 0, 0, 3, -1, StableHash.Of("a"), StableHash.Of(null), 0),
            new RootRecord(2, 5, 1, 1, 1, 4, ulong.MaxValue, 0, -7)
        };

        Assert.That(CellContentsRecord.TryParse(new CellContentsRecord(0xabcdefUL, types, roots).Format(), out var parsed),
            Is.True);

        Assert.That(parsed!.LayoutHash, Is.EqualTo(0xabcdefUL));
        Assert.That(parsed.Types, Is.EqualTo(types));
        Assert.That(parsed.Roots, Is.EqualTo(roots));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("DSC2\t0000000000000000\n")]
    [TestCase("DSC1\tnot-hex\n")]
    [TestCase("DSC1\t0000000000000000\nX\t1\n")]
    [TestCase("DSC1\t0000000000000000\nT\tbread\t%%%\n")]
    [TestCase("DSC1\t0000000000000000\nR\t1\t0\t0\t0\t1\t0\t0\t0\t0\n")]
    [TestCase("DSC1\t0000000000000000\n\nR\t1\t0\t0\t0\t1\t0\t0\t0\t0\n")]
    public void TryParse_UnreadableRecord_IsRejectedAsAWhole(string? text)
    {
        Assert.That(CellContentsRecord.TryParse(text, out var record), Is.False);
        Assert.That(record, Is.Null);
    }

    [TestCase(1, 0, 0, 0, 0, "units must be positive")]
    [TestCase(1, 0, 0, 1, 1, "the type does not exist")]
    [TestCase(-1, 0, 0, 0, 1, "the page does not exist")]
    public void TryParse_RootThatCannotBeTrue_FailsTheRecord(int page, int x, int y, int type, int units, string reason)
    {
        var text = Header() + Type("bread", 1) + Root(page, x, y, type, units);

        Assert.That(CellContentsRecord.TryParse(text, out _), Is.False, reason);
    }

    [Test]
    public void TryParse_TwoRootsAtOnePlace_FailsTheRecord()
    {
        var text = Header() + Type("bread", 1) + Root(1, 2, 0, 0, 1) + Root(1, 2, 0, 0, 1);

        Assert.That(CellContentsRecord.TryParse(text, out _), Is.False);
    }

    [Test]
    public void TryParse_TypeAfterTheFirstRoot_FailsTheRecord()
    {
        var text = Header() + Type("bread", 1) + Root(1, 0, 0, 0, 1) + Type("bread", 2);

        Assert.That(CellContentsRecord.TryParse(text, out _), Is.False);
    }

    [Test]
    public void TryParse_TypeWhoseStateNamesAnotherItem_FailsTheRecord()
    {
        var state = Convert.ToBase64String(Key("bread", 1).CopyCanonicalState());

        Assert.That(CellContentsRecord.TryParse(Header() + $"T\tcheese\t{state}\n", out _), Is.False);
    }

    [Test]
    public void CanRecord_OnlyCanonicalTypesWithAWritableIdentifier()
    {
        Assert.That(CellContentsRecord.CanRecord(Key("bread", 1)), Is.True);
        Assert.That(CellContentsRecord.CanRecord(new ItemKey("bread")), Is.False);
        Assert.That(CellContentsRecord.CanRecord(Key("bre\tad", 1)), Is.False);
    }

    [Test]
    public void StableHash_DependsOnlyOnTheText()
    {
        Assert.That(StableHash.Of("bread"), Is.EqualTo(StableHash.Of(new string("bread".ToCharArray()))));
        Assert.That(StableHash.Of("bread"), Is.Not.EqualTo(StableHash.Of("braed")));
        Assert.That(StableHash.Of(string.Empty), Is.Not.EqualTo(StableHash.Of(null)));
        Assert.That(StableHash.Of("Ā"), Is.Not.EqualTo(StableHash.Of("\u0001")));
    }

    private static ItemKey Key(string identifier, long value) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(
        identifier, Array.Empty<string>(), Array.Empty<CanonicalIdentityTag>(), Array.Empty<CanonicalIdentityFeature>(),
        unitValue: value));

    private static string Header() => "DSC1\t0000000000000000\n";

    private static string Type(string identifier, long value) =>
        $"T\t{identifier}\t{Convert.ToBase64String(Key(identifier, value).CopyCanonicalState())}\n";

    private static string Root(int page, int x, int y, int type, int units) =>
        $"R\t{page}\t{x}\t{y}\t{type}\t{units}\t0\t0000000000000000\t0000000000000000\t0\n";
}
