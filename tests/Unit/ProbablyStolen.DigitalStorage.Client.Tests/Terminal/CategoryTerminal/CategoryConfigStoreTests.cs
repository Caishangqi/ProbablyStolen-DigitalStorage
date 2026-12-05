using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.CategoryTerminal;

[TestFixture]
public sealed class CategoryConfigStoreTests
{
    private readonly List<string> _log = new();
    private MemoryData _data = null!;
    private CategoryConfigStore _store = null!;

    [SetUp]
    public void Build()
    {
        _log.Clear();
        _data = new MemoryData();
        _store = new CategoryConfigStore(_data, _log.Add);
    }

    [Test]
    public void MissingTag_ReadsAsEmptyWithoutWriting()
    {
        var read = _store.Read();

        Assert.That(read.Status, Is.EqualTo(TerminalCategoryReadStatus.Missing));
        Assert.That(read.Config!.Categories, Is.Empty);
        Assert.That(_data.Values, Is.Empty);
        Assert.That(_log, Is.Empty);
    }

    [Test]
    public void Commit_SavesAndReadsBack()
    {
        var candidate = TerminalCategoryConfig.Empty.Add("Food", 0x4CD964, out _);

        Assert.That(_store.TryCommit(candidate), Is.EqualTo(CategoryCommitResult.Saved));
        Assert.That(_store.Read().Config!.Find("c1")!.Name, Is.EqualTo("Food"));
    }

    [Test]
    public void UnreadableTag_RefusesCommitAndKeepsTheText()
    {
        _data.Values[CategoryTerminalModule.ConfigTag] = "categories\t9";

        Assert.That(_store.TryCommit(TerminalCategoryConfig.Empty), Is.EqualTo(CategoryCommitResult.Refused));
        Assert.That(_data.Values[CategoryTerminalModule.ConfigTag], Is.EqualTo("categories\t9"));
        Assert.That(_log, Has.Count.EqualTo(1));
        _store.Read();
        Assert.That(_log, Has.Count.EqualTo(1), "The same text is reported once.");
    }

    [Test]
    public void UnreadableConfiguration_RefusesCommit()
    {
        const string future = "categories\t9\nanything";
        _data.Values[CategoryTerminalModule.ConfigTag] = future;

        Assert.That(_store.TryCommit(TerminalCategoryConfig.Empty), Is.EqualTo(CategoryCommitResult.Refused));
        Assert.That(_data.Values[CategoryTerminalModule.ConfigTag], Is.EqualTo(future));
    }

    [Test]
    public void OversizedConfiguration_IsNotWritten()
    {
        var config = TerminalCategoryConfig.Empty;
        for (var index = 0; index < TerminalCategoryConfig.MaxCategories; index++)
        {
            config = config.Add(new string('x', 30) + index.ToString("00"), 0x4CD964, out var created);
            config = config.WithRules(created.Id, Enumerable.Range(0, 8).Select(slot => Rule("rule-" + slot, slot)).ToArray());
        }

        Assert.That(_store.TryCommit(config), Is.EqualTo(CategoryCommitResult.TooLarge));
        Assert.That(_data.Values, Is.Empty);
    }

    [Test]
    public void RefusedWrite_KeepsThePreviousConfiguration()
    {
        _store.TryCommit(TerminalCategoryConfig.Empty.Add("Food", 0x4CD964, out _));
        _data.RefuseWrites = true;

        Assert.That(_store.TryCommit(TerminalCategoryConfig.Empty), Is.EqualTo(CategoryCommitResult.WriteFailed));
        Assert.That(_store.Read().Config!.Categories, Has.Count.EqualTo(1));
    }

    [Test]
    public void MismatchedReadBack_IsAFailedWrite()
    {
        _data.Corrupt = true;

        Assert.That(_store.TryCommit(TerminalCategoryConfig.Empty.Add("Food", 0x4CD964, out _)), Is.EqualTo(CategoryCommitResult.WriteFailed));
    }

    private static PartitionRule Rule(string id, int slot) => new(id, slot, null, null, new[]
    {
        new PartitionCondition(PartitionFieldRegistry.Type, PartitionOperator.Contains, PartitionValue.Of("TYPE_" + id))
    });

    private sealed class MemoryData : ITerminalFeatureData
    {
        internal Dictionary<string, string> Values { get; } = new();
        internal bool RefuseWrites { get; set; }
        internal bool Corrupt { get; set; }

        public string? Read(string key) => Values.TryGetValue(key, out var value) ? value : null;

        public bool TryWrite(string key, string value)
        {
            if (RefuseWrites) return false;
            Values[key] = Corrupt ? "categories\t1" : value;
            return true;
        }
    }
}
