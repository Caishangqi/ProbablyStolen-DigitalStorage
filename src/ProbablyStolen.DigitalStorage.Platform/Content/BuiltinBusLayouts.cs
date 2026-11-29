using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>The builtin bus layouts, registered once and frozen before any bus is created.</summary>
internal static class BuiltinBusLayouts
{
    internal static BusLayoutRegistry Create()
    {
        var registry = new BusLayoutRegistry();
        registry.Register(ImportBusLayout.Create());
        registry.Freeze();
        return registry;
    }
}
