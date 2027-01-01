using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rendering;

/// <summary>Turns a 0xRRGGBB value into the opaque color that tints a picture, swatch or highlight.</summary>
internal static class RgbTint
{
    internal static Color Of(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
}
