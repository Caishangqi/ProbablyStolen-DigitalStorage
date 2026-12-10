using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

internal sealed class UiObstacleKeyTests
{
    [Test]
    public void Key_UsesOwnerIdentityAndOwnerLocalId()
    {
        var firstOwner = new object();
        var secondOwner = new object();

        var first = new UiObstacleKey(firstOwner, "badge");
        var same = new UiObstacleKey(firstOwner, "badge");
        var otherOwner = new UiObstacleKey(secondOwner, "badge");
        var otherId = new UiObstacleKey(firstOwner, "contents");

        Assert.That(first, Is.EqualTo(same));
        Assert.That(first.GetHashCode(), Is.EqualTo(same.GetHashCode()));
        Assert.That(first, Is.Not.EqualTo(otherOwner));
        Assert.That(first, Is.Not.EqualTo(otherId));
    }
}
