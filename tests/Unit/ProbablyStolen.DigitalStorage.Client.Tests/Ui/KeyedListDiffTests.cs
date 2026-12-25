using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Ui;

[TestFixture]
public sealed class KeyedListDiffTests
{
    [TestCase("abc", "abc", "", "", false, TestName = "Unchanged")]
    [TestCase("", "ab", "", "ab", false, TestName = "First build")]
    [TestCase("abc", "abcd", "", "d", false, TestName = "Added last")]
    [TestCase("abc", "abdc", "", "d", true, TestName = "Added in the middle")]
    [TestCase("abc", "dabc", "", "d", true, TestName = "Added first")]
    [TestCase("abc", "bc", "a", "", false, TestName = "Removed first")]
    [TestCase("abc", "ac", "b", "", false, TestName = "Removed in the middle")]
    [TestCase("abc", "ab", "c", "", false, TestName = "Removed last")]
    [TestCase("abc", "cab", "", "", true, TestName = "Moved")]
    [TestCase("abc", "adc", "b", "d", true, TestName = "Replaced")]
    [TestCase("ab", "", "ab", "", false, TestName = "Cleared")]
    public void Compare_FindsWhatChanged(string before, string after, string removed, string added, bool orderChanged)
    {
        var diff = KeyedListDiff<char>.Compare(before.ToArray(), after.ToArray());

        Assert.That(diff.Removed, Is.EqualTo(removed.ToArray()));
        Assert.That(diff.Added.Select(index => after[index]), Is.EqualTo(added.ToArray()));
        Assert.That(diff.OrderChanged, Is.EqualTo(orderChanged));

        // What the list control does: drop, append, and place every row only when the order changed.
        var rows = new List<char>(before.Where(key => !diff.Removed.Contains(key)));
        rows.AddRange(diff.Added.Select(index => after[index]));
        Assert.That(rows.SequenceEqual(after), Is.EqualTo(!orderChanged));
    }

    [Test]
    public void Compare_RefusesRepeatedKeys() =>
        Assert.Throws<ArgumentException>(new Action(() => KeyedListDiff<char>.Compare(new[] { 'a' }, new[] { 'b', 'b' })));
}
