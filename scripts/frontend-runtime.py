#!/usr/bin/env python3
"""Build/publish only FE; carry existing BE digests without downloading layers.

Keep runtime-images.py unchanged: it is itself a fingerprint input for every
component. This orchestration must not invalidate otherwise unchanged BE images.
"""
from __future__ import annotations

import argparse
import copy
import importlib.util
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from urllib.parse import urlsplit


SPEC = importlib.util.spec_from_file_location("runtime_images", Path(__file__).with_name("runtime-images.py"))
runtime = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(runtime)


def validate_candidate(candidate):
    if not isinstance(candidate, dict) or candidate.get("schema") != 1:
        raise ValueError("Invalid frontend candidate schema")
    revision, source, entry = (candidate.get(key) for key in ("release_revision", "source", "frontend"))
    if not isinstance(revision, str) or not runtime.SHA.fullmatch(revision) or not isinstance(source, str):
        raise ValueError("Missing frontend revision/source")
    url = urlsplit(source)
    if (url.scheme != "https" or not url.hostname or url.username or url.password or url.query or url.fragment
            or not re.fullmatch(r"/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", url.path)):
        raise ValueError("Invalid frontend source repository")
    repository = "ghcr.io" + url.path.lower() + "/frontend"
    if (not isinstance(entry, dict) or entry.get("built") is not True or entry.get("repository") != repository
            or entry.get("source_revision") != revision or entry.get("image") != "ticketing-frontend:" + revision
            or not isinstance(entry.get("fingerprint"), str) or not re.fullmatch(r"[0-9a-f]{64}", entry["fingerprint"])):
        raise ValueError("Invalid frontend candidate metadata")


def build_cached_frontend(root, info, reference, revision, source):
    """Use the same fingerprinted context, with persistent FE-only GHA cache."""
    with tempfile.TemporaryDirectory(prefix="ticketing-frontend-build-") as temporary:
        context = Path(temporary)
        for path in info["paths"]:
            if path.startswith("production/frontend/") or path == ".dockerignore":
                destination = context / path
                destination.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(root / path, destination, follow_symlinks=False)
        runtime.command([
            "docker", "buildx", "build", "--load", "--platform", "linux/amd64",
            "--file", "production/frontend/Dockerfile", "--build-arg", "GIT_SHA=" + revision,
            "--label", "org.opencontainers.image.source=" + source,
            "--label", runtime.LABEL + "=" + info["fingerprint"], "--tag", reference,
            "--cache-from", "type=gha,version=2,scope=ticketing-frontend",
            "--cache-to", "type=gha,version=2,scope=ticketing-frontend,mode=max,ignore-error=true",
            ".",
        ], root=context)


def build(root, repository, revision, source, archive, cache_gha=False):
    info = runtime.inputs(root)["frontend"]
    candidate = {"schema": 1, "release_revision": revision, "source": source, "frontend": {
        "built": True, "repository": repository + "/frontend", "source_revision": revision,
        "image": "ticketing-frontend:" + revision, "fingerprint": info["fingerprint"]}}
    validate_candidate(candidate)
    entry = candidate["frontend"]
    if cache_gha:
        build_cached_frontend(root, info, entry["image"], revision, source)
    else:
        runtime.build_image(root, "frontend", info, entry["image"], revision, source)
    runtime.verify_image(runtime.inspect_image(entry["image"]), source=source,
                         fingerprint=entry["fingerprint"], expected_revision=revision)
    runtime.command(["docker", "image", "save", "--output", str(archive), entry["image"]])
    return candidate


def restore(candidate, archive):
    validate_candidate(candidate)
    if not archive.is_file():
        raise ValueError("Missing tested frontend archive; refusing a substitute rebuild")
    runtime.command(["docker", "image", "load", "--input", str(archive)])
    entry = candidate["frontend"]
    runtime.verify_image(runtime.inspect_image(entry["image"]), source=candidate["source"],
                         fingerprint=entry["fingerprint"], expected_revision=entry["source_revision"])


def remote_entry(repository, fingerprint, source):
    """Read only registry manifest/config blobs; never pull/run an unchanged BE."""
    lookup = repository + ":inputs-" + fingerprint
    try:
        descriptor = json.loads(runtime.command([
            "docker", "buildx", "imagetools", "inspect", lookup, "--format", "{{json .Manifest}}"
        ], capture=True).stdout)
        digest = descriptor.get("digest", "")
        if not re.fullmatch(r"sha256:[0-9a-f]{64}", digest):
            raise ValueError("Missing immutable registry digest")
        reference = repository + "@" + digest
        # Resolve the tag first, then inspect that immutable digest to avoid a
        # concurrent tag update mixing a digest with another image's config.
        config = json.loads(runtime.command([
            "docker", "buildx", "imagetools", "inspect", reference, "--format", "{{json .Image}}"
        ], capture=True).stdout)
        if "linux/amd64" in config:
            config = config["linux/amd64"]
        data = {"Os": config.get("os"), "Architecture": config.get("architecture"), "Config": config.get("config")}
        revision = runtime.verify_image(data, source=source, fingerprint=fingerprint)
        return {"image": reference, "source_revision": revision, "fingerprint": fingerprint,
                "repository": repository, "built": False}
    except (ValueError, TypeError, AttributeError, subprocess.CalledProcessError) as error:
        raise ValueError("Unchanged backend image metadata is unavailable or invalid; run the full CI refresh. "
                         "The frontend-only path will not build backend substitutes.") from error


def publish(root, candidate):
    validate_candidate(candidate)
    entry = copy.deepcopy(candidate["frontend"])
    runtime.verify_image(runtime.inspect_image(entry["image"]), source=candidate["source"],
                         fingerprint=entry["fingerprint"], expected_revision=entry["source_revision"])
    manifest = {"schema": 1, "release_revision": candidate["release_revision"],
                "source": candidate["source"], "components": {"frontend": entry}}
    base = entry["repository"].removesuffix("/frontend")
    for component, info in runtime.inputs(root).items():
        if component != "frontend":
            package = base + "/" + runtime.COMPONENTS[component]["package"]
            manifest["components"][component] = remote_entry(package, info["fingerprint"], candidate["source"])
        elif info["fingerprint"] != entry["fingerprint"]:
            raise ValueError("Frontend inputs changed after candidate build")
    runtime.validate_manifest(manifest)
    lookup = entry["repository"] + ":inputs-" + entry["fingerprint"]
    for destination in (entry["repository"] + ":" + entry["source_revision"], lookup):
        runtime.command(["docker", "tag", entry["image"], destination])
        runtime.command(["docker", "push", destination])
    entry["image"] = runtime.immutable_reference(runtime.inspect_image(lookup), entry["repository"])
    runtime.validate_manifest(manifest, published=True)
    return manifest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=["build", "restore", "publish"])
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--candidate", type=Path, default=Path("frontend-candidate.json"))
    parser.add_argument("--archive", type=Path, default=Path("runtime-candidate-images.tar"))
    parser.add_argument("--manifest", type=Path, default=Path("runtime-images.json"))
    parser.add_argument("--repository")
    parser.add_argument("--revision")
    parser.add_argument("--source")
    parser.add_argument("--outputs", type=Path)
    parser.add_argument("--cache-gha", action="store_true", help="Use GitHub Actions v2 FE layer cache")
    args = parser.parse_args()
    if args.operation == "build":
        if not all((args.repository, args.revision, args.source)):
            parser.error("build requires --repository, --revision, --source")
        candidate = build(args.root.resolve(), args.repository, args.revision, args.source, args.archive, args.cache_gha)
        args.candidate.write_text(json.dumps(candidate, indent=2) + "\n", encoding="utf-8")
    else:
        candidate = json.loads(args.candidate.read_text(encoding="utf-8"))
        if args.operation == "restore":
            restore(candidate, args.archive)
        else:
            manifest = publish(args.root.resolve(), candidate)
            args.manifest.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
            if args.outputs:
                runtime.write_outputs(manifest, args.outputs)
            return
    if args.outputs:
        with args.outputs.open("a", encoding="utf-8") as output:
            output.write(f"frontend_image_digest={candidate['frontend']['image']}\n")


if __name__ == "__main__":
    try:
        main()
    except (ValueError, subprocess.CalledProcessError) as error:
        sys.exit(str(error))
