namespace ProbablyStolen.DigitalStorage.Client.Workbench;

/// <summary>What saving an edited rule did.</summary>
public enum RuleSaveStatus
{
    /// <summary>The rule was stored.</summary>
    Saved,

    /// <summary>The stored rule already matches.</summary>
    Unchanged,

    /// <summary>A condition still lacks a usable value, so the last complete version stays stored.</summary>
    Incomplete,

    /// <summary>The rule could not be stored; the edit has to be undone.</summary>
    Failed,
}

/// <summary>The outcome of saving an edited rule, with the message a failure shows.</summary>
public readonly struct RuleSaveResult
{
    private RuleSaveResult(RuleSaveStatus status, string? messageKey) => (Status, MessageKey) = (status, messageKey);

    /// <summary>The rule was stored.</summary>
    public static RuleSaveResult Saved => new(RuleSaveStatus.Saved, null);

    /// <summary>The stored rule already matches.</summary>
    public static RuleSaveResult Unchanged => new(RuleSaveStatus.Unchanged, null);

    /// <summary>The rule is not complete yet.</summary>
    public static RuleSaveResult Incomplete => new(RuleSaveStatus.Incomplete, null);

    /// <summary>Gets the outcome.</summary>
    public RuleSaveStatus Status { get; }

    /// <summary>Gets the localization key of a failure, or null when the page reports it elsewhere.</summary>
    public string? MessageKey { get; }

    /// <summary>The rule could not be stored.</summary>
    public static RuleSaveResult Failed(string? messageKey) => new(RuleSaveStatus.Failed, messageKey);
}
