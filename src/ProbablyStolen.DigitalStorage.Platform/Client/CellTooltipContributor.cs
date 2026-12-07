using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class CellTooltipContributor : INativeTooltipContributor
{
    private static readonly Identifier ContributorId = new("digital_storage", "cell");
    private readonly CellLoreCache _lore;
    private readonly ModText _text;

    internal CellTooltipContributor(CellLoreCache lore, ModText text) => (_lore, _text) = (lore, text);

    public Identifier Identity => ContributorId;

    public void Append(NativeTooltipContext context)
    {
        if (StorageCellTier.FromCellId(context.Item.identifier) == null) return;
        foreach (var line in _lore.Read(context.Item))
        {
            if (!context.IsActive) return;
            var text = _text.Get(line.Key, line.Arguments);
            if (context.IsActive) context.Builder.Detail(text);
        }
    }
}
