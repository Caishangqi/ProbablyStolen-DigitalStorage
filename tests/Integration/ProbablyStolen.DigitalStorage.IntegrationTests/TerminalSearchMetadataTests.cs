using System;
using System.IO;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

public sealed class TerminalSearchMetadataTests
{
    private static PinyinSearchAddon Pinyin() => new(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Resources", "pinyin-dictionary.txt")), new SearchConfiguration());

    private static TerminalSearchService Service(PinyinSearchAddon addon, SearchConfiguration? configuration = null)
    {
        var registry = new SearchMatcherRegistry();
        registry.RegisterField(new SearchFieldProvider("tags", document => document.TagNames, config => config.Tags));
        registry.RegisterField(new SearchFieldProvider("mod_names", document => document.ModNames, config => config.ModNames));
        registry.RegisterPrefix('#', "tags");
        registry.RegisterPrefix('@', "mod_names");
        registry.RegisterMatcher("pinyin", addon.Matches);
        return new TerminalSearchService(registry, configuration ?? new SearchConfiguration());
    }

    private static SearchDocument ItemOf(string modId, params string?[] names) =>
        new("Sample", modNames: TerminalSearchMetadata.ModNames(modId, names));

    [TestCase("#日用")]
    [TestCase("#riyong")]
    [TestCase("#RIYONG")]
    [TestCase("#ryp")]
    [TestCase("#ri用")]
    [TestCase("#ri4yong4")]
    [TestCase("#household_good")]
    public void ItemType_IsFoundAsATagByChinesePinyinAndIdentifier(string query)
    {
        using var addon = Pinyin();
        var service = Service(addon);
        var document = new SearchDocument("Household sample",
            tagNames: TerminalSearchMetadata.TagNames(new[] { "OTHER_TAG" }, new[] { "HOUSEHOLD_GOOD" }, _ => "日用品"));

        Assert.That(service.Matches(document, query), Is.True);
        Assert.That(service.Matches(document, query.Substring(1)), Is.False, "Tags require their prefix by default.");
        Assert.That(service.Matches(document, "@" + query.Substring(1)), Is.False, "The mod prefix does not search types.");
    }

    [Test]
    public void TagNames_KeepTagsFirstAndDropBlanksAndRepeats()
    {
        var calls = 0;
        var names = TerminalSearchMetadata.TagNames(new[] { "HOUSEHOLD_GOOD", null, " ", "OTHER" },
            new[] { "HOUSEHOLD_GOOD", "HOUSEHOLD_GOOD" }, _ =>
            {
                calls++;
                return "日用品";
            });

        Assert.That(names, Is.EqualTo(new[] { "HOUSEHOLD_GOOD", "OTHER", "日用品" }));
        Assert.That(calls, Is.EqualTo(1));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    [TestCase("UNKNOWN_TYPE")]
    public void TagNames_WithoutATypeTranslationKeepOnlyTheIdentifier(string? translation) =>
        Assert.That(TerminalSearchMetadata.TagNames(Array.Empty<string>(), new[] { "UNKNOWN_TYPE" }, _ => translation),
            Is.EqualTo(new[] { "UNKNOWN_TYPE" }));

    [TestCase("@ital")]
    [TestCase("@stora")]
    [TestCase("@STORA")]
    [TestCase("@tal_st")]
    [TestCase("@digital_storage")]
    [TestCase("@digitalstorage")]
    [TestCase("@talsto")]
    [TestCase("@\"digital storage\"")]
    [TestCase("@数字存储")]
    [TestCase("@存储")]
    [TestCase("@shuzicunchu")]
    [TestCase("@cunchu")]
    [TestCase("@szcc")]
    [TestCase("@cc")]
    [TestCase("@数zi")]
    public void ModNames_MatchAnyPartOfTheIdNameOrPinyin(string query)
    {
        using var addon = Pinyin();
        var service = Service(addon);
        var document = ItemOf("digital_storage", "数字存储", "Digital Storage");

        Assert.That(service.Matches(document, query), Is.True);
        Assert.That(service.Matches(ItemOf("agri_expansion", "Agri Expansion"), query), Is.False);
        Assert.That(service.Matches(new SearchDocument("Sample"), query), Is.False, "The game's own items have no mod.");
    }

    [TestCase("@shanghuo")]
    [TestCase("@dsshang")]
    [TestCase("@s上h")]
    public void ModNames_MatchPinyinAcrossLatinAndChineseText(string query)
    {
        using var addon = Pinyin();
        Assert.That(Service(addon).Matches(ItemOf("ds_stocking", "DS 上货助手"), query), Is.True);
    }

    [Test]
    public void ModNames_CombineWithOperatorsAndFollowTheirMode()
    {
        using var addon = Pinyin();
        var service = Service(addon);
        var document = ItemOf("digital_storage", "Digital Storage");

        Assert.That(service.Matches(document, "@agri|@stora"), Is.True);
        Assert.That(service.Matches(document, "sample @ital"), Is.True);
        Assert.That(service.Matches(document, "-@ital"), Is.False);
        Assert.That(service.Matches(document, "@"), Is.False);
        Assert.That(service.Matches(document, "ital"), Is.False, "Mod names require their prefix by default.");

        service.UpdateConfiguration(new SearchConfiguration(modNames: SearchMode.Enabled));
        Assert.That(service.Matches(document, "ital"), Is.True);
        service.UpdateConfiguration(new SearchConfiguration(modNames: SearchMode.Disabled));
        Assert.That(service.Matches(document, "@ital"), Is.False);
    }

    [Test]
    public void ModNames_StripRichTextAndDropBlanksAndRepeats()
    {
        Assert.That(TerminalSearchMetadata.ModNames("my_mod",
                new[] { "<color=#FF0000>My  Mod</color>", null, "", "<b></b>", "My  Mod" }),
            Is.EqualTo(new[] { "My  Mod", "MyMod", "my_mod" }));
    }
}
