using System;

namespace ProbablyStolen.DigitalStorage.Platform.Native;

/// <summary>The item tags in which the game keeps a container's liquid, as whole microlitres.</summary>
internal static class NativeLiquidTags
{
    /// <summary>The capacity of a container.</summary>
    internal const string Capacity = "LIQUID_CONTAINER_CAPACITY";

    /// <summary>The start of each liquid's amount tag; the liquid's name follows in capitals.</summary>
    internal const string PartPrefix = "CURRENT_PART_";

    /// <summary>Gets whether a tag holds the amount of one liquid or a container's capacity.</summary>
    internal static bool IsVolume(string tag) =>
        tag.StartsWith(PartPrefix, StringComparison.Ordinal) || string.Equals(tag, Capacity, StringComparison.Ordinal);
}
