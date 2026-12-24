"""Exercise the actual workflow conditions with success/skip/failure results."""
from __future__ import annotations

import json
import os
from pathlib import Path
import re
import subprocess
import sys
import textwrap
import unittest


ROOT = Path(__file__).resolve().parents[2]


def jobs(filename):
    text = (ROOT / ".github/workflows" / filename).read_text(encoding="utf-8")
    matches = list(re.finditer(r"^  ([a-z][a-z0-9-]*):\n", text, re.MULTILINE))
    return {item.group(1): text[item.end():matches[index + 1].start() if index + 1 < len(matches) else len(text)]
            for index, item in enumerate(matches)}


def condition(job):
    match = re.search(r"^    if: (.+)$", job, re.MULTILINE)
    value = match.group(1)
    if value == ">-":
        value = re.match(r"(?:      .+\n)+", job[match.end() + 1:]).group(0).strip()
    return value


def evaluate(expression, needs, *, event="push", cancelled=False,
             ref="refs/heads/main", deploy="true"):
    # This evaluator covers only the small set used by these job conditions;
    # actionlint separately validates the GitHub expression types and syntax.
    expression = expression.replace("always()", "True").replace("cancelled()", str(cancelled))
    expression = re.sub(r"contains\(needs\.\*\.result, '(\w+)'\)",
                        lambda m: str(any(job["result"] == m[1] for job in needs.values())), expression)
    expression = expression.replace("github.event_name", repr(event))
    expression = expression.replace("github.ref", repr(ref)).replace("vars.DEPLOY_PRODUCTION", repr(deploy))
    expression = re.sub(r"needs\.([\w-]+)\.outputs\.([\w-]+)",
                        lambda m: repr(needs[m[1]]["outputs"][m[2]]), expression)
    expression = re.sub(r"needs\.([\w-]+)\.result", lambda m: repr(needs[m[1]]["result"]), expression)
    expression = expression.replace("&&", " and ").replace("||", " or ")
    expression = re.sub(r"!(?!=)", "not ", expression)
    return eval(" ".join(expression.split()), {"__builtins__": {}}, {})


class WorkflowGateTests(unittest.TestCase):
    def setUp(self):
        self.ci = jobs("ci.yml")
        self.pr = self.ci  # PR delegates to this same reusable workflow.

    def results(self, *, backend=False, frontend=True, pr=False, ticketbox=False):
        workflow = self.pr if pr else self.ci
        result = {}
        for name, job in workflow.items():
            if name == "changes":
                result[name] = {"result": "success", "outputs": {
                    "backend": str(backend).lower(), "frontend": str(frontend).lower(),
                    "integration": str(backend).lower(), "ticketbox": str(ticketbox).lower(),
                    "nuget_audit": "false", "npm_audit": "false", "sbom_syft": "false",
                    "trivy_filesystem": "false", "trivy_images": "false"}}
            elif name == "verify-integration":
                result[name] = {"result": "success" if backend else "skipped"}
            elif name == "verify-frontend":
                result[name] = {"result": "success" if frontend and not backend else "skipped"}
            elif re.search(r"^    if: needs.changes.outputs.backend == 'true'", job, re.MULTILINE):
                result[name] = {"result": "success" if backend else "skipped"}
            elif re.search(r"^    if: needs.changes.outputs.frontend == 'true'", job, re.MULTILINE):
                result[name] = {"result": "success" if frontend else "skipped"}
            elif re.search(r"^    if: needs.changes.outputs.ticketbox == 'true'", job, re.MULTILINE):
                result[name] = {"result": "success" if ticketbox else "skipped"}
            else:
                result[name] = {"result": "success"}
        return result

    def test_frontend_only_all_backend_jobs_skip_in_both_workflows(self):
        for workflow in (self.ci, self.pr):
            needs = self.results()
            for name in ("backend-full-postgres", "migrate-foundation"):
                with self.subTest(job=name):
                    self.assertFalse(evaluate(condition(workflow[name]), needs))
            frontend = "build-frontend" if "build-frontend" in workflow else "frontend-checks"
            self.assertTrue(evaluate(condition(workflow[frontend]), needs))
        self.assertFalse(evaluate(condition(self.ci["backend-full-postgres"]), self.results()))

    def test_integration_runs_for_backend_with_or_without_frontend_changes(self):
        for backend, frontend in ((True, False), (True, True)):
            with self.subTest(backend=backend, frontend=frontend):
                self.assertTrue(evaluate(condition(self.ci["verify-integration"]), self.results(backend=backend, frontend=frontend)))

    def test_frontend_only_skips_full_stack_security_and_uses_standalone_smoke(self):
        needs = self.results()
        for name in ("verify-integration", "security-scans"):
            self.assertFalse(evaluate(condition(self.ci[name]), needs))
        self.assertTrue(evaluate(condition(self.ci["verify-frontend"]), needs))
        for backend, frontend in ((True, True), (True, False), (False, False)):
            self.assertFalse(evaluate(condition(self.ci["verify-frontend"]), self.results(backend=backend, frontend=frontend)))
        standalone = self.ci["verify-frontend"]
        self.assertNotIn("docker compose", standalone)
        self.assertNotIn("scripts/smoke.mjs", standalone)
        self.assertIn("scripts/smoke-frontend.py", standalone)

    def test_integration_never_runs_after_selected_job_failure_cancellation_or_skip(self):
        names = ["backend-full-postgres", "migrate-foundation",
                 "build-frontend", "security-scans", "changes"]
        for name in names:
            for status in ("failure", "cancelled", "skipped"):
                with self.subTest(job=name, status=status):
                    needs = self.results(backend=True)
                    needs[name]["result"] = status
                    self.assertFalse(evaluate(condition(self.ci["verify-integration"]), needs))

    def test_docs_only_and_cancelled_runs_do_not_start_integration(self):
        self.assertFalse(evaluate(condition(self.ci["verify-integration"]), self.results(frontend=False)))
        self.assertFalse(evaluate(condition(self.ci["verify-integration"]), self.results(), cancelled=True))

    def test_publish_accepts_frontend_smoke_without_full_stack_or_security(self):
        self.assertTrue(evaluate(condition(self.ci["publish-images"]), self.results()))
        self.assertTrue(evaluate(condition(self.ci["publish-images"]), self.results(backend=True)))

    def test_publish_requires_frontend_checks_and_image_smoke_on_frontend_only_path(self):
        for name in ("build-frontend", "verify-frontend", "changes"):
            for status in ("failure", "cancelled", "skipped"):
                needs = self.results()
                needs[name]["result"] = status
                self.assertFalse(evaluate(condition(self.ci["publish-images"]), needs))
        self.assertFalse(evaluate(condition(self.ci["publish-images"]), self.results(frontend=False)))

    def test_publish_never_runs_on_pr_or_failed_cancelled_skipped_integration(self):
        expression = condition(self.ci["publish-images"])
        self.assertFalse(evaluate(expression, self.results(), event="pull_request"))
        self.assertFalse(evaluate(expression, self.results(), cancelled=True))
        for name in ("verify-integration", "security-scans"):
            for status in ("failure", "cancelled", "skipped"):
                with self.subTest(job=name, status=status):
                    needs = self.results(backend=True)
                    needs[name]["result"] = status
                    self.assertFalse(evaluate(expression, needs))

    def test_backend_image_scans_are_gated_but_frontend_scan_is_retained(self):
        publish = self.ci["publish-images"]
        for component in ("api", "worker", "qr_key_init"):
            self.assertIn(
                f"- name: Scan {component} image\n"
                "        if: needs.changes.outputs.backend == 'true' && needs.changes.outputs.trivy_images == 'true'",
                publish)
        self.assertIn(
            "- name: Scan frontend image\n"
            "        if: needs.changes.outputs.trivy_images == 'true'\n"
            "        uses:",
            publish)
        self.assertIn("scripts/frontend-runtime.py restore", publish)
        self.assertIn("scripts/frontend-runtime.py publish", publish)

    def test_every_scan_step_is_gated_by_repo_security_config(self):
        ci = (ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        for step, flag in (
            ("Audit NuGet dependencies", "nuget_audit"),
            ("Audit frontend dependencies", "npm_audit"),
            ("Generate SBOM with Syft", "sbom_syft"),
            ("Run Trivy filesystem scan", "trivy_filesystem"),
        ):
            self.assertIn(f"- name: {step}\n        if: needs.changes.outputs.{flag} == 'true'", ci)
        for output in ("backend", "frontend", "integration", "ticketbox", "nuget_audit", "npm_audit",
                       "sbom_syft", "trivy_filesystem", "trivy_images"):
            self.assertIn(f"{output}: ${{{{ steps.scope.outputs.{output} }}}}", ci)
        action = (ROOT / ".github/actions/ci-changes/action.yml").read_text(encoding="utf-8")
        self.assertIn("python3 scripts/ci-security.py", action)
        self.assertIn("test_ci_security.py", action)

    def test_deploy_still_requires_successful_publish_release_branch_and_opt_in(self):
        expression = condition(self.ci["deploy-vps-compose"])
        needs = self.results()
        self.assertTrue(evaluate(expression, needs))
        for kwargs in ({"event": "pull_request"}, {"ref": "refs/heads/feature"},
                       {"deploy": "false"}, {"deploy": ""}, {"cancelled": True}):
            with self.subTest(overrides=kwargs):
                self.assertFalse(evaluate(expression, needs, **kwargs))
        for status in ("failure", "cancelled", "skipped"):
            needs["publish-images"]["result"] = status
            self.assertFalse(evaluate(expression, needs))

    def test_pr_delegates_once_and_ci_does_not_also_trigger_on_pull_request(self):
        caller = (ROOT / ".github/workflows/pr.yml").read_text(encoding="utf-8")
        ci = (ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        self.assertEqual({"checks"}, set(jobs("pr.yml")))
        self.assertIn("uses: ./.github/workflows/ci.yml", caller)
        self.assertNotIn("npm ", caller)
        self.assertIn("  workflow_call:", ci)
        self.assertNotIn("  pull_request:", ci)
        # Regression guard for "Startup failure" on every PR: a reusable
        # workflow cannot exceed the caller's GITHUB_TOKEN permissions, and
        # GitHub validates this at startup even when the job that needs the
        # higher permission (publish-images: packages: write) is skipped for
        # pull_request events. The caller must therefore grant at least the
        # maximum permission requested anywhere in ci.yml.
        self.assertIn("packages: write", self.ci["publish-images"])
        caller_block = re.search(r"permissions:\n((?:      .+\n)+)", caller)
        self.assertIsNotNone(caller_block, "pr.yml caller must declare permissions")
        self.assertIn("packages: write", caller_block.group(1))
        self.assertIn("contents: read", caller_block.group(1))

    def test_frontend_compiles_only_inside_docker_and_retains_all_checks(self):
        checks = self.ci["build-frontend"]
        self.assertNotIn("npm run build", checks)
        for required in ("npm ci", "npm test", "npm audit", "npm run lint", "npm run typecheck", "npm run check:api"):
            self.assertIn(required, checks)
        dockerfile = (ROOT / "production/frontend/Dockerfile").read_text(encoding="utf-8")
        self.assertEqual(1, dockerfile.count("RUN npm run build"))
        image = self.ci["verify-frontend"]
        self.assertIn("docker/setup-buildx-action@v3", image)
        self.assertIn("crazy-max/ghaction-github-runtime@v3", image)
        self.assertIn("--cache-gha", image)

    def test_only_pr_updates_cancel_previous_runs_and_release_jobs_remain_serial(self):
        ci = (ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        self.assertIn("group: ci-${{ github.workflow }}-${{ github.event.pull_request.number || github.run_id }}", ci)
        self.assertIn("cancel-in-progress: ${{ github.event_name == 'pull_request' }}", ci)
        self.assertIn("cancel-in-progress: false", self.ci["publish-images"])
        self.assertIn("cancel-in-progress: false", self.ci["deploy-vps-compose"])

    def test_backend_suites_run_once_without_duplicate_jobs_or_split_cache(self):
        # backend-full-postgres builds the solution once and runs every suite
        # with Postgres/Redis/RabbitMQ; the old catalog/outbox/api jobs (and
        # the migration subset inside migrate-foundation) re-ran the same
        # suites. Guard against those duplicates, dangling references and a
        # return to split NuGet caches / Windows runners coming back.
        ci = (ROOT / ".github/workflows/ci.yml").read_text(encoding="utf-8")
        for removed in ("catalog-postgres", "outbox-postgres", "api-postgres",
                        "cache-scope", "windows-latest"):
            self.assertNotIn(removed, ci)
        # The DB-independent subset job re-built the solution and re-ran suites
        # already covered by backend-full-postgres; it must not come back.
        self.assertNotIn("build-backend", self.ci)
        self.assertNotIn("-Project @(", ci)
        self.assertIn("runs-on: ubuntu-latest", self.ci["backend-full-postgres"])
        for job in ("backend-full-postgres", "migrate-foundation"):
            self.assertNotIn("-Filter", self.ci[job])
        self.assertIn("scripts/test.ps1 -NoBuild\n", self.ci["backend-full-postgres"])
        self.assertIn("check-dotnet-audit.ps1", self.ci["backend-full-postgres"])
        action = (ROOT / ".github/actions/setup-dotnet/action.yml").read_text(encoding="utf-8")
        self.assertNotIn("cache-scope", action)

    def run_pr_gate(self, needs):
        code = self.pr["lightweight-smoke"].split("        run: |\n", 1)[1]
        return subprocess.run([sys.executable, "-c", textwrap.dedent(code)],
                              env={**os.environ, "RESULTS": json.dumps(needs)}, capture_output=True, text=True)

    def test_pr_aggregate_accepts_only_expected_skips(self):
        for backend, frontend in ((False, True), (True, False), (True, True), (False, False)):
            with self.subTest(backend=backend, frontend=frontend):
                result = self.run_pr_gate(self.results(backend=backend, frontend=frontend, pr=True))
                self.assertEqual(0, result.returncode, result.stderr)

    def test_pr_aggregate_fails_when_a_selected_job_does_not_succeed(self):
        selected = ["changes", "backend-full-postgres", "migrate-foundation",
                    "build-frontend", "verify-frontend"]
        for name in selected:
            for status in ("failure", "cancelled", "skipped"):
                with self.subTest(job=name, status=status):
                    needs = self.results(backend=name != "verify-frontend", pr=True)
                    needs[name]["result"] = status
                    self.assertNotEqual(0, self.run_pr_gate(needs).returncode)


    def test_ticketbox_tooling_runs_alone_and_is_required_by_the_gate(self):
        job = self.ci["ticketbox-scripts"]
        self.assertEqual("needs.changes.outputs.ticketbox == 'true'", condition(job))
        self.assertIn("scripts/ticketbox_pipeline/requirements.txt", job)
        self.assertIn("test_*ticketbox*.py", job)
        for name in ("verify-integration", "publish-images", "backend-full-postgres", "build-frontend"):
            self.assertFalse(evaluate(condition(self.ci[name]), self.results(frontend=False, ticketbox=True)))
        self.assertEqual(0, self.run_pr_gate(self.results(frontend=False, ticketbox=True, pr=True)).returncode)
        for status in ("failure", "cancelled", "skipped"):
            with self.subTest(status=status):
                needs = self.results(frontend=False, ticketbox=True, pr=True)
                needs["ticketbox-scripts"]["result"] = status
                self.assertNotEqual(0, self.run_pr_gate(needs).returncode)

    def test_runtime_image_archives_expire_quickly(self):
        for name in ("verify-integration", "verify-frontend"):
            self.assertIn("retention-days: 3", self.ci[name])

    def test_draft_pull_requests_do_not_start_ci(self):
        caller = jobs("pr.yml")["checks"]
        self.assertIn("if: github.event.pull_request.draft == false", caller)
        self.assertIn("ready_for_review", (ROOT / ".github/workflows/pr.yml").read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
