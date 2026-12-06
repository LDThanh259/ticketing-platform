#!/usr/bin/env python3
"""Select runtime images by their inputs, retaining each image's real source SHA.

The inputs-* registry tag is only a lookup index. Every reuse resolves an immutable
digest and verifies fingerprint, source, revision and baked GIT_SHA metadata first.
Missing tags build; authentication/network errors or corrupt metadata fail closed.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import sys
import tempfile
from urllib.parse import urlsplit
import xml.etree.ElementTree as ET

POLICY = "ticketing-runtime-inputs-v1-linux-amd64"
LABEL = "me.vemoi.runtime-inputs"
SHA = re.compile(r"[0-9a-f]{40}(?:[0-9a-f]{24})?\Z")
DIGEST = re.compile(r"ghcr\.io/[a-z0-9_./-]+@sha256:[0-9a-f]{64}\Z")
COMPONENTS = {
    "api": {"package": "backend", "dockerfile": "production/backend/Dockerfile", "target": "final", "project": "production/backend/src/Ticketing.Api/Ticketing.Api.csproj"},
    "worker": {"package": "ticket-issuance-worker", "dockerfile": "production/backend/Dockerfile", "target": "ticket-issuance-worker", "project": "production/backend/src/Ticketing.TicketIssuance.Worker/Ticketing.TicketIssuance.Worker.csproj"},
    "frontend": {"package": "frontend", "dockerfile": "production/frontend/Dockerfile"},
    "qr_key_init": {"package": "qr-key-init", "dockerfile": "production/backend/qr-key-init.Dockerfile"},
}


def command(args, *, root=None, capture=False, check=True):
    return subprocess.run(args, cwd=root, text=True, capture_output=capture, check=check)


def tracked_files(root):
    raw = subprocess.check_output(["git", "ls-files", "--stage", "-z"], cwd=root)
    result = {}
    for entry in raw.split(b"\0"):
        if not entry:
            continue
        metadata, name = entry.split(b"\t", 1)
        mode, _, stage = metadata.decode().split()
        if stage != "0":
            raise ValueError("Cannot fingerprint an unresolved Git merge")
        path = name.decode("utf-8")
        if (root / path).exists() or (root / path).is_symlink():
            result[path] = mode
    return result


def project_closure(root, project):
    pending, found = [project], set()
    while pending:
        path = pending.pop()
        if path in found:
            continue
        if not path.startswith("production/backend/src/") or not (root / path).is_file():
            raise ValueError(f"Unsupported/missing runtime project reference: {path}")
        found.add(path)
        document = ET.parse(root / path)
        for element in document.iter():
            tag = element.tag.rsplit("}", 1)[-1]
            if tag == "Import":
                raise ValueError(f"Review input policy for custom MSBuild import in {path}")
            if tag != "ProjectReference":
                continue
            value = element.attrib.get("Include", "").replace("\\", "/")
            if not value or "$" in value or "*" in value or ";" in value:
                raise ValueError(f"Review nonliteral project reference in {path}")
            target = (root / path).parent.joinpath(value).resolve()
            pending.append(target.relative_to(root).as_posix())
    return {str(PurePosixPath(path).parent) + "/" for path in found}


def nonruntime(path):
    parts = PurePosixPath(path).parts
    name = parts[-1].lower()
    return (any(part.lower() in {"bin", "obj", "node_modules", "dist", "coverage", "logs", "app_data", "testresults", "playwright-report", "test-results", "__tests__", "tests", "e2e", ".vite", ".cache"} for part in parts)
            or name.endswith((".md", ".trx", ".log", ".tsbuildinfo"))
            or ".test." in name or ".spec." in name
            or name.startswith(".env")
            or name in {"testsetup.ts", "setuptests.ts", "test-setup.ts"}
            or name.startswith(("vitest.config.", "playwright.config.", "eslint.config.", ".eslintrc")))


def inputs(root, tracked=None):
    tracked = tracked_files(root) if tracked is None else tracked
    # This policy is deliberately coupled to the current Dockerfile COPY model.
    # New repository-wide MSBuild inputs must be reviewed rather than silently missed.
    for path in tracked:
        name = PurePosixPath(path).name.lower()
        if (not path.startswith("production/tests/") and
                (path.startswith("production/backend/") or "/" not in path or path.startswith("production/")) and
                ((name.startswith("directory.") and name.endswith((".props", ".targets")))
                 or name in {"nuget.config", "global.json"})):
            raise ValueError(f"Review new shared MSBuild input before reusing images: {path}")
    result = {}
    for component, spec in COMPONENTS.items():
        paths = {spec["dockerfile"], "scripts/runtime-images.py"}
        if component in {"api", "worker"}:
            roots = project_closure(root, spec["project"])
            paths.add(".dockerignore")
            paths.update(path for path in tracked if any(path.startswith(prefix) for prefix in roots) and not nonruntime(path))
        elif component == "frontend":
            paths.add(".dockerignore")
            paths.update(path for path in tracked if path.startswith("production/frontend/") and not nonruntime(path))
        for path in paths:
            if not (root / path).is_file():
                raise ValueError(f"Required runtime input is missing: {path}")
        digest = hashlib.sha256((POLICY + "\0" + component + "\0").encode())
        for path in sorted(paths):
            item = root / path
            data = os.readlink(item).encode() if item.is_symlink() else item.read_bytes()
            for part in (path.encode(), tracked.get(path, "100644").encode(), data):
                digest.update(len(part).to_bytes(8, "big"))
                digest.update(part)
        result[component] = {"fingerprint": digest.hexdigest(), "paths": sorted(paths)}
    return result


def inspect_image(reference):
    data = json.loads(command(["docker", "image", "inspect", reference], capture=True).stdout)
    if not isinstance(data, list) or len(data) != 1:
        raise ValueError(f"Expected exactly one image for {reference}")
    return data[0]


def verify_image(data, *, source, fingerprint, expected_revision=None):
    config = data.get("Config") or {}
    labels = config.get("Labels") or {}
    revision = labels.get("org.opencontainers.image.revision", "")
    if (labels.get("org.opencontainers.image.source") != source
            or labels.get(LABEL) != fingerprint or not SHA.fullmatch(revision)
            or (expected_revision is not None and revision != expected_revision)
            or f"GIT_SHA={revision}" not in (config.get("Env") or [])
            or data.get("Os") != "linux" or data.get("Architecture") != "amd64"):
        raise ValueError("Image provenance/input/revision metadata is absent or inconsistent; refusing reuse/deploy")
    return revision


def immutable_reference(data, repository):
    matches = [item for item in data.get("RepoDigests", []) if item.startswith(repository + "@") and DIGEST.fullmatch(item)]
    if len(set(matches)) != 1:
        raise ValueError(f"Missing or ambiguous immutable registry digest for {repository}")
    return matches[0]


def build_image(root, component, info, reference, revision, source, *, refresh=False):
    spec = COMPONENTS[component]
    args = ["docker", "build", "--platform", "linux/amd64", "--file", spec["dockerfile"], "--build-arg", f"GIT_SHA={revision}",
            "--label", f"org.opencontainers.image.source={source}", "--label", f"{LABEL}={info['fingerprint']}", "--tag", reference]
    if spec.get("target"):
        args += ["--target", spec["target"]]
    if refresh:
        # A base/OS security refresh must rerun apt/apk RUN layers as well as
        # pulling current base tags. --pull alone can reuse package-install cache.
        args += ["--pull", "--no-cache"]
    if component == "frontend":
        # Tailwind otherwise scans tests and their class strings into runtime CSS.
        # Stage exactly the fingerprinted frontend inputs so test/docs/env changes
        # cannot change these images. Actual runtime env remains Compose-managed.
        with tempfile.TemporaryDirectory(prefix="ticketing-frontend-build-") as temporary:
            context = Path(temporary)
            for path in info["paths"]:
                if path.startswith("production/frontend/") or path == ".dockerignore":
                    destination = context / path
                    destination.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copy2(root / path, destination, follow_symlinks=False)
            command(args + ["."], root=context)
    else:
        command(args + ["."], root=root)


def registry_tag_missing(pull, reference):
    """Accept only complete missing-manifest errors for the requested tag.

    Docker's containerd image store reports a missing tag as a reference-specific
    `not found`, rather than the classic image store's `manifest unknown`.
    Matching the whole error prevents an auth/network error with incidental
    missing-manifest text from turning into a build fallback.
    """
    error = " ".join((pull.stdout + "\n" + pull.stderr).lower().split())
    reference = re.escape(reference.lower())
    prefix = r"(?:error response from daemon: )?"
    manifest_unknown = r"manifest(?: unknown|_unknown)"
    patterns = (
        prefix + r"(?:error from registry: )?" + manifest_unknown + r"(?:: " + manifest_unknown + r")?",
        prefix + rf"manifest for {reference} not found: " + manifest_unknown + r"(?:: " + manifest_unknown + r")?",
        # Docker 29.4 also wraps a missing tag in a platform-selection error.
        # A platform mismatch alone is not a cache miss: require the underlying
        # reference-specific not-found error as well.
        prefix + r"(?:no matching manifest for linux/amd64 in the manifest list entries: )?"
        + rf'failed to resolve reference "{reference}": {reference}: not found',
    )
    return pull.returncode != 0 and any(re.fullmatch(pattern, error) for pattern in patterns)


def registry_failure_reason(pull):
    """Report a useful cause without logging registry URLs or credential text."""
    error = (pull.stdout + "\n" + pull.stderr).lower()
    reasons = (
        (("unauthorized", "authentication required", "failed to authorize", "401 unauthorized"), "registry authentication failed"),
        (("denied", "forbidden", "403 forbidden"), "registry access denied"),
        (("x509", "certificate", "tls"), "registry TLS/certificate failure"),
        (("timeout", "timed out", "deadline exceeded"), "registry request timed out"),
        (("connection", "no such host", "dial tcp", "network is unreachable"), "registry network failure"),
    )
    for markers, reason in reasons:
        if any(marker in error for marker in markers):
            return reason
    return "unrecognized registry response (not a confirmed missing tag)"


def prepare(root, repository, revision, source, force=False, local=False):
    if not SHA.fullmatch(revision) or not re.fullmatch(r"ghcr\.io/[a-z0-9_.-]+/[a-z0-9_./-]+", repository):
        raise ValueError("Expected a full source revision and lowercase GHCR repository")
    manifest = {"schema": 1, "release_revision": revision, "source": source, "components": {}}
    for component, info in inputs(root).items():
        package = repository + "/" + COMPONENTS[component]["package"]
        lookup = package + ":inputs-" + info["fingerprint"]
        built = force or local
        if not built:
            pull = command(["docker", "pull", "--platform", "linux/amd64", lookup], capture=True, check=False)
            if pull.returncode:
                if not registry_tag_missing(pull, lookup):
                    raise ValueError(f"Cannot resolve {component} fingerprint (registry/auth/network failure): "
                                     f"{registry_failure_reason(pull)}; docker pull exited {pull.returncode} for {lookup}; "
                                     "refusing an unverified fallback")
                built = True
        if built:
            reference = f"ticketing-{COMPONENTS[component]['package']}:{revision}"
            build_image(root, component, info, reference, revision, source, refresh=force)
        else:
            reference = lookup
        data = inspect_image(reference)
        actual_revision = verify_image(data, source=source, fingerprint=info["fingerprint"], expected_revision=revision if built else None)
        if not built:
            reference = immutable_reference(data, package)
        manifest["components"][component] = {"image": reference, "source_revision": actual_revision, "fingerprint": info["fingerprint"], "repository": package, "built": built}
        print(f"{component}: {'build' if built else 'reuse'} {actual_revision}", file=sys.stderr)
    return manifest


def validate_manifest(manifest, *, published=False):
    if (not isinstance(manifest, dict) or manifest.get("schema") != 1
            or not isinstance(manifest.get("release_revision"), str)
            or not SHA.fullmatch(manifest["release_revision"])
            or not isinstance(manifest.get("components"), dict)
            or set(manifest["components"]) != set(COMPONENTS)
            or not isinstance(manifest.get("source"), str)):
        raise ValueError("Incomplete release/component manifest")
    source = urlsplit(manifest["source"])
    if (source.scheme != "https" or not source.hostname or source.username or source.password
            or source.query or source.fragment or not re.fullmatch(r"/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", source.path)):
        raise ValueError("Missing or invalid image source repository metadata")
    for component, entry in manifest["components"].items():
        if (not isinstance(entry, dict) or type(entry.get("built")) is not bool
                or not isinstance(entry.get("source_revision"), str)
                or not SHA.fullmatch(entry["source_revision"])
                or not isinstance(entry.get("fingerprint"), str)
                or not re.fullmatch(r"[0-9a-f]{64}", entry["fingerprint"])):
            raise ValueError("Missing image revision/input fingerprint metadata")
        expected_repository = "ghcr.io" + source.path.lower() + "/" + COMPONENTS[component]["package"]
        if entry.get("repository") != expected_repository or not isinstance(entry.get("image"), str):
            raise ValueError("Component image repository does not match its trusted source/package")
        immutable = DIGEST.fullmatch(entry["image"]) and entry["image"].startswith(expected_repository + "@")
        local = entry["image"] == f"ticketing-{COMPONENTS[component]['package']}:{entry['source_revision']}"
        if (published or not entry["built"]) and not immutable:
            raise ValueError("Release manifest must contain only immutable image digests")
        if entry["built"] and (entry["source_revision"] != manifest["release_revision"] or not (local or immutable)):
            raise ValueError("Built candidate does not match this release/source revision")


def publish(manifest):
    validate_manifest(manifest)
    for entry in manifest["components"].values():
        data = inspect_image(entry["image"])
        verify_image(data, source=manifest["source"], fingerprint=entry["fingerprint"], expected_revision=entry["source_revision"])
        if entry["built"]:
            tag = entry["repository"] + ":" + entry["source_revision"]
            lookup = entry["repository"] + ":inputs-" + entry["fingerprint"]
            for destination in (tag, lookup):
                command(["docker", "tag", entry["image"], destination])
                command(["docker", "push", destination])
            entry["image"] = immutable_reference(inspect_image(lookup), entry["repository"])
    validate_manifest(manifest, published=True)
    return manifest


def save_candidates(manifest, archive):
    """Carry exact integration-tested bytes to the publishing job, not a rebuild."""
    validate_manifest(manifest)
    references = [entry["image"] for entry in manifest["components"].values() if entry["built"]]
    if references:
        command(["docker", "image", "save", "--output", str(archive), *references])


def restore_candidates(manifest, archive):
    validate_manifest(manifest)
    if any(entry["built"] for entry in manifest["components"].values()):
        if not archive.is_file():
            raise ValueError("Missing integration-tested image archive; refusing to rebuild substitutes")
        command(["docker", "image", "load", "--input", str(archive)])
    for entry in manifest["components"].values():
        if not entry["built"]:
            if not DIGEST.fullmatch(entry["image"]):
                raise ValueError("Reused integration candidate is not an immutable digest")
            command(["docker", "pull", "--platform", "linux/amd64", entry["image"]])
        verify_image(inspect_image(entry["image"]), source=manifest["source"],
                     fingerprint=entry["fingerprint"], expected_revision=entry["source_revision"])
    return manifest


def write_outputs(manifest, path):
    validate_manifest(manifest)
    with open(path, "a", encoding="utf-8") as output:
        for name, entry in manifest["components"].items():
            output.write(f"{name}_image_digest={entry['image']}\n{name}_image_sha={entry['source_revision']}\n")


def compose_override(manifest):
    validate_manifest(manifest)
    names = {"api": "backend", "worker": "ticket-issuance-worker", "frontend": "frontend", "qr_key_init": "qr-key-init"}
    return {"services": {names[name]: {"image": entry["image"], "environment": {"GIT_SHA": entry["source_revision"]}} for name, entry in manifest["components"].items()}}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=["fingerprints", "prepare", "save", "restore", "publish"])
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--manifest", type=Path, default=Path("runtime-images.json"))
    parser.add_argument("--repository")
    parser.add_argument("--revision")
    parser.add_argument("--source")
    parser.add_argument("--force", action="store_true")
    parser.add_argument("--local", action="store_true", help="Build locally without registry reads (untrusted fork PRs)")
    parser.add_argument("--outputs")
    parser.add_argument("--compose", type=Path)
    parser.add_argument("--github-env")
    parser.add_argument("--archive", type=Path, default=Path("runtime-candidate-images.tar"))
    args = parser.parse_args()
    root = args.root.resolve()
    if args.operation == "fingerprints":
        print(json.dumps(inputs(root), indent=2))
        return
    if args.operation == "prepare":
        if not all([args.repository, args.revision, args.source]):
            parser.error("prepare requires --repository, --revision and --source")
        result = prepare(root, args.repository, args.revision, args.source, args.force, args.local)
    else:
        result = json.loads(args.manifest.read_text(encoding="utf-8"))
        if args.operation == "save":
            save_candidates(result, args.archive)
        elif args.operation == "restore":
            result = restore_candidates(result, args.archive)
        else:
            result = publish(result)
    args.manifest.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    if args.outputs:
        write_outputs(result, args.outputs)
    if args.compose:
        args.compose.write_text(json.dumps(compose_override(result), indent=2) + "\n", encoding="utf-8")
    if args.github_env:
        with open(args.github_env, "a", encoding="utf-8") as output:
            output.write(f"SMOKE_EXPECTED_GIT_SHA={result['components']['api']['source_revision']}\n")


if __name__ == "__main__":
    try:
        main()
    except (ValueError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
