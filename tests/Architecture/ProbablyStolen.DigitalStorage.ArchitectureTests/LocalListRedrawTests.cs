using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace ProbablyStolen.DigitalStorage.ArchitectureTests;

[TestFixture]
public sealed class LocalListRedrawTests
{
    [Test]
    public void PopupDropdown_ConfiguresContentFitScrollingAndStableHover()
    {
        var popup = ReadSource("PopupDropdown.cs");
        var rowStyle = ReadSource("ChecklistRowStyle.cs");
        var quantityScreen = ReadSource("Terminal/Features/AdvancedLogistics/QuantityRulesScreen.cs");
        var hover = ReadSource("PopupDropdownHover.cs");

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(quantityScreen, Does.Contain("_dropdown.Open(anchor, names.Select(name => new DropdownOption(name)).ToArray(), -1"));
        Assert.That(popup, Does.Match(@"(?s)_settings\.FitOptionWidth.*?GetPreferredValues\(label\.text\).*?Place\(_popup\.sizeDelta\.x, popupHeight\)"));
        Assert.That(popup, Does.Contain("visibleOptions > _settings.MaxVisibleRows"));
        Assert.That(popup, Does.Contain("scroll.vertical = overflows"));
        Assert.That(popup, Does.Contain("scroll.verticalScrollbar.gameObject.SetActive(overflows)"));
        Assert.That(popup, Does.Contain("Size(scroll.gameObject, -1f, listHeight)"));
        Assert.That(popup, Does.Contain("_settings.SearchPlaceholder != null"));
        Assert.That(popup, Does.Contain("ScrollRect.ScrollbarVisibility.AutoHide"));
        Assert.That(rowStyle, Does.Match(@"(?s)fontSize = row\.Text\.fontSizeMax;.*?enableAutoSizing = false;"));
        Assert.That(popup, Does.Contain("background.raycastTarget = true"));
        Assert.That(popup, Does.Contain("NativeWindowLayer.AttachInputShield(_popup"));
        var enter = Method(hover, "internal void Enter");
        var reset = Method(hover, "internal void ResetForRebuild");
        Assert.That(enter, Does.Match(@"(?s)if \(_displayedIndex == row\.Index\)\s*\{\s*_hovered = row;\s*return;\s*\}"));
        Assert.That(reset, Does.Not.Contain("Clear()"));
        Assert.That(reset, Does.Not.Contain("Hide()"));
        Assert.That(reset, Does.Not.Contain("_displayedIndex = null"));
        Assert.That(hover, Does.Contain("if (_refreshAfterFrame.HasValue) return;"));
        Assert.That(hover, Does.Match(@"(?s)private void OnListMoved\(Vector2 _\) => _refreshAfterFrame = Time\.frameCount;.*?else Clear\(\);"));
    }

    [Test]
    public void RebuildList_ValidatesRowsAndBindingsBeforePublishingOrInvalidatingHover()
    {
        var source = ReadSource("PopupDropdown.cs");
        var rebuild = Method(source, "private bool RebuildList");

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(rebuild, Does.Not.Contain("UiComposition.Clear"));
        Assert.That(rebuild, Does.Match(@"(?s)new UiStaging\(candidate\.gameObject\).*?new UiComposition\(_window, candidate\).*?_hover\?\.Bind\(button\.Root, index\).*?ForceRebuildLayoutImmediate\(candidate\).*?finally.*?UiStaging\.Destroy\(candidate\.gameObject\).*?scroll\.content = candidate;.*?_search = search;.*?_checks = checks;.*?_hover\?\.ResetForRebuild\(\);.*?UiStaging\.Destroy\(previous\.gameObject\);.*?staging\.Remove\(\);"));
        Assert.That(rebuild, Does.Contain("ReferenceEquals(_list, candidate) && candidate != null && candidate.gameObject.activeInHierarchy"));
        Assert.That(Method(source, "private void Choose"), Does.Match(@"(?s)var checks = \(bool\[\]\)_checks\.Clone\(\);.*?RebuildList\(_search, checks\);"));
        Assert.That(source, Does.Match(@"(?s)if \(!RebuildList\(typed \?\? string\.Empty, _checks\).*?searchInput\?\.SetTextWithoutNotify\(_search\);"));
    }

    [Test]
    public void RebuildRows_MeasuresCandidateBeforePublishingRowsAndInvalidatingLore()
    {
        var source = ReadSource("ControllerWindow.cs");
        var rebuild = Method(source, "private bool RebuildRows");

        using var assertions = Assert.EnterMultipleScope();
        Assert.That(Method(source, "private Action CaptureRowGeometry"), Does.Match(@"(?s)var contentSize = content.sizeDelta;.*?content.sizeDelta = contentSize;.*?LayoutRebuilder.ForceRebuildLayoutImmediate\(content\);"));
        Assert.That(rebuild, Does.Not.Contain("_rows.Clear"));
        Assert.That(rebuild, Does.Match(@"(?s)Abandon\(\(\) => UiStaging\.Destroy\(candidate\.gameObject\)\).*?new UiStaging\(candidate\.gameObject\).*?rows\.Add\(\(BuildRow\(candidate, reading, group, index, metrics\), group\)\);.*?Fit\(\);.*?RestoreRowOffset\(candidate, viewport, offset\);.*?scroll\.content = candidate;.*?scroll\.content = previous;.*?transaction\.Rollback\(\);.*?\(_query, _reading, _rowHost, _rows\) = .*?HideLore\(\);.*?UiStaging\.Destroy\(previous\.gameObject\);.*?staging\.Remove\(\);"));
        var search = Method(source, "private void CreateSearch");
        Assert.That(search, Does.Match(@"(?s)_content != content.*?_rowHost\.IsChildOf\(content\.transform\).*?_pendingSearch ="));
        Assert.That(Method(source, "private void OnFrame"), Does.Match(@"(?s)var listPressed = HasListPress;.*?_pendingSearch is .*?!listPressed.*?!RebuildRows\(search.Query\).*?SetTextWithoutNotify\(_query\)"));
        var refresh = Method(source, "private void Refresh");
        Assert.That(refresh, Does.Match(@"(?s)if \(_rowHost == null\).*?Rebuild\(reading\).*?return;.*?RebuildRows\(_query, proposed: reading\).*?RetryRows\(\)"));
        Assert.That(refresh, Does.Match(@"(?s)if \(reading == null\)\s*\{\s*RetryRows\(\);\s*return;\s*\}"));
    }

    [TestCase("Bus/IOBusWindow.cs")]
    [TestCase("Bus/IOBusSlotScreen.cs")]
    [TestCase("Bus/IOBusRuleScreen.cs")]
    [TestCase("../Logistics/IOBusPart.cs")]
    public void BusHosts_DoNotDependOnTheAdvancedLogisticsModule(string host)
    {
        Assert.That(ReadSource(host), Does.Not.Match("AdvancedLogistics|QuantityRulesScreen|QuantityRuleEditor"));
    }

    [Test]
    public void BusStageRedraw_DefersWhileNativeDragOrPointerPressIsActive()
    {
        var source = ReadSource("Bus/IOBusOverviewView.cs");
        var refresh = Method(source, "private void Refresh");
        Assert.That(refresh, Does.Contain("HasNativeDragOrPress"));
        Assert.That(source, Does.Match(@"(?s)private bool HasNativeDragOrPress\s*=>\s*ItemMouseDragHandler\.current\?\.IsDraggingItem == true\s*\|\|\s*ItemMultiSelectHandler\.current\?\.IsGroupDragging == true\s*\|\|\s*Input\.GetMouseButton\(0\).*?Input\.GetMouseButton\(1\).*?Input\.GetMouseButton\(2\)"));
    }

    [Test]
    public void ControllerBattery_UsesTheEnergyRowWithoutChangingInventoryOwnership()
    {
        var source = ReadSource("ControllerWindow.cs");
        var stage = Method(source, "private Action StageContent");
        var battery = Method(source, "private void StageBattery");
        Assert.That(stage, Does.Match(@"(?s)BuildEnergy\(.*?Fit\(.*?StageBattery\(transaction, batteryHolder\);.*?staging.Show\(\)"));
        Assert.That(stage, Does.Match(@"(?s)var previous = \([^\n]*, _batteryLayout\);.*?\}, \(\) =>.*?\([^\n]*, _batteryLayout\) = previous;"));
        Assert.That(Method(source, "private void OnFrame"), Does.Contain("!listPressed && !HasNativeDrag) Refresh();"));
        Assert.That(source, Does.Match(@"(?s)private static bool HasNativeDrag => ItemMouseDragHandler\.current\?\.IsDraggingItem == true \|\|\s*ItemMultiSelectHandler\.current\?\.IsGroupDragging == true;"));
        Assert.That(battery, Does.Match(@"(?s)void Restore\(\).*?rect.SetParent\(parent, false\);.*?rect.SetSiblingIndex\(index\);.*?= geometry;.*?rect.gameObject.SetActive\(active\);"));
        Assert.That(battery, Does.Match(@"(?s)transaction.Apply\(.*?rect.SetParent\(holder, false\).*?\}, Restore\);\s*transaction.OnPublished\(\(\) => _restoreBattery \?\?= Restore\);"));
        Assert.That(battery, Does.Not.Match(@"\.(Attach|Detach|SetContent|RelinkStorage|SetRenderingParent)\("));
        Assert.That(Method(source, "private void Close"), Does.Contain("_restoreBattery?.Invoke();"));
        Assert.That(Method(source, "private RectTransform BuildEnergy"), Does.Contain("ProgressBar.Add(readout, "));
        Assert.That(Method(source, "private void Refresh"), Does.Contain("if (rescan) RefreshBatteryLayout();"));
        Assert.That(Method(source, "private void RefreshBatteryLayout"), Does.Match(@"(?s)_battery.ResizePixels\(0, 0\);.*?BatterySize\(\);.*?SizeEnergyRow\(layout.Slot, layout.Readout, size\);.*?Fit\(\);"));
    }

    [Test]
    public void ControllerList_KeepsTheGameScrollbarWithRectangularClipping()
    {
        var factory = ReadSource("UiComponentFactory.cs");
        Assert.That(factory, Does.Match(@"(?s)CreateClippedScrollView\(.*?Create\(parent, name, ElementKind.ScrollView,.*?Require\(view.Scroll.verticalScrollbar,.*?mask.enabled = false;.*?AddComponent<RectMask2D>\(\)"));
        var controller = ReadSource("ControllerWindow.cs");
        var list = Method(controller, "private void CreateScrollHost");
        Assert.That(list, Does.Match(@"(?s)RuleCardWidgets.BeginListBox\(builder, Gap, BodyWidth\);.*?factory.CreateClippedScrollView.*?RuleCardWidgets.ConfigureListScroll\(view, MachinerySection.IntakeInner\(BodyWidth\), Gap, overflows: false\);.*?_list = view;"));
        var rebuild = Method(controller, "private bool RebuildRows");
        Assert.That(rebuild, Does.Match(@"(?s)var metrics = _metrics.Current;.*?BuildRow\(candidate, reading, group, index, metrics\).*?var height = VisibleRows \* \(RowHeight\(metrics\) \+ Gap\) - Gap;.*?transaction.Apply\(.*?listLayout.minHeight = listLayout.preferredHeight = height;.*?SetListGutter\(scroll, viewport, groups.Count > VisibleRows\);.*?if \(refit\) Fit\(\);.*?\}, \(\) =>.*?\(listLayout.minHeight, listLayout.preferredHeight\) = previousHeight;.*?viewport.offsetMax = previousViewportOffset;"));
        Assert.That(controller, Does.Match(@"(?s)private bool HasListPress => _list != null && _container != null &&\s*UiPointerPress\.Attach\(_container\.gameObject\)\.Blocks\(_list\.Rect\);"));
    }

    [Test]
    public void Controller_UsesTheOriginalSectionAndReadoutStyles()
    {
        var source = ReadSource("ControllerWindow.cs");
        Assert.That(Method(source, "private RectTransform BuildEnergy"), Does.Match(@"(?s)MachinerySection.BeginPanel\(builder, _text.Get\(""controller_energy_title""\), BodyWidth\);.*?MachinerySection.BeginIntake\(builder,.*?ProgressBar.Add\(readout,"));
        Assert.That(Method(source, "private Action StageContent"), Does.Match(@"(?s)MachinerySection.BeginPanel\(builder, _text.Get\(""controller_network_title""\), BodyWidth,.*?out _count\);\s*network.gameObject.AddComponent<NativeMarqueeBlocker>\(\);.*?CreateScrollHost\(factory, builder\);\s*builder.End\(\);\s*_status = builder.AddLabel.*?_warning = builder.AddWarning"));
        Assert.That(Method(source, "internal void Attach"), Does.Not.Contain("NativeMarqueeBlocker"));
    }

    [Test]
    public void PartitionRuleScreen_FitsHeightFromThePublishedOrPreparedContent()
    {
        var partition = ReadSource("PartitionWindow.Host.cs");
        Assert.That(partition, Does.Match(@"(?s)class PartitionRuleScreen : SubScreen.*?override bool FitsContentHeight => true;"));
        var host = ReadSource("Terminal/TerminalWindowHost.cs");
        Assert.That(host, Does.Match(@"(?s)private void FitSubScreen\(ScreenPage page\).*?LayoutUtility.GetPreferredHeight\(page.Container\).*?GetLength\(baseline.y, needed.y, chrome.y, page.Screen.FitsContentHeight\).*?_window.SetSize\(width, height\);"));
        Assert.That(Method(host, "private bool TryRefreshScreenContent"), Does.Contain("FitSubScreen(next);"));
    }

    [Test]
    public void Workbench_RecessWrapsTheRenderMount()
    {
        var workbench = ReadSource("../Content/CellWorkbenchItem.cs");
        Assert.That(workbench, Does.Contain("NativeControlFactory.Recess(bayView, vents: true), \"workbench_modules\""));
    }

    [Test]
    public void StagedSpriteSwapButton_ClearsTheRendererTintAfterFactoryCreation()
    {
        var source = ReadSource("UiComponentFactory.cs");
        Assert.That(source, Does.Match(@"(?s)CreateButton\(.*?transition == Selectable.Transition.SpriteSwap.*?button.targetGraphic.CrossFadeColor\(Color.white, 0f, true, true\).*?return new UiButton"));
    }

    private static string ReadSource(string file)
    {
        var root = typeof(LocalListRedrawTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
        return File.ReadAllText(Path.Combine(root, "src", "ProbablyStolen.DigitalStorage.Platform", "Client", file));
    }

    private static string Method(string source, string signature)
    {
        var match = Regex.Match(source, $@"(?ms)^    {Regex.Escape(signature)}\([^\n]*\).*?^    \{{.*?^    \}}");
        Assert.That(match.Success, Is.True, signature);
        return match.Value;
    }
}
