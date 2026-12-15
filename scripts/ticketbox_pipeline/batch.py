"""Offline selection, reuse of previous decisions and P0 validation."""
import argparse
import hashlib
import json
from collections import Counter
from datetime import datetime
from pathlib import Path

from jsonschema import Draft202012Validator
from jsonschema.exceptions import ValidationError

from .prepare import build, utc
from .validation import HERE, read, validate


def prepare(snapshot, digest, policy, workspace, manifest, bindings, decisions, previous, *,
            registered=(), scheduled_at=None, fetch_banner=None):
    Draft202012Validator(read(HERE / "policy.schema.json")).validate(policy)
    if snapshot["schemaVersion"] != 2 or snapshot["source"] != policy["source"]:
        raise ValueError("Expected ticketbox.vn crawl schema 2")
    if previous and previous["inputSha256"] != digest:
        raise ValueError("Replay requires identical input")
    old = {e["sourceId"]: e for e in previous.get("events", [])}
    layouts = {m["showClientId"]: m for m in previous.get("showMaps", [])}
    assets = {a["sourceUrl"]: a for a in manifest["assets"]}
    stamp = utc(scheduled_at or decisions.get("asOf") or previous.get("asOf") or snapshot["crawledAt"])
    now = datetime.fromisoformat(stamp.replace("Z", "+00:00"))
    target = dict(currency="USD", mode="Offline", exchangeRateVndPerUsd=str(policy["exchangeRateVndPerUsd"]))
    bundle = dict(schemaVersion=1, inputSha256=digest, datasetId=digest[:16], source=policy["source"],
                  asOf=stamp, target=target, requireOfflineMaps=True, events=[], showMaps=[],
                  organizations=[], venues=[], assets=[], blockers=[dict(code="catalog_media_upload_pending")])
    candidates, excluded, proposals = [], {}, []
    imported = set(map(str, decisions.get("imported", []))).union(registered)
    counts = Counter(str(e.get("sourceId")) for e in snapshot["events"])
    for raw in snapshot["events"]:
        source = str(raw.get("sourceId"))
        if counts[source] > 1 or not source.isdigit() or (scheduled_at and (
                not source.isascii() or len(source) > 20 or source.startswith("0"))):
            excluded[source] = "duplicate_or_invalid_source"
            continue
        if source in imported:
            excluded[source] = "already_imported"
            continue
        if (old and source not in old) or ("include" in decisions and source not in decisions["include"]):
            excluded[source] = "outside_selection"
            continue
        prior = old.get(source, {})
        choice = decisions.get("events", {}).get(source, {})
        if prior:
            mapped = any(t["salesMode"] == "Mapped" for s in prior["shows"] for t in s["tickets"])
            choice = dict(category=prior["categorySlugs"][0], organizer=prior["targetOrganizerKey"],
                          mode="mappedSeat" if prior["draftOnly"] else "mappedGA" if mapped else "generalAdmission")
        try:
            item = build(raw, choice, bindings["organizations"], assets, target, policy, now, prior, layouts,
                         defer_banner=fetch_banner is not None)
            event, org, venue, maps, used = item
            if scheduled_at and any(datetime.fromisoformat(t["saleEndAt"].replace("Z", "+00:00")) <= now
                                    for show in event["shows"] for t in show["tickets"]):
                raise ValueError("expired_sale")
            candidates.append(item)
        except (KeyError, TypeError, ValueError, AttributeError, OverflowError) as exc:
            excluded[source] = str(exc) if isinstance(exc, ValueError) else "invalid_source_fields"
    selected = Counter()
    limit = policy["limit"]
    while candidates and len(bundle["events"]) < limit:
        def priority(item):
            e = item[0]
            mode = e["mapMode"]
            deficit = policy["preferredDistribution"][mode]*limit/100 - selected[mode]
            return (-deficit, -len(e["shows"]) if mode == "mappedSeat" else 0, e["sourceId"])
        item = min(candidates, key=priority)
        candidates.remove(item)
        event, org, venue, maps, used = item
        if fetch_banner:
            banner = used[0]
            try:
                if banner not in assets:
                    assets[banner] = fetch_banner(banner)
                event["bannerAssetKey"] = assets[banner]["assetKey"]
            except ValueError as exc:
                excluded[event["sourceId"]] = str(exc)
                continue
        try:
            single = dict(bundle, events=[event], organizations=[org], venues=[venue],
                          assets=[assets[u] for u in used], showMaps=maps)
            check = validate(single, policy, workspace)
        except (KeyError, TypeError, ValueError, AttributeError, OverflowError):
            excluded[event["sourceId"]] = "invalid_source_fields"
            continue
        if not check["valid"]:
            excluded[event["sourceId"]] = check["errors"][0]["code"]
            continue
        selected[event["mapMode"]] += 1
        bundle["events"].append(event)
        (proposals if event["draftOnly"] else bundle["showMaps"]).extend(maps)
        for field, values in (("organizations", [org]), ("venues", [venue]), ("assets", [assets[u] for u in used])):
            for value in values:
                if value not in bundle[field]:
                    bundle[field].append(value)
    for item in candidates:
        excluded[item[0]["sourceId"]] = "batch_limit"
    result = validate(bundle, policy, workspace)
    result.update(exclusions=excluded, distribution=dict(selected), proposalCount=len(proposals),
                  selectedCount=len(bundle["events"]),
                  crawlComplete=snapshot.get("complete") is True and not snapshot.get("errors"))
    return bundle, proposals, result


def add_options(parser, *, require_out=True):
    parser.add_argument("snapshot", type=Path)
    for name in ("workspace", "bindings", "out", "decisions", "previous", "manifest", "policy"):
        parser.add_argument("--"+name, type=Path, required=name in ("workspace", "bindings")
                            or (name == "out" and require_out))
    parser.add_argument("--limit", type=int)


def prepare_files(args, *, registered=(), scheduled_at=None, fetch_banner=None):
    digest = hashlib.sha256(args.snapshot.read_bytes()).hexdigest()
    policy = read(args.policy or HERE / "policy.json")
    if args.limit is not None:
        if not 1 <= args.limit <= policy["limit"]:
            raise ValueError("Limit must be positive and within policy")
        policy["limit"] = args.limit
    bundle, proposals, report = prepare(
        read(args.snapshot), digest, policy, args.workspace,
        {"assets": []} if fetch_banner else read(args.manifest or args.workspace / "06-asset-manifest.json"),
        read(args.bindings), read(args.decisions) if args.decisions else {},
        read(args.previous) if args.previous else {}, registered=registered, scheduled_at=scheduled_at,
        fetch_banner=fetch_banner)
    args.out.mkdir(parents=True, exist_ok=False)
    outputs = {"report": report}
    if report["valid"]:
        outputs.update(bundle=bundle, proposals=proposals)
    for name, data in outputs.items():
        (args.out / (name+".json")).write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf8")
    return bundle, proposals, report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    add_options(parser)
    args = parser.parse_args()
    try:
        _, _, report = prepare_files(args)
        print(report.get("summary", report["errors"][:2]), report["distribution"],
              Counter(report["exclusions"].values()))
        return 0 if report["valid"] else 1
    except (ValueError, OSError, KeyError, TypeError, ValidationError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    raise SystemExit(main())
