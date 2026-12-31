"""Resource checks exercise the actual preparation functions with temporary assets."""

import hashlib
import re
import shutil
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

REPOSITORY = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(REPOSITORY / "scripts"))
from digital_storage_tools.package import load_layouts  # noqa: E402
from digital_storage_tools.assets import (  # noqa: E402
    ASSETS, ContentValidationError, check_assets, check_image, image_api,
    check_content, format_parameters, main, prepare_assets, read_localization, validate_write_root,
)


class ContentContractTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="digital-storage-contract-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name).resolve()
        self.platform = self.root / "src" / "ProbablyStolen.DigitalStorage.Platform"
        original = REPOSITORY / "src" / self.platform.name
        for name in ("Content", "NativeContent"):
            shutil.copytree(original / name, self.platform / name)
        catalog = Path("src/ProbablyStolen.DigitalStorage.Common/Domain/Storage/StorageTier.cs")
        (self.root / catalog).parent.mkdir(parents=True)
        shutil.copy2(REPOSITORY / catalog, self.root / catalog)
        self.output = self.root / "resources"
        self.resource_entries = load_layouts()["resources"]
        self.localization_paths = tuple(entry["path"] for entry in self.resource_entries
                                        if Path(entry["path"]).suffix == ".csv")
        for entry in self.resource_entries:
            if "image" in entry:
                continue
            relative = Path(entry["path"])
            destination = self.output / relative
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(REPOSITORY / "packaging/resources" / relative, destination)

    def test_tier_vendor_value_and_resource_wiring(self):
        vendor = (self.platform / "Content/StorageVendors.cs").read_text(encoding="utf-8")
        self.assertIn("RNG.Roll(10)) PlayerStore.Instance.AddDirectSellingItemToTable(DrawTier().ComponentId)", vendor)
        self.assertIn("_goods.OfferOnCounter(StorageOffer.TypeLimit(ModuleQuality.Common))", vendor)
        self.assertIn("RNG.GetRandomInt(1, totalWeight)", vendor)
        self.assertIn("StoreClient.ClientIntent.SELLNBUY", vendor)
        self.assertIn("client.SetBudget(DigitalStorageBuybackTerms.VisitBudget);", vendor)
        self.assertIn("client.clientBuyingIdList.AddRange(DigitalStorageBuybackTerms.BuyingIds)", vendor)
        # Other mods price items through the native acceptance check, so the scientist adds no acceptance or budget callbacks.
        self.assertNotIn("willAcceptItem", vendor)
        self.assertNotIn("OverrideBudget", vendor)
        self.assertNotIn("onItemBought", vendor)
        self.assertIn("GeneralHelper.IsItemOwned(item)", vendor)
        self.assertIn("ItemFeatureList.DiscountSell50()", vendor)
        self.assertIn("DigitalStorageOffers.ScientistStock(", vendor)
        self.assertIn("DigitalStorageOffers.JacksonGuaranteedStock(", vendor)
        self.assertIn("DigitalStorageOffers.ExpertStock()", vendor)
        network = (self.platform / "Content/DigitalStorageNetwork.cs").read_text(encoding="utf-8")
        self.assertIn('ExpertId = "digital_storage.DIGITAL_STORAGE_EXPERT"', network)
        self.assertIn("ExpertCost = 1398", network)
        self.assertIn("GrantExpert", network)
        self.assertIn("prerequisites: new[] { AdvancedId }", network)
        self.assertIn("NetworkSprites.IconKey(_modId, NetworkSprites.DigitalSheet, 3)", network)
        logistics = (self.platform / "Content/DigitalLogisticsNetwork.cs").read_text(encoding="utf-8")
        self.assertIn('StarterId = "digital_storage.DIGITAL_LOGISTICS_STARTER"', logistics)
        self.assertIn("StarterCost = 898", logistics)
        self.assertIn("NetworkSprites.IconKey(_modId, NetworkSprites.LogisticsSheet, 1)", logistics)
        self.assertIn('AdvancedId = "digital_storage.DIGITAL_LOGISTICS_ADVANCED"', logistics)
        self.assertIn("AdvancedCost = 998", logistics)
        self.assertIn("prerequisites: new[] { StarterId }", logistics)
        self.assertIn("NetworkSprites.IconKey(_modId, NetworkSprites.LogisticsSheet, 2)", logistics)
        self.assertIn("DigitalLogisticsNetwork.IsAdvancedUnlocked()", vendor)
        sprites = (self.platform / "Content/NetworkSprites.cs").read_text(encoding="utf-8")
        self.assertIn("private const int IconCount = 3", sprites)
        terms = (REPOSITORY / "src/ProbablyStolen.DigitalStorage.Common/Domain/Commerce/DigitalStorageBuybackTerms.cs").read_text(encoding="utf-8")
        self.assertIn("VisitBudget = 800", terms)
        self.assertIn("StorageTier.All.Select(tier => tier.ComponentId)", terms)
        definitions = (self.platform / "Content/ItemContentSynchronization.cs").read_text(encoding="utf-8")
        self.assertIn("tier.ComponentValue", definitions)
        self.assertIn('cellKey + "_desc", ItemPrices.CellHousing', definitions)
        prices = (self.platform / "Content/ItemPrices.cs").read_text(encoding="utf-8")
        self.assertRegex(prices, r"IoPort\s*=\s*1600")
        self.assertRegex(prices, r"CellHousing\s*=\s*80")
        composition = (REPOSITORY / "src" / self.platform.name / "Composition/PlatformComposition.cs").read_text(encoding="utf-8")
        self.assertIn('_appearance.EnsureReady("item_storage_cell_" + tier.Name)', composition)
        self.assertIn('_appearance.EnsureReady("cell_component_" + tier.Name)', composition)

    def test_network_upgrade_sheet_has_three_visible_cells(self):
        sheet = load_layouts()["images"]["network_digital"]
        self.assertEqual(sheet["source"], [108, 36])
        self.assertEqual(sheet["sheetCellSize"], [36, 36])
        self.assertEqual(sheet["sheetCells"], 3)
        check_image(REPOSITORY / "packaging/resources", "network_digital")

    def test_logistics_sheet_has_three_visible_cells(self):
        sheet = load_layouts()["images"]["network_digital_logistics"]
        self.assertEqual(sheet["source"], [108, 36])
        self.assertEqual(sheet["sheetCellSize"], [36, 36])
        self.assertEqual(sheet["sheetCells"], 3)
        check_image(REPOSITORY / "packaging/resources", "network_digital_logistics")

    def test_io_port_images_are_declared_with_item_and_button_dimensions(self):
        images = load_layouts()["images"]
        self.assertEqual(images["io_port"]["path"], "Textures/Items/io_port.png")
        self.assertEqual(images["io_port"]["source"], [48, 48])
        self.assertEqual(images["io_port"]["runtime"], [48, 48])
        for name in ("button_io_start", "button_io_pause", "button_io_cancel", "button_io_finish_empty",
                     "button_io_finish_full", "button_io_finish_done"):
            with self.subTest(name=name):
                self.assertEqual(images[name]["path"], "Textures/" + name + ".png")
                self.assertEqual(images[name]["source"], [16, 16])
                self.assertEqual(images[name]["runtime"], [16, 16])
                self.assertTrue(images[name]["interface"])
                self.assertTrue(images[name]["visible"])
        paths = {entry["path"] for entry in self.resource_entries}
        for removed in ("button_io_network_to_cell", "button_io_cell_to_cell", "button_io_cell_to_network"):
            self.assertNotIn("Textures/" + removed + ".png", paths)

    def test_io_port_icons_use_shared_loader_keys_and_machine_appearance(self):
        platform = REPOSITORY / "src/ProbablyStolen.DigitalStorage.Platform"
        icons = (platform / "Client/ButtonIcons.cs").read_text(encoding="utf-8")
        window = (platform / "Client/IoPortWindow.cs").read_text(encoding="utf-8")
        state = (REPOSITORY / "src/ProbablyStolen.DigitalStorage.Client/Machines/IoPort/IoPortPanelState.cs").read_text(encoding="utf-8")
        machine = (platform / "Content/IoPortItem.cs").read_text(encoding="utf-8")
        expected = {
            "IoStart": "button_io_start",
            "IoPause": "button_io_pause",
            "IoCancel": "button_io_cancel",
            "IoFinishEmpty": "button_io_finish_empty",
            "IoFinishFull": "button_io_finish_full",
            "IoFinishDone": "button_io_finish_done",
        }
        constants = dict(re.findall(r'internal const string (Io\w+)\s*=\s*"([a-z0-9_]+)";', icons))
        self.assertEqual(constants, expected)
        loading = re.search(r"foreach \(var key in new\[\]\s*\{(?P<keys>.*?)\}\)\s*TryCreate", icons, re.S)
        self.assertIsNotNone(loading)
        for name, key in expected.items():
            with self.subTest(key=key):
                self.assertIn(name, loading.group("keys"))
                # The window binds the run buttons; the rail binds the eject-condition icons by key.
                self.assertTrue("ButtonIcons." + name in window or '"' + key + '"' in state, key)
                self.assertIn(key, ASSETS)
        self.assertIn("_appearance.EnsureReady(SpriteKey);", machine)
        self.assertIn("_appearance.Apply(machine, SpriteKey, Width, Height);", machine)
        self.assertIn("state.ArrowPointsRight ? ButtonIcons.ToRight : ButtonIcons.ToLeft", window)

    def test_io_port_feature_does_not_add_public_api_symbols(self):
        for project in ("ProbablyStolen.DigitalStorage.Api.Core", "ProbablyStolen.DigitalStorage.Api"):
            source_root = REPOSITORY / "src" / project
            offenders = [path for path in source_root.rglob("*.cs")
                         if "IoPort" in path.read_text(encoding="utf-8")]
            self.assertEqual(offenders, [], project)

    def test_io_port_machine_keeps_native_shape_slots_panel_order_and_battery_lock(self):
        platform = REPOSITORY / "src/ProbablyStolen.DigitalStorage.Platform"
        item = (platform / "Content/IoPortItem.cs").read_text(encoding="utf-8")
        settings = (REPOSITORY / "src/ProbablyStolen.DigitalStorage.Common/Domain/Machines/IoPortSettings.cs").read_text(encoding="utf-8")
        machine_window = (platform / "Client/MachineContentWindow.cs").read_text(encoding="utf-8")
        self.assertIn("internal const int Width = 3;", item)
        self.assertIn("internal const int Height = 3;", item)
        self.assertIn("public const int SlotsPerBank = 6;", settings)
        self.assertIn("private const int BankColumns = 2;", item)
        self.assertIn("private const int SlotsPerBank = IoPortSettings.SlotsPerBank;", item)
        self.assertIn("new GameSlotInventory[SlotsPerBank]", item)
        self.assertIn("new GameSlotInventory(1, 2)", item)
        identity = (platform / "Content/IoPortItem.Identity.cs").read_text(encoding="utf-8")
        self.assertIn('identifier = BayPrefix + (right ? index + SlotsPerBank : index)', item)
        self.assertIn('private const string BayPrefix = "digital_storage.io_port_bay.";', identity)
        self.assertIn("bool acceptsBattery = false", machine_window)
        self.assertIn("grid.AttachPos(bay, index % BankColumns, index / BankColumns)", item)
        # Save positions: battery 0, modules 1, input bank 2, output bank 3; native home displays the same banks.
        attach = item.split("_windows.Attach(machine, additionalPanels: new[]", 1)[1].split("});", 1)[0]
        self.assertLess(attach.index("IoPortWindow.InputPanelRole"), attach.index("IoPortWindow.OutputPanelRole"))
        self.assertIn("return !right || _coordinator.IsEjecting(owner, cell, slot);", item)
        self.assertIn("battery.mayInventoryAddItemFunc = (_, _) => false;", machine_window)
        self.assertIn("battery.maxSlotAddItemFunc = (_, _, _) => 0;", machine_window)
        self.assertIn("battery.maxSlotAmountItemFunc = (_, _, _) => 0;", machine_window)
        self.assertIn("if (!NativeMachinePageHost.IsPage(window)) power.SetHidden(battery.childItem == null);", machine_window)
        for project in ("ProbablyStolen.DigitalStorage.Api.Core", "ProbablyStolen.DigitalStorage.Api"):
            source_root = REPOSITORY / "src" / project
            offenders = [path for path in source_root.rglob("*.cs")
                         if "IoPort" in path.read_text(encoding="utf-8")]
            self.assertEqual(offenders, [], project)

    def test_io_port_factory_and_run_lifecycle_are_composed(self):
        platform = REPOSITORY / "src/ProbablyStolen.DigitalStorage.Platform"
        registration = (platform / "Content/StorageContentRegistration.cs").read_text(encoding="utf-8")
        content = (platform / "Content/DigitalStorageContentService.cs").read_text(encoding="utf-8")
        composition = (platform / "Composition/PlatformComposition.cs").read_text(encoding="utf-8")
        coordinator = (platform / "Network/IoPortCoordinator.cs").read_text(encoding="utf-8")
        self.assertIn("IoPortItem ioPort", registration)
        self.assertIn("Add(IoPortItem.ItemId, () => Create(ioPort.Create));", registration)
        self.assertIn('["digital_storage.io_port"] = ("digital_storage:vanilla_standard", "digital_storage:native_standard", 2)', content)
        self.assertIn("new IoPortCoordinator(networkScanner, networkPower.Storage, transferDiagnostics, networkEvents,", composition)
        self.assertIn("new IoPortWindow(text, networkPowerSettings, buttonIcons, slotMetrics, coordinator", composition)
        self.assertIn("new IoPortItem(appearance, windows,", composition)
        self.assertIn("_appearance.EnsureReady(IoPortItem.SpriteKey);", composition)
        for subscription in (
            "OnGameLoadedInit += _ioPortCoordinator.EndRun",
            "OnNewGameStarted += OnIoPortNewGameStarted",
            "OnGameLoadedLate += StartIoPortRun",
        ):
            with self.subTest(subscription=subscription):
                self.assertIn("ModHook." + subscription + ";", composition)
                hook, callback = subscription.split(" += ")
                self.assertIn("ModHook." + hook + " -= " + callback + ";", composition)
        self.assertIn("_ioPortCoordinator.StartRun(PlayerStore.Instance, StoreStation.Instance);", composition)
        self.assertIn("_ioPortCoordinator.Dispose();", composition)
        enable = composition.split("public void Enable()", 1)[1].split("public void Dispose()", 1)[0]
        dispose = composition.split("public void Dispose()", 1)[1].split("private void ExposeRuntime", 1)[0]
        self.assertLess(enable.index("SceneManager.sceneUnloaded += OnSceneUnloaded;"),
                        enable.index("if (_integrations != null)"))
        self.assertLess(dispose.index("SceneManager.sceneUnloaded -= OnSceneUnloaded;"),
                        dispose.index("if (_integrations != null)"))
        scene_handler = composition.split("private void OnSceneUnloaded(Scene scene)", 1)[1].split("private void OnLocaleConfirmed", 1)[0]
        self.assertIn('if (scene.name != "InventoryScene") return;', scene_handler)
        self.assertIn("_ioPortCoordinator.EndRun();", scene_handler)
        self.assertIn("_integrations?.OnGameUnloaded();", scene_handler)
        self.assertIn("networkPowerSettings, () => UnityEngine.Time.frameCount, networkPower.CreateTransferEnergyPort)", composition)
        runner = (platform / "Network/IoPortSessionRunner.cs").read_text(encoding="utf-8")
        self.assertIn("var energy = _energyOf(_machine);", runner)
        self.assertIn("SubscribeCellChange<CellContentsChanged>", coordinator)
        self.assertIn("SubscribeCellChange<CellPartitionCommitted>", coordinator)
        self.assertIn("SubscribeCellChange<CellModulesChanged>", coordinator)

    def test_io_port_content_constants_and_art_resources_match_the_contract(self):
        check_content(self.root, self.output)
        self.assertIn("io_port", ASSETS)
        self.assertTrue({"button_io_start", "button_io_pause", "button_io_cancel", "button_io_finish_empty",
                         "button_io_finish_full", "button_io_finish_done"} <= set(ASSETS))

    def test_tier_catalog_drift_fails(self):
        path = self.root / "src/ProbablyStolen.DigitalStorage.Common/Domain/Storage/StorageTier.cs"
        path.write_text(path.read_text(encoding="utf-8").replace('"256k", 256, 1600, 2', '"256k", 256, 1601, 2'), encoding="utf-8")
        with self.assertRaisesRegex(ContentValidationError, "tier catalog"):
            check_content(self.root, self.output)

    def test_actual_contract_and_resources_pass(self):
        check_content(self.root, self.output)

    def test_terminal_drop_refusal_reasons_have_text_in_every_language(self):
        source = (REPOSITORY / "src/ProbablyStolen.DigitalStorage.Client/Terminal/Features/StorageTerminal"
                  / "DropRefusalReasons.cs").read_text(encoding="utf-8")
        keys = set(re.findall(r'"((?:terminal|storage)_[a-z_]+)"', source))
        self.assertIn("terminal_drag_reason_not_owned", keys)
        for index, language in enumerate(self.localization_paths):
            texts = read_localization(REPOSITORY / "packaging/resources" / language)
            self.assertEqual(set(), keys - set(texts), language)
            self.assertIn("terminal_storage_drag_refused", texts)
            self.assertIn("terminal_storage_drag_pending", texts)

    def test_log_category_settings_and_localization_are_wired(self):
        platform = REPOSITORY / "src/ProbablyStolen.DigitalStorage.Platform"
        settings = (platform / "Composition/DigitalStorageSettings.cs").read_text(encoding="utf-8")
        categories = (platform / "Composition/BuiltinLogCategories.cs").read_text(encoding="utf-8")
        self.assertNotIn("debug_storage_diagnostics", settings)
        self.assertIn("foreach (var category in _logCategories.Entries)", settings)
        self.assertIn("config.DefineEnum(setting.VerbosityKey, category.DefaultVerbosity", settings)
        self.assertIn("config.Define(setting.EnabledKey, category.DefaultEnabled", settings)
        for category in ("storage", "transfer", "temp"):
            self.assertIn(f'Register("log_{category}", "log_category_{category}"', categories)
        keys = {"config_section_logs", "log_category_enabled"}
        keys.update("log_category_" + kind for kind in ("storage", "transfer", "temp"))
        keys.update("log_level_" + level for level in ("error", "warning", "info", "verbose"))
        for path in self.localization_paths:
            texts = read_localization(REPOSITORY / "packaging/resources" / path)
            self.assertTrue(keys <= texts.keys(), path)
            self.assertNotIn("debug_storage_diagnostics_name", texts)

    def test_missing_search_resources_are_rejected(self):
        text_resources = [entry["path"] for entry in self.resource_entries if Path(entry["path"]).suffix == ".txt"]
        for name in text_resources:
            with self.subTest(resource=name):
                path = self.output / name
                content = path.read_bytes()
                path.unlink()
                try:
                    with self.assertRaisesRegex(ContentValidationError, "Required text resource"):
                        check_content(self.root, self.output)
                finally:
                    path.write_bytes(content)

    def test_pinyin_dictionary_read_is_deferred_until_own_mod_assets_are_loaded(self):
        original = REPOSITORY / "src" / self.platform.name / "Composition"
        source = (original / "TerminalSearchComposition.cs").read_text(encoding="utf-8")
        constructor = source[source.index("internal TerminalSearchComposition("):
                             source.index("internal TerminalSearchService Service")]
        self.assertNotIn("ReadModFileText", constructor)
        self.assertIn('registry.RegisterMatcher("pinyin", _pinyin.Matches, changesWithConfigurationOnly: true)', constructor)
        load = source[source.index("internal void MarkAssetsReady()"):
                      source.index("    internal void Update(")]
        self.assertIn("_dictionaryGate.MarkAssetsReady() && !_disposed) _service.UpdateConfiguration(_configuration)", load)
        configure = source[source.index("internal void Update("):source.index("private void ReadDictionary()")]
        self.assertLess(configure.index("_pinyin.Configure(configuration)"),
                        configure.index("_service.UpdateConfiguration(configuration)"))
        dictionary_path = next(entry["path"] for entry in self.resource_entries
                               if Path(entry["path"]).suffix == ".txt" and Path(entry["path"]).parent.name == "Search")
        self.assertIn(f'ReadModFileText(_modId, "{dictionary_path}")', source)
        self.assertNotIn("ReadModFileText", constructor)
        platform = (original / "PlatformComposition.cs").read_text(encoding="utf-8")
        callback = platform[platform.index("private void OnAssetsLoaded("):
                            platform.index("private void ValidateResources()")]
        self.assertIn("mod.Manifest.ID != _modId", callback)
        self.assertIn("_search.MarkAssetsReady()", callback)

    def test_terminal_display_registers_tall_and_compact_defaults(self):
        settings = (REPOSITORY / "src" / self.platform.name / "Composition/DigitalStorageSettings.cs").read_text(
            encoding="utf-8"
        )
        self.assertIn("config.DefineEnum(SizeKey, TerminalSize.Tall, view,", settings)
        self.assertIn("config.DefineEnum(IconMarginKey, IconMarginTier.Compact, view,", settings)
        self.assertIn("config.DefineEnum(PartitionSizeKey, TerminalSize.Medium, view,", settings)

    def test_pinyin_mode_settings_and_localized_dropdown_preserve_native_indices(self):
        original = REPOSITORY / "src" / self.platform.name
        settings = (original / "Composition/DigitalStorageSettings.cs").read_text(encoding="utf-8")
        self.assertIn('DefineEnum(PinyinSearchModePolicy.Key, PinyinSearchMode.Auto', settings)
        self.assertIn("GetSearchConfiguration(string? confirmedLocale", settings)
        self.assertNotIn("terminal_search_pinyin_enabled", settings)
        dropdown = (original / "Composition/PinyinModeDropdown.cs").read_text(encoding="utf-8")
        for gate in ("mod.Manifest.ID", "window.IsAlive", "entry.ValueType != typeof(PinyinSearchMode)",
                     "HasCanonicalChoices(entry.Choices)", "element.dropdown == null"):
            self.assertIn(gate, dropdown)
        self.assertIn("var index = element.GetIndex()", dropdown)
        self.assertIn("PinyinDropdownDisplay.Apply", dropdown)
        self.assertIn("element.SetOptions(options)", dropdown)
        self.assertIn("element.SetIndex(selectedIndex, notify: false)", dropdown)
        self.assertIn("dropdown!.RefreshShownValue()", dropdown)
        self.assertNotIn("entry.Choices =", dropdown)
        english = read_localization(self.output / self.localization_paths[0])
        chinese = read_localization(self.output / self.localization_paths[1])
        for suffix in ("auto", "on", "off"):
            key = "terminal_search_pinyin_mode_option_" + suffix
            self.assertTrue(english[key])
            self.assertTrue(chinese[key])
        patch = (REPOSITORY / "src" / "ProbablyStolen.DigitalStorage.Mod/Patches/ModConfigWindowPatch.cs").read_text(encoding="utf-8")
        self.assertIn("AccessTools.Method(typeof(ModConfigWindow), nameof(ModConfigWindow.Open))", patch)
        self.assertIn("PinyinModeDropdown.Localize(mod, __result)", patch)

    def test_assembled_cell_sprite_refreshes_live_view_without_move(self):
        appearance = (self.platform / "Content/ItemAppearance.cs").read_text(encoding="utf-8")
        self.assertRegex(
            appearance,
            r"item\.useSpriteFromMod = true;\s*item\.SetSpriteQuick\(_modId, spriteKey\);",
        )

    def test_drive_priority_page_and_input_wiring(self):
        original = REPOSITORY / "src" / self.platform.name
        window = (original / "Client/MachineContentWindow.cs").read_text(encoding="utf-8")
        panel_order = ('power,', '"modules_panel"', '"cells_panel"')
        positions = [window.index(part) for part in panel_order]
        self.assertEqual(positions, sorted(positions))
        self.assertNotIn("priority", window)
        self.assertNotIn("AddHeaderButton", window)

        priority = (original / "Client/PriorityPanel.cs").read_text(encoding="utf-8")
        self.assertIn("Steps = { 1, 10, 100, 1000 }", priority)
        self.assertIn("TextAlignmentOptions.Center", priority)
        self.assertIn("MachineHelper.Panel(text.Get(\"priority_title\"), content, Role)", priority)
        self.assertIn("if (PriorityBounds.TryParse(text, out var priority)) Store(priority);", priority)
        self.assertIn("Store(PriorityBounds.Clamp((long)_host.GetPriority() + delta));", priority)
        self.assertIn("if (priority != _host.GetPriority()) _host.SetPriority(priority);", priority)
        drive = (original / "Content/DriveItem.cs").read_text(encoding="utf-8")
        self.assertIn("PriorityPanel.Create(item, new DriveHost(item), _text).Panel", drive)
        self.assertIn("_createWindow().Attach(item);", drive)
        self.assertIn("DriveWindow.HasLiveOwner(item) &&", drive)
        self.assertIn("ReferenceEquals(GraphUtils.FindParentType<GameItem>(bay), item) &&", drive)
        drive_window = (original / "Client/DriveWindow.cs").read_text(encoding="utf-8")
        self.assertIn("!element.IsDestroyed()", drive_window)
        self.assertIn("window.parentItems.Contains(drive)", drive_window)
        self.assertIn("new NativeMachineHomeHost(drive", drive_window)

    def test_machine_pages_keep_installed_inventory_order(self):
        client = REPOSITORY / "src" / self.platform.name / "Client"
        machine = (client / "MachineContentWindow.cs").read_text(encoding="utf-8")
        self.assertLess(machine.index("            power,"), machine.index("NativeMachinePage.ModuleRole"))
        self.assertLess(machine.index("NativeMachinePage.ModuleRole"), machine.index("panels.AddRange(additionalPanels)"))
        self.assertEqual(machine.count("SetContentWindow("), 1)
        presentation = (client / "MachinePixelWindow.cs").read_text(encoding="utf-8").split("internal void Present")[1]
        self.assertIn("Row.SetDisplayOrder(order)", presentation)
        for forbidden in ("Attach(", "Detach(", "SetContentWindow(", "SetRenderingParent(", "RelinkStorage("):
            self.assertNotIn(forbidden, presentation)

    def test_native_modules_have_no_borrowed_path(self):
        client = REPOSITORY / "src" / self.platform.name / "Client"
        native = "\n".join((client / name).read_text(encoding="utf-8") for name in
                           ("MachinePixelWindow.cs", "NativeMachinePageHost.cs", "NativeMachineHomeHost.cs",
                            "Terminal/Widgets/NativeWindowSurface.cs"))
        for forbidden in ("NativeWindowLayer.Attach(", "UIDragHandler", "new CustomUIWindow", "SetRenderingParent("):
            self.assertNotIn(forbidden, native)
        for retired in ("ModuleBayHost.cs", "TerminalModulesScreen.cs", "BorrowedPanelInput.cs", "DrivePriorityScreen.cs",
                        "DrivePriorityPanel.cs"):
            self.assertFalse(any(client.rglob(retired)))
        mount = (client / "WorkbenchModuleMount.cs").read_text(encoding="utf-8")
        self.assertIn("SetRenderingParent(this)", mount)
        self.assertIn("SetRenderingParent(home)", mount)
        for forbidden in ("GraphNodeStorage", "AddParent(", "RelinkStorage(", "CollectStorage("):
            self.assertNotIn(forbidden, mount)

    def test_native_workbench_band_surface_uses_the_native_factory(self):
        client = REPOSITORY / "src" / self.platform.name / "Client"
        workbench = (client / "CellWorkbenchPixelWindow.cs").read_text(encoding="utf-8")
        self.assertIn("TreeNodeRender.Instantiate().SetParent(_row.handler)", workbench)
        self.assertIn("_bandSurface.rectTransform.SetAsFirstSibling()", workbench)
        self.assertNotIn("mouseBeginDragFunc", workbench)
        band = (client / "WorkbenchModuleBand.cs").read_text(encoding="utf-8")
        self.assertIn("node.FindParentElement() is GameItemElement", band)
        self.assertIn("overBay || workbench.IsBandWhitespace(node)", band)
        self.assertIn("WindowBackBridge.IsFocused(window)", band)

    def test_native_window_teardown_tracks_item_owned_windows_and_blocks_commits(self):
        client = REPOSITORY / "src" / self.platform.name / "Client"
        lifetime = (client / "NativeItemPixelWindow.cs").read_text(encoding="utf-8")
        self.assertIn("_windows.Track(this)", lifetime)
        self.assertIn("IsCurrentSession => !_windows.Closing && !SaveManager.IsDecoding", lifetime)
        self.assertIn("ModUiEnabled && IsCurrentSession", lifetime)
        windows = (client / "NativeItemWindows.cs").read_text(encoding="utf-8")
        self.assertLess(windows.index("Closing = true"), windows.index("window.Hide()"))
        self.assertIn("if (disabling) window.DisableModUi()", windows)
        self.assertNotIn("GraphHandler.windowGraphNodeRoots", windows)

    def test_native_window_teardown_can_retire_a_page_without_a_live_handler(self):
        client = REPOSITORY / "src" / self.platform.name / "Client"
        windows = (client / "NativeItemWindows.cs").read_text(encoding="utf-8")
        self.assertRegex(windows, r"if \(window\.handler != null && window\.IsVisible\(\)\) window\.Hide\(\);\s*"
                                 r"else NativeMachinePageHost\.Hidden\(window\);")
        pages = (client / "NativeMachinePageHost.cs").read_text(encoding="utf-8")
        hidden = pages.split("internal static void Hidden(PixelWindow window)", 1)[1].split("\n    }", 1)[0]
        self.assertRegex(hidden, r"if \(machine\.handler != null && machine\.IsVisible\(\)\) return;\s*"
                                 r"host\._navigation\.Hidden\(host\.Dispose, host\._close\);")
        self.assertEqual(hidden.count("IsVisible()"), 1)

    def test_native_content_callbacks_use_the_tested_production_coordinators(self):
        original = REPOSITORY / "src" / self.platform.name
        cell = (original / "Client/CellContentWindow.cs").read_text(encoding="utf-8")
        for callback in ("CanInsert", "CanRemove", "Removing", "Inserted", "Removed"):
            self.assertIn("_callbacks." + callback + "(", cell)
        self.assertIn("BasicCellHandler.Instance.IsAssemblyConsistent(_host)", cell)
        self.assertNotIn("onOneSecondItemFunc", cell)
        self.assertIn("new CellAssemblyCallbacks(recipe, this)", cell)
        self.assertIn("ICellAssemblyPort.Read() => ContentSnapshots.Cell(_host)", cell)
        drive = (original / "Content/DriveItem.cs").read_text(encoding="utf-8")
        self.assertIn("new DriveBayBinding(_inventory, ports)", drive)
        self.assertIn("binding.CanInsert(", drive)
        self.assertIn("ports[index] = new NativeCellBay(bay)", drive)
        window = (original / "Client/MachineContentWindow.cs").read_text(encoding="utf-8")
        self.assertIn("new MachineContentLifecycle(new NativeMachineContents(machine))", window)
        self.assertIn("void RestoreModules() => lifecycle.RestoreIfReady(SaveManager.IsDecoding)", window)
        self.assertIn("openCallback += RestoreModules", window)
        self.assertRegex(window, r"onOneSecondItemFunc \+= \(_, _, _\) =>\s*\{\s*if \(NativeNetworkScanner\.CanAccessGrid\(machine\)\) "
                                 r"lifecycle\.RestoreIfReady\(SaveManager\.IsDecoding\);")

    def test_network_power_config_and_native_controller_battery_wiring(self):
        original = REPOSITORY / "src" / self.platform.name
        config = (original / "Composition/DigitalStorageSettings.cs").read_text(encoding="utf-8")
        self.assertIn("ModHelper.GetConfig(modId)", config)
        for key, default in (("controller_power_usage", "3"), ("drive_power_usage", "2"), ("terminal_power_usage", "1")):
            definition = re.search(rf'config\.Define\("{key}", {default}, power,\s*[^;]+\);', config)
            self.assertIsNotNone(definition)
            self.assertNotRegex(definition.group(), r"\b(?:min|max):")
        for key in ("network_power_controller_name", "network_power_controller_desc",
                    "network_power_drive_name", "network_power_drive_desc",
                    "network_power_terminal_name", "network_power_terminal_desc"):
            self.assertIn(f'text.Get("{key}")', config)
        self.assertIn("internal const int MaximumPowerUsage = 1000", config)
        self.assertIn("}, 0, MaximumPowerUsage);", config)
        window = (original / "Client/MachineContentWindow.cs").read_text(encoding="utf-8")
        self.assertIn("if (acceptsBattery)", window)
        self.assertIn("MachineHelper.SetupBatterySlot(battery, machine)", window)
        self.assertIn("battery.onToggleSlotItemFunc += (source, _, _) =>", window)
        self.assertIn("NativeControllerSlot.IsConverter(source) && CurrentConverterHelper.IsOn(source)", window)
        self.assertIn("battery.maxSlotAddItemFunc = (_, _, _) => 0", window)
        # Settled in the callback native shop machines draw their nightly power in.
        self.assertIn("machine.onCycleEndSlotItemFunc += (_, _, _) => _networkPower.OnControllerCycleEnd(machine)", window)
        self.assertNotIn("onCycleEndLateSlotItemFunc", window)
        self.assertNotIn("onTurnEndSlotItemFunc", window)
        controller = (original / "Content/ControllerItem.cs").read_text(encoding="utf-8")
        self.assertIn("acceptsBattery: true, consumesNetworkPower: true", controller)
        drive = (original / "Content/DriveItem.cs").read_text(encoding="utf-8")
        terminal = (original / "Content/TerminalItem.cs").read_text(encoding="utf-8")
        self.assertIn("_windows.Attach(item, bays, additionalPanels:", drive)
        self.assertNotIn("configurePartitions:", drive)
        self.assertNotIn("new CellPartitionSource(slots[index])", drive)
        self.assertIn("_windows.Attach(item, moduleTypes: ModuleTypes);", terminal)
        scanner = (original / "Network/NativeNetworkScanner.cs").read_text(encoding="utf-8")
        self.assertIn("FindAdjacentType<GameItem>()", scanner)
        self.assertIn("ReferenceEquals(item.parentInventory, parentInventory)", scanner)
        self.assertNotIn("GetUniqueID()", scanner)
        self.assertIn("foreach (var item in parentInventory.childItems)", scanner)
        self.assertNotIn("GameMaster", scanner)
        self.assertNotIn("shipManager", scanner)
        slot = (original / "Energy/NativeControllerSlot.cs").read_text(encoding="utf-8")
        self.assertIn("PowerHelper.CanDrawPowerSource(_item, (int)amount)", slot)
        self.assertIn("PowerHelper.DrawPowerSource(_item, (int)amount)", slot)
        self.assertIn("PowerHelper.TryRemoveEnergy(_item, request, useBandwidth: false)", slot)
        # A slot battery counts where it is; its charge is changed through the game's setter, so the sprite follows.
        self.assertIn("PowerHelper.SetPowerSourceAt(_item, (int)replacement)", slot)
        self.assertIn("IsPowerSource(item) && MaxEnergy(item) <= 0", slot)
        # A slot battery charged by others is reported through the sprite refresh; the mod's own writes stay silent.
        self.assertIn("using (EnergyChargeHooks.Suppress()) PowerHelper.SetPowerSourceAt", slot)
        hooks = (original / "Energy/EnergyChargeHooks.cs").read_text(encoding="utf-8")
        self.assertIn("ReferenceEquals(MachineHelper.GetBatterySlot(controller), slot)", hooks)
        self.assertIn("POWER_SOURCE_ITEM_MAX_ENERGY).GetInt() <= 0) return;", hooks)
        coordinator = (original / "Network/GridNetworkPowerCoordinator.cs").read_text(encoding="utf-8")
        # Only a network with exactly one controller looks the controller up.
        self.assertIn("GetControllerState() == ControllerState.Online", coordinator)
        self.assertIn("? snapshot.FindController(grid) : null;", coordinator)
        cycle_method = coordinator[coordinator.index("internal EnergySettlement? OnControllerCycleEnd"):
                                  coordinator.index("    internal void BeginNight", coordinator.index("internal EnergySettlement? OnControllerCycleEnd"))]
        self.assertLess(cycle_method.index("if (!EnergyCycleHooks.InNight) return null;"), cycle_method.index("SettleCycle()"))
        presenter = (original / "Client/GridNetworkTooltipPresenter.cs").read_text(encoding="utf-8")
        for key in ("network_status_online", "network_status_unpowered",
                    "network_status_no_controller", "network_status_controller_conflict"):
            self.assertIn(key, presenter)
        self.assertIn("network_tooltip_drive_slots", (original / "Client/DriveTooltipDetail.cs").read_text(encoding="utf-8"))
        self.assertNotIn("OnControllerCycleEnd", presenter)
        self.assertNotIn("TryDraw(", presenter)
        context = (original / "Client/NativeTooltipContext.cs").read_text(encoding="utf-8")
        composition = (original / "Composition/TooltipComposition.cs").read_text(encoding="utf-8")
        self.assertIn("_snapshot ??= _scanner.Capture(Item)", context)
        self.assertIn("RegistrationEntries.Select(entry => entry.Value).ToArray()", composition)
        self.assertIn("_registries.Freeze()", composition)
        self.assertLess(composition.index("_registries.Freeze()"),
                        composition.index("ModHook.OnCreateTooltipLate += _dispatcher.OnCreateTooltipLate"))
        self.assertIn("OnCreateTooltipLate += _dispatcher.OnCreateTooltipLate", composition)
        self.assertIn("OnCreateTooltipLate -= dispatcher.OnCreateTooltipLate", composition)
        self.assertIn("new ControllerTooltipDetail(text, power.GetEnergyService)", composition)
        self.assertIn("DeferredRegister<INativeTooltipContributor>", composition)
        self.assertIn("DeferredRegister<INetworkTooltipDetail>", composition)
        for filename in ("NativeTooltipContext.cs", "INativeTooltipContributor.cs", "INetworkTooltipDetail.cs",
                         "CellTooltipContributor.cs", "ModuleTooltipContributor.cs", "ControllerTooltipDetail.cs",
                         "DriveTooltipDetail.cs", "GridNetworkTooltipPresenter.cs"):
            self.assertTrue((original / "Client" / filename).is_file(), filename)

    def test_unsupported_or_changed_constant_and_class_name_fail(self):
        path = self.platform / "Content/TerminalItem.cs"
        original = path.read_text(encoding="utf-8")
        for old, new in [('Width = 3;', 'Width = 1 + 2;'), ('Width = 3;', 'Width = 2;'),
                         ('class TerminalItem', 'class WrongClass'), ('terminal_name', 'drive_name')]:
            with self.subTest(new=new):
                path.write_text(original.replace(old, new), encoding="utf-8")
                with self.assertRaises(ContentValidationError):
                    check_content(self.root, self.output)

    def test_obsolete_localization_keys_are_rejected(self):
        language = self.output / self.localization_paths[0]
        language.write_text(language.read_text(encoding="utf-8") + "command_spawn_help,obsolete\n", encoding="utf-8")
        with self.assertRaisesRegex(ContentValidationError, "required content keys"):
            check_content(self.root, self.output)

    def test_missing_empty_duplicate_bom_multiline_and_placeholder_drift_fail(self):
        path = self.output / self.localization_paths[1]
        original = path.read_text(encoding="utf-8")
        first = original.splitlines()[0]
        key, value = first.split(",", 1)
        variants = [
            original.split("\n", 1)[1],
            original + key + ",duplicate\n",
            original.replace(first, key + ",", 1),
            "\ufeff" + original,
            original + "unexpected_key,extra\n",
            original.replace(first, first + " {0}", 1),
            original + 'bad,"real\nmultiline"\n',
            original.replace(first, first + " {name}", 1),
        ]
        for content in variants:
            with self.subTest(content=content[-50:]):
                self.assertNotEqual(content, original, "A negative fixture must actually change the source.")
                path.write_bytes(content.encode("utf-8"))
                with self.assertRaises(ContentValidationError):
                    check_content(self.root, self.output)

    def test_io_port_localization_parameters_match_the_callers_in_both_languages(self):
        for language in self.localization_paths:
            values = read_localization(self.output / language)
            self.assertIn("42%", values["io_progress"].format(42))
            self.assertIn(values["io_finish_done"], values["io_finish_button"].format(values["io_finish_done"]))

        originals = {self.output / language: (self.output / language).read_text(encoding="utf-8")
                     for language in self.localization_paths}
        for key, placeholder, replacement in (
            ("io_finish_button", "{0}", "unknown"),
            ("io_status_idle", "", " {0}"),
            ("workbench_info_count", "{1}", "unknown"),
        ):
            with self.subTest(key=key):
                for path, original in originals.items():
                    def replace_row(match):
                        value = match[2]
                        if placeholder:
                            value = value.replace(placeholder, replacement)
                        else:
                            value += replacement
                        return match[1] + value

                    changed = re.sub(rf"^({key},)(.*)$", replace_row, original, flags=re.MULTILINE)
                    self.assertNotEqual(original, changed)
                    path.write_text(changed, encoding="utf-8")
                with self.assertRaisesRegex(ContentValidationError, f"IO Port caller: {key}"):
                    check_content(self.root, self.output)

    def test_native_first_comma_quotes_and_literal_newline_decode(self):
        path = self.root / "quotes.csv"
        path.write_text('first,"a,b and ""quoted"" text\\nnext"\nsecond,unquoted,comma\n', encoding="utf-8")
        self.assertEqual(read_localization(path), {'first': 'a,b and "quoted" text\nnext', 'second': 'unquoted,comma'})
        for invalid in ('key,"unclosed', 'key,unescaped"quote', 'key,"single"quote"'):
            path.write_text(invalid, encoding="utf-8")
            with self.assertRaises(ContentValidationError):
                read_localization(path)
        self.assertEqual(format_parameters('{{literal}} {0} {0}'), [0, 0])
        with self.assertRaisesRegex(ContentValidationError, "Only numbered localization placeholders"):
            format_parameters("{０}")


if __name__ == "__main__":
    unittest.main()
