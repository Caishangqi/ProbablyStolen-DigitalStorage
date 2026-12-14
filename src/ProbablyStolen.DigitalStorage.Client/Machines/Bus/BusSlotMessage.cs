namespace ProbablyStolen.DigitalStorage.Client.Machines.Bus;

internal static class BusSlotMessage
{
    internal static string? Select(string? action, string? configNotice, string? slotWarning) =>
        action ?? configNotice ?? slotWarning;
}
