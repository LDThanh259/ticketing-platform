"""CI scoping tests use real Git history, without GitHub or Docker access."""
from __future__ import annotations

import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


HELPER = Path(__file__).resolve().parents[1] / "ci-changes.py"
SPEC = importlib.util.spec_from_file_location("ci_changes", HELPER)
scope = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(scope)


class ClassificationTests(unittest.TestCase):
    def assert_scope(self, paths, backend, frontend, ticketbox=None):
        if ticketbox is None:
            ticketbox = backend and frontend
        self.assertEqual({"backend": backend, "frontend": frontend,
                          "integration": backend, "ticketbox": ticketbox}, scope.classify(paths))

    def test_frontend_only_with_handoff_and_design_does_not_run_backend(self):
        self.assert_scope([
            "production/frontend/src/admin/ui/index.tsx",
            "production/frontend/src/shared/api.generated.ts",
            "production/frontend/package-lock.json", "production/frontend/Dockerfile",
            "docs/reports/admin-workspace/screenshots/orders.png", "design/ticketing.pen",
        ], False, True)

    def test_frontend_test_only_still_runs_frontend_checks(self):
        self.assert_scope(["production/frontend/src/App.test.tsx"], False, True)

    def test_backend_source_tests_and_solution_require_backend(self):
        for path in ("production/backend/src/Ticketing.Api/Program.cs",
                     "production/tests/Modules/Ticketing.Api.Tests/OrderTests.cs",
                     "production/Ticketing.sln"):
            with self.subTest(path=path):
                self.assert_scope([path], True, False)

    def test_contracts_run_both_including_contract_documentation(self):
        for path in ("docs/api/openapi.yaml", "docs/api/README.md"):
            with self.subTest(path=path):
                self.assert_scope([path], True, True, False)

    def test_ticketbox_tooling_runs_only_its_python_suite(self):
        for path in ("scripts/ticketbox_pipeline/p4_runner.py", "scripts/ticketbox_state.py",
                     "scripts/crawl_ticketbox.py", "scripts/gen_ticketbox_sql.py",
                     "scripts/tests/test_ticketbox_p4.py", "scripts/tests/test_crawl_ticketbox.py",
                     "data/ticketbox/import-workspaces/a/bundle.json"):
            with self.subTest(path=path):
                self.assert_scope([path], False, False, True)
        self.assert_scope(["scripts/ticketbox_pipeline/cli.py", "production/frontend/src/App.tsx"],
                          False, True, True)
        # Other scripts can still affect builds, images or deployment.
        self.assert_scope(["scripts/runtime-images.py"], True, True, True)

    def test_shared_build_deploy_and_unknown_paths_run_every_suite(self):
        for path in (".github/workflows/ci.yml", ".github/actions/setup-dotnet/action.yml",
                     "scripts/ci-changes.py", "scripts/test.ps1", ".dockerignore",
                     "production/docker-compose.yml", "production/vps/deploy.sh",
                     "Directory.Build.props", "global.json", "NuGet.Config",
                     "new-build-input.config"):
            with self.subTest(path=path):
                self.assert_scope([path], True, True)

    def test_docs_design_and_empty_diff_do_not_run_component_jobs(self):
        self.assert_scope(["README.md", "docs/reports/result.json", "design/ticketing.pen"], False, False)
        self.assert_scope([], False, False)


class GitHistoryTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix="ci-changes-test-")
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.git("init", "-b", "main")
        self.git("config", "user.email", "ci-test@example.invalid")
        self.git("config", "user.name", "CI selection test")
        self.base = self.commit({"production/backend/old.cs": "backend\n", "README.md": "base\n"})

    def git(self, *args):
        return scope.git(self.root, *args).decode("utf-8").strip()

    def commit(self, files):
        for path, content in files.items():
            destination = self.root / path
            destination.parent.mkdir(parents=True, exist_ok=True)
            if content is None:
                destination.unlink()
            else:
                destination.write_text(content, encoding="utf-8")
        self.git("add", "-A")
        self.git("commit", "-m", "test history")
        return self.git("rev-parse", "HEAD")

    def push_plan(self, head, base=None):
        return scope.plan(self.root, "push", {"before": base or self.base, "after": head})

    def test_frontend_only_push(self):
        head = self.commit({"production/frontend/src/App.tsx": "frontend\n"})
        result = self.push_plan(head)
        self.assertFalse(result["backend"])
        self.assertTrue(result["frontend"])
        self.assertEqual(1, result["changed_files"])

    def test_multi_commit_push_checks_backend_changed_before_last_commit(self):
        self.commit({"production/backend/old.cs": "backend changed\n"})
        head = self.commit({"production/frontend/src/App.tsx": "frontend\n"})
        result = self.push_plan(head)
        self.assertTrue(result["backend"])
        self.assertTrue(result["frontend"])
        self.assertEqual(2, result["changed_files"])

    def test_backend_deletion_and_move_into_docs_still_require_backend(self):
        head = self.commit({"production/backend/old.cs": None, "docs/moved.cs": "backend\n"})
        paths = scope.changed_paths(self.root, "push", {"before": self.base, "after": head})
        self.assertIn("production/backend/old.cs", paths)
        self.assertTrue(self.push_plan(head)["backend"])

    def test_large_diff_does_not_drop_backend_after_three_hundred_files(self):
        files = {f"docs/report/{i}.txt": "documentation\n" for i in range(350)}
        files["production/backend/old.cs"] = "backend changed\n"
        head = self.commit(files)
        result = self.push_plan(head)
        self.assertEqual(351, result["changed_files"])
        self.assertTrue(result["backend"])

    def test_pr_merge_base_excludes_unrelated_target_branch_backend_changes(self):
        self.git("checkout", "-b", "feature")
        head = self.commit({"production/frontend/src/App.tsx": "frontend\n"})
        self.git("checkout", "main")
        target = self.commit({"production/backend/old.cs": "target branch changed\n"})
        result = scope.plan(self.root, "pull_request", {"pull_request": {"base": {"sha": target}, "head": {"sha": head}}})
        self.assertFalse(result["backend"])
        self.assertTrue(result["frontend"])
        self.assertEqual(1, result["changed_files"])

    def test_filenames_with_spaces_and_newlines_are_not_split(self):
        paths = ["production/frontend/src/has space.ts", "docs/report/has space.txt"]
        # Windows cannot create newline filenames; NUL parsing is also tested
        # on Linux runners where such filenames are valid.
        if os.name != "nt":
            paths.append("docs/report/line\nbreak.txt")
        head = self.commit({path: "fixture\n" for path in paths})
        result = self.push_plan(head)
        self.assertEqual(len(paths), result["changed_files"])
        self.assertFalse(result["backend"])

    def test_missing_history_initial_push_and_manual_runs_select_all(self):
        for event_name, event in (
            ("push", {"before": "0" * 40, "after": self.base}),
            ("push", {"before": "f" * 40, "after": self.base}),
            ("pull_request", {}),
            ("workflow_dispatch", {"inputs": {"rebuild_images": False}}),
            ("workflow_dispatch", {"inputs": {"rebuild_images": True}}),
        ):
            with self.subTest(event=event):
                result = scope.plan(self.root, event_name, event)
                self.assertTrue(result["backend"])
                self.assertTrue(result["frontend"])
                self.assertTrue(result["integration"])
                self.assertTrue(result["ticketbox"])
                self.assertIsNone(result["changed_files"])

    def test_invalid_revision_never_becomes_a_git_option(self):
        result = self.push_plan(self.base, base="--output=untrusted")
        self.assertIsNone(result["changed_files"])
        self.assertTrue(result["backend"])

    def test_cli_outputs_lowercase_flags_and_summary_for_actions(self):
        head = self.commit({"production/frontend/src/App.tsx": "frontend\n"})
        event_file, output, summary = [self.root / name for name in ("event.json", "output.txt", "summary.md")]
        event_file.write_text(json.dumps({"before": self.base, "after": head}), encoding="utf-8")
        environment = {**os.environ, "GITHUB_EVENT_NAME": "push", "GITHUB_EVENT_PATH": str(event_file),
                       "GITHUB_OUTPUT": str(output), "GITHUB_STEP_SUMMARY": str(summary)}
        subprocess.run([sys.executable, str(HELPER), "--root", str(self.root)], env=environment,
                       check=True, capture_output=True)
        self.assertEqual("backend=false\nfrontend=true\nintegration=false\nticketbox=false\n",
                         output.read_text(encoding="utf-8"))
        self.assertIn("| backend | false |", summary.read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
