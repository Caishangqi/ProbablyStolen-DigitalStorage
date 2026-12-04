namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>The preferred layout and opening direction of a named terminal action group.</summary>
public enum TerminalActionGroupLayout
{
    /// <summary>Prefers outward vertical on the left rail and inward horizontal on the right rail.</summary>
    Default,

    /// <summary>Uses outward columns of up to three buttons when the full panel fits. Otherwise tries the horizontal layout.</summary>
    OutwardVerticalFirst,

    /// <summary>Uses inward rows with wrapping and paging. Tries outward rows if the inward side cannot fit one button.</summary>
    InwardHorizontalFirst
}
