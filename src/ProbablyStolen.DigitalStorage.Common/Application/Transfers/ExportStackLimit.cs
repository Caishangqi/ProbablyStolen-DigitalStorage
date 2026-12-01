using System;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

internal static class ExportStackLimit
{
    internal static int Request(int rootUnits, long allowance, bool existingStack) => existingStack
        ? (int)Math.Min(rootUnits, allowance)
        : rootUnits <= allowance ? rootUnits : 0;
}
