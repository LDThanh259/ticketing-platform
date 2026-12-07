"""FE release path must never build, pull, inspect locally or push BE images."""
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest import mock


SPEC = importlib.util.spec_from_file_location("frontend_runtime", Path(__file__).resolve().parents[1] / "frontend-runtime.py")
frontend = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(frontend)
runtime = frontend.runtime
SOURCE = "https://github.com/example/ticketing-platform"
REPOSITORY = "ghcr.io/example/ticketing-platform"
SHA = "1" * 40
OLD_SHA = "2" * 40
DIGEST = "sha256:" + "a" * 64


def inputs():
    return {name: {"fingerprint": str(i) * 64, "paths": []} for i, name in enumerate(runtime.COMPONENTS, 1)}


def candidate():
    return {"schema": 1, "release_revision": SHA, "source": SOURCE, "frontend": {
        "built": True, "repository": REPOSITORY + "/frontend", "source_revision": SHA,
        "image": "ticketing-frontend:" + SHA, "fingerprint": inputs()["frontend"]["fingerprint"]}}


def image(name="frontend", revision=SHA):
    return {"Os": "linux", "Architecture": "amd64", "Config": {
        "Labels": {"org.opencontainers.image.source": SOURCE, "org.opencontainers.image.revision": revision,
                   runtime.LABEL: inputs()[name]["fingerprint"]}, "Env": ["GIT_SHA=" + revision]},
        "RepoDigests": [REPOSITORY + "/" + runtime.COMPONENTS[name]["package"] + "@" + DIGEST]}


def config(name="api"):
    data = image(name, OLD_SHA)
    return {"os": data["Os"], "architecture": data["Architecture"], "config": data["Config"]}


class FrontendCandidateTests(unittest.TestCase):
    def test_cache_mode_uses_cached_builder_without_a_second_source_build(self):
        with mock.patch.object(runtime, "inputs", return_value=inputs()), \
             mock.patch.object(frontend, "build_cached_frontend") as cached, \
             mock.patch.object(runtime, "build_image") as plain, \
             mock.patch.object(runtime, "inspect_image", return_value=image()), \
             mock.patch.object(runtime, "command"):
            result = frontend.build(Path("."), REPOSITORY, SHA, SOURCE, Path("candidate.tar"), cache_gha=True)
        self.assertEqual(candidate(), result)
        cached.assert_called_once_with(Path("."), inputs()["frontend"], "ticketing-frontend:" + SHA, SHA, SOURCE)
        plain.assert_not_called()

    def test_buildx_cache_stages_only_fingerprinted_frontend_inputs(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            content = {".dockerignore": "node_modules\n", "production/frontend/Dockerfile": "FROM fixture\n",
                       "production/frontend/src/main.tsx": "export default 1\n", "scripts/runtime-images.py": "policy\n"}
            for path, value in content.items():
                destination = root / path
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_text(value, encoding="utf-8")
            (root / "production/frontend/.env.production").write_text("private fixture", encoding="utf-8")
            info = {"fingerprint": "a" * 64, "paths": list(content)}
            def command(args, *, root):
                self.assertEqual(["docker", "buildx", "build", "--load"], args[:4])
                self.assertIn("type=gha,version=2,scope=ticketing-frontend", args)
                self.assertIn("type=gha,version=2,scope=ticketing-frontend,mode=max,ignore-error=true", args)
                self.assertTrue((root / "production/frontend/src/main.tsx").is_file())
                self.assertFalse((root / "production/frontend/.env.production").exists())
                self.assertFalse((root / "scripts/runtime-images.py").exists())
                self.assertNotIn("--no-cache", args)
            with mock.patch.object(runtime, "command", side_effect=command) as build:
                frontend.build_cached_frontend(root, info, "ticketing-frontend:" + SHA, SHA, SOURCE)
            self.assertEqual(1, build.call_count)

    def test_build_only_frontend_and_archive_its_exact_reference(self):
        with mock.patch.object(runtime, "inputs", return_value=inputs()), \
             mock.patch.object(runtime, "build_image") as build, \
             mock.patch.object(runtime, "inspect_image", return_value=image()), \
             mock.patch.object(runtime, "command") as command:
            result = frontend.build(Path("."), REPOSITORY, SHA, SOURCE, Path("candidate.tar"))
        self.assertEqual(candidate(), result)
        self.assertEqual(["frontend"], [call.args[1] for call in build.call_args_list])
        command.assert_called_once_with(["docker", "image", "save", "--output", "candidate.tar", "ticketing-frontend:" + SHA])

    def test_restore_loads_only_frontend_and_does_not_rebuild(self):
        with tempfile.TemporaryDirectory() as directory:
            archive = Path(directory) / "candidate.tar"
            archive.write_bytes(b"fixture")
            with mock.patch.object(runtime, "command") as command, \
                 mock.patch.object(runtime, "inspect_image", return_value=image()) as inspect, \
                 mock.patch.object(runtime, "build_image") as build:
                frontend.restore(candidate(), archive)
            command.assert_called_once_with(["docker", "image", "load", "--input", str(archive)])
            inspect.assert_called_once_with("ticketing-frontend:" + SHA)
            build.assert_not_called()

    def test_missing_archive_cannot_trigger_build(self):
        with mock.patch.object(runtime, "command") as command, mock.patch.object(runtime, "build_image") as build:
            with self.assertRaisesRegex(ValueError, "Missing tested frontend archive"):
                frontend.restore(candidate(), Path("nonexistent-frontend-candidate.tar"))
        command.assert_not_called()
        build.assert_not_called()

    def test_untrusted_candidate_is_rejected_before_docker(self):
        cases = [
            lambda data: data.update({"source": "https://user:secret@github.com/example/ticketing-platform"}),
            lambda data: data["frontend"].update({"repository": "ghcr.io/untrusted/frontend"}),
            lambda data: data["frontend"].update({"source_revision": OLD_SHA}),
            lambda data: data["frontend"].update({"image": REPOSITORY + "/frontend:latest"}),
            lambda data: data["frontend"].update({"built": "true"}),
            lambda data: data["frontend"].update({"fingerprint": "invalid"}),
        ]
        for mutate in cases:
            data = candidate()
            mutate(data)
            with self.subTest(data=data), mock.patch.object(runtime, "command") as command:
                with self.assertRaises(ValueError):
                    frontend.restore(data, Path("candidate.tar"))
                command.assert_not_called()

    def test_publish_only_pushes_frontend_and_preserves_backend_digests_and_sha(self):
        def remote(package, fingerprint, source):
            return {"image": package + "@" + DIGEST, "repository": package, "fingerprint": fingerprint,
                    "source_revision": OLD_SHA, "built": False}
        with mock.patch.object(runtime, "inputs", return_value=inputs()), \
             mock.patch.object(runtime, "inspect_image", return_value=image()) as inspect, \
             mock.patch.object(runtime, "command") as command, \
             mock.patch.object(frontend, "remote_entry", side_effect=remote) as metadata, \
             mock.patch.object(runtime, "build_image") as build:
            result = frontend.publish(Path("."), candidate())
        runtime.validate_manifest(result, published=True)
        self.assertEqual(3, metadata.call_count)
        self.assertEqual(4, command.call_count)
        for call in command.call_args_list:
            self.assertIn(call.args[0][1], {"tag", "push"})
            self.assertTrue(call.args[0][-1].startswith(REPOSITORY + "/frontend:"))
        for call in inspect.call_args_list:
            self.assertIn("frontend:", call.args[0])
        build.assert_not_called()
        for name in ("api", "worker", "qr_key_init"):
            self.assertFalse(result["components"][name]["built"])
            self.assertEqual(OLD_SHA, result["components"][name]["source_revision"])
            self.assertTrue(result["components"][name]["image"].endswith("@" + DIGEST))

    def test_backend_metadata_failure_prevents_any_push_or_backend_build(self):
        with mock.patch.object(runtime, "inputs", return_value=inputs()), \
             mock.patch.object(runtime, "inspect_image", return_value=image()), \
             mock.patch.object(frontend, "remote_entry", side_effect=ValueError("missing backend metadata")), \
             mock.patch.object(runtime, "command") as command, mock.patch.object(runtime, "build_image") as build:
            with self.assertRaisesRegex(ValueError, "missing backend metadata"):
                frontend.publish(Path("."), candidate())
        command.assert_not_called()
        build.assert_not_called()

    def test_changed_frontend_inputs_prevent_push(self):
        changed = inputs()
        changed["frontend"]["fingerprint"] = "f" * 64
        with mock.patch.object(runtime, "inputs", return_value=changed), \
             mock.patch.object(runtime, "inspect_image", return_value=image()), \
             mock.patch.object(frontend, "remote_entry", return_value={}), \
             mock.patch.object(runtime, "command") as command:
            with self.assertRaisesRegex(ValueError, "inputs changed"):
                frontend.publish(Path("."), candidate())
        command.assert_not_called()


class RemoteMetadataTests(unittest.TestCase):
    def resolve(self, data):
        responses = [subprocess.CompletedProcess([], 0, json.dumps({"digest": DIGEST})),
                     subprocess.CompletedProcess([], 0, json.dumps(data))]
        with mock.patch.object(runtime, "command", side_effect=responses) as command:
            result = frontend.remote_entry(REPOSITORY + "/backend", inputs()["api"]["fingerprint"], SOURCE)
        return result, command

    def test_remote_single_platform_config_is_checked_at_pinned_digest_without_pull(self):
        result, command = self.resolve(config())
        self.assertEqual(OLD_SHA, result["source_revision"])
        self.assertEqual(REPOSITORY + "/backend@" + DIGEST, result["image"])
        self.assertEqual(REPOSITORY + "/backend@" + DIGEST, command.call_args_list[1].args[0][4])
        for call in command.call_args_list:
            self.assertEqual(["docker", "buildx", "imagetools", "inspect"], call.args[0][:4])

    def test_remote_multi_platform_selects_only_linux_amd64(self):
        result, _ = self.resolve({"linux/amd64": config(), "linux/arm64": {"os": "linux", "architecture": "arm64"}})
        self.assertEqual(OLD_SHA, result["source_revision"])

    def test_remote_config_with_wrong_source_fingerprint_sha_or_architecture_fails(self):
        mutations = [lambda data: data.update({"architecture": "arm64"}),
                     lambda data: data["config"]["Labels"].update({runtime.LABEL: "f" * 64}),
                     lambda data: data["config"]["Labels"].update({"org.opencontainers.image.source": "https://github.com/untrusted/repo"}),
                     lambda data: data["config"].update({"Env": ["GIT_SHA=" + SHA]})]
        for mutate in mutations:
            data = config()
            mutate(data)
            with self.subTest(config=data), self.assertRaisesRegex(ValueError, "full CI refresh"):
                self.resolve(data)

    def test_missing_registry_or_bad_digest_never_falls_back_to_pull_or_build(self):
        for failure in (subprocess.CalledProcessError(1, ["registry"]),
                        subprocess.CompletedProcess([], 0, json.dumps({"digest": "invalid"}))):
            with self.subTest(failure=failure), \
                 mock.patch.object(runtime, "command", side_effect=[failure]) as command, \
                 mock.patch.object(runtime, "build_image") as build:
                with self.assertRaisesRegex(ValueError, "full CI refresh"):
                    frontend.remote_entry(REPOSITORY + "/backend", inputs()["api"]["fingerprint"], SOURCE)
                self.assertEqual(1, command.call_count)
                build.assert_not_called()


if __name__ == "__main__":
    unittest.main()
