using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>The item identity of one kind of bus. Item ids are saved with every placed bus, so they never change.</summary>
internal sealed class IOBusDefinition
{
    /// <summary>The import bus item id.</summary>
    internal const string ImportItemId = "digital_storage.import_bus";

    /// <summary>The export bus item id.</summary>
    internal const string ExportItemId = "digital_storage.export_bus";

    private IOBusDefinition(IOBusKind kind, string itemId, string spriteKey, string nameKey, string descriptionKey)
    {
        Kind = kind;
        ItemId = itemId;
        SpriteKey = spriteKey;
        NameKey = nameKey;
        DescriptionKey = descriptionKey;
    }

    /// <summary>Gets the import bus.</summary>
    internal static IOBusDefinition Import { get; } =
        new(IOBusKind.Import, ImportItemId, "import_bus", "import_bus_name", "import_bus_desc");

    /// <summary>Gets the export bus.</summary>
    internal static IOBusDefinition Export { get; } =
        new(IOBusKind.Export, ExportItemId, "export_bus", "export_bus_name", "export_bus_desc");

    /// <summary>Gets which way the bus moves items.</summary>
    internal IOBusKind Kind { get; }

    /// <summary>Gets the item id.</summary>
    internal string ItemId { get; }

    /// <summary>Gets the sprite of the bus body.</summary>
    internal string SpriteKey { get; }

    /// <summary>Gets the localization key of the name.</summary>
    internal string NameKey { get; }

    /// <summary>Gets the localization key of the description.</summary>
    internal string DescriptionKey { get; }

    /// <summary>Finds the definition of a bus item id, or null for any other item.</summary>
    internal static IOBusDefinition? Of(string? itemId) =>
        string.Equals(itemId, ImportItemId, StringComparison.Ordinal) ? Import :
        string.Equals(itemId, ExportItemId, StringComparison.Ordinal) ? Export : null;
}
