namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// How purity labels move when liquid is poured, following the game's own pouring rules: an empty receiver takes over
/// the source's labels, a receiver that already held liquid keeps its claim but loses its strip test, and a container
/// poured empty drops its labels. Buckets and player containers follow the same rules, so mixing never splits a rule
/// by claimed purity.
/// </summary>
public static class FluidLabelRules
{
    /// <summary>Gets the receiver's labels after liquid from <paramref name="source"/> was poured into it.</summary>
    public static FluidLabels OnReceive(FluidLabels receiver, bool receiverWasEmpty, FluidLabels source) =>
        receiverWasEmpty
            ? new FluidLabels(source.ClaimedPurity, source.Exposed, source.StripTested)
            : new FluidLabels(receiver.ClaimedPurity, receiver.Exposed, false);

    /// <summary>Gets a source's labels after liquid was poured out of it.</summary>
    public static FluidLabels OnPouredOut(FluidLabels source, bool nowEmpty) => nowEmpty ? OnEmptied() : source;

    /// <summary>Gets the labels of a container that no longer holds liquid.</summary>
    public static FluidLabels OnEmptied() => FluidLabels.None;
}
