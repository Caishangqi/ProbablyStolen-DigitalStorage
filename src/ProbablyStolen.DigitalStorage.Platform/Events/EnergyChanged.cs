namespace ProbablyStolen.DigitalStorage.Platform.Events;

/// <summary>
/// Signals that a network's stored energy changed without its machines changing. Kept apart from
/// <c>NetworkChanged</c>, which makes terminals and buses reread their networks, because IO Port fees change the
/// balance on every transfer step.
/// </summary>
internal readonly struct EnergyChanged
{
}
