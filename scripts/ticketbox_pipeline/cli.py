"""Ticketbox batch commands. API writes always require explicit execution."""
import argparse
import json
import os
import subprocess
import sys
from contextlib import nullcontext
from datetime import datetime, timezone
from pathlib import Path

from jsonschema.exceptions import ValidationError

from scripts.ticketbox_state import RunLock, StateError
from . import batch, scheduler
from .audit import audit
from .configure import approved_bundle, configure
from .p4_api import Api, ImportFailure, require
from .p4_runner import Runner, load_sources, write_file
from .reporting import prepare_batch, preview, summarize
from .validation import HERE, read, validate

ROOT = Path(".tmp/ticketbox-batches")


def output(data):
    print(json.dumps(data, indent=2))


def parser():
    cli = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    commands = cli.add_subparsers(dest="command", required=True)
    for name, help_text in (("login", "Authorize in the browser (Windows)"),
                            ("logout", "Remove the local browser login")):
        auth = commands.add_parser(name, help=help_text, allow_abbrev=False)
        auth.add_argument("--target", required=True, choices=("local", "staging", "production"))
    commands.add_parser("crawl", help="Run the existing crawler (crawl --help for options)")
    scheduler.add_options(commands.add_parser("schedule", allow_abbrev=False,
                                            help="Run a recurring Ticketbox import job"))
    run = commands.add_parser("run", help="Prepare a new offline batch and HTML preview")
    batch.add_options(run, require_out=False)
    run.add_argument("--dry-run", action="store_true", help="Default and only mode for run")
    check = commands.add_parser("validate", help="Validate a bundle offline")
    check.add_argument("bundle", type=Path)
    check.add_argument("--workspace", type=Path)
    check.add_argument("--policy", type=Path, default=HERE / "policy.json")
    for name, help_text in (
            ("preview", "Render a self-contained HTML file"),
            ("apply", "Plan import, or write with --execute"),
            ("resume", "Reconcile an existing checkpoint, write only with --execute"),
            ("verify", "Check registry, published shows, maps and inventory without writing"),
            ("audit", "Read every live event and report configuration, review and inventory blockers"),
            ("configure", "Attach approved maps and ticket assignments to imported drafts")):
        sub = commands.add_parser(name, help=help_text, allow_abbrev=False)
        sub.add_argument("--batch", required=True, help="Batch directory or latest")
        sub.add_argument("--workspace", type=Path)
        if name == "preview":
            continue
        sub.add_argument("--snapshot", type=Path)
        if name in ("audit", "configure"):
            sub.add_argument("--decisions", type=Path, required=name == "configure",
                             help="Approval manifest bound to the original bundle hash")
        target = sub.add_mutually_exclusive_group(required=name in ("verify", "audit", "configure"))
        target.add_argument("--base-url")
        target.add_argument("--target", choices=["local", "staging", "production"],
                            help="Use TICKETBOX_<TARGET>_BASE_URL")
        sub.add_argument("--as-admin", action="store_true", help="Import for verified owners using the admin login")
        sub.add_argument("--attempts", type=int, default=10)
        sub.add_argument("--retries", type=int, default=2)
        if name not in ("verify", "audit"):
            if name != "configure":
                sub.add_argument("--state", type=Path)
            mode = sub.add_mutually_exclusive_group()
            mode.add_argument("--execute", action="store_true")
            mode.add_argument("--dry-run", action="store_true")
            if name != "configure":
                sub.add_argument("--ack-publish", action="store_true")
    return cli


def resolve_batch(name):
    if name != "latest":
        return Path(name)
    latest = read(ROOT / "latest.json")
    return Path(latest["directory"])


def prepare(args):
    if not args.out:
        args.out = ROOT / datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S%fZ")
    data, report = prepare_batch(args)
    if not data:
        output(report)
        return 1
    ROOT.mkdir(parents=True, exist_ok=True)
    write_file(ROOT / "latest.json", json.dumps(dict(directory=data["directory"])))
    output(data)
    return 0


def api_command(args, directory, bundle, report, workspace, local):
    verify = args.command == "verify"
    execute = getattr(args, "execute", False)
    publish = getattr(args, "ack_publish", False)
    require(not publish or execute, "Publish requires --execute")
    require(1 <= args.attempts <= 60 and 0 <= args.retries <= 5, "Invalid polling or retry limit")
    url = args.base_url
    if args.target:
        url = os.environ.get("TICKETBOX_" + args.target.upper() + "_BASE_URL")
        require(url, "Missing target environment URL")
    require(not (execute or verify or args.command == "audit") or url, "Specify --base-url or --target")
    snapshot = args.snapshot or (Path(local["snapshot"]) if local.get("snapshot") else None)
    require(not (execute or verify or args.command == "audit") or snapshot, "Specify --snapshot")
    sources = load_sources(snapshot, bundle) if snapshot else None
    require(not args.as_admin or url, "--as-admin requires --target or --base-url")
    api = Api(url, retries=args.retries, as_admin=args.as_admin) if url else None
    effective = None
    if getattr(args, "decisions", None):
        effective, approved_report, approved = approved_bundle(
            bundle, read(args.decisions), read(HERE / "policy.json"), workspace)
        if args.command == "configure":
            require(api and sources, "Configuration requires API target and snapshot")
            with RunLock(directory / "configure.lock") if execute else nullcontext():
                result = configure(bundle, effective, approved, sources, api, execute)
            output(result)
            return 0
        report = approved_report
    if args.command == "audit":
        result = audit(bundle, report, sources, api, effective)
        output(result)
        return 3 if result["summary"]["statuses"].get("failed") else 0
    path = getattr(args, "state", None) or directory / "p4-state.json"
    protected = [directory / name for name in ("bundle.json", "local.json", "report.json",
                                               "manifest.json", "proposals.json")]
    if snapshot:
        protected.append(snapshot)
    protected.extend(workspace / asset["localPath"] for asset in bundle["assets"])
    require(path.resolve() not in {p.resolve() for p in protected}, "Checkpoint must be separate from input files")
    runner = Runner(bundle, report, workspace, api, path, publish, args.attempts)
    with RunLock(Path(str(path) + ".lock")) if execute else nullcontext():
        if args.command == "resume":
            require(path.is_file(), "No checkpoint to resume")
            require(api, "Resume requires an explicit API target")
            checkpoint = runner.load_checkpoint()
        elif execute:
            require(not path.exists(), "Checkpoint exists, use resume")
        try:
            result = runner.run(sources, execute, verify_only=verify)
        except ImportFailure as exc:
            output(dict(command=args.command, error=str(exc), retries=api.retry_count if api else 0,
                        checkpoint=str(path) if execute and path.exists() else None))
            return 3
    if args.command == "resume" and not execute:
        for source, entry in result["events"].items():
            saved = checkpoint["events"][source]
            entry.update(previousStatus=saved.get("status"), previousStage=saved.get("stage"))
            require(entry["registered"] or not saved.get("draftCreated"), "Registered source disappeared")
    summary = summarize(report, result)
    result = dict(result, command=args.command, summary=summary, retries=api.retry_count if api else 0)
    output(result)
    if summary["statuses"].get("failed"):
        return 3
    if verify and summary["verifiedEvents"] != summary["events"]:
        return 4
    if publish and any(s not in ("verified", "skip_registered") for s in summary["statuses"]):
        return 4
    return 0


def main(argv=None):
    argv = list(sys.argv[1:] if argv is None else argv)
    cli = parser()
    if argv and argv[0] == "crawl":
        return subprocess.call([sys.executable, str(HERE.parent / "crawl_ticketbox.py"), *argv[1:]])
    if argv and argv[0] not in ("-h", "--help") and argv[0] not in (
            "login", "logout", "validate", "run", "schedule", "preview", "apply", "resume", "verify", "audit", "configure"):
        argv.insert(0, "validate")  # P0 positional form
    args = cli.parse_args(argv)
    try:
        if args.command in ("login", "logout"):
            from .oauth import authenticate
            output(authenticate(args.target, args.command))
            return 0
        if args.command == "validate":
            report = validate(read(args.bundle), read(args.policy), args.workspace or args.bundle.parent)
            output(report)
            return 0 if report["valid"] else 1
        if args.command == "schedule":
            return scheduler.run(args)
        if args.command == "run":
            return prepare(args)
        directory = resolve_batch(args.batch)
        local_path = directory / "local.json"
        local = read(local_path) if local_path.is_file() else {}
        workspace = args.workspace or Path(local.get("workspace", directory))
        bundle = read(directory / "bundle.json")
        report = validate(bundle, read(HERE / "policy.json"), workspace)
        if not report["valid"]:
            output(report)
            return 2
        if args.command == "preview":
            html = preview(directory, bundle, report, workspace, local.get("crawlComplete"))
            output(dict(preview=html, summary=report["summary"]))
            return 0
        return api_command(args, directory, bundle, report, workspace, local)
    except ImportFailure as exc:
        print(str(exc), file=sys.stderr)
        return 3
    except StateError:
        print("Checkpoint is in use", file=sys.stderr)
        return 3
    except (OSError, ValueError, KeyError, TypeError, AttributeError, ArithmeticError,
            RecursionError, ValidationError) as exc:
        if args.command == "validate":
            output(dict(valid=False, errors=[dict(code="input_error", detail=str(exc))]))
            return 1
        print("Invalid input or output", type(exc).__name__, getattr(exc, "filename", "") or "", file=sys.stderr)
        return 2
