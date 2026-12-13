from pathlib import Path
from tempfile import TemporaryDirectory
import json
import unittest

from scripts.catalog import DLL, merge, package


class CatalogTests(unittest.TestCase):
    repository = "Wazurim/jellyfin-audio-resume"

    def setUp(self):
        workspace = TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        root = Path(workspace.name)
        self.manifest = root / "manifest.json"
        self.manifest.write_text("[]", encoding="utf-8")
        self.artifacts = root / "artifacts"
        self.dll = root / DLL
        self.dll.write_bytes(b"MZ sample bytes")

    def package(self, version):
        package(self.dll, self.artifacts, "10.11.0", version + ".0", self.repository, "Test build")
        package(self.dll, self.artifacts, "12.0.0", version + ".1", self.repository, "Test build")

    def merge(self):
        merge(self.manifest, self.manifest, self.artifacts, self.repository)
        return json.loads(self.manifest.read_text(encoding="utf-8"))[0]["versions"]

    def test_update_preserves_history_and_prefers_native_abi(self):
        self.package("0.2.0")
        entries = self.merge()
        self.assertEqual(entries, self.merge())

        self.package("0.3.0")
        entries = self.merge()
        self.assertEqual([e["version"] for e in entries], ["0.3.0.1", "0.3.0.0", "0.2.0.1", "0.2.0.0"])
        self.assertEqual([e["targetAbi"] for e in entries[:2]], ["12.0.0.0", "10.11.0.0"])

    def test_rejects_corrupted_zip(self):
        self.package("0.2.0")
        with (self.artifacts / "AudioResume-jf12.0.0.zip").open("ab") as archive:
            archive.write(b"different")
        with self.assertRaisesRegex(ValueError, "Checksum"):
            self.merge()
        self.assertEqual(self.manifest.read_text(encoding="utf-8"), "[]")

    def test_rejects_replacing_published_version(self):
        self.package("0.2.0")
        self.merge()
        self.dll.write_bytes(b"MZ different bytes")
        self.package("0.2.0")
        with self.assertRaisesRegex(ValueError, "immutable"):
            self.merge()

    def test_requires_both_abi_packages(self):
        self.package("0.2.0")
        (self.artifacts / "AudioResume-jf10.11.0.zip.json").unlink()
        with self.assertRaisesRegex(ValueError, "each configured ABI"):
            self.merge()
