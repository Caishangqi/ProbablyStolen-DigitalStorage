using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Reads and writes a host machine's storage priority. The tag is part of the native <c>itemState</c>, so the save
/// graph keeps it with the machine. A machine without the tag, including every drive from an older save, has the
/// default priority.
/// </summary>
internal static class PriorityTag
{
    internal const string Tag = "digital_storage.priority";

    /// <summary>Gets a machine's priority, clamped to the allowed range; reading never rewrites the tag.</summary>
    internal static int Read(GameItem? host) =>
        host != null && host.IsTag(Tag) ? PriorityBounds.Clamp(host.GetTagReadonly(Tag).GetInt()) : IStorageMounts.DefaultPriority;

    /// <summary>Writes a clamped priority; the default removes the tag.</summary>
    internal static void Write(GameItem host, int priority)
    {
        var value = PriorityBounds.Clamp(priority);
        if (value == IStorageMounts.DefaultPriority)
        {
            host.DisableTag(Tag);
            return;
        }

        host.ModifyTag(Tag, state => state.Enable().SetInt(value));
    }
}
