using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Rules;

/// <summary>How a sample dropped onto a rule list becomes a rule.</summary>
internal static class SampleDropModifier
{
    /// <summary>
    /// Gets whether the drop should keep the sample's details, such as its sprite, instead of only its identifier:
    /// the player holds Shift while releasing it.
    /// </summary>
    internal static bool Detailed => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
}
