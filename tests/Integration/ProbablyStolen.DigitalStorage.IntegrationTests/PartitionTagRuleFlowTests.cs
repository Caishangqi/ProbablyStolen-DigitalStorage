using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class PartitionTagRuleFlowTests
{
    private const string Tag = "CURRENT_PART_DREAM_CAP_MUSH";
    private static readonly CanonicalAttributeSource Attributes = CanonicalAttributeSource.Instance;

    [Test]
    public void PartitionCommit_UsesTheLastCompleteEditUntilTheRangeIsRepaired()
    {
        var item = Tagged(value: 12);
        var stored = new MemoryPartition();
        var overview = new PartitionDraft(PartitionConfig.Empty, 4, 4, () => "rule");
        var added = overview.AddSample(item, 0, detailed: false);
        var detail = new RuleDraft(overview.At(added.Slot)!, Attributes.Read(item));
        detail.AddCondition(PartitionFieldRegistry.TagField(Tag));

        Assert.That(Autosave(), Is.True);
        var baseline = stored.Capture();
        detail.SetOperator(1, PartitionOperator.Range);
        detail.EditInput(1, "overflow", upper: true);
        Assert.That(Autosave(), Is.False);
        Assert.That(stored.Capture(), Is.EqualTo(baseline));
        Assert.That(ReadPartition().Rejection(Tagged(value: 14)), Is.Not.Null);

        detail.EditInput(1, "0014", upper: true);
        Assert.That(Autosave(), Is.True);
        Assert.That(ReadPartition().Rejection(Tagged(value: 14)), Is.Null);
        Assert.That(ReadPartition().Rejection(Tagged(enabled: false, value: 12)), Is.Not.Null);

        bool Autosave()
        {
            if (detail.Validate() != null) return false;
            overview.Replace(detail.Complete());
            var updated = PartitionCommit.Apply(stored, new PartitionConfig(PartitionMode.Whitelist, overview.Rules), stored.Capture().Revision ?? 0);
            Assert.That(updated.Status, Is.EqualTo(PartitionCommitStatus.Applied));
            return true;
        }

        CellPartition ReadPartition() => CellPartition.From(stored.Capture().Interpret().Config, Attributes);
    }

    [TestCase(IOBusKind.Import, false)]
    [TestCase(IOBusKind.Export, false)]
    [TestCase(IOBusKind.Import, true)]
    [TestCase(IOBusKind.Export, true)]
    public void BusDraft_PersistsItemAndGlobalNumericTagRules(IOBusKind kind, bool global)
    {
        var item = Tagged(value: 12);
        var persisted = string.Empty;
        var bus = new BusDraft(kind, BusConfig.Empty, readOnly: false, () => new[] { (0, 0, 0) }, () => "rule", (config, _) =>
        {
            persisted = kind == IOBusKind.Import ? ImportBusConfigCodec.Encode(config) : ExportBusConfigCodec.Encode(config);
            return true;
        });
        bus.Open(0);
        var rule = global ? PartitionRule.ForSample("rule", 0, item) : bus.List!.At(bus.List.AddSample(item, 0, detailed: false).Slot)!;
        var detail = new RuleDraft(rule, Attributes.Read(item));
        var offered = SampleConditions.For(item, Attributes).Single(entry => entry.Condition.FieldId == PartitionFieldRegistry.TagField(Tag));
        detail.AddConditions(new[] { offered.Condition });
        detail.SetOperator(1, PartitionOperator.Ne);
        if (global) Assert.That(bus.AddGlobal(detail.Complete()), Is.True);
        else bus.List!.Replace(detail.Complete());

        var success = kind == IOBusKind.Import
            ? ImportBusConfigCodec.TryDecode(persisted, out var decoded, out _, out var dropped)
            : ExportBusConfigCodec.TryDecode(persisted, out decoded, out _, out dropped);
        Assert.That(success, Is.True);
        Assert.That(dropped, Is.Zero);
        var filter = new BusFilter(kind, decoded.Slots.Single(), Attributes);
        Assert.That((global ? filter.GlobalRules : filter.ItemRules).Single().Conditions[1].Operator, Is.EqualTo(PartitionOperator.Ne));
        Assert.That(filter.Admits(Tagged(value: 13)), Is.True);
        Assert.That(filter.Admits(item), Is.False);
        Assert.That(filter.Admits(Tagged(enabled: false, value: 13)), Is.False);
    }

    [Test]
    public void CategoryEditor_PersistsTheTypedThresholdAndUsesItAfterReopening()
    {
        var data = new MemoryCategory();
        var editor = new CategoryConfigEditor(new CategoryConfigStore(data));
        var categoryId = editor.Add(_ => "Extracts")!;
        var detail = new RuleDraft(editor.NewRule(categoryId)!, null);
        detail.AddCondition(PartitionFieldRegistry.TagField(Tag));
        detail.EditInput(0, "0012");
        detail.SetOperator(0, PartitionOperator.Ge);

        Assert.That(editor.SaveRule(categoryId, detail.Complete()), Is.True);
        var read = new CategoryConfigStore(data).Read();
        Assert.That(read.DroppedRules, Is.Zero);
        var filter = new CategoryPartitionList(read.Config!.Categories);
        Assert.That(filter.IsListed(Tagged(value: 13)), Is.True);
        Assert.That(filter.IsListed(Tagged(value: 11)), Is.False);
        Assert.That(filter.IsListed(Tagged(enabled: false, value: 13)), Is.False);
    }

    [Test]
    public void CategoryEditor_RetriesTheSameThresholdWhenTheFirstWriteFails()
    {
        var data = new MemoryCategory();
        var editor = new CategoryConfigEditor(new CategoryConfigStore(data));
        var categoryId = editor.Add(_ => "Extracts")!;
        var detail = new RuleDraft(editor.NewRule(categoryId)!, null);
        var row = detail.AddCondition(PartitionFieldRegistry.TagField(Tag));
        detail.EditInput(0, "12");
        Assert.That(editor.SaveRule(categoryId, detail.Complete()), Is.True);

        data.RefuseNextWrite = true;
        Assert.That(detail.EditInput(0, "0014"), Is.True);
        Assert.That(editor.SaveRule(categoryId, detail.Complete()), Is.False);
        Assert.That(editor.MessageKey, Is.EqualTo(CategoryConfigEditor.WriteFailedKey));
        Assert.That(editor.Find(categoryId)!.Rules.Single().Conditions[0].Target, Is.EqualTo(PartitionValue.Of(12)));

        Assert.That(detail.EditInput(0, row.InputText()), Is.False);
        Assert.That(editor.SaveRule(categoryId, detail.Complete()), Is.True);
        Assert.That(editor.Find(categoryId)!.Rules.Single().Conditions[0].Target, Is.EqualTo(PartitionValue.Of(14)));
    }

    private static ItemKey Tagged(bool enabled = true, int value = 0) => CanonicalIdentityEncoder.Encode(new CanonicalIdentityInput(
        "bottle", Array.Empty<string>(), new[] { new CanonicalIdentityTag(Tag, enabled: enabled, valueInt: value) },
        Array.Empty<CanonicalIdentityFeature>()));

    private sealed class MemoryPartition : ICellPartitionStore
    {
        private PartitionSnapshot _snapshot = new(null, null, null, false);

        public PartitionSnapshot Capture() => _snapshot;

        public void Replace(PartitionSnapshot snapshot) => _snapshot = snapshot;
    }

    private sealed class MemoryCategory : ITerminalFeatureData
    {
        private string? _value;

        public bool RefuseNextWrite { get; set; }

        public string? Read(string key) => _value;

        public bool TryWrite(string key, string value)
        {
            if (RefuseNextWrite)
            {
                RefuseNextWrite = false;
                return false;
            }
            _value = value;
            return true;
        }
    }
}
