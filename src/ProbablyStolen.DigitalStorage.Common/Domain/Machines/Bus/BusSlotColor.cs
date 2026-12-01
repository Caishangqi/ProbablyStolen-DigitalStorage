using System;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>An opaque slot color.</summary>
public readonly struct BusSlotColor : IEquatable<BusSlotColor>
{
    /// <summary>Creates a color.</summary>
    public BusSlotColor(byte r, byte g, byte b)
    {
        R = r;
        G = g;
        B = b;
    }

    /// <summary>Gets the red channel.</summary>
    public byte R { get; }

    /// <summary>Gets the green channel.</summary>
    public byte G { get; }

    /// <summary>Gets the blue channel.</summary>
    public byte B { get; }

    /// <summary>Gets the color of a newly configured slot.</summary>
    public static BusSlotColor Default { get; } = new(0x4F, 0xA3, 0xE0);

    /// <summary>Returns <c>RRGGBB</c> in upper case.</summary>
    public string ToHex() => $"{R:X2}{G:X2}{B:X2}";

    /// <summary>Parses exactly six hexadecimal digits.</summary>
    public static bool TryParseHex(string? text, out BusSlotColor color)
    {
        color = default;
        if (text == null || text.Length != 6) return false;
        var value = 0;
        foreach (var ch in text)
        {
            int digit = ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'A' && ch <= 'F' ? ch - 'A' + 10 : -1;
            if (digit < 0) return false;
            value = value * 16 + digit;
        }

        color = new BusSlotColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <inheritdoc />
    public bool Equals(BusSlotColor other) => R == other.R && G == other.G && B == other.B;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is BusSlotColor other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (R << 16) | (G << 8) | B;
}
