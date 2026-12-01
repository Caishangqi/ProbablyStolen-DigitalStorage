using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusTransferContextTests
{
    [Test]
    public void NewContext_HasDoneNoWork()
    {
        var context = new BusTransferContext(64);

        Assert.That((context.OperationsRemaining, context.HasOperationsLeft, context.HasDoneWork), Is.EqualTo((64, true, false)));
    }

    [Test]
    public void Reducing_SpendsAtLeastOneOperation()
    {
        var context = new BusTransferContext(3);

        context.ReduceOperations(0);
        Assert.That((context.OperationsRemaining, context.HasDoneWork), Is.EqualTo((2, true)));

        context.ReduceOperations(5);
        Assert.That((context.OperationsRemaining, context.HasOperationsLeft), Is.EqualTo((0, false)));
    }

    [Test]
    public void NegativeBudget_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new BusTransferContext(-1)));
    }
}
