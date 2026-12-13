using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class KeyTypeSelectionTests
{
    private int _changes;

    [Test]
    public void StartsWithEveryAllowedType()
    {
        var selection = Create();

        Assert.That(selection.EnabledSet(), Is.EqualTo(new[] { KeyType.Items(), KeyType.Fluids() }));
        Assert.That(selection.Enabled().Values, Is.All.True);
    }

    [Test]
    public void TheLastShownTypeCannotBeHidden()
    {
        var selection = Create();

        selection.SetEnabled(KeyType.Fluids(), false);
        selection.SetEnabled(KeyType.Items(), false);

        Assert.That(selection.EnabledSet(), Is.EqualTo(new[] { KeyType.Items() }));
        Assert.That(_changes, Is.EqualTo(1), "Refused changes do not notify.");
    }

    [Test]
    public void DisallowedTypesAreNeverShown()
    {
        var selection = Create(type => type != KeyType.Fluids());

        selection.SetEnabled(KeyType.Fluids(), true);
        selection.Cycle();

        Assert.That(selection.IsEnabled(KeyType.Fluids()), Is.False);
        Assert.That(selection.Enabled().Keys, Is.EqualTo(new[] { KeyType.Items() }));
        Assert.That(_changes, Is.Zero, "One allowed type leaves nothing to cycle.");
    }

    [Test]
    public void CycleGoesBothThenEachAloneThenBoth()
    {
        var selection = Create();
        var seen = new List<string>();

        for (var step = 0; step < 3; step++)
        {
            selection.Cycle();
            seen.Add(string.Join(",", selection.EnabledSet().Select(type => type.Id)));
        }

        Assert.That(seen, Is.EqualTo(new[] { "items", "fluids", "items,fluids" }));
        Assert.That(_changes, Is.EqualTo(3));
    }

    [Test]
    public void WriteAndReadRoundTrip()
    {
        var data = new MemoryData();
        var selection = Create();
        selection.SetEnabled(KeyType.Items(), false);
        selection.Write(data);

        var restored = Create();
        restored.Read(data);

        Assert.That(data.Values[KeyTypeSelection.DataKey], Is.EqualTo("fluids"));
        Assert.That(restored.EnabledSet(), Is.EqualTo(new[] { KeyType.Fluids() }));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("gas,mana")]
    public void UnreadableDataKeepsTheCurrentSet(string? text)
    {
        var data = new MemoryData();
        if (text != null) data.Values[KeyTypeSelection.DataKey] = text;
        var selection = Create();

        selection.Read(data);

        Assert.That(selection.EnabledSet(), Has.Count.EqualTo(2));
        Assert.That(_changes, Is.Zero);
    }

    [Test]
    public void ThePredicateFollowsLaterChanges()
    {
        var selection = Create();
        var shown = selection.EnabledPredicate();

        selection.SetEnabled(KeyType.Items(), false);

        Assert.That(shown(KeyType.Items()), Is.False);
        Assert.That(shown(KeyType.Fluids()), Is.True);
    }

    private KeyTypeSelection Create(System.Predicate<KeyType>? allow = null)
    {
        _changes = 0;
        return new KeyTypeSelection(_ => _changes++, allow ?? (_ => true));
    }

    private sealed class MemoryData : ITerminalFeatureData
    {
        public Dictionary<string, string> Values { get; } = new();

        public string? Read(string key) => Values.TryGetValue(key, out var value) ? value : null;

        public bool TryWrite(string key, string value)
        {
            Values[key] = value;
            return true;
        }
    }
}
