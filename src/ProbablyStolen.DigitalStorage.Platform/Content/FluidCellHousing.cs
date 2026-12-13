namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed class FluidCellHousing
{
    internal const string ItemId = "digital_storage.item_fluid_cell_housing";
    internal const string SpriteKey = "item_fluid_cell_housing";
    internal const int Width = 1;
    internal const int Height = 2;
    internal const string NameKey = "item_fluid_cell_housing_name";
    internal const string DescriptionKey = "item_fluid_cell_housing_desc";
    private readonly BasicStorageCell _cell;

    internal FluidCellHousing(BasicStorageCell cell)
    {
        _cell = cell;
    }

    internal GameItem Create() => _cell.CreateHost(false);
}
