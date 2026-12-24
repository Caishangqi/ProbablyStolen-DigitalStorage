using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Records;

/// <summary>
/// One independently readable line of a saved configuration: <c>owner TAB kind TAB version TAB payload</c>. The
/// envelope never looks inside a payload, so a payload its codec cannot read harms only this record. A line without
/// the envelope has a null owner.
/// </summary>
public sealed class LeafRecord
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    private LeafRecord(string line, string? owner, string kind, int version, string payload) =>
        (Line, Owner, Kind, Version, Payload) = (line, owner, kind, version, payload);

    /// <summary>Gets the line exactly as it was read or will be written.</summary>
    public string Line { get; }

    /// <summary>Gets what the record belongs to, or null when the line is not a record.</summary>
    public string? Owner { get; }

    /// <summary>Gets which leaf of the owner the record holds.</summary>
    public string Kind { get; }

    /// <summary>Gets the payload's own format version.</summary>
    public int Version { get; }

    /// <summary>Gets the payload, which may contain tabs but no line break.</summary>
    public string Payload { get; }

    /// <summary>Creates a record to write.</summary>
    /// <exception cref="ArgumentException">A part contains a separator it must not contain.</exception>
    public static LeafRecord Of(string owner, string kind, int version, string payload)
    {
        if (string.IsNullOrEmpty(owner) || owner.IndexOfAny(new[] { '\t', '\n' }) >= 0) throw new ArgumentException("A record needs a plain owner.", nameof(owner));
        if (string.IsNullOrEmpty(kind) || kind.IndexOfAny(new[] { '\t', '\n' }) >= 0) throw new ArgumentException("A record needs a plain kind.", nameof(kind));
        if (version < 0) throw new ArgumentOutOfRangeException(nameof(version));
        if (payload == null || payload.IndexOf('\n') >= 0) throw new ArgumentException("A payload is one line.", nameof(payload));
        var line = string.Join("\t", owner, kind, version.ToString(CultureInfo.InvariantCulture), payload);
        return new LeafRecord(line, owner, kind, version, payload);
    }

    /// <summary>Joins a header and record lines.</summary>
    public static string Join(string header, IEnumerable<string> lines)
    {
        if (header == null) throw new ArgumentNullException(nameof(header));
        if (lines == null) throw new ArgumentNullException(nameof(lines));
        return string.Join("\n", new[] { header }.Concat(lines));
    }

    /// <summary>Splits saved text; with an unexpected header every line, including the header, is kept as a record.</summary>
    public static IReadOnlyList<LeafRecord> Split(string header, string text)
    {
        if (header == null) throw new ArgumentNullException(nameof(header));
        if (text == null) throw new ArgumentNullException(nameof(text));
        var lines = text.Split('\n');
        return lines.Skip(lines[0] == header ? 1 : 0).Where(line => line.Length > 0).Select(Parse).ToArray();
    }

    /// <summary>Reads one line; it never fails.</summary>
    public static LeafRecord Parse(string line)
    {
        if (line == null) throw new ArgumentNullException(nameof(line));
        var parts = line.Split(new[] { '\t' }, 4);
        return parts.Length == 4 && parts[0].Length > 0 && parts[1].Length > 0 && TryNumber(parts[2], out var version)
            ? new LeafRecord(line, parts[0], parts[1], version, parts[3])
            : new LeafRecord(line, null, string.Empty, 0, string.Empty);
    }

    internal static string EncodeText(string? value) => value == null ? "-" : Convert.ToBase64String(Utf8.GetBytes(value));

    internal static bool TryDecodeText(string token, out string? value)
    {
        value = null;
        if (token == "-") return true;
        try
        {
            value = Utf8.GetString(Convert.FromBase64String(token));
            return true;
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Reads a non-negative number without sign or leading zeros.</summary>
    internal static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
        value.ToString(CultureInfo.InvariantCulture) == text;
}
