using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Recognizes item storage cells, describes them and opens their inventories.</summary>
internal sealed partial class BasicCellHandler : ICellHandler
{
    private BasicCellHandler()
    {
    }

    /// <summary>Gets the handler.</summary>
    internal static BasicCellHandler Instance { get; } = new();

    /// <summary>Gets whether an item is an assembled item storage cell with its storage component.</summary>
    public bool IsCell(GameItem? cell) => IsAssembled(cell, CellFamily.Items);

    /// <summary>Gets whether an item is an assembled cell of <paramref name="family"/> holding its tier's component.</summary>
    internal static bool IsAssembled(GameItem? cell, CellFamily? family)
    {
        if (cell == null || family?.TierOfCell(cell.identifier) is not { } tier)
        {
            return false;
        }

        var component = CellContentWindow.Component(cell);
        return component != null && StorageTier.FromComponentId(component.identifier) == tier &&
            cell.unitCount == 1 && component.unitCount == 1;
    }

    /// <summary>
    /// Gets whether a cell of any family holds exactly the component of its own tier, or is an empty housing.
    /// </summary>
    internal bool IsAssemblyConsistent(GameItem cell)
    {
        if (cell.unitCount != 1) return false;
        var component = CellContentWindow.Component(cell);
        if (CellFamily.OfHousing(cell.identifier) != null) return component == null;
        return CellFamily.OfCell(cell.identifier)?.TierOfCell(cell.identifier) is { } tier && component != null &&
            StorageTier.FromComponentId(component.identifier) == tier && component.unitCount == 1;
    }
}
