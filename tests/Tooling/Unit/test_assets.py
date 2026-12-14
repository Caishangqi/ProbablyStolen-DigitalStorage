"""Resource checks exercise the actual preparation functions with temporary assets."""

import hashlib
import json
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
    ASSETS, ContentValidationError, check_assets, check_image, check_matches_source, check_resource_tree,
    image_api, check_content, check_manual, format_parameters, main, prepare_assets, read_localization, validate_write_root,
)


class ManualAssetTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix="digital-storage-manual-")
        self.addCleanup(temporary.cleanup)
        self.output = Path(temporary.name)
        self.path = self.output / "Books" / "digital_storage_manual.json"
        self.path.parent.mkdir()
        self.resources = REPOSITORY / "packaging" / "resources"
        self.book = json.loads((self.resources / "Books" / self.path.name).read_text(encoding="utf-8"))

    def write_book(self):
        self.path.write_text(json.dumps(self.book), encoding="utf-8")

    def test_manual_references_exist_after_reordering_chapters(self):
        self.book["pages"][1:] = reversed(self.book["pages"][1:])
        self.write_book()
        keys = check_manual(self.output)
        for locale in ("en", "zh"):
            with self.subTest(locale=locale):
                text = read_localization(self.resources / "Localization" / f"{locale}.csv")
                self.assertLessEqual(keys, set(text))
                self.assertIn("manual_step_connect_heading", keys)
                self.assertNotIn("</u>", text["manual_step_connect"])
                self.assertIn("<color=#9C3738>", text["manual_cells_remove"])
                self.assertIn("manual_rule_conditions_heading", keys)

    def test_fluid_chapter_links_from_the_contents_through_transfers(self):
        pages = {page["name"]: page["elements"] for page in self.book["pages"]}
        for source, target in (("toc", "fluid_storage"), ("fluid_storage", "fluid_rules"),
                               ("fluid_rules", "fluid_terminal"), ("terminal", "fluid_terminal")):
            with self.subTest(source=source, target=target):
                actions = {element.get("action") for element in pages[source] if element["type"] == "button"}
                self.assertIn(f"goto:{target}", actions)

    def test_display_settings_navigation_matches_each_manual_page(self):
        pages = {page["name"]: {element.get("loc") for element in page["elements"]} for page in self.book["pages"]}
        self.assertIn("manual_dock_display", pages["partition_controls"])
        self.assertNotIn("manual_terminal_display_open", pages["partition_controls"])
        self.assertIn("manual_terminal_display_open", pages["terminal_dock_display"])
        self.assertNotIn("manual_dock_display", pages["terminal_dock_display"])

    def test_native_item_block_rejected(self):
        self.book["item"] = {"id": "digital_storage.digital_storage_manual"}
        self.write_book()
        with self.assertRaisesRegex(ContentValidationError, "register its item in code"):
            check_manual(self.output)

    def test_missing_link_target_rejected(self):
        self.book["pages"] = [page for page in self.book["pages"] if page["name"] != "cell_workbench"]
        self.write_book()
        with self.assertRaisesRegex(ContentValidationError, "Invalid manual action target"):
            check_manual(self.output)

    def test_manual_uses_the_native_handbook_controls(self):
        chrome = {element.get("id"): element for element in self.book["chrome"]}
        for key, sprite, hover in (("close", "paper_buttons_close1", "paper_buttons_close2"),
                                   ("zoom", "paper_buttons_screen_0", "paper_buttons_screen_1"),
                                   ("flip_left", "paper_buttons_l_1", "paper_buttons_l_2"),
                                   ("flip_right", "paper_buttons1", "paper_buttons2")):
            self.assertEqual(chrome[key]["sprite"], sprite)
            self.assertEqual(chrome[key]["hoverSprite"], hover)
        self.assertEqual(chrome["page_indicator"]["style"], "page_number")
        self.assertEqual(chrome["page_indicator"]["color"], "#79746E")

    def test_page_titles_align_with_the_book_heading_above_any_bands(self):
        heading = next(element for element in self.book["chrome"] if element.get("loc") == "manual_book_heading")
        for page in self.book["pages"]:
            with self.subTest(page=page["name"]):
                title, *contents = page["elements"]
                self.assertEqual(title["type"], "text")
                for key in ("x", "w", "style", "color", "align"):
                    self.assertEqual(title[key], heading[key])
                self.assertGreater(title["y"], heading["y"])
                self.assertLess(title["fontSize"], heading["fontSize"])
                self.assertTrue(all(element["y"] >= title["y"] + title["h"] for element in contents))

    def test_subsections_use_native_bands_above_the_body(self):
        element_ids = [element["id"] for element in self.book["chrome"] if element.get("id")]
        element_ids.extend(element["id"] for page in self.book["pages"] for element in page["elements"]
                           if element.get("id"))
        for page in self.book["pages"]:
            with self.subTest(page=page["name"]):
                by_location = {element["loc"]: element for element in page["elements"] if "loc" in element}
                bands = [element for element in page["elements"] if element["type"] == "image"
                         and element.get("sprite") == "notebook_manual_section"]
                if page["name"] == "toc":
                    self.assertFalse(bands)
                    continue

                labels = [element for key, element in by_location.items() if key.endswith("_heading")]
                self.assertTrue(labels)
                self.assertEqual(len(labels), len(bands))
                for index, (label, band) in enumerate(zip(labels, bands, strict=True)):
                    self.assertTrue(band.get("id"), label["loc"])
                    self.assertEqual(element_ids.count(band["id"]), 1, band["id"])
                    body = by_location[label["loc"].removesuffix("_heading")]
                    self.assertEqual((label["y"], label["h"]), (band["y"], band["h"]))
                    self.assertAlmostEqual(label["x"] + label["w"] / 2, band["x"] + band["w"] / 2)
                    self.assertGreater(body["y"], band["y"] + band["h"])
                    if index + 1 < len(bands):
                        self.assertLessEqual(body["y"] + body["h"], bands[index + 1]["y"])
        for locale in ("en", "zh"):
            text = read_localization(self.resources / "Localization" / f"{locale}.csv")
            for key, label in text.items():
                if key.startswith("manual_") and key.endswith("_heading") and key != "manual_book_heading":
                    self.assertNotIn("\n", label)
                    self.assertNotIn("<u>", text[key.removesuffix("_heading")])

    def test_number_tables_attach_the_template_and_center_cells_on_the_bands(self):
        template = next(template for template in self.book["templates"] if template["id"] == "number_table")
        bands = template["elements"]
        self.assertEqual(len(bands), 6)
        pages = {page["name"]: page for page in self.book["pages"]}
        for name, column_count in (("storage_cells", 4), ("fluid_storage", 4), ("bus_controls", 2)):
            with self.subTest(page=name):
                page = pages[name]
                self.assertEqual(page["template"], template["id"])
                columns = None
                for index, band in enumerate(bands):
                    self.assertEqual(band["type"], "line")
                    self.assertEqual(band["y"], band["y2"])
                    top = band["y"] - band["thickness"] / 2
                    cells = [element for element in page["elements"]
                             if element["type"] == "text" and top <= element["y"] < band["y"]]
                    self.assertEqual(len(cells), column_count)
                    row_columns = []
                    for cell in cells:
                        self.assertEqual(cell["y"] + cell["h"] / 2, band["y"])
                        self.assertEqual(cell["valign"], "middle")
                        self.assertFalse(cell["wrap"])
                        self.assertIn("loc" if index == 0 else "text", cell)
                        row_columns.append((cell["x"], cell["w"], cell.get("align", "left")))
                    if index == 0:
                        columns = row_columns
                    self.assertEqual(row_columns, columns)

    def test_missing_native_background_rejected(self):
        del self.book["background"]
        self.write_book()
        with self.assertRaisesRegex(ContentValidationError, "native notebook background"):
            check_manual(self.output)

    def test_unbound_or_unknown_toolbar_icon_rejected(self):
        dock = next(page for page in self.book["pages"] if page["name"] == "terminal_dock")
        image = next(row for row in dock["elements"] if row.get("id", "").startswith("button_modules@"))
        for identifier in ("button_modules_terminal_dock_0", "button_modules@", "button_missing@terminal_dock_0"):
            with self.subTest(identifier=identifier):
                image["id"] = identifier
                self.write_book()
                with self.assertRaisesRegex(ContentValidationError, "Invalid manual toolbar icon binding"):
                    check_manual(self.output)

    def test_duplicate_toolbar_binding_across_pages_rejected(self):
        dock = next(page for page in self.book["pages"] if page["name"] == "terminal_dock")
        icon = next(row for row in dock["elements"] if row.get("id", "").startswith("button_modules@"))
        self.book["pages"][-1]["elements"].append(icon.copy())
        self.write_book()
        with self.assertRaisesRegex(ContentValidationError, "Duplicate manual toolbar icon ID"):
            check_manual(self.output)

    def test_unavailable_sprite_rejected(self):
        self.book["pages"][0]["elements"][1]["sprite"] = "digital_storage:missing"
        self.write_book()
        with self.assertRaisesRegex(ContentValidationError, "Invalid manual sprite reference"):
            check_manual(self.output)


class ContentAssetTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="digital-storage-assets-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name).resolve()
        self.source = self.root / "source"
        self.output = self.root / "runtime"
        self.source.mkdir()
        self.Image = image_api()
        self.image_contracts = load_layouts()["images"]
        for name, (size, _) in ASSETS.items():
            image = self.Image.new("RGBA", size, (27, 43, 83, 255))
            image.putpixel((0, 0), (93, 3, 7, 0))
            if name == "button_io_finish_done":
                image.save(self.source / (name + ".png"))
                alternate = self.source / "io-port-artwork"
                alternate.mkdir()
                candidate = self.Image.new("RGBA", size, (0, 0, 0, 0))
                candidate.putpixel((7, 7), (241, 197, 13, 255))
                candidate.save(alternate / (name + ".png"))
            else:
                image.save(self.source / (name + ".png"))

    def image(self, predicate):
        return next(name for name, contract in self.image_contracts.items() if predicate(name, contract))

    def runtime(self, name):
        return self.output / self.image_contracts[name]["path"]

    def snapshot(self):
        return {p.relative_to(self.root).as_posix(): hashlib.sha256(p.read_bytes()).hexdigest()
                for p in self.root.rglob("*") if p.is_file()}

    def test_prepare_is_repeatable_preserves_sources_and_check_is_read_only(self):
        before = {p.relative_to(self.source).as_posix(): p.read_bytes()
                  for p in self.source.rglob("*") if p.is_file()}
        prepare_assets(self.source, self.output)
        first = self.snapshot()
        check_assets(self.output)
        self.assertEqual(self.snapshot(), first)
        prepare_assets(self.source, self.output)
        self.assertEqual(self.snapshot(), first)
        self.assertEqual(before, {p.relative_to(self.source).as_posix(): p.read_bytes()
                                  for p in self.source.rglob("*") if p.is_file()})
        for name, (source_size, runtime_size) in ASSETS.items():
            if source_size == runtime_size:
                source_path = f"io-port-artwork/{name}.png" if name == "button_io_finish_done" else f"{name}.png"
                self.assertEqual(self.runtime(name).read_bytes(), before[source_path])

    def test_finish_done_uses_nested_candidate_and_never_falls_back_to_old_source(self):
        name = "button_io_finish_done"
        old_source = self.source / (name + ".png")
        candidate = self.source / "io-port-artwork" / (name + ".png")
        with self.Image.open(old_source) as old, self.Image.open(candidate) as approved:
            old_pixel = old.getpixel((7, 7))
            self.assertNotEqual(old_pixel, approved.getpixel((7, 7)))
            expected = approved.getpixel((7, 7))

        prepare_assets(self.source, self.output, (name,))
        with self.Image.open(self.runtime(name)) as result:
            result_pixel = result.getpixel((7, 7))
            self.assertEqual(result_pixel, expected)
            self.assertNotEqual(result_pixel, old_pixel)
        prepared = self.runtime(name).read_bytes()
        candidate.unlink()
        with self.assertRaisesRegex(ContentValidationError, "Could not read source"):
            prepare_assets(self.source, self.output, (name,))
        self.assertEqual(self.runtime(name).read_bytes(), prepared)

    def test_button_image_requires_visible_pixels_and_rejects_old_sheet(self):
        name = self.image(lambda _, item: item["interface"] and item["runtime"] == [16, 16])
        prepare_assets(self.source, self.output, (name,))
        path = self.runtime(name)
        self.Image.new("RGBA", tuple(self.image_contracts[name]["runtime"]), (0, 0, 0, 0)).save(path)
        with self.assertRaisesRegex(ContentValidationError, "Image has no visible pixels"):
            check_image(self.output, name)
        self.Image.new("RGBA", (self.image_contracts[name]["runtime"][0] * 3, self.image_contracts[name]["runtime"][1]), "white").save(path)
        with self.assertRaisesRegex(ContentValidationError, "dimensions"):
            check_image(self.output, name)

    def test_icon_sheet_requires_declared_visible_cells(self):
        name = self.image(lambda _, item: item["sheetCells"] > 0)
        width, height = self.image_contracts[name]["runtime"]
        cell_width = width // self.image_contracts[name]["sheetCells"]
        prepare_assets(self.source, self.output, (name,))
        path = self.runtime(name)
        sheet = self.Image.new("RGBA", (width, height), (0, 0, 0, 0))
        sheet.paste((27, 43, 83, 255), (0, 0, cell_width * self.image_contracts[name]["sheetCells"], height))
        sheet.save(path)
        check_image(self.output, name)
        sheet.paste((0, 0, 0, 0), (cell_width, 0, cell_width * 2, height))
        sheet.save(path)
        with self.assertRaisesRegex(ContentValidationError, "cell 2"):
            check_image(self.output, name)

    def test_padded_image_keeps_rgba_and_zero_padding(self):
        name = self.image(lambda _, item: item["source"] != item["runtime"])
        prepare_assets(self.source, self.output, (name,))
        with self.Image.open(self.runtime(name)) as image:
            self.assertEqual(image.size, tuple(self.image_contracts[name]["runtime"]))
            self.assertEqual(image.getpixel((0, 0)), (93, 3, 7, 0))
            width, height = self.image_contracts[name]["runtime"]
            source_width, source_height = self.image_contracts[name]["source"]
            self.assertEqual(image.getpixel((width - 1, 0)), (0, 0, 0, 0) if width > source_width else image.getpixel((width - 1, 0)))
            self.assertEqual(image.getpixel((0, height - 1)), (0, 0, 0, 0) if height > source_height else image.getpixel((0, height - 1)))

    def test_missing_source_fails_before_outputs_are_written(self):
        name = next(iter(ASSETS))
        (self.source / (name + ".png")).unlink()
        with self.assertRaises(ContentValidationError):
            prepare_assets(self.source, self.output)
        self.assertFalse((self.output / "Textures").exists())

    def test_missing_runtime_check_does_not_repair(self):
        name = next(iter(ASSETS))
        prepare_assets(self.source, self.output)
        self.runtime(name).unlink()
        before = self.snapshot()
        with self.assertRaises(ContentValidationError):
            check_assets(self.output)
        self.assertEqual(self.snapshot(), before)

    def test_runtime_tree_reports_missing_and_unexpected_declared_paths(self):
        from digital_storage_tools.package import load_layouts
        for entry in load_layouts()["resources"]:
            path = self.output / entry["path"]
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"synthetic resource")
        missing = load_layouts()["resources"][-1]["path"]
        (self.output / missing).unlink()
        unexpected = self.output / "unexpected-resource.bin"
        unexpected.write_bytes(b"unexpected")
        with self.assertRaisesRegex(ContentValidationError, "missing=.*unexpected=.*unexpected-resource"):
            check_resource_tree(self.output)

    def test_art_edit_after_prepare_is_detected_against_source(self):
        name = self.image(lambda _, item: item["source"] != item["runtime"])
        prepare_assets(self.source, self.output, (name,))
        source_path = self.source / (name + ".png")
        with self.Image.open(source_path) as opened:
            edited = opened.copy()
        edited.putpixel((1, 1), (249, 31, 7, 255))
        edited.save(source_path)
        with self.assertRaisesRegex(ContentValidationError, "Source pixels changed"):
            check_matches_source(self.source, self.output, name)

    def test_wrong_source_size_is_rejected(self):
        name = self.image(lambda _, item: item["source"] != item["runtime"])
        width, height = self.image_contracts[name]["source"]
        self.Image.new("RGBA", (width + 3, height + 5), "white").save(self.source / (name + ".png"))
        with self.assertRaisesRegex(ContentValidationError, "source dimensions"):
            prepare_assets(self.source, self.output, (name,))

    def test_crop_and_stretch_are_rejected(self):
        name = self.image(lambda _, item: item["source"] != item["runtime"])
        prepare_assets(self.source, self.output, (name,))
        width, height = self.image_contracts[name]["runtime"]
        for size in ((width - 1, height - 1), (width + 16, height + 16)):
            with self.subTest(size=size):
                self.Image.new("RGBA", size, "white").save(self.runtime(name))
                with self.assertRaisesRegex(ContentValidationError, "dimensions"):
                    check_image(self.output, name)

    def test_changed_source_pixel_and_opaque_padding_are_rejected(self):
        name = self.image(lambda _, item: item["source"] != item["runtime"])
        name = self.image(lambda _, item: item["source"] != item["runtime"])
        if self.image_contracts[name]["runtime"][0] > self.image_contracts[name]["source"][0]:
            padding = (self.image_contracts[name]["runtime"][0] - 1, 1)
        else:
            padding = (1, self.image_contracts[name]["runtime"][1] - 1)
        checks = (((1, 1), "pixels", lambda: check_matches_source(self.source, self.output, name)),
                  (padding, "Padding", lambda: check_image(self.output, name)))
        for position, message, check in checks:
            with self.subTest(position=position):
                prepare_assets(self.source, self.output, (name,))
                path = self.runtime(name)
                with self.Image.open(path) as opened:
                    image = opened.copy()
                image.putpixel(position, (1, 2, 3, 255))
                image.save(path)
                with self.assertRaisesRegex(ContentValidationError, message):
                    check()

    def test_transparent_grid_center_is_rejected_even_if_source_matches(self):
        name = self.image(lambda _, item: not item["openCenters"] and not item["visible"] and item["source"] == item["runtime"])
        path = self.source / (name + ".png")
        with self.Image.open(path) as opened:
            image = opened.copy()
        image.putpixel((8, 8), (0, 0, 0, 0))
        image.save(path)
        with self.assertRaisesRegex(ContentValidationError, "grid center"):
            prepare_assets(self.source, self.output, (name,))

    def test_wrong_image_with_correct_size_is_rejected_against_its_source(self):
        name = self.image(lambda _, item: item["source"] == item["runtime"] and not item["visible"] and not item["openCenters"])
        prepare_assets(self.source, self.output)
        self.Image.new("RGBA", tuple(self.image_contracts[name]["runtime"]), "white").save(self.runtime(name))
        with self.assertRaisesRegex(ContentValidationError, "pixels"):
            check_matches_source(self.source, self.output, name)

    def test_check_validates_runtime_images_without_art_sources(self):
        prepare_assets(self.source, self.output)
        shutil.rmtree(self.source)
        check_assets(self.output)
        self.assertEqual(main(["--check", "--output-dir", str(self.output), "--items", next(iter(ASSETS))]), 0)

    def test_source_overlap_and_repository_protected_paths_are_rejected(self):
        for output in (self.source, self.source / "runtime", self.root, REPOSITORY / "art", REPOSITORY / ".reference" / "out"):
            with self.subTest(output=output), self.assertRaises(ContentValidationError):
                validate_write_root(self.source, output)

    def test_reparse_point_is_rejected_without_following_it(self):
        from types import SimpleNamespace
        with patch("digital_storage_tools.assets.Path.lstat", return_value=SimpleNamespace(st_mode=0o040755, st_file_attributes=0x400)):
            with self.assertRaisesRegex(ContentValidationError, "reparse"):
                validate_write_root(self.source, self.output)

    def test_missing_pillow_has_actionable_error(self):
        with patch.dict(sys.modules, {"PIL": None}):
            with self.assertRaisesRegex(ContentValidationError, "mise run setup"):
                image_api()

    def test_cli_requires_explicit_mode_and_reports_failure_nonzero(self):
        with self.assertRaises(SystemExit):
            main([])
        with self.assertRaises(SystemExit):
            main(["--write", "--output-dir", str(self.output)])
        self.assertEqual(main(["--check", "--output-dir", str(self.output)]), 1)


