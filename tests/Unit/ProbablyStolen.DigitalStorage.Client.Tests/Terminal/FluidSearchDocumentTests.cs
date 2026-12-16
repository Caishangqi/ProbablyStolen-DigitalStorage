using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

public sealed class FluidSearchDocumentTests
{
    private const string Dictionary = "水: shui3\n盐: yan2\n液: ye4\n体: ti3\n流: liu2\n";
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey Salt = FluidKey.Of("salt");
    private static readonly IReadOnlyDictionary<FluidKey, string> Names = new Dictionary<FluidKey, string>
    {
        [Water] = "水",
        [Salt] = "盐",
    };

    private PinyinSearchAddon _pinyin = null!;

    [SetUp]
    public void Load() => _pinyin = new PinyinSearchAddon(Dictionary, new SearchConfiguration());

    [TearDown]
    public void Unload() => _pinyin.Dispose();

    [Test]
    public void PlainWords_MatchTheNameAndEachLiquidWithPinyin()
    {
        var service = Service();
        var card = Brine();

        Assert.That(service.Matches(card, "盐"), Is.True, "A liquid that is not in the card name still matches.");
        Assert.That(service.Matches(card, "yan"), Is.True);
        Assert.That(service.Matches(card, "shui"), Is.True);
        Assert.That(service.Matches(card, "90%"), Is.True, "Shares are searchable as the tooltip shows them.");
        Assert.That(service.Matches(card, "-yan"), Is.False);
        Assert.That(service.Matches(card, "oil|yan"), Is.True);
    }

    [Test]
    public void Prefixes_FileTheRuleNamesTypeAndLiquidIdsLikeItemCards()
    {
        var service = Service(new SearchConfiguration(identifiers: SearchMode.RequirePrefix));
        var card = Brine();

        Assert.That(service.Matches(card, "#sea"), Is.True);
        Assert.That(service.Matches(card, "#tank"), Is.True);
        Assert.That(service.Matches(card, "sea"), Is.False, "Rule names need their prefix.");
        Assert.That(service.Matches(card, "@液体"), Is.True);
        Assert.That(service.Matches(card, "@yeti"), Is.True);
        Assert.That(service.Matches(card, "@fluid"), Is.True);
        Assert.That(service.Matches(card, "@liquid"), Is.True);
        Assert.That(service.Matches(card, "@流体"), Is.True);
        Assert.That(service.Matches(card, "@lt"), Is.True);
        Assert.That(service.Matches(card, "@liuti"), Is.True);
        Assert.That(service.Matches(card, "&salt"), Is.True);
        Assert.That(service.Matches(card, "$盐 10%"), Is.True);
    }

    [Test]
    public void IdentifierPrefix_FollowsTheSameSettingAsItems()
    {
        Assert.That(Service().Matches(Brine(), "&salt"), Is.False, "Identifier search is off unless enabled.");
    }

    [Test]
    public void TypePrefix_SeparatesFluidsFromItems()
    {
        var service = Service();
        var item = new SearchDocument("Salt", "salt", itemTypes: new[] { "FOOD", "食物" });

        Assert.That(service.Matches(item, "@fluid"), Is.False);
        Assert.That(service.Matches(Brine(), "@食物"), Is.False);
    }

    [Test]
    public void AnEmptyBucket_HasNoLiquids()
    {
        var document = FluidSearchDocument.Of("Water", Rule(), FluidMixture.Empty, Name, new[] { "流体", "液体" });

        Assert.That(document.Descriptions, Is.Empty);
        Assert.That(document.Identifier, Is.Empty);
    }

    private static SearchDocument Brine() => FluidSearchDocument.Of("水 / 盐", Rule(),
        FluidMixture.Of(new[] { new KeyValuePair<FluidKey, long>(Water, 900), new KeyValuePair<FluidKey, long>(Salt, 100) }),
        Name, new[] { "流体", "液体" });

    private static FluidRuleSlot Rule() => new(0, Array.Empty<FluidCondition>(), "sea", "tank");

    private static string Name(FluidKey key) => Names[key];

    private TerminalSearchService Service(SearchConfiguration? configuration = null)
    {
        var registry = new SearchMatcherRegistry();
        registry.RegisterField(new SearchFieldProvider("tags", document => document.TagNames, options => options.Tags));
        registry.RegisterField(new SearchFieldProvider("types", document => document.ItemTypes, options => options.ItemTypes));
        registry.RegisterField(new SearchFieldProvider("descriptions", document => document.Descriptions, options => options.Descriptions));
        registry.RegisterField(new SearchFieldProvider("identifier", document => new[] { document.Identifier }, options => options.Identifiers));
        foreach (var (id, prefix) in new[] { ("tags", '#'), ("types", '@'), ("descriptions", '$'), ("identifier", '&') })
            registry.RegisterPrefix(prefix, id);
        registry.RegisterMatcher("pinyin", _pinyin.Matches);
        return new TerminalSearchService(registry, configuration ?? new SearchConfiguration());
    }
}
