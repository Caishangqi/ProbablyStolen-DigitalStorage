namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

/// <summary>Why the limits of one item rule cannot run.</summary>
public enum QuantityIssue
{
    /// <summary>The limits can run.</summary>
    None,

    /// <summary>A limit was added and still waits for a number.</summary>
    Pending,

    /// <summary>Refilling would start above the target ceiling, so it could never stop where it starts.</summary>
    RestockAboveCeiling,
}

/// <summary>Checks the limits of one item rule. A rule with an issue moves nothing until the player fixes it.</summary>
public static class QuantityValidator
{
    /// <summary>Gets the first issue of a node, or <see cref="QuantityIssue.None"/>.</summary>
    public static QuantityIssue Validate(AdvancedLogisticsNode node)
    {
        if (node == null) throw new System.ArgumentNullException(nameof(node));
        if (node.HasPending) return QuantityIssue.Pending;
        var ceiling = node.Get(QuantityKind.TargetCeiling).Value;
        var threshold = node.Get(QuantityKind.RestockThreshold).Value;
        return ceiling.HasValue && threshold.HasValue && threshold.Value > ceiling.Value
            ? QuantityIssue.RestockAboveCeiling
            : QuantityIssue.None;
    }

    /// <summary>Gets the kinds an issue concerns, so the panel can mark their rows.</summary>
    public static bool Concerns(QuantityIssue issue, QuantityKind kind, AdvancedLogisticsNode node) => issue switch
    {
        QuantityIssue.Pending => node.Get(kind).IsPending,
        QuantityIssue.RestockAboveCeiling => kind is QuantityKind.TargetCeiling or QuantityKind.RestockThreshold,
        _ => false,
    };
}
