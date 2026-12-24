using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>What dropping the target button at one place links. The content is decided here and saved with the link.</summary>
internal readonly struct BusLinkPlan
{
    internal BusLinkPlan(BusTargetKey key, BusSlotContent content, string path, GameItem? container = null) =>
        (Key, Content, Path, Container) = (key, content, path, container);

    internal BusTargetKey Key { get; }
    internal BusSlotContent Content { get; }
    internal string Path { get; }

    /// <summary>Gets the linked liquid container, or null when the link is to a grid or slot.</summary>
    internal GameItem? Container { get; }
}
