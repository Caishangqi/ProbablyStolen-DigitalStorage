using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Bus;

[TestFixture]
public sealed class BusSlotMessageTests
{
    [TestCase(null, null)]
    [TestCase(null, "bus_moves_everything")]
    [TestCase("bus_save_failed", "bus_moves_everything")]
    public void Select_UpdatesRecoveryNoticeAndPreservesActionMessages(string? action, string? warning)
    {
        const string pending = "bus_status_config_recovery_pending";
        const string failed = "bus_status_config_recovery_failed";

        Assert.That(BusSlotMessage.Select(action, pending, warning), Is.EqualTo(action ?? pending));
        Assert.That(BusSlotMessage.Select(action, failed, warning), Is.EqualTo(action ?? failed));
        Assert.That(BusSlotMessage.Select(action, pending, warning), Is.EqualTo(action ?? pending));
        Assert.That(BusSlotMessage.Select(action, null, warning), Is.EqualTo(action ?? warning));
    }
}
