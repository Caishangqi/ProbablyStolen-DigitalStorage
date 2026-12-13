namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>How an amount is written.</summary>
public enum AmountFormat
{
    /// <summary>The exact amount, for tooltips and previews.</summary>
    Full,

    /// <summary>A short label for the corner of a slot.</summary>
    Slot,

    /// <summary>A short label for a slot drawn with a large font.</summary>
    SlotLargeFont,
}
