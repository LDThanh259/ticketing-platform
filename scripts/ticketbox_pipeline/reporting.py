"""Shared validation, offline preview and summaries for manual and scheduled runs."""
import json
from collections import Counter

from . import batch
from .p4_runner import Runner, load_sources, write_file
from .preview import render
from .validation import HERE, read, validate


def summarize(report, result):
    entries = result["events"]
    verified = {k for k, v in entries.items() if v.get("inventoryVerified") is True}
    plans = [p for p in report["expectedInventory"] if p["sourceId"] in verified]
    return dict(report["summary"], needsReview=len(report["needsReview"]),
                runtimeBlockedEvents=sum(bool(e.get("runtimeIssues")) for e in entries.values()),
                draftOnlyEvents=[source for source, e in entries.items() if e.get("draftOnly")],
                verifiedEvents=len(verified), verifiedBuckets=sum(p["kind"] == "bucket" for p in plans),
                verifiedUnits=sum(len(p["seatIds"]) for p in plans),
                statuses=dict(Counter(v.get("status", "planned") for v in entries.values())))


def preview(directory, bundle, report, workspace, crawl_complete=None):
    proposals = directory / "proposals.json"
    html = render(bundle, report, workspace, read(proposals) if proposals.exists() else [], crawl_complete)
    path = directory / "preview.html"
    write_file(path, html)
    return str(path.resolve())


def prepare_batch(args, **options):
    bundle, _, report = batch.prepare_files(args, **options)
    if not report["valid"]:
        return None, report
    # The import policy is pinned to the same production defaults as P4.
    checks = validate(bundle, read(HERE / "policy.json"), args.workspace)
    if not checks["valid"]:
        return None, checks
    sources = load_sources(args.snapshot, bundle)
    runner = Runner(bundle, checks, args.workspace, None, None, False, 1)
    result = runner.run(sources, False)
    html = preview(args.out, bundle, checks, args.workspace, report["crawlComplete"])
    local = dict(workspace=str(args.workspace.resolve()), snapshot=str(args.snapshot.resolve()),
                 crawlComplete=report["crawlComplete"])
    write_file(args.out / "local.json", json.dumps(local, indent=2))
    data = dict(directory=str(args.out.resolve()), preview=html, dryRun=True, snapshotChecked=True,
                summary=summarize(checks, result), distribution=report["distribution"],
                exclusions=dict(Counter(report["exclusions"].values())), crawlComplete=report["crawlComplete"])
    return data, report
