using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Ui.Animation;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Ui;

public sealed class ScalePulseTests
{
    [Test]
    public void Sample_AfterTrigger_RisesAndSettlesToRest()
    {
        var pulse = new ScalePulse(0.14, 1.12f);
        Assert.That(pulse.Sample(1), Is.EqualTo(1f));

        pulse.Trigger(1);

        Assert.That(pulse.Sample(1), Is.EqualTo(1f));
        Assert.That(pulse.Sample(1.014), Is.InRange(1f, 1.12f));
        Assert.That(pulse.Sample(1.028), Is.EqualTo(1.12f).Within(0.0001f));
        Assert.That(pulse.Sample(1.084), Is.EqualTo(1.03f).Within(0.0001f));
        Assert.That(pulse.Sample(1.141), Is.EqualTo(1f));
    }

    [Test]
    public void Trigger_WhileRunning_PreservesProgressAndAcceptsTheNextPulseAtRest()
    {
        var pulse = new ScalePulse(0.14, 1.12f);
        pulse.Trigger(1);
        var before = pulse.Sample(1.09);

        pulse.Trigger(1.09);

        Assert.That(pulse.Sample(1.09), Is.EqualTo(before));
        Assert.That(pulse.Sample(1.141), Is.EqualTo(1f));
        pulse.Trigger(1.141);
        Assert.That(pulse.Sample(1.169), Is.EqualTo(1.12f).Within(0.0001f));
    }

    [Test]
    public void Reset_DuringPulse_ClearsTheScaleAndAllowsImmediateReuse()
    {
        var pulse = new ScalePulse(0.14, 1.12f);
        pulse.Trigger(1);

        pulse.Reset();

        Assert.That(pulse.Sample(1.028), Is.EqualTo(1f));
        pulse.Trigger(1.03);
        Assert.That(pulse.Sample(1.058), Is.EqualTo(1.12f).Within(0.0001f));
    }
}
