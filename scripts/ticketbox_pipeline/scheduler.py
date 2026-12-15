"""Sequential Ticketbox jobs. Only explicit execution can create Drafts."""
import json
import os
import re
import shutil
import subprocess
import sys
from argparse import Namespace
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path

from jsonschema.exceptions import ValidationError

from scripts.ticketbox_schedule import parse_times, run_loop
from scripts.ticketbox_state import RunLock, StateError, utc_now
from .banners import Banners
from .p4_api import Api, ImportFailure, digest, require
from .p4_runner import Runner, load_sources, write_file
from .reporting import prepare_batch, summarize
from .validation import HERE, read, validate


def add_options(parser):
    cadence = parser.add_mutually_exclusive_group(required=True)
    cadence.add_argument("--once", action="store_true", help="Run now and exit")
    cadence.add_argument("--at", action="append", metavar="HH:MM", help="Daily Vietnam time, repeatable")
    cadence.add_argument("--interval", type=int, metavar="SECONDS", help="Wait after each run, start now")
    parser.add_argument("--max-runs", type=int, default=0, help="0 means unlimited for recurring jobs")
    parser.add_argument("--run-immediately", action="store_true", help="Also run now with --at")
    parser.add_argument("--job-dir", type=Path, required=True, help="Dedicated local state and reports")
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--snapshot", type=Path, help="Read an existing schema 2 export each time")
    source.add_argument("--crawl", action="store_true", help="Run one resumable online scan each time")
    source.add_argument("--verify-batch", type=Path, help="Only verify a fixed P5/P7 batch against the API")
    media = parser.add_mutually_exclusive_group()
    media.add_argument("--workspace", type=Path, help="Local media workspace")
    media.add_argument("--fetch-banners", action="store_true", help="Download banners from Ticketbox CDN")
    parser.add_argument("--manifest", type=Path)
    parser.add_argument("--bindings", type=Path, help="Required for preparation and Draft creation")
    parser.add_argument("--previous", type=Path, help="Replay decisions for an identical snapshot")
    parser.add_argument("--decisions", type=Path)
    parser.add_argument("--limit", type=int, default=20)
    target = parser.add_mutually_exclusive_group()
    target.add_argument("--base-url")
    target.add_argument("--target", choices=["local", "staging", "production"])
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--dry-run", action="store_true", help="Default. No writes to project API")
    mode.add_argument("--execute", action="store_true", help="Create Drafts and resume unfinished writes")


def lookup(api, events):
    ids = sorted({str(e.get("sourceId")) for e in events
                  if re.fullmatch(r"[1-9][0-9]{0,19}", str(e.get("sourceId")))})
    registered = set()
    for i in range(0, len(ids), 1000):
        chunk = ids[i:i+1000]
        result = api.call("/api/catalog/imports/sources/lookup", chunk)
        require(isinstance(result, list) and set(result) <= set(chunk), "Invalid registry response")
        registered.update(result)
    return registered


def capture(args, path):
    if args.snapshot:
        shutil.copyfile(args.snapshot, path)
    else:
        code = subprocess.call([sys.executable, str(HERE.parent / "crawl_ticketbox.py"),
                                "--resume", "--limit", "0", "--output", str(path),
                                "--state", str(args.job_dir / "crawl.sqlite3")], stdout=sys.stderr)
        if code == 130:
            raise KeyboardInterrupt
        require(code == 0, "Crawler failed")
    snapshot = read(path)
    require(snapshot["schemaVersion"] == 2 and snapshot["source"] == "ticketbox.vn"
            and isinstance(snapshot["events"], list), "Invalid snapshot")
    return snapshot


def verify(directory, api, folder, info):
    info.update(stage="verify", directory=str(directory.resolve()))
    local = read(directory / "local.json")
    workspace = Path(local["workspace"])
    bundle = read(directory / "bundle.json")
    report = validate(bundle, read(HERE / "policy.json"), workspace)
    require(report["valid"], "Invalid batch")
    sources = load_sources(Path(local["snapshot"]), bundle)
    runner = Runner(bundle, report, workspace, api, None, publish=False, attempts=1)
    result = runner.run(sources, execute=False, verify_only=True)
    summary = summarize(report, result)
    write_file(folder / "verification.json", json.dumps(result, indent=2))
    info.update(summary=summary, datasetId=bundle["datasetId"])
    if summary["statuses"].get("failed"):
        return 3
    if summary["verifiedEvents"] != summary["events"]:
        info["status"] = "needs_attention"
        return 4
    info["status"] = "verified"
    return 0


def apply_pending(pending, api, info):
    saved = read(pending)
    require(api.origin == saved["origin"], "Pending import belongs to another API")
    directory = Path(saved["directory"])
    info.update(directory=str(directory), stage="resume" if info["resumed"] else "apply")
    local = read(directory / "local.json")
    workspace = Path(local["workspace"])
    bundle = read(directory / "bundle.json")
    require(digest(bundle) == saved["bundleSha256"] and workspace == Path(saved["workspace"]),
            "Pending batch changed")
    report = validate(bundle, read(HERE / "policy.json"), workspace)
    require(report["valid"], "Pending batch failed validation")
    sources = load_sources(directory.parent / "snapshot.json", bundle)
    state = directory / "p4-state.json"
    with RunLock(directory / "p4-state.json.lock"):
        runner = Runner(bundle, report, workspace, api, state, publish=False, attempts=10)
        result = runner.run(sources, execute=True)
        info.update(status="completed", summary=summarize(report, result), datasetId=bundle["datasetId"])
        pending.unlink()
    return 0


def process(args, folder, api, info):
    if args.verify_batch:
        return verify(args.verify_batch, api, folder, info)
    pending = args.job_dir / "pending.json"
    if pending.exists():
        require(args.execute, "Unfinished import requires --execute to resume")
        info["resumed"] = True
        return apply_pending(pending, api, info)

    info["stage"] = "crawl" if args.crawl else "snapshot"
    path = folder / "snapshot.json"
    snapshot = capture(args, path)
    complete = snapshot.get("complete") is True and not snapshot.get("errors")
    info["crawlComplete"] = complete
    require(complete or not args.execute, "Incomplete snapshot cannot be imported")
    info["stage"] = "lookup"
    registered = lookup(api, snapshot["events"]) if api else set()
    info["registered"] = len(registered) if api else None

    info["stage"] = "prepare"
    directory = folder / "batch"
    workspace = args.workspace or folder / "media"
    fetch = None
    if args.fetch_banners:
        workspace.mkdir()
        fetch = Banners(workspace, args.limit)
    options = Namespace(snapshot=path, out=directory, workspace=workspace, policy=None, limit=args.limit,
                        manifest=args.manifest, bindings=args.bindings, decisions=args.decisions, previous=args.previous)
    data, report = prepare_batch(options, registered=registered, scheduled_at=utc_now(), fetch_banner=fetch)
    info.update(directory=str(directory), exclusions=dict(Counter(report["exclusions"].values())))
    if not report["selectedCount"]:
        idle = set(info["exclusions"]) <= {"already_imported", "outside_selection", "expired_show", "expired_sale"}
        info["status"] = "no_new_events" if idle else "needs_attention"
        return 0 if idle else 4
    require(data, "Invalid prepared batch")
    bundle = read(directory / "bundle.json")
    info.update(preview=data["preview"], summary=data["summary"], datasetId=bundle["datasetId"])
    if not args.execute:
        info["status"] = "prepared"
        return 0

    # Persist intent before the first API mutation, even before P4 saves its checkpoint.
    write_file(pending, json.dumps(dict(directory=str(directory), workspace=str(workspace.resolve()),
                                        origin=api.origin, bundleSha256=digest(bundle))))
    return apply_pending(pending, api, info)


def tick(args, url):
    folder = args.job_dir / datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%S%fZ")
    folder.mkdir()
    info = dict(startedAt=utc_now(), dryRun=not args.execute, resumed=False, stage="start",
                status="failed", runDirectory=str(folder))
    try:
        api = Api(url) if url else None
        code = process(args, folder, api, info)
    except KeyboardInterrupt:
        info["status"] = "interrupted"
        code = 130
    except (ImportFailure, StateError) as exc:
        info["error"] = str(exc)
        code = 3
    except (OSError, ValueError, KeyError, TypeError, AttributeError, ArithmeticError,
            RecursionError, ValidationError) as exc:
        info["error"] = type(exc).__name__
        code = 2
    info.update(finishedAt=utc_now(), exitCode=code)
    for path in (folder / "result.json", args.job_dir / "last.json"):
        write_file(path, json.dumps(info, indent=2))
    print(json.dumps(info), flush=True)
    return code


def run(args):
    times = parse_times(args.at or [])
    if args.verify_batch:
        require(not any((args.execute, args.workspace, args.fetch_banners, args.bindings,
                         args.previous, args.decisions, args.manifest)), "Verification is read-only, use a fixed batch")
    else:
        require(args.bindings and (args.workspace or args.fetch_banners),
                "Specify --bindings and either --workspace or --fetch-banners")
    require(not args.run_immediately or times, "--run-immediately requires --at")
    require(not args.once or args.max_runs in (0, 1), "--once conflicts with --max-runs")
    require(not args.previous or args.snapshot, "--previous requires --snapshot")
    require(not args.manifest or args.workspace, "--manifest requires --workspace")
    require(1 <= args.limit <= read(HERE / "policy.json")["limit"], "Invalid batch limit")
    url = args.base_url
    if args.target:
        url = os.environ.get("TICKETBOX_" + args.target.upper() + "_BASE_URL")
        require(url, "Missing target environment URL")
    require(not (args.execute or args.verify_batch) or url, "Specify --target or --base-url")
    if url:
        url = Api(url).origin
    args.job_dir = args.job_dir.resolve()
    interval = args.interval if args.interval is not None else 900
    with RunLock(args.job_dir / "job.lock"):
        return run_loop(lambda: tick(args, url), interval_min=interval, interval_max=interval,
                        at_times=times or None, run_immediately=args.run_immediately,
                        max_runs=1 if args.once else args.max_runs,
                        on_wait=lambda delay: print(f"Next run in {delay:.0f}s", file=sys.stderr))
