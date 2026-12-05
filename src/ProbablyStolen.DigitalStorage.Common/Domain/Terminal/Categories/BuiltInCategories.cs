using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

/// <summary>Builds the fixed categories of the game's item types.</summary>
public static class BuiltInCategories
{
    /// <summary>
    /// Creates one category per type: the major types first in their order, then the remaining types in theirs.
    /// Blank and repeated types are skipped.
    /// </summary>
    public static IReadOnlyList<TerminalCategory> Create(IEnumerable<string> allTypes, IEnumerable<string> majorTypes)
    {
        if (allTypes == null) throw new ArgumentNullException(nameof(allTypes));
        if (majorTypes == null) throw new ArgumentNullException(nameof(majorTypes));
        return majorTypes.Concat(allTypes).Where(type => !string.IsNullOrWhiteSpace(type))
            .Distinct(StringComparer.Ordinal).Select(TerminalCategory.BuiltIn).ToArray();
    }
}
