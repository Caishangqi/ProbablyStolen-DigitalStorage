using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Builds the tag and mod name terms of an item's search document from detached strings.</summary>
internal static class TerminalSearchMetadata
{
    private static readonly Regex RichText = new("<[^>]*>", RegexOptions.CultureInvariant);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>Joins enabled tag terms with the item's type ids and their translated names.</summary>
    internal static IReadOnlyList<string> TagNames(IEnumerable<string?> tags, IEnumerable<string> itemTypes,
        Func<string, string?> resolveTypeName)
    {
        if (tags == null) throw new ArgumentNullException(nameof(tags));
        if (itemTypes == null) throw new ArgumentNullException(nameof(itemTypes));
        if (resolveTypeName == null) throw new ArgumentNullException(nameof(resolveTypeName));
        return Terms(tags.Concat(itemTypes.Distinct(StringComparer.Ordinal)
            .SelectMany(type => new[] { type, resolveTypeName(type) })));
    }

    /// <summary>
    /// Lists the terms a mod is found by: its names, the same names without spaces, and its id. A space ends a query
    /// term, so "Digital Storage" has to match <c>digitalstorage</c> as well.
    /// </summary>
    internal static IReadOnlyList<string> ModNames(string? modId, IEnumerable<string?> names)
    {
        if (names == null) throw new ArgumentNullException(nameof(names));
        return Terms(names.Where(name => name != null).Select(name => RichText.Replace(name!, string.Empty).Trim())
            .SelectMany(name => new[] { name, Whitespace.Replace(name, string.Empty) })
            .Append(modId));
    }

    private static IReadOnlyList<string> Terms(IEnumerable<string?> values) => values
        .Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!)
        .Distinct(StringComparer.Ordinal).ToArray();
}
