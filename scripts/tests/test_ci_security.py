"""Cấu hình scan CI (.github/ci-security.yml) được đọc đúng trong mọi trường hợp."""
from __future__ import annotations

import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
HELPER = ROOT / "scripts" / "ci-security.py"
SPEC = importlib.util.spec_from_file_location("ci_security", HELPER)
security = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(security)


class ParseConfigTests(unittest.TestCase):
    def test_parses_booleans_comments_and_blank_lines(self):
        values = security.parse_config(
            "# comment\n"
            "\n"
            "nuget_audit: true\n"
            "npm_audit: FALSE # inline comment\n"
            "trivy_images: True\n"
        )
        self.assertEqual(values, {
            "nuget_audit": True,
            "npm_audit": False,
            "trivy_images": True,
        })

    def test_rejects_non_boolean_values_with_location(self):
        with self.assertRaisesRegex(ValueError, "ci-security.yml:2"):
            security.parse_config("nuget_audit: true\nnpm_audit: yes\n")

    def test_rejects_unparsable_lines(self):
        with self.assertRaisesRegex(ValueError, "không phân tích được"):
            security.parse_config("- just\n")


class LoadFlagsTests(unittest.TestCase):
    def root_with(self, text):
        temporary = tempfile.TemporaryDirectory(prefix="ci-security-test-")
        self.addCleanup(temporary.cleanup)
        root = Path(temporary.name)
        if text is not None:
            config = root / ".github" / "ci-security.yml"
            config.parent.mkdir(parents=True)
            config.write_text(text, encoding="utf-8")
        return root

    def test_missing_file_defaults_everything_off(self):
        self.assertEqual(
            {name: False for name in security.SECURITY_FLAGS},
            security.load_flags(self.root_with(None)),
        )

    def test_missing_keys_default_off_individually(self):
        flags = security.load_flags(self.root_with("sbom_syft: true\n"))
        self.assertTrue(flags["sbom_syft"])
        for name in security.SECURITY_FLAGS:
            if name != "sbom_syft":
                self.assertFalse(flags[name], name)

    def test_repo_config_has_every_flag_explicitly_off(self):
        flags = security.load_flags(ROOT)
        self.assertEqual({name: False for name in security.SECURITY_FLAGS}, flags)


class MainTests(unittest.TestCase):
    def run_helper(self, text):
        temporary = tempfile.TemporaryDirectory(prefix="ci-security-main-")
        self.addCleanup(temporary.cleanup)
        root = Path(temporary.name)
        config = root / ".github" / "ci-security.yml"
        config.parent.mkdir(parents=True)
        config.write_text(text, encoding="utf-8")
        output, summary = root / "output.txt", root / "summary.md"
        env = {**os.environ, "GITHUB_OUTPUT": str(output), "GITHUB_STEP_SUMMARY": str(summary)}
        result = subprocess.run(
            [sys.executable, str(HELPER), str(root)], env=env, capture_output=True, text=True)
        return result, output, summary

    def test_writes_all_outputs_and_summary(self):
        result, output, summary = self.run_helper(
            "nuget_audit: true\ntrivy_images: true\n")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(
            "nuget_audit=true\nnpm_audit=false\nsbom_syft=false\n"
            "trivy_filesystem=false\ntrivy_images=true\n",
            output.read_text(encoding="utf-8"),
        )
        text = summary.read_text(encoding="utf-8")
        self.assertIn("| nuget_audit | true |", text)
        self.assertIn("| trivy_images | true |", text)
        self.assertIn(".github/ci-security.yml", text)

    def test_invalid_value_fails_closed_without_outputs(self):
        result, output, _ = self.run_helper("npm_audit: 1\n")
        self.assertEqual(1, result.returncode)
        self.assertIn("::error::", result.stderr)
        self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main()
