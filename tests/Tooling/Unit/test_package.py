"""Validate the installable Digital Storage package contents and manifest."""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import stat
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path, PurePosixPath
from types import SimpleNamespace
from typing import Sequence
from unittest.mock import patch


REPOSITORY = Path(__file__).resolve().parents[3]
from digital_storage_tools.package import *
from digital_storage_tools.package import _REPARSE_POINT, _manifest_assemblies

class PackageValidationTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary_directory = tempfile.TemporaryDirectory()
        self.package_directory = Path(self.temporary_directory.name) / "DigitalStorage"
        self.package_directory.mkdir()
        self.owned_path = Path(self.temporary_directory.name) / "owned-resources.json"
        owned_patch = patch("digital_storage_tools.package.OWNED_RESOURCES_PATH", self.owned_path)
        owned_patch.start()
        self.addCleanup(owned_patch.stop)
        self._write_valid_package()

    def tearDown(self) -> None:
        self.temporary_directory.cleanup()

    def _write_valid_package(self) -> None:
        self._write_layout(CURRENT_FILES, CURRENT_PLATFORM_ASSEMBLY)

    def _clear_layout(self) -> None:
        for path in sorted(self.package_directory.rglob("*"), key=lambda value: len(value.parts), reverse=True):
            if path.is_file():
                path.unlink()
            else:
                path.rmdir()

    def _write_layout(self, names: Sequence[str], platform_assembly: str) -> None:
        """Write a synthetic known layout whose manifest names that layout's Platform assembly."""
        self._clear_layout()
        for name in names:
            if name == "manifest.xml":
                continue
            path = self.package_directory / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(f"synthetic {name}".encode("ascii"))
        (self.package_directory / "manifest.xml").write_bytes(
            manifest_text(platform_assembly, [name for name in names if name.endswith(".dll")]).encode("utf-8")
        )

    def _replace_manifest_text(self, old: str, new: str) -> None:
        path = self.package_directory / "manifest.xml"
        path.write_text(path.read_text(encoding="utf-8").replace(old, new), encoding="utf-8")

    def _set_mod_version(self, version: str) -> None:
        path = self.package_directory / "manifest.xml"
        tree = ET.parse(path)
        element = tree.getroot().find("ModVersion")
        self.assertIsNotNone(element)
        element.text = version
        tree.write(path, encoding="utf-8", xml_declaration=True)

    def test_manifest_assembly_source_remains_guarded_by_approved_load_order(self) -> None:
        manifest = Path(self.temporary_directory.name) / "manifest.xml"
        text = SOURCE_MANIFEST_PATH.read_text(encoding="utf-8")
        first, second = EXPECTED_ASSEMBLIES[:2]
        manifest.write_text(text.replace(f"<Assembly>{first}</Assembly>\n    <Assembly>{second}</Assembly>",
                                         f"<Assembly>{second}</Assembly>\n    <Assembly>{first}</Assembly>"), encoding="utf-8")
        with self.assertRaisesRegex(PackageValidationError, "independently approved assembly/load order"):
            _manifest_assemblies(manifest)

    def test_current_package_declaration_matches_staged_file_inventory(self) -> None:
        declared = set(load_layouts()["current"])
        inventory = validate_package_directory(self.package_directory)
        self.assertEqual(declared, {item["name"] for item in inventory})
        self.assertTrue(all(len(str(item["sha256"])) == 64 for item in inventory))

    def test_current_package_allows_mod_version_changes(self) -> None:
        path = self.package_directory / "manifest.xml"
        current = ET.parse(path).getroot().findtext("ModVersion")
        self._set_mod_version("0.4.1" if current == "0.4.0" else "0.4.0")
        inventory = validate_package_directory(self.package_directory)
        self.assertEqual(len(inventory), len(CURRENT_FILES))

    def test_all_declared_installed_layouts_are_accepted_with_their_own_manifest(self) -> None:
        self.assertEqual(len(KNOWN_LAYOUTS), len(load_installed_layouts()["layouts"]) + 1)
        for label, names, platform_assembly in KNOWN_LAYOUTS:
            with self.subTest(layout=label):
                self._write_layout(names, platform_assembly)
                inventory = validate_package_directory(self.package_directory, require_current_metadata=False)
                self.assertEqual([item["name"] for item in inventory], list(names))
                alternatives = {candidate for _, _, candidate in KNOWN_LAYOUTS if candidate != platform_assembly}
                if alternatives:
                    self._write_layout(names, next(iter(alternatives)))
                    with self.assertRaisesRegex(PackageValidationError, "load order"):
                        validate_package_directory(self.package_directory, require_current_metadata=False)

    def test_historical_layouts_are_loaded_as_data(self) -> None:
        for label, names, platform_assembly in KNOWN_LAYOUTS[1:]:
            with self.subTest(layout=label):
                self._write_layout(names, platform_assembly)
                self.assertEqual([entry["name"] for entry in validate_package_directory(self.package_directory, False)], list(names))

    def test_mod_version_must_not_be_empty(self) -> None:
        self._set_mod_version("")
        with self.assertRaisesRegex(PackageValidationError, "ModVersion must not be empty"):
            validate_package_directory(self.package_directory)

    def test_game_versions_must_match_the_supported_game_line(self) -> None:
        self._replace_manifest_text("<Version>1.0.2</Version>", "<Version>1.0.1</Version>")
        with self.assertRaisesRegex(PackageValidationError, "Expected GameVersions"):
            validate_package_directory(self.package_directory)

    def test_manifest_listing_both_platform_names_is_rejected(self) -> None:
        path = self.package_directory / "manifest.xml"
        text = path.read_text(encoding="utf-8").replace(
            f"<Assembly>{CURRENT_PLATFORM_ASSEMBLY}</Assembly>",
            f"<Assembly>{CURRENT_PLATFORM_ASSEMBLY}</Assembly><Assembly>{LEGACY_PLATFORM_ASSEMBLY}</Assembly>",
        )
        path.write_text(text, encoding="utf-8")
        with self.assertRaisesRegex(PackageValidationError, "load order"):
            validate_package_directory(self.package_directory)

    def test_renamed_platform_layout_is_accepted_only_for_existing_packages(self) -> None:
        self._write_layout(RENAMED_PLATFORM_FILES, LEGACY_PLATFORM_ASSEMBLY)
        inventory = validate_package_directory(self.package_directory, require_current_metadata=False)
        self.assertEqual([item["name"] for item in inventory], list(RENAMED_PLATFORM_FILES))
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)

    def test_legacy_is_accepted_only_for_existing_complete_packages(self) -> None:
        self._write_layout(LEGACY_FILES, LEGACY_PLATFORM_ASSEMBLY)
        self.assertEqual(len(validate_package_directory(self.package_directory, False)), 5)
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)
        (self.package_directory / "Localization").mkdir()
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory, False)

    def test_earlier_build_missing_a_declared_resource_is_replaceable(self) -> None:
        missing_resources = (RESOURCE_FILES[-1],)
        for name in missing_resources:
            (self.package_directory / name).unlink()
        inventory = validate_package_directory(self.package_directory, False, allow_earlier_build=True)
        self.assertEqual({item["name"] for item in inventory}, set(CURRENT_FILES) - set(missing_resources))
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory, False)
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)

    def test_earlier_build_still_holding_last_released_files_is_replaceable(self) -> None:
        for name in DATA_RESOURCE_FILES:
            path = self.package_directory / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(f"synthetic {name}".encode("ascii"))
        inventory = validate_package_directory(self.package_directory, False, allow_earlier_build=True)
        self.assertEqual({item["name"] for item in inventory}, set(CURRENT_FILES) | set(DATA_RESOURCE_FILES))
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)

    def test_earlier_build_with_extra_file_or_missing_assembly_is_refused(self) -> None:
        (self.package_directory / RESOURCE_FILES[-1]).unlink()
        foreign = self.package_directory / "Textures" / "player_notes.png"
        foreign.write_bytes(b"foreign")
        with self.assertRaisesRegex(PackageValidationError, "extra=.*player_notes.png"):
            validate_package_directory(self.package_directory, False, allow_earlier_build=True)
        foreign.unlink()
        (self.package_directory / "ProbablyStolen.DigitalStorage.Mod.dll").unlink()
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory, False, allow_earlier_build=True)

    def test_earlier_build_with_owned_leftover_resource_is_replaceable(self) -> None:
        leftover = self.package_directory / "Textures" / "button_retired.png"
        leftover.write_bytes(b"retired icon")
        with self.assertRaisesRegex(PackageValidationError, "extra=.*button_retired.png"):
            validate_package_directory(self.package_directory, False, allow_earlier_build=True)

        remember_owned_resources([{"name": "Textures/button_retired.png", "size": 12,
                                   "sha256": hashlib.sha256(b"retired icon").hexdigest()}])

        inventory = validate_package_directory(self.package_directory, False, allow_earlier_build=True)
        self.assertEqual({item["name"] for item in inventory}, set(CURRENT_FILES) | {"Textures/button_retired.png"})
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory, False)
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)

    def test_owned_name_with_other_content_or_assembly_is_still_refused(self) -> None:
        leftover = self.package_directory / "Textures" / "button_retired.png"
        leftover.write_bytes(b"player edited")
        owned = {"Textures/button_retired.png": {hashlib.sha256(b"retired icon").hexdigest()}}
        with self.assertRaisesRegex(PackageValidationError, "extra=.*button_retired.png"):
            validate_package_directory(self.package_directory, False, allow_earlier_build=True, owned_resources=owned)
        leftover.unlink()
        foreign = self.package_directory / "Other.dll"
        foreign.write_bytes(b"assembly")
        owned = {"Other.dll": {hashlib.sha256(b"assembly").hexdigest()}}
        with self.assertRaisesRegex(PackageValidationError, "extra=.*Other.dll"):
            validate_package_directory(self.package_directory, False, allow_earlier_build=True, owned_resources=owned)

    def test_remember_owned_resources_keeps_earlier_hashes_and_skips_code(self) -> None:
        remember_owned_resources([{"name": "Textures/a.png", "size": 1, "sha256": "1"},
                                  {"name": "manifest.xml", "size": 1, "sha256": "2"},
                                  {"name": "X.dll", "size": 1, "sha256": "3"}])
        remember_owned_resources([{"name": "Textures/a.png", "size": 1, "sha256": "4"}])
        self.assertEqual(load_owned_resources(), {"Textures/a.png": {"1", "4"}})
        self.owned_path.write_text("not json", encoding="utf-8")
        self.assertEqual(load_owned_resources(), {})

    def test_earlier_build_needs_this_mods_manifest(self) -> None:
        (self.package_directory / RESOURCE_FILES[-1]).unlink()
        self._replace_manifest_text("<ID>digital_storage</ID>", "<ID>other_mod</ID>")
        with self.assertRaisesRegex(PackageValidationError, "package ID"):
            validate_package_directory(self.package_directory, False, allow_earlier_build=True)

    def test_nested_missing_empty_unknown_and_reparse_resources_are_rejected(self) -> None:
        path = self.package_directory / RESOURCE_FILES[0]
        path.unlink()
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)
        path.write_bytes(b"")
        with self.assertRaisesRegex(PackageValidationError, "empty"):
            validate_package_directory(self.package_directory)
        path.write_bytes(b"image")
        foreign = path.parent / "unknown.txt"
        foreign.write_bytes(b"foreign")
        with self.assertRaisesRegex(PackageValidationError, "extra=.*unknown.txt"):
            validate_package_directory(self.package_directory)
        foreign.unlink()
        original = Path.lstat
        def reparse(p, *args, **kwargs):
            if p == path.parent:
                return SimpleNamespace(st_mode=stat.S_IFDIR, st_file_attributes=_REPARSE_POINT)
            return original(p, *args, **kwargs)
        with patch.object(Path, "lstat", new=reparse), self.assertRaisesRegex(PackageValidationError, "reparse"):
            validate_package_directory(self.package_directory)

    def test_layout_rejects_unsafe_and_colliding_paths(self) -> None:
        path = Path(self.temporary_directory.name) / "layout.json"
        valid = load_layouts()
        for name in ("../foreign", "/absolute", "Textures\\foreign.png", "NUL.txt", "safe/../foreign", "bad. "):
            with self.subTest(name=name):
                data = {"schemaVersion": 2, "resources": [dict(entry) for entry in valid["resources"]]}
                data["resources"][0] = {"path": name}
                path.write_text(json.dumps(data), encoding="utf-8")
                with self.assertRaises(PackageValidationError):
                    load_layouts(path)
        data = {"schemaVersion": 2, "resources": [{"path": "a/file.txt"}, {"path": "A/other.txt"}]}
        path.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaisesRegex(PackageValidationError, "collision"):
            load_layouts(path)

    def test_layout_rejects_missing_or_null_png_constraints(self) -> None:
        path = Path(self.temporary_directory.name) / "layout.json"
        for constraints, message in (({}, "requires image constraints"), ({"image": None}, "Invalid image constraints")):
            with self.subTest(constraints=constraints):
                data = {"schemaVersion": 2, "resources": [{"path": "example/icon.png", **constraints}]}
                path.write_text(json.dumps(data), encoding="utf-8")
                with self.assertRaisesRegex(PackageValidationError, message):
                    load_layouts(path)

    def test_wrong_case_resource_name_is_rejected(self) -> None:
        relative = RESOURCE_FILES[0]
        path = self.package_directory / relative
        interim = path.with_name("temp" + path.suffix)
        path.rename(interim)
        interim.rename(path.with_name(path.name.swapcase()))
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)

    def test_rejects_missing_product_dll(self) -> None:
        (self.package_directory / EXPECTED_ASSEMBLIES[-1]).unlink()
        with self.assertRaisesRegex(PackageValidationError, "allowlist mismatch"):
            validate_package_directory(self.package_directory)

    def test_rejects_unlisted_game_dll(self) -> None:
        (self.package_directory / "Assembly-CSharp.dll").write_bytes(b"forbidden")
        with self.assertRaisesRegex(PackageValidationError, "extra=.*Assembly-CSharp.dll"):
            validate_package_directory(self.package_directory)

    def test_rejects_unlisted_test_runner(self) -> None:
        (self.package_directory / "nunit.framework.dll").write_bytes(b"forbidden")
        with self.assertRaisesRegex(PackageValidationError, "nunit.framework.dll"):
            validate_package_directory(self.package_directory)

    def test_rejects_nested_directories(self) -> None:
        (self.package_directory / "nested").mkdir()
        with self.assertRaisesRegex(PackageValidationError, "regular files"):
            validate_package_directory(self.package_directory)

    def test_rejects_malformed_xml(self) -> None:
        (self.package_directory / "manifest.xml").write_text("<Manifest>", encoding="utf-8")
        with self.assertRaisesRegex(PackageValidationError, "could not be parsed"):
            validate_package_directory(self.package_directory)

    def test_rejects_unconfirmed_or_mismatched_author(self) -> None:
        self._replace_manifest_text("<Author>Caizii</Author>", "<Author>Unknown</Author>")
        with self.assertRaisesRegex(PackageValidationError, "Author"):
            validate_package_directory(self.package_directory)

    def test_rejects_wrong_identity(self) -> None:
        self._replace_manifest_text("<ID>digital_storage</ID>", "<ID>other_mod</ID>")
        with self.assertRaisesRegex(PackageValidationError, "Expected package ID"):
            validate_package_directory(self.package_directory)

    def test_rejects_invalid_loader_id_characters(self) -> None:
        self._replace_manifest_text("<ID>digital_storage</ID>", "<ID>../digital_storage</ID>")
        with self.assertRaisesRegex(PackageValidationError, "rejected by the game loader"):
            validate_package_directory(self.package_directory)

    def test_rejects_assembly_order_or_path_changes(self) -> None:
        self._replace_manifest_text(
            "<Assembly>ProbablyStolen.DigitalStorage.Common.dll</Assembly>",
            "<Assembly>../ProbablyStolen.DigitalStorage.Common.dll</Assembly>",
        )
        with self.assertRaisesRegex(PackageValidationError, "load order"):
            validate_package_directory(self.package_directory)

    def test_rejects_missing_capabilities_element(self) -> None:
        self._replace_manifest_text("  <Capabilities/>\n", "")
        with self.assertRaisesRegex(PackageValidationError, "approved order"):
            validate_package_directory(self.package_directory)

    def test_rejects_declared_capabilities_for_this_package(self) -> None:
        self._replace_manifest_text("<Capabilities/>", "<Capabilities><Capability>files</Capability></Capabilities>")
        with self.assertRaisesRegex(PackageValidationError, "must remain empty"):
            validate_package_directory(self.package_directory)

    def test_rejects_empty_release_file(self) -> None:
        (self.package_directory / EXPECTED_ASSEMBLIES[0]).write_bytes(b"")
        with self.assertRaisesRegex(PackageValidationError, "is empty"):
            validate_package_directory(self.package_directory)

    def test_rejects_package_directory_reparse_point(self) -> None:
        original_lstat = Path.lstat

        def reparse_directory(path: Path, *args: object, **kwargs: object) -> object:
            if path == self.package_directory:
                return SimpleNamespace(st_mode=stat.S_IFDIR, st_file_attributes=_REPARSE_POINT)
            return original_lstat(path, *args, **kwargs)

        with patch.object(Path, "lstat", new=reparse_directory):
            with self.assertRaisesRegex(PackageValidationError, "symbolic link or reparse point"):
                validate_package_directory(self.package_directory)

    def test_rejects_reparse_file_entries(self) -> None:
        original_lstat = Path.lstat
        target = self.package_directory / EXPECTED_ASSEMBLIES[0]

        def reparse_file(path: Path, *args: object, **kwargs: object) -> object:
            if path == target:
                return SimpleNamespace(st_mode=stat.S_IFREG, st_file_attributes=_REPARSE_POINT)
            return original_lstat(path, *args, **kwargs)

        with patch.object(Path, "lstat", new=reparse_file):
            with self.assertRaisesRegex(PackageValidationError, "links or reparse points"):
                validate_package_directory(self.package_directory)


