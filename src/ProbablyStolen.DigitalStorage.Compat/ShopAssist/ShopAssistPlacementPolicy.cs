namespace ProbablyStolen.DigitalStorage.Compat.ShopAssist;

internal readonly struct ShopAssistPlacementPolicy
{
    internal ShopAssistPlacementPolicy(bool auto, bool stacks, bool contents) =>
        (Auto, Stacks, Contents) = (auto, stacks, contents);

    internal bool Auto { get; }
    internal bool Stacks { get; }
    internal bool Contents { get; }

    internal bool AllowsSource(bool automatic, bool shopAuto) => !automatic || Auto && shopAuto;

    internal bool AllowsRoot(int units, bool hasContents, bool isContainer, bool fill, bool variety) =>
        units > 0 && (!hasContents || Contents && units == 1) &&
        (units == 1 || fill && Stacks && !variety && !isContainer);

    internal static bool FitsBudget(long price, int units, long budget, bool fill, bool budgetFilter) =>
        units > 0 && price >= 0 && (fill ? price > 0 && price <= budget / units : !budgetFilter || price <= budget);
}
