using System;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed class StorageManualItem : IDisposable
{
    internal const string ItemId = "digital_storage.digital_storage_manual";
    internal const string BookId = "digital_storage_manual";
    internal const string SpriteKey = BookId;
    internal const int Width = 2;
    internal const int Height = 3;
    internal const int Value = 25;
    internal const string NameKey = "digital_storage_manual_name";
    internal const string DescriptionKey = "digital_storage_manual_desc";
    private readonly string _modId;
    private readonly string _fullBookId;
    private readonly ItemAppearance _appearance;
    private readonly ModText _text;
    private readonly CategoryLog _log;
    private readonly ManualPaperStyle _paperStyle;
    private string? _renderedLocale;
    private bool _enabled;

    internal StorageManualItem(string modId, ItemAppearance appearance, ModText text, CategoryLog log, ButtonIcons icons)
    {
        _modId = modId;
        _fullBookId = modId + ":" + BookId;
        _appearance = appearance;
        _text = text;
        _log = log;
        _paperStyle = new ManualPaperStyle(icons);
    }

    internal bool CanDistribute() => IsBookLoaded() && _appearance.HasSprite(SpriteKey, Width, Height);

    private bool IsBookLoaded() => _enabled && ModHelper.GetPaperBookIds(_modId).Contains(BookId);

    internal GameItem Create()
    {
        var item = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            SetBookSprite(item);
            item.SetShape(new GridShapeBuilder(Width, Height).SetDataFill(1));
            // The decoder applies saved sprite keys after creating the item. Reapply the available art afterwards.
            item.onLoaded += SetBookSprite;
            item.SetGameItemType("DOCUMENT");
            item.EnableTag("DOCUMENT");
            item.EnableTag("IMPORTANT_TAG");
            item.EnableTag("GUIDE_PAPER_TAG");
            BookHelper.InitGuide(item);
            item.mayStackItemFunc = (_, _) => false;
            item.maxSlotAmountItemFunc = (_, _, _) => 1;
            item.canActivateSlotItemFunc = (_, _, _) => HealthData.CanRead();
            item.mayActivateSlotItemFunc = (_, _, _) => HealthData.CanRead();
            item.onActivateSlotItemFunc = (_, _, _) => Open();
            return item;
        }
        catch
        {
            item.Destroy();
            throw;
        }
    }

    private void SetBookSprite(GameItem item)
    {
        var hasArt = _appearance.HasSprite(SpriteKey, Width, Height);
        item.useSpriteFromMod = hasArt;
        if (hasArt) item.SetSprite(_modId, SpriteKey);
        else item.SetSprite("Items/items_misc", "book3");
    }

    internal void Enable()
    {
        if (_enabled) return;
        _enabled = true;
        ModHook.OnPaperOpened += BindNavigation;
    }

    internal void RefreshLocale()
    {
        if (!_enabled) return;
        try
        {
            if (ModHelper.GetOpenPaper(_modId, BookId) is { } paper) RebuildIfLocaleChanged(paper);
        }
        catch (Exception error)
        {
            _log.Error("manual_locale_failed", $"The manual could not be refreshed: {error.GetType().Name}.");
        }
    }

    public void Dispose()
    {
        if (!_enabled) return;
        _enabled = false;
        ModHook.OnPaperOpened -= BindNavigation;
        if (ModHelper.GetOpenPaper(_modId, BookId) is { } paper) paper.ActionFired -= Navigate;
    }

    private void Open()
    {
        try
        {
            if (IsBookLoaded() && ModHelper.OpenPaper(_modId, BookId) is { IsAlive: true } paper)
            {
                RebuildIfLocaleChanged(paper);
                var index = ManualPageRouting.FindPage(paper.Data.pages.Select(page => page?.name), ManualPageRouting.Contents);
                if (index >= 0)
                {
                    paper.FlipTo(index);
                    return;
                }
                _log.Error("manual_contents_missing", "The manual has no unique contents page.");
            }
        }
        catch (Exception error)
        {
            _log.Error("manual_read_failed", $"The manual could not be opened: {error.GetType().Name}.");
        }
        StoreUIManager.Instance?.Notify(_text.Get("digital_storage_manual_unavailable"));
    }

    private void RebuildIfLocaleChanged(PaperUI paper)
    {
        // PaperUI resolves localized text when it builds each page, not when it shows a cached page.
        if (!string.Equals(_renderedLocale, LocHelper.GetCurrentLocaleCode(), StringComparison.Ordinal)) paper.Rebuild();
    }

    private void BindNavigation(string bookId, PaperUI paper)
    {
        if (!_enabled || !string.Equals(bookId, _fullBookId, StringComparison.Ordinal)) return;
        paper.ActionFired -= Navigate;
        paper.ActionFired += Navigate;
        _renderedLocale = LocHelper.GetCurrentLocaleCode();
        _paperStyle.Apply(paper);
    }

    private void Navigate(PaperUI paper, string action)
    {
        if (!_enabled || !ManualPageRouting.IsPageAction(action)) return;
        var index = ManualPageRouting.FindActionPage(paper.Data.pages.Select(page => page?.name), action);
        if (index >= 0) paper.FlipTo(index);
        else _log.Error("manual_page_missing", $"The manual action '{action}' has no unique target.");
    }
}
