using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Items;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
public sealed class UnreadableIdentityMergeTests
{
    [TearDown]
    public void RestoreDefault() => StorageService.SetMergeUnreadable(false);

    [Test]
    public void MergeOn_UnreadableItemsOfOneId_ShareOneUnverifiedKey()
    {
        StorageService.SetMergeUnreadable(true);

        var first = StorageService.Identify(Unreadable("evidence_box", 1), out var failure);
        var second = StorageService.Identify(Unreadable("evidence_box", 2));
        var other = StorageService.Identify(Unreadable("ras", 3));
        var readable = StorageService.Identify(new GameItemElement("evidence_box") { uniqueId = 4 });

        Assert.That(failure, Is.EqualTo(NativeItemIdentityFailure.UnsupportedGraph));
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.EqualTo(first));
        Assert.That(FallbackItemKey.IsUnverified(first!), Is.True);
        Assert.That(other, Is.Not.EqualTo(first), "Items with another identifier stay apart.");
        Assert.That(readable, Is.Not.Null);
        Assert.That(readable, Is.Not.EqualTo(first), "A fully read item never joins the unverified entry.");
        Assert.That(StorageService.TryGetFallbackReason(first!, out var reason), Is.True);
        Assert.That(reason.At, Is.EqualTo("evidence_box/node:Mod.Lock"));
    }

    [Test]
    public void MergeOff_EachUnreadableItemKeepsItsOwnKey()
    {
        var firstItem = Unreadable("evidence_box", 1);
        var first = StorageService.Identify(firstItem);
        var second = StorageService.Identify(Unreadable("evidence_box", 2));

        Assert.That(second, Is.Not.EqualTo(first));
        Assert.That(FallbackItemKey.IsUnverified(first!), Is.False);
        Assert.That(StorageService.Identify(firstItem), Is.EqualTo(first), "One item keeps its key for the session.");
    }

    private static GameItem Unreadable(string identifier, int uniqueId) =>
        new GameItemElement(identifier) { uniqueId = uniqueId, UnreadableAt = identifier + "/node:Mod.Lock" };
}
