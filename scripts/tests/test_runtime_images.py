"""Runtime image selection/provenance checks without Docker or a registry."""
from __future__ import annotations

import copy
import importlib.util
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest import mock


HELPER = Path(__file__).resolve().parents[1] / "runtime-images.py"
SPEC = importlib.util.spec_from_file_location("runtime_images", HELPER)
runtime = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(runtime)

SOURCE = "https://github.com/example/ticketing-platform"
REPOSITORY = "ghcr.io/example/ticketing-platform"
RELEASE_SHA = "1" * 40
OLD_SHA = "2" * 40


def image_data(component, fingerprint, revision=OLD_SHA):
    repository = REPOSITORY + "/" + runtime.COMPONENTS[component]["package"]
    return {
        "Config": {
            "Labels": {
                "org.opencontainers.image.source": SOURCE,
                "org.opencontainers.image.revision": revision,
                runtime.LABEL: fingerprint,
            },
            "Env": ["ASPNETCORE_ENVIRONMENT=Production", f"GIT_SHA={revision}"],
        },
        "Os": "linux",
        "Architecture": "amd64",
        "RepoDigests": [repository + "@sha256:" + "a" * 64],
    }


def selected_inputs():
    return {
        component: {"fingerprint": str(index) * 64, "paths": []}
        for index, component in enumerate(runtime.COMPONENTS, start=1)
    }


class RuntimeInputsTests(unittest.TestCase):
    """Use a small graph containing both shared and host-only dependencies."""

    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="runtime-images-test-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name).resolve()
        self.tracked = {}
        self.write(".dockerignore", "**/node_modules/\n**/obj/\n**/bin/\n")
        self.write("scripts/runtime-images.py", "# fingerprint policy fixture\n")
        for spec in runtime.COMPONENTS.values():
            self.write(spec["dockerfile"], "FROM fixture\n")
        self.project("Ticketing.Core")
        self.project("Ticketing.Infrastructure", "Ticketing.Core")
        self.project("Modules/Ticketing.Identity", "Ticketing.Core", "Ticketing.Infrastructure")
        self.project("Modules/Ticketing.Inventory", "Ticketing.Core", "Ticketing.Infrastructure")
        self.project("Modules/Ticketing.Booking", "Ticketing.Core", "Ticketing.Infrastructure", "Modules/Ticketing.Inventory")
        self.project("Modules/Ticketing.Ticketing", "Ticketing.Core", "Ticketing.Infrastructure", "Modules/Ticketing.Booking")
        self.project("Ticketing.Api", "Ticketing.Core", "Ticketing.Infrastructure", "Modules/Ticketing.Identity", "Modules/Ticketing.Booking", "Modules/Ticketing.Ticketing")
        self.project("Ticketing.TicketIssuance.Worker", "Ticketing.Infrastructure", "Modules/Ticketing.Booking", "Modules/Ticketing.Ticketing")
        for path, content in {
            "production/frontend/package.json": '{"scripts":{"build":"vite build"}}\n',
            "production/frontend/package-lock.json": '{"lockfileVersion":3}\n',
            "production/frontend/index.html": '<div id="root"></div>\n',
            "production/frontend/src/main.tsx": "export const app = 'runtime';\n",
            "production/frontend/public/service-worker.js": "self.addEventListener('fetch', () => {});\n",
            "production/frontend/nginx.conf": "server { listen 80; }\n",
            "production/frontend/tailwind.config.ts": "export default {content: ['./src/**/*.tsx']};\n",
        }.items():
            self.write(path, content)

    def write(self, path, text):
        destination = self.root / path
        destination.parent.mkdir(parents=True, exist_ok=True)
        destination.write_text(text, encoding="utf-8")
        self.tracked[path] = "100644"

    def project(self, name, *references):
        directory = Path("production/backend/src") / name
        project_path = directory / (Path(name).name + ".csproj")
        items = []
        for reference in references:
            target = Path("production/backend/src") / reference / (Path(reference).name + ".csproj")
            relative = os.path.relpath(target, directory).replace("\\", "/")
            items.append(f'<ProjectReference Include="{relative}" />')
        self.write(project_path.as_posix(), '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>' + "".join(items) + "</ItemGroup></Project>\n")
        self.write((directory / "Runtime.cs").as_posix(), "public class Runtime {}\n")

    def fingerprints(self):
        return {name: info["fingerprint"] for name, info in runtime.inputs(self.root, self.tracked).items()}

    def assert_changed(self, path, expected):
        before = self.fingerprints()
        self.write(path, (self.root / path).read_text(encoding="utf-8") + "\n// changed\n")
        after = self.fingerprints()
        self.assertEqual(set(expected), {name for name in before if before[name] != after[name]})

    def test_docs_tests_compose_env_and_deploy_script_do_not_change_inputs(self):
        before = self.fingerprints()
        for path in (
            "README.md", "docs/api/openapi.yaml", "production/backend/src/Ticketing.Api/README.md",
            "production/tests/MigrationTests.cs", "production/frontend/src/App.test.tsx",
            "production/frontend/src/__tests__/helpers.ts", "production/frontend/docs/architecture.md",
            "production/frontend/.env.production", "production/.env.vps", "production/.env.vps.example",
            "production/docker-compose.yml", "production/docker-compose.vps.yml",
            "production/vps/deploy.sh", "production/vps/nginx.conf",
        ):
            with self.subTest(path=path):
                self.write(path, "a non-runtime change\n")
                self.assertEqual(before, self.fingerprints())

    def test_frontend_source_changes_only_frontend(self):
        self.assert_changed("production/frontend/src/main.tsx", {"frontend"})

    def test_frontend_runtime_nginx_changes_only_frontend(self):
        self.assert_changed("production/frontend/nginx.conf", {"frontend"})

    def test_api_host_change_does_not_rebuild_worker(self):
        self.assert_changed("production/backend/src/Ticketing.Api/Runtime.cs", {"api"})

    def test_api_only_module_change_does_not_rebuild_worker(self):
        self.assert_changed("production/backend/src/Modules/Ticketing.Identity/Runtime.cs", {"api"})

    def test_worker_host_change_does_not_rebuild_api(self):
        self.assert_changed("production/backend/src/Ticketing.TicketIssuance.Worker/Runtime.cs", {"worker"})

    def test_shared_core_change_rebuilds_both_dotnet_images(self):
        self.assert_changed("production/backend/src/Ticketing.Core/Runtime.cs", {"api", "worker"})

    def test_shared_booking_dependency_changes_both_dotnet_images(self):
        self.assert_changed("production/backend/src/Modules/Ticketing.Inventory/Runtime.cs", {"api", "worker"})

    def test_qr_dockerfile_changes_only_qr_init(self):
        self.assert_changed("production/backend/qr-key-init.Dockerfile", {"qr_key_init"})

    def test_shared_backend_dockerfile_changes_both_dotnet_images(self):
        self.assert_changed("production/backend/Dockerfile", {"api", "worker"})

    def test_project_reference_change_expands_transitive_input_closure(self):
        path = "production/backend/src/Ticketing.TicketIssuance.Worker/Ticketing.TicketIssuance.Worker.csproj"
        before = self.fingerprints()
        self.project("Ticketing.TicketIssuance.Worker", "Ticketing.Infrastructure", "Modules/Ticketing.Booking", "Modules/Ticketing.Ticketing", "Modules/Ticketing.Identity")
        self.assertNotEqual(before["worker"], self.fingerprints()["worker"])
        self.assertIn("production/backend/src/Modules/Ticketing.Identity/Runtime.cs", runtime.inputs(self.root, self.tracked)["worker"]["paths"])
        self.assert_changed("production/backend/src/Modules/Ticketing.Identity/Runtime.cs", {"api", "worker"})
        self.assertIn(path, self.tracked)

    def test_nonliteral_project_reference_fails_closed(self):
        path = runtime.COMPONENTS["worker"]["project"]
        self.write(path, '<Project><ItemGroup><ProjectReference Include="$(OtherProject)" /></ItemGroup></Project>')
        with self.assertRaisesRegex(ValueError, "nonliteral project reference"):
            self.fingerprints()

    def test_custom_msbuild_import_fails_closed(self):
        path = runtime.COMPONENTS["api"]["project"]
        self.write(path, '<Project><Import Project="custom.props" /></Project>')
        with self.assertRaisesRegex(ValueError, "custom MSBuild import"):
            self.fingerprints()

    def test_new_shared_msbuild_input_fails_closed(self):
        self.write("production/backend/src/Directory.Build.props", "<Project />")
        with self.assertRaisesRegex(ValueError, "shared MSBuild input"):
            self.fingerprints()

    def test_root_and_production_build_configuration_require_policy_review(self):
        for path in (
            "Directory.Build.props", "Directory.Build.targets", "NuGet.Config", "global.json",
            "production/Directory.Packages.props", "production/NuGet.Config",
            "production/backend/Directory.Build.props", "production/backend/global.json",
        ):
            with self.subTest(path=path):
                self.write(path, "<Project />")
                with self.assertRaisesRegex(ValueError, "shared MSBuild input"):
                    self.fingerprints()
                self.tracked.pop(path)
                (self.root / path).unlink()

    def test_test_project_build_configuration_does_not_block_runtime_selection(self):
        before = self.fingerprints()
        self.write("production/tests/Directory.Build.props", "<Project />")
        self.assertEqual(before, self.fingerprints())

    def test_file_mode_is_part_of_runtime_fingerprint(self):
        before = self.fingerprints()
        self.tracked["production/frontend/public/service-worker.js"] = "100755"
        after = self.fingerprints()
        self.assertNotEqual(before["frontend"], after["frontend"])
        self.assertEqual(before["api"], after["api"])

    def test_frontend_build_context_matches_exclusions(self):
        self.write("production/frontend/src/main.test.tsx", "throw new Error('not runtime');")
        self.write("production/frontend/.env.production", "VITE_UNEXPECTED=do-not-ship\n")
        self.write("production/frontend/docs/README.md", "not runtime")
        info = runtime.inputs(self.root, self.tracked)["frontend"]
        calls = []

        def inspect_context(args, *, root=None, **kwargs):
            context = Path(root)
            calls.append(args)
            self.assertNotEqual(context, self.root)
            self.assertTrue((context / "production/frontend/src/main.tsx").is_file())
            self.assertTrue((context / "production/frontend/package-lock.json").is_file())
            self.assertTrue((context / ".dockerignore").is_file())
            self.assertFalse((context / "production/frontend/src/main.test.tsx").exists())
            self.assertFalse((context / "production/frontend/.env.production").exists())
            self.assertFalse((context / "production/frontend/docs/README.md").exists())
            self.assertFalse((context / "production/backend").exists())
            self.assertIn("GIT_SHA=" + RELEASE_SHA, args)
            return subprocess.CompletedProcess(args, 0, "", "")

        with mock.patch.object(runtime, "command", side_effect=inspect_context):
            runtime.build_image(self.root, "frontend", info, "fixture:frontend", RELEASE_SHA, SOURCE)
        self.assertEqual(1, len(calls))

    def test_explicit_refresh_pulls_bases_and_reruns_package_layers(self):
        for component in ("api", "frontend", "qr_key_init"):
            with self.subTest(component=component), mock.patch.object(runtime, "command") as command:
                info = runtime.inputs(self.root, self.tracked)[component]
                runtime.build_image(self.root, component, info, "fixture:refresh", RELEASE_SHA, SOURCE, refresh=True)
                args = command.call_args.args[0]
                self.assertIn("--pull", args)
                self.assertIn("--no-cache", args)
                self.assertIn("GIT_SHA=" + RELEASE_SHA, args)

    def test_normal_build_keeps_cache_and_does_not_force_base_refresh(self):
        with mock.patch.object(runtime, "command") as command:
            info = runtime.inputs(self.root, self.tracked)["api"]
            runtime.build_image(self.root, "api", info, "fixture:normal", RELEASE_SHA, SOURCE)
        args = command.call_args.args[0]
        self.assertNotIn("--pull", args)
        self.assertNotIn("--no-cache", args)


class RegistrySelectionTests(unittest.TestCase):
    def setUp(self):
        self.info = selected_inputs()

    def existing_image(self, reference):
        component = next(name for name, spec in runtime.COMPONENTS.items() if "/" + spec["package"] + ":" in reference)
        return image_data(component, self.info[component]["fingerprint"])

    def built_image(self, reference):
        component = next(name for name, spec in runtime.COMPONENTS.items() if reference.startswith("ticketing-" + spec["package"] + ":"))
        return image_data(component, self.info[component]["fingerprint"], RELEASE_SHA)

    def prepare(self, **kwargs):
        with mock.patch.object(runtime, "inputs", return_value=self.info):
            return runtime.prepare(Path("."), REPOSITORY, RELEASE_SHA, SOURCE, **kwargs)

    def test_missing_registry_tag_builds_instead_of_reusing(self):
        missing = subprocess.CompletedProcess([], 1, "", "manifest unknown")
        with mock.patch.object(runtime, "command", return_value=missing), \
             mock.patch.object(runtime, "build_image") as build, \
             mock.patch.object(runtime, "inspect_image", side_effect=self.built_image):
            manifest = self.prepare()
        self.assertEqual(len(runtime.COMPONENTS), build.call_count)
        self.assertTrue(all(entry["built"] for entry in manifest["components"].values()))
        self.assertTrue(all(entry["source_revision"] == RELEASE_SHA for entry in manifest["components"].values()))

    def test_missing_tag_formats_build_with_classic_and_containerd_image_stores(self):
        for template in (
            "manifest_unknown",
            "Error response from daemon: manifest unknown: manifest unknown",
            "Error response from daemon: error from registry: manifest unknown",
            "Error response from daemon: manifest for {reference} not found: manifest unknown: manifest unknown",
            'Error response from daemon: failed to resolve reference "{reference}": {reference}: not found',
            'Error response from daemon: no matching manifest for linux/amd64 in the manifest list entries: failed to resolve reference "{reference}": {reference}: not found',
        ):
            for stream in ("stdout", "stderr"):
                with self.subTest(error=template, stream=stream):
                    def missing(args, **kwargs):
                        error = template.format(reference=args[-1]) + "\n"
                        return subprocess.CompletedProcess(args, 1, error if stream == "stdout" else "", error if stream == "stderr" else "")

                    with mock.patch.object(runtime, "command", side_effect=missing), \
                         mock.patch.object(runtime, "build_image") as build, \
                         mock.patch.object(runtime, "inspect_image", side_effect=self.built_image):
                        manifest = self.prepare()
                    self.assertEqual(len(runtime.COMPONENTS), build.call_count)
                    self.assertTrue(all(entry["built"] for entry in manifest["components"].values()))

    def test_mixed_release_builds_missing_api_and_keeps_other_original_revisions(self):
        def pull(args, **kwargs):
            missing = "/backend:inputs-" in args[-1]
            error = f'Error response from daemon: failed to resolve reference "{args[-1]}": {args[-1]}: not found' if missing else ""
            return subprocess.CompletedProcess(args, 1 if missing else 0, "", error)

        def inspect(reference):
            return self.built_image(reference) if reference.startswith("ticketing-") else self.existing_image(reference)

        with mock.patch.object(runtime, "command", side_effect=pull), \
             mock.patch.object(runtime, "inspect_image", side_effect=inspect), \
             mock.patch.object(runtime, "build_image") as build:
            manifest = self.prepare()
        self.assertEqual(1, build.call_count)
        self.assertEqual("api", build.call_args.args[1])
        self.assertTrue(manifest["components"]["api"]["built"])
        self.assertEqual(RELEASE_SHA, manifest["components"]["api"]["source_revision"])
        for component in ("worker", "frontend", "qr_key_init"):
            with self.subTest(component=component):
                self.assertFalse(manifest["components"][component]["built"])
                self.assertEqual(OLD_SHA, manifest["components"][component]["source_revision"])
                self.assertIn("@sha256:", manifest["components"][component]["image"])

    def test_unauthorized_or_network_failure_never_falls_back_to_build(self):
        for detail in (
            "unauthorized: authentication required", "denied: permission denied",
            "TLS handshake timeout", "connection reset by peer", "404 page not found",
            "manifest unknown: unauthorized: authentication required",
            "manifest_unknown\nTLS handshake timeout",
            "executable docker not found",
            'Error response from daemon: failed to resolve reference "ghcr.io/other/image:tag": ghcr.io/other/image:tag: not found',
            "Error response from daemon: no matching manifest for linux/amd64 in the manifest list entries",
        ):
            with self.subTest(error=detail), \
                 mock.patch.object(runtime, "command", return_value=subprocess.CompletedProcess([], 1, "", detail)), \
                 mock.patch.object(runtime, "build_image") as build:
                with self.assertRaisesRegex(ValueError, "registry/auth/network failure"):
                    self.prepare()
                build.assert_not_called()

    def test_github_runner_docker_29_4_2_missing_tag_error(self):
        # Captured by the read-only registry diagnostic on the failing runner.
        reference = "ghcr.io/ldthanh259/ticketing-platform/backend:inputs-0d5da8bd01ae98f1a19b6f663b9126ba041768f66b3b8e4816c53c20b8d0aaac"
        error = ("Error response from daemon: no matching manifest for linux/amd64 in the manifest list entries: "
                 f'failed to resolve reference "{reference}": {reference}: not found\n')
        pull = subprocess.CompletedProcess([], 1, "", error)
        self.assertTrue(runtime.registry_tag_missing(pull, reference))
        self.assertFalse(runtime.registry_tag_missing(pull, reference + "-other"))
        for detail in (
            error + "unauthorized\n", error + "connection reset by peer\n",
            error.replace("linux/amd64", "linux/arm64"),
            error.replace(": not found\n", ": unauthorized\n"),
            error.replace(": not found\n", ": 500 Internal Server Error\n"),
        ):
            with self.subTest(error=detail):
                self.assertFalse(runtime.registry_tag_missing(subprocess.CompletedProcess([], 1, "", detail), reference))

    def test_reference_not_found_does_not_hide_a_second_auth_or_network_error(self):
        reference = REPOSITORY + "/backend:inputs-" + self.info["api"]["fingerprint"]
        missing = f'Error response from daemon: failed to resolve reference "{reference}": {reference}: not found'
        for detail in ("unauthorized", "connection reset by peer", "TLS handshake timeout"):
            for stdout, stderr in ((missing, detail), (detail, missing), ("", missing + "\n" + detail)):
                with self.subTest(error=detail, stdout=stdout), \
                     mock.patch.object(runtime, "command", return_value=subprocess.CompletedProcess([], 1, stdout, stderr)), \
                     mock.patch.object(runtime, "build_image") as build:
                    with self.assertRaisesRegex(ValueError, "registry/auth/network failure"):
                        self.prepare()
                    build.assert_not_called()

    def test_failed_lookup_diagnostic_reports_cause_and_reference_without_sensitive_detail(self):
        for detail, reason in (
            ("unauthorized: authentication required", "registry authentication failed"),
            ("denied: permission denied", "registry access denied"),
            ("TLS handshake timeout", "registry TLS/certificate failure"),
            ("context deadline exceeded", "registry request timed out"),
            ("connection reset by peer", "registry network failure"),
            ("unexpected registry response", "not a confirmed missing tag"),
        ):
            with self.subTest(error=detail), \
                 mock.patch.object(runtime, "command", return_value=subprocess.CompletedProcess([], 1, "", detail + " https://registry.example/token?token=sensitive-fixture")), \
                 mock.patch.object(runtime, "build_image") as build:
                with self.assertRaises(ValueError) as raised:
                    self.prepare()
                message = str(raised.exception)
                self.assertIn(reason, message)
                self.assertIn("docker pull exited 1", message)
                self.assertIn(REPOSITORY + "/backend:inputs-" + self.info["api"]["fingerprint"], message)
                self.assertNotIn("sensitive-fixture", message)
                self.assertNotIn("registry.example", message)
                build.assert_not_called()

    def test_reuse_keeps_original_sha_and_immutable_digest(self):
        with mock.patch.object(runtime, "command", return_value=subprocess.CompletedProcess([], 0, "", "")), \
             mock.patch.object(runtime, "inspect_image", side_effect=self.existing_image), \
             mock.patch.object(runtime, "build_image") as build:
            manifest = self.prepare()
        build.assert_not_called()
        self.assertEqual(RELEASE_SHA, manifest["release_revision"])
        for component, entry in manifest["components"].items():
            with self.subTest(component=component):
                self.assertEqual(OLD_SHA, entry["source_revision"])
                self.assertFalse(entry["built"])
                self.assertEqual(REPOSITORY + "/" + runtime.COMPONENTS[component]["package"] + "@sha256:" + "a" * 64, entry["image"])

    def test_frontend_release_only_builds_frontend_and_reuses_all_backend_images(self):
        def pull(args, **kwargs):
            missing = "/frontend:inputs-" in args[-1]
            error = "manifest unknown" if missing else ""
            return subprocess.CompletedProcess(args, int(missing), "", error)

        def inspect(reference):
            return self.built_image(reference) if reference.startswith("ticketing-") else self.existing_image(reference)

        with mock.patch.object(runtime, "command", side_effect=pull), \
             mock.patch.object(runtime, "inspect_image", side_effect=inspect), \
             mock.patch.object(runtime, "build_image") as build:
            manifest = self.prepare()
        self.assertEqual(["frontend"], [call.args[1] for call in build.call_args_list])
        for component, entry in manifest["components"].items():
            with self.subTest(component=component):
                self.assertEqual(component == "frontend", entry["built"])
                self.assertEqual(RELEASE_SHA if entry["built"] else OLD_SHA, entry["source_revision"])
                if not entry["built"]:
                    self.assertIn("@sha256:", entry["image"])

    def test_registry_lookup_with_wrong_input_metadata_fails_closed(self):
        data = image_data("api", "f" * 64)
        with mock.patch.object(runtime, "command", return_value=subprocess.CompletedProcess([], 0, "", "")), \
             mock.patch.object(runtime, "inspect_image", return_value=data), \
             mock.patch.object(runtime, "build_image") as build:
            with self.assertRaisesRegex(ValueError, "metadata"):
                self.prepare()
        build.assert_not_called()

    def test_force_build_does_not_consult_registry_lookup(self):
        with mock.patch.object(runtime, "command") as command, \
             mock.patch.object(runtime, "build_image") as build, \
             mock.patch.object(runtime, "inspect_image", side_effect=self.built_image):
            self.prepare(force=True)
        command.assert_not_called()
        self.assertEqual(len(runtime.COMPONENTS), build.call_count)
        self.assertTrue(all(call.kwargs.get("refresh") is True for call in build.call_args_list))

    def test_local_fork_mode_builds_all_without_registry_access(self):
        with mock.patch.object(runtime, "command") as command, \
             mock.patch.object(runtime, "build_image") as build, \
             mock.patch.object(runtime, "inspect_image", side_effect=self.built_image):
            manifest = self.prepare(local=True)
        command.assert_not_called()
        self.assertEqual(len(runtime.COMPONENTS), build.call_count)
        self.assertTrue(all(entry["built"] for entry in manifest["components"].values()))
        self.assertTrue(all(entry["source_revision"] == RELEASE_SHA for entry in manifest["components"].values()))
        self.assertTrue(all(call.kwargs.get("refresh") is False for call in build.call_args_list))

    def test_provenance_rejects_source_revision_platform_and_environment_mismatches(self):
        correct = image_data("api", self.info["api"]["fingerprint"])
        mutations = (
            lambda data: data["Config"]["Labels"].update({"org.opencontainers.image.source": "https://github.com/untrusted/repo"}),
            lambda data: data["Config"]["Labels"].update({runtime.LABEL: "0" * 64}),
            lambda data: data["Config"]["Labels"].update({"org.opencontainers.image.revision": "unknown"}),
            lambda data: data["Config"].update({"Env": ["GIT_SHA=" + RELEASE_SHA]}),
            lambda data: data["Config"].update({"Env": ["ASPNETCORE_ENVIRONMENT=Production"]}),
            lambda data: data["Config"].pop("Env"),
            lambda data: data.update({"Architecture": "arm64"}),
            lambda data: data.update({"Os": "windows"}),
        )
        for index, mutate in enumerate(mutations):
            with self.subTest(mutation=index):
                data = copy.deepcopy(correct)
                mutate(data)
                with self.assertRaisesRegex(ValueError, "metadata"):
                    runtime.verify_image(data, source=SOURCE, fingerprint=self.info["api"]["fingerprint"])
        with self.assertRaisesRegex(ValueError, "metadata"):
            runtime.verify_image(correct, source=SOURCE, fingerprint=self.info["api"]["fingerprint"], expected_revision=RELEASE_SHA)

    def test_missing_or_ambiguous_immutable_digest_fails_closed(self):
        repository = REPOSITORY + "/backend"
        for values in ([], [repository + ":latest"], [repository + "@sha256:" + "a" * 64, repository + "@sha256:" + "b" * 64]):
            with self.subTest(digests=values), self.assertRaisesRegex(ValueError, "immutable registry digest"):
                runtime.immutable_reference({"RepoDigests": values}, repository)

    def test_compose_and_outputs_keep_distinct_component_revisions(self):
        manifest = {"schema": 1, "release_revision": RELEASE_SHA, "source": SOURCE, "components": {}}
        for index, (component, info) in enumerate(self.info.items(), start=2):
            repository = REPOSITORY + "/" + runtime.COMPONENTS[component]["package"]
            manifest["components"][component] = {"image": repository + "@sha256:" + "a" * 64, "source_revision": str(index) * 40, "fingerprint": info["fingerprint"], "repository": repository, "built": False}
        override = runtime.compose_override(manifest)
        services = {"api": "backend", "worker": "ticket-issuance-worker", "frontend": "frontend", "qr_key_init": "qr-key-init"}
        for component, service in services.items():
            self.assertEqual(manifest["components"][component]["image"], override["services"][service]["image"])
            self.assertEqual(manifest["components"][component]["source_revision"], override["services"][service]["environment"]["GIT_SHA"])
            self.assertNotEqual(RELEASE_SHA, override["services"][service]["environment"]["GIT_SHA"])
        with tempfile.TemporaryDirectory() as temporary:
            path = Path(temporary) / "outputs"
            runtime.write_outputs(manifest, path)
            output = path.read_text(encoding="utf-8")
        self.assertIn("api_image_sha=" + "2" * 40, output)
        self.assertIn("frontend_image_sha=" + "4" * 40, output)

    def test_publish_reused_images_does_not_retag_or_relabel_them(self):
        with mock.patch.object(runtime, "command", return_value=subprocess.CompletedProcess([], 0, "", "")), \
             mock.patch.object(runtime, "inspect_image", side_effect=self.existing_image):
            manifest = self.prepare()
        by_reference = {entry["image"]: image_data(component, entry["fingerprint"]) for component, entry in manifest["components"].items()}
        before = copy.deepcopy(manifest)
        with mock.patch.object(runtime, "inspect_image", side_effect=lambda reference: by_reference[reference]), \
             mock.patch.object(runtime, "command") as command:
            result = runtime.publish(manifest)
        command.assert_not_called()
        self.assertEqual(before, result)

    def test_incomplete_or_mutable_published_manifest_fails_closed(self):
        with self.assertRaisesRegex(ValueError, "Incomplete"):
            runtime.validate_manifest({"schema": 1, "release_revision": RELEASE_SHA, "components": {}})
        manifest = {"schema": 1, "release_revision": RELEASE_SHA, "source": SOURCE, "components": {}}
        for component, info in self.info.items():
            repository = REPOSITORY + "/" + runtime.COMPONENTS[component]["package"]
            manifest["components"][component] = {
                "image": repository + "@sha256:" + "a" * 64, "source_revision": OLD_SHA,
                "fingerprint": info["fingerprint"], "repository": repository, "built": False,
            }
        runtime.validate_manifest(manifest, published=True)
        manifest["components"]["api"]["image"] = REPOSITORY + "/backend:latest"
        with self.assertRaisesRegex(ValueError, "immutable image digests"):
            runtime.validate_manifest(manifest, published=True)


class CandidateTransferTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="runtime-candidates-test-")
        self.addCleanup(self.temporary.cleanup)
        self.archive = Path(self.temporary.name) / "candidates.tar"

    def manifest(self, built=()):
        result = {"schema": 1, "release_revision": RELEASE_SHA, "source": SOURCE, "components": {}}
        for component, info in selected_inputs().items():
            package = runtime.COMPONENTS[component]["package"]
            repository = REPOSITORY + "/" + package
            is_built = component in built
            result["components"][component] = {
                "image": "ticketing-" + package + ":" + RELEASE_SHA if is_built else repository + "@sha256:" + "a" * 64,
                "source_revision": RELEASE_SHA if is_built else OLD_SHA,
                "fingerprint": info["fingerprint"], "repository": repository, "built": is_built,
            }
        return result

    def inspectors(self, manifest):
        return {entry["image"]: image_data(component, entry["fingerprint"], entry["source_revision"])
                for component, entry in manifest["components"].items()}

    def test_reused_only_release_needs_no_docker_save(self):
        with mock.patch.object(runtime, "command") as command:
            runtime.save_candidates(self.manifest(), self.archive)
        command.assert_not_called()
        self.assertFalse(self.archive.exists())

    def test_archive_contains_only_newly_built_candidate_references(self):
        manifest = self.manifest({"api", "frontend"})
        with mock.patch.object(runtime, "command") as command:
            runtime.save_candidates(manifest, self.archive)
        command.assert_called_once_with([
            "docker", "image", "save", "--output", str(self.archive),
            manifest["components"]["api"]["image"], manifest["components"]["frontend"]["image"],
        ])

    def test_restore_missing_new_image_archive_refuses_substitute_build(self):
        with mock.patch.object(runtime, "command") as command, \
             mock.patch.object(runtime, "build_image") as build, \
             mock.patch.object(runtime, "inspect_image") as inspect:
            with self.assertRaisesRegex(ValueError, "refusing to rebuild substitutes"):
                runtime.restore_candidates(self.manifest({"api"}), self.archive)
        command.assert_not_called()
        build.assert_not_called()
        inspect.assert_not_called()

    def test_restore_loads_tested_builds_and_pulls_reused_exact_digests(self):
        manifest = self.manifest({"api", "frontend"})
        before = copy.deepcopy(manifest)
        data = self.inspectors(manifest)
        self.archive.write_bytes(b"Docker save fixture, never parsed by this unit test")
        with mock.patch.object(runtime, "command") as command, \
             mock.patch.object(runtime, "inspect_image", side_effect=lambda reference: data[reference]) as inspect, \
             mock.patch.object(runtime, "build_image") as build:
            result = runtime.restore_candidates(manifest, self.archive)
        self.assertEqual(before, result)
        self.assertEqual([
            mock.call(["docker", "image", "load", "--input", str(self.archive)]),
            mock.call(["docker", "pull", "--platform", "linux/amd64", manifest["components"]["worker"]["image"]]),
            mock.call(["docker", "pull", "--platform", "linux/amd64", manifest["components"]["qr_key_init"]["image"]]),
        ], command.call_args_list)
        self.assertEqual([mock.call(entry["image"]) for entry in manifest["components"].values()], inspect.call_args_list)
        build.assert_not_called()

    def test_restore_reused_only_release_does_not_require_or_load_archive(self):
        manifest = self.manifest()
        data = self.inspectors(manifest)
        with mock.patch.object(runtime, "command") as command, \
             mock.patch.object(runtime, "inspect_image", side_effect=lambda reference: data[reference]), \
             mock.patch.object(runtime, "build_image") as build:
            runtime.restore_candidates(manifest, self.archive)
        self.assertEqual([
            mock.call(["docker", "pull", "--platform", "linux/amd64", entry["image"]])
            for entry in manifest["components"].values()
        ], command.call_args_list)
        build.assert_not_called()

    def test_restore_altered_candidate_metadata_fails_without_rebuild(self):
        manifest = self.manifest({"api"})
        self.archive.write_bytes(b"fixture")
        altered = image_data("api", "f" * 64, RELEASE_SHA)
        with mock.patch.object(runtime, "command") as command, \
             mock.patch.object(runtime, "inspect_image", return_value=altered), \
             mock.patch.object(runtime, "build_image") as build:
            with self.assertRaisesRegex(ValueError, "metadata"):
                runtime.restore_candidates(manifest, self.archive)
        command.assert_called_once_with(["docker", "image", "load", "--input", str(self.archive)])
        build.assert_not_called()

    def test_restore_reused_tag_is_rejected_before_network_or_build(self):
        manifest = self.manifest()
        manifest["components"]["api"]["image"] = REPOSITORY + "/backend:latest"
        with mock.patch.object(runtime, "command") as command, \
             mock.patch.object(runtime, "build_image") as build:
            with self.assertRaisesRegex(ValueError, "immutable image digests"):
                runtime.restore_candidates(manifest, self.archive)
        command.assert_not_called()
        build.assert_not_called()

    def test_invalid_manifest_metadata_is_rejected_before_any_docker_operation(self):
        cases = {
            "string built flag": lambda value: value["components"]["api"].update({"built": "false"}),
            "numeric built flag": lambda value: value["components"]["api"].update({"built": 1}),
            "missing source": lambda value: value.pop("source"),
            "non-HTTPS source": lambda value: value.update({"source": "http://github.com/example/ticketing-platform"}),
            "source contains credentials": lambda value: value.update({"source": "https://user:password@github.com/example/ticketing-platform"}),
            "source contains query": lambda value: value.update({"source": SOURCE + "?revision=untrusted"}),
            "source has no repository path": lambda value: value.update({"source": "https://github.com/example"}),
            "repository mismatches package": lambda value: value["components"]["api"].update({"repository": REPOSITORY + "/frontend"}),
            "reused digest from another repository": lambda value: value["components"]["worker"].update({"image": "ghcr.io/untrusted/ticketing/ticket-issuance-worker@sha256:" + "b" * 64}),
            "reused digest from another component": lambda value: value["components"]["worker"].update({"image": REPOSITORY + "/backend@sha256:" + "a" * 64}),
            "built SHA differs from release": lambda value: value["components"]["api"].update({"source_revision": OLD_SHA, "image": "ticketing-backend:" + OLD_SHA}),
        }
        self.archive.write_bytes(b"existing candidate archive fixture")
        for label, mutate in cases.items():
            for operation in ("save", "restore", "publish"):
                with self.subTest(metadata=label, operation=operation):
                    manifest = self.manifest({"api"})
                    runtime.validate_manifest(manifest)
                    mutate(manifest)
                    with mock.patch.object(runtime, "command") as command, \
                         mock.patch.object(runtime, "inspect_image") as inspect, \
                         mock.patch.object(runtime, "build_image") as build:
                        with self.assertRaises(ValueError):
                            if operation == "save":
                                runtime.save_candidates(manifest, self.archive)
                            elif operation == "restore":
                                runtime.restore_candidates(manifest, self.archive)
                            else:
                                runtime.publish(manifest)
                    command.assert_not_called()
                    inspect.assert_not_called()
                    build.assert_not_called()

    def test_failed_archive_load_has_no_build_fallback(self):
        self.archive.write_bytes(b"invalid archive fixture")
        failure = subprocess.CalledProcessError(1, ["docker", "image", "load"])
        with mock.patch.object(runtime, "command", side_effect=failure), \
             mock.patch.object(runtime, "build_image") as build, \
             mock.patch.object(runtime, "inspect_image") as inspect:
            with self.assertRaises(subprocess.CalledProcessError):
                runtime.restore_candidates(self.manifest({"api"}), self.archive)
        build.assert_not_called()
        inspect.assert_not_called()

    def test_failed_reused_digest_pull_has_no_build_fallback(self):
        failure = subprocess.CalledProcessError(1, ["docker", "pull"])
        with mock.patch.object(runtime, "command", side_effect=failure), \
             mock.patch.object(runtime, "build_image") as build, \
             mock.patch.object(runtime, "inspect_image") as inspect:
            with self.assertRaises(subprocess.CalledProcessError):
                runtime.restore_candidates(self.manifest(), self.archive)
        build.assert_not_called()
        inspect.assert_not_called()


if __name__ == "__main__":
    unittest.main()
