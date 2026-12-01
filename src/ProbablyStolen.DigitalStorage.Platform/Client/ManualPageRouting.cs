using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal static class ManualPageRouting
{
    internal const string Contents = "toc";
    internal const string Prefix = "goto:";

    internal static bool IsPageAction(string? action) => action?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    internal static int FindActionPage(IEnumerable<string?> pageKeys, string action) =>
        IsPageAction(action) ? FindPage(pageKeys, action.Substring(Prefix.Length)) : -1;

    internal static int FindPage(IEnumerable<string?> pageKeys, string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return -1;
        var match = -1;
        var index = 0;
        foreach (var key in pageKeys)
        {
            if (string.Equals(key, target, StringComparison.Ordinal))
            {
                if (match >= 0) return -1;
                match = index;
            }
            index++;
        }
        return match;
    }
}
