using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>
/// What a cell's pages held when the game was last saved: each stored root's place, a few of its plain fields and its
/// type. Only a hint for reading the pages after a load; a root whose place or fields differ is read as usual, and a
/// record that cannot be parsed is ignored as a whole. Never the record of what a cell holds.
/// </summary>
internal sealed class CellContentsRecord
{
    internal const string Header = "DSC1";
    private const char Separator = '\t';

    internal CellContentsRecord(ulong layoutHash, IReadOnlyList<ItemKey> types, IReadOnlyList<RootRecord> roots)
    {
        LayoutHash = layoutHash;
        Types = types;
        Roots = roots;
    }

    /// <summary>The hash of the layout text the pages had; page numbers mean nothing under another layout.</summary>
    internal ulong LayoutHash { get; }

    internal IReadOnlyList<ItemKey> Types { get; }

    internal IReadOnlyList<RootRecord> Roots { get; }

    /// <summary>Gets whether a type can be written: canonical, with an identifier the text format can hold.</summary>
    internal static bool CanRecord(ItemKey key) => key.IsCanonical && key.Identifier.IndexOf(Separator) < 0 &&
                                                   key.Identifier.IndexOf('\n') < 0 && key.Identifier.IndexOf('\r') < 0;

    internal string Format()
    {
        var text = new StringBuilder();
        text.Append(Header).Append(Separator).Append(Hex(LayoutHash)).Append('\n');
        foreach (var type in Types)
            text.Append('T').Append(Separator).Append(type.Identifier).Append(Separator)
                .Append(Convert.ToBase64String(type.CopyCanonicalState())).Append('\n');
        foreach (var root in Roots)
            text.Append('R').Append(Separator).Append(Number(root.Page)).Append(Separator).Append(Number(root.X))
                .Append(Separator).Append(Number(root.Y)).Append(Separator).Append(Number(root.Type))
                .Append(Separator).Append(Number(root.Units)).Append(Separator).Append(Number(root.Features))
                .Append(Separator).Append(Hex(root.Description)).Append(Separator).Append(Hex(root.Flavor))
                .Append(Separator).Append(Number(root.UniqueId)).Append('\n');
        return text.ToString();
    }

    /// <summary>
    /// Parses a record. Any line that cannot be read, an unknown header, a type that is not a valid canonical identity,
    /// a root that names a missing type, or two roots at one place fail the whole record.
    /// </summary>
    internal static bool TryParse(string? text, out CellContentsRecord? record)
    {
        record = null;
        if (string.IsNullOrEmpty(text)) return false;
        var lines = text!.Split('\n');
        var head = lines[0].Split(Separator);
        if (head.Length != 2 || head[0] != Header || !TryHex(head[1], out var layoutHash)) return false;

        var types = new List<ItemKey>();
        var roots = new List<RootRecord>();
        var places = new HashSet<(int, int, int)>();
        for (var index = 1; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.Length == 0)
            {
                if (index == lines.Length - 1) break;
                return false;
            }
            var fields = line.Split(Separator);
            if (fields[0] == "T" && fields.Length == 3 && roots.Count == 0)
            {
                if (!TryType(fields[1], fields[2], out var key)) return false;
                types.Add(key!);
            }
            else if (fields[0] == "R" && fields.Length == 10)
            {
                if (!TryNumber(fields[1], out var page) || !TryNumber(fields[2], out var x) || !TryNumber(fields[3], out var y) ||
                    !TryNumber(fields[4], out var type) || !TryNumber(fields[5], out var units) ||
                    !TryNumber(fields[6], out var features) || !TryHex(fields[7], out var description) ||
                    !TryHex(fields[8], out var flavor) || !TryNumber(fields[9], out var uniqueId)) return false;
                if (page < 0 || type < 0 || type >= types.Count || units <= 0 || !places.Add((page, x, y))) return false;
                roots.Add(new RootRecord(page, x, y, type, units, features, description, flavor, uniqueId));
            }
            else return false;
        }
        record = new CellContentsRecord(layoutHash, types, roots);
        return true;
    }

    private static bool TryType(string identifier, string state, out ItemKey? key)
    {
        key = null;
        if (identifier.Length == 0) return false;
        try
        {
            key = ItemKey.FromCanonical(identifier, Convert.FromBase64String(state));
            return true;
        }
        catch (FormatException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Hex(ulong value) => value.ToString("x16", CultureInfo.InvariantCulture);

    private static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    private static bool TryHex(string text, out ulong value) =>
        ulong.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
}

/// <summary>One stored root of a <see cref="CellContentsRecord"/>: where it sat, its plain fields and its type.</summary>
internal readonly struct RootRecord : IEquatable<RootRecord>
{
    internal RootRecord(int page, int x, int y, int type, int units, int features, ulong description, ulong flavor,
        int uniqueId)
    {
        Page = page;
        X = x;
        Y = y;
        Type = type;
        Units = units;
        Features = features;
        Description = description;
        Flavor = flavor;
        UniqueId = uniqueId;
    }

    internal int Page { get; }
    internal int X { get; }
    internal int Y { get; }
    /// <summary>The index of the root's type in <see cref="CellContentsRecord.Types"/>.</summary>
    internal int Type { get; }
    internal int Units { get; }
    internal int Features { get; }
    internal ulong Description { get; }
    internal ulong Flavor { get; }
    /// <summary>The native unique id, or 0 when the game had not given the root one.</summary>
    internal int UniqueId { get; }

    public bool Equals(RootRecord other) => Page == other.Page && X == other.X && Y == other.Y && Type == other.Type &&
                                            Units == other.Units && Features == other.Features &&
                                            Description == other.Description && Flavor == other.Flavor &&
                                            UniqueId == other.UniqueId;

    public override bool Equals(object? obj) => obj is RootRecord other && Equals(other);

    public override int GetHashCode() => (Page, X, Y, Type, Units, Features, Description, Flavor, UniqueId).GetHashCode();
}

/// <summary>A 64-bit FNV-1a hash of text, the same in every process, unlike <see cref="string.GetHashCode()"/>.</summary>
internal static class StableHash
{
    private const ulong Offset = 14695981039346656037;
    private const ulong Prime = 1099511628211;

    /// <summary>Hashes the UTF-16 code units of <paramref name="value"/>; null hashes differently from empty.</summary>
    internal static ulong Of(string? value)
    {
        if (value == null) return 0;
        var hash = Offset;
        foreach (var unit in value)
        {
            hash = (hash ^ (byte)unit) * Prime;
            hash = (hash ^ (byte)(unit >> 8)) * Prime;
        }
        return hash;
    }
}
