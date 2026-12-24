#!/usr/bin/env python3
"""Select CI suites from the complete Git diff, without API pagination limits.

PRs compare their merge base with the head; pushes compare before/after so that
multi-commit pushes, deletions and renames cannot hide backend changes. Missing
history, new branches, manual runs and unknown paths select all suites.
Runtime image selection remains the separate content fingerprint policy.
"""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import subprocess


REVISION = re.compile(r"[0-9a-f]{40}(?:[0-9a-f]{24})?\Z")


# Offline Ticketbox import tooling and its data never enter a runtime image or
# deployment; only its own Python suite has to run.
TICKETBOX = ("scripts/ticketbox_", "scripts/crawl_ticketbox", "scripts/gen_ticketbox_",
             "scripts/tests/test_ticketbox_", "scripts/tests/test_crawl_ticketbox",
             "scripts/tests/test_gen_ticketbox_", "data/ticketbox/")


def classify(paths):
    backend = frontend = ticketbox = False
    for path in paths:
        # API contracts must be checked before the documentation exclusion.
        if path.startswith("docs/api/"):
            backend = frontend = True
        elif path.startswith(("docs/", "design/")) or path.lower().endswith(".md"):
            continue
        elif path.startswith(TICKETBOX):
            ticketbox = True
        elif path.startswith("production/frontend/"):
            frontend = True
        elif path.startswith(("production/backend/", "production/tests/")) or path == "production/Ticketing.sln":
            backend = True
        else:
            # Workflow/build tooling, Compose and new/unclassified inputs affect
            # the whole pipeline until their scope has been explicitly reviewed.
            backend = frontend = ticketbox = True
    return {"backend": backend, "frontend": frontend, "integration": backend, "ticketbox": ticketbox}


def git(root, *args):
    return subprocess.check_output(["git", *args], cwd=root, stderr=subprocess.PIPE)


def changed_paths(root, event_name, event):
    if event_name == "pull_request":
        base = event["pull_request"]["base"]["sha"]
        head = event["pull_request"]["head"]["sha"]
    elif event_name == "push":
        base, head = event["before"], event["after"]
    else:
        raise ValueError("Manual or unsupported event: run every suite")
    for revision in (base, head):
        if not REVISION.fullmatch(revision) or set(revision) == {"0"}:
            raise ValueError("No trustworthy before/after revision: run every suite")
        git(root, "cat-file", "-e", revision + "^{commit}")
    if event_name == "pull_request":
        base = git(root, "merge-base", base, head).decode("ascii").strip()
    # Disabling rename detection includes both old and new paths. A backend file
    # moved to frontend/docs still requires backend checks for its removal.
    raw = git(root, "diff", "--name-only", "--no-renames", "-z", base, head, "--")
    return [path.decode("utf-8") for path in raw.split(b"\0") if path]


def plan(root, event_name, event):
    try:
        paths = changed_paths(root, event_name, event)
    except (KeyError, TypeError, ValueError, UnicodeError, OSError, subprocess.CalledProcessError) as error:
        return {"backend": True, "frontend": True, "integration": True, "ticketbox": True,
                "reason": "Full checks: " + type(error).__name__, "changed_files": None}
    return {**classify(paths), "reason": "Complete Git diff", "changed_files": len(paths)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path.cwd())
    args = parser.parse_args()
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text(encoding="utf-8"))
    result = plan(args.root, os.environ["GITHUB_EVENT_NAME"], event)
    with Path(os.environ["GITHUB_OUTPUT"]).open("a", encoding="utf-8") as output:
        for name in ("backend", "frontend", "integration", "ticketbox"):
            output.write(f"{name}={str(result[name]).lower()}\n")
    print(json.dumps(result, indent=2))
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with Path(summary).open("a", encoding="utf-8") as output:
            output.write("### CI scope\n\n| Suite | Selected |\n| --- | --- |\n")
            for name in ("backend", "frontend", "integration", "ticketbox"):
                output.write(f"| {name} | {str(result[name]).lower()} |\n")
            output.write(f"\n{result['reason']}; changed files: {result['changed_files']}\n")


if __name__ == "__main__":
    main()
