using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Tests;

[TestFixture]
public sealed class ImportBusNativeStateTests
{
    private static string Text(ImportBusConfig config) => ImportBusConfigCodec.Encode(config);

    [Test]
    public void NoTags_IsAnUnconfiguredUsableBus()
    {
        var result = ImportBusNativeState.Decode(false, null, false, null);

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Unconfigured));
        Assert.That(result.Usable, Is.True);
        Assert.That(result.Config.Count, Is.Zero);
    }

    [Test]
    public void CurrentSchemaAndValidData_AreReadable()
    {
        var config = ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(3).With(target: BusTargetKey.Store(StoreGrid.Main), lastPath: "main") });

        var result = ImportBusNativeState.Decode(true, ImportBusNativeState.SchemaVersion, true, Text(config));

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Readable));
        Assert.That(ImportBusConfigCodec.SameAs(result.Config, config), Is.True);
    }

    [Test]
    public void DisabledTag_IsUnreadableWhateverTheValues()
    {
        var result = ImportBusNativeState.Decode(new ImportBusTags(true, true, null, true, null));

        Assert.That((result.State, result.Failure), Is.EqualTo((ImportBusConfigState.Unreadable, ImportBusConfigFailure.MissingTag)));
    }

    [Test]
    public void Tags_DecodeLikeTheirValues()
    {
        var text = Text(ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(1) }));

        var result = ImportBusNativeState.Decode(new ImportBusTags(false, true, ImportBusNativeState.SchemaVersion, true, text));

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Readable));
        Assert.That(ImportBusNativeState.Decode(default(ImportBusTags)).State, Is.EqualTo(ImportBusConfigState.Unconfigured));
    }

    [Test]
    public void Tags_AreEqualOnlyWhenEveryRawValueMatches()
    {
        var text = Text(ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(1) }));
        var same = new ImportBusTags(false, true, 1, true, new string(text.ToCharArray()));
        var tags = new ImportBusTags(false, true, 1, true, text);

        Assert.That(tags.Equals(same), Is.True, "Equal text in a different string object is the same configuration.");
        Assert.That(tags.Equals(new ImportBusTags(false, true, 1, true, text + " ")), Is.False);
        Assert.That(tags.Equals(new ImportBusTags(false, true, 2, true, text)), Is.False);
        Assert.That(tags.Equals(new ImportBusTags(true, true, 1, true, text)), Is.False);
    }

    [TestCase(2, ImportBusConfigFailure.UnknownSchema)]
    [TestCase(0, ImportBusConfigFailure.UnknownSchema)]
    public void UnknownSchema_IsUnreadable(int schema, ImportBusConfigFailure failure)
    {
        var result = ImportBusNativeState.Decode(true, schema, true, "v1");

        Assert.That((result.State, result.Failure, result.Usable), Is.EqualTo((ImportBusConfigState.Unreadable, failure, false)));
    }

    [Test]
    public void OnlyOneTag_IsUnreadable()
    {
        Assert.That(ImportBusNativeState.Decode(true, 1, false, null).Failure, Is.EqualTo(ImportBusConfigFailure.MissingTag));
        Assert.That(ImportBusNativeState.Decode(false, null, true, "v1").Failure, Is.EqualTo(ImportBusConfigFailure.MissingTag));
    }

    [Test]
    public void DamagedData_IsUnreadableAndKeepsNoPartialConfig()
    {
        var result = ImportBusNativeState.Decode(true, 1, true, "v1\n0\t-\t-\tW\t99\tFFFFFF\t-\t-\t\t");

        Assert.That(result.State, Is.EqualTo(ImportBusConfigState.Unreadable));
        Assert.That(result.Config.Count, Is.Zero);
    }

    [Test]
    public void EncodeVerified_ReturnsTextThatDecodesBack()
    {
        var config = ImportBusConfig.Of(new[] { ImportBusSlotConfig.New(0).With(name: "名称") });

        var text = ImportBusNativeState.EncodeVerified(config);

        Assert.That(text, Is.Not.Null);
        Assert.That(ImportBusNativeState.Decode(true, 1, true, text).State, Is.EqualTo(ImportBusConfigState.Readable));
    }
}
