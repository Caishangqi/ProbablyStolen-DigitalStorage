using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.CategoryTerminal;

[TestFixture]
public sealed class CategoryConfigEditorTests
{
    private MemoryData _data = null!;
    private CategoryConfigEditor _editor = null!;

    [SetUp]
    public void Build()
    {
        _data = new MemoryData();
        _editor = new CategoryConfigEditor(new CategoryConfigStore(_data));
    }

    [Test]
    public void Add_UsesTheFirstFreeDefaultNameAndSaves()
    {
        var first = _editor.Add(Name);
        var second = _editor.Add(Name);

        Assert.That(new[] { first, second }, Is.EqualTo(new[] { "c1", "c2" }));
        Assert.That(_editor.Config!.Categories.Select(category => category.Name), Is.EqualTo(new[] { "Category 1", "Category 2" }));
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.SavedKey));
    }

    [Test]
    public void Add_GivesEachNewCategoryTheNextPresetColor()
    {
        for (var index = 0; index <= StackingMarker.Presets.Count; index++) _editor.Add(Name);

        var colors = _editor.Config!.Categories.Select(category => category.Color!.Value).ToArray();
        Assert.That(colors.Take(StackingMarker.Presets.Count), Is.EqualTo(StackingMarker.Presets.Select(preset => preset.Rgb)));
        Assert.That(colors.Last(), Is.EqualTo(StackingMarker.Presets[0].Rgb), "The presets start over once all are used.");
    }

    [Test]
    public void SetColor_SavesAValidColorAndIgnoresAnUnchangedOne()
    {
        var id = _editor.Add(Name)!;

        Assert.That(_editor.SetColor(id, " #f80 "), Is.True);
        Assert.That(_editor.Find(id)!.Color, Is.EqualTo(0xFF8800));
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.SavedKey));
        var stored = _data.Values[CategoryTerminalModule.ConfigTag];
        Assert.That(_editor.SetColor(id, "#FF8800"), Is.False);
        Assert.That(_data.Values[CategoryTerminalModule.ConfigTag], Is.EqualTo(stored));
    }

    [TestCase("")]
    [TestCase("FF8800")]
    [TestCase("#FF88")]
    [TestCase("#GG8800")]
    public void SetColor_RefusesTextThatIsNotAColorAndKeepsTheOld(string text)
    {
        var id = _editor.Add(Name)!;
        var stored = _data.Values[CategoryTerminalModule.ConfigTag];

        Assert.That(_editor.SetColor(id, text), Is.False);
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.InvalidColorKey));
        Assert.That(_data.Values[CategoryTerminalModule.ConfigTag], Is.EqualTo(stored));
    }

    [Test]
    public void Add_AtTheLimit_SavesNothingAndSaysWhy()
    {
        for (var index = 0; index < TerminalCategoryConfig.MaxCategories; index++) _editor.Add(Name);
        var stored = _data.Values[CategoryTerminalModule.ConfigTag];

        Assert.That(_editor.Add(Name), Is.Null);
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.LimitKey));
        Assert.That(_data.Values[CategoryTerminalModule.ConfigTag], Is.EqualTo(stored));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("a\tb")]
    [TestCase("123456789012345678901234567890123")]
    public void Rename_RefusesAnInvalidNameAndKeepsTheOld(string name)
    {
        var id = _editor.Add(Name)!;

        Assert.That(_editor.Rename(id, name), Is.False);
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.InvalidNameKey));
        Assert.That(_editor.Find(id)!.Name, Is.EqualTo("Category 1"));
    }

    [Test]
    public void Rename_TrimsAndSaves()
    {
        var id = _editor.Add(Name)!;

        Assert.That(_editor.Rename(id, "  Food "), Is.True);
        Assert.That(_editor.Find(id)!.Name, Is.EqualTo("Food"));
    }

    [Test]
    public void Remove_DeletesAndSaysSo()
    {
        var id = _editor.Add(Name)!;

        Assert.That(_editor.Remove(id), Is.True);
        Assert.That(_editor.Config!.Categories, Is.Empty);
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.DeletedKey));
    }

    [Test]
    public void NewRule_IsStoredOnlyOnceValid()
    {
        var id = _editor.Add(Name)!;
        var empty = _editor.NewRule(id)!;

        Assert.That(_editor.SaveRule(id, empty), Is.False, "A rule without conditions is not saved.");
        Assert.That(_editor.Find(id)!.Rules, Is.Empty);
        var valid = Valid(empty);
        Assert.That(_editor.SaveRule(id, valid), Is.True);
        Assert.That(_editor.Find(id)!.Rules.Single().RuleId, Is.EqualTo(empty.RuleId));
    }

    [Test]
    public void NewRule_TakesAFreshIdAndPosition()
    {
        var id = _editor.Add(Name)!;
        var first = _editor.NewRule(id)!;
        _editor.SaveRule(id, Valid(first));
        var second = _editor.NewRule(id)!;

        Assert.That(second.RuleId, Is.Not.EqualTo(first.RuleId));
        Assert.That(second.Slot, Is.Not.EqualTo(first.Slot));
        Assert.That(_editor.SaveRule(id, Valid(second)), Is.True);
        Assert.That(_editor.Find(id)!.Rules, Has.Count.EqualTo(2));
    }

    [Test]
    public void SaveRule_ReplacesTheRuleWithTheSameId()
    {
        var id = _editor.Add(Name)!;
        var rule = Valid(_editor.NewRule(id)!);
        _editor.SaveRule(id, rule);
        var renamed = rule.With(name: "Edited");

        Assert.That(_editor.SaveRule(id, renamed), Is.True);
        Assert.That(_editor.Find(id)!.Rules.Single().Name, Is.EqualTo("Edited"));
    }

    [Test]
    public void RemoveRule_DeletesOnlyThatRule()
    {
        var id = _editor.Add(Name)!;
        var first = Valid(_editor.NewRule(id)!);
        _editor.SaveRule(id, first);
        var second = Valid(_editor.NewRule(id)!);
        _editor.SaveRule(id, second);

        Assert.That(_editor.RemoveRule(id, first.RuleId), Is.True);
        Assert.That(_editor.Find(id)!.Rules.Select(rule => rule.RuleId), Is.EqualTo(new[] { second.RuleId }));
    }

    [Test]
    public void UnreadableConfiguration_RefusesEveryEditAndKeepsTheText()
    {
        _data.Values[CategoryTerminalModule.ConfigTag] = "categories\t9";

        Assert.That(_editor.IsEditable, Is.False);
        Assert.That(_editor.Add(Name), Is.Null);
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.ReadOnlyKey));
        Assert.That(_data.Values[CategoryTerminalModule.ConfigTag], Is.EqualTo("categories\t9"));
    }

    [Test]
    public void RefusedWrite_KeepsTheConfigurationReadBefore()
    {
        var id = _editor.Add(Name)!;
        _data.RefuseWrites = true;

        Assert.That(_editor.Rename(id, "Food"), Is.False);
        Assert.That(_editor.MessageKey, Is.EqualTo(CategoryConfigEditor.WriteFailedKey));
        Assert.That(_editor.Find(id)!.Name, Is.EqualTo("Category 1"));
    }

    private static string Name(int number) => "Category " + number;

    private static PartitionRule Valid(PartitionRule rule) => rule.With(conditions: new[]
    {
        new PartitionCondition(PartitionFieldRegistry.Type, PartitionOperator.Contains, PartitionValue.Of("FOOD"))
    });

    private sealed class MemoryData : ITerminalFeatureData
    {
        internal Dictionary<string, string> Values { get; } = new();
        internal bool RefuseWrites { get; set; }

        public string? Read(string key) => Values.TryGetValue(key, out var value) ? value : null;

        public bool TryWrite(string key, string value)
        {
            if (RefuseWrites) return false;
            Values[key] = value;
            return true;
        }
    }
}
