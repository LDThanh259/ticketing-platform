"""Prepare or execute a Ticketbox API import. Offline dry run by default."""
import argparse
import hashlib
import json
import re
import sys
import time
from pathlib import Path
from tempfile import NamedTemporaryFile
from uuid import UUID

from .p4_api import Api, ImportFailure, RequestFailure, digest, require
from .p4_contracts import (MODES, check_event, check_inventory, check_show, check_time,
                           fields, map_snapshot, registration)
from .validation import HERE, read, validate

CAT = "/api/catalog"
EVENTS = CAT + "/events"


def write_file(path, content):
    with NamedTemporaryFile(dir=path.parent, delete=False, mode="w", encoding="utf8") as tmp:
        temp = Path(tmp.name)
    try:
        temp.write_text(content, encoding="utf8")
        temp.replace(path)
    finally:
        temp.unlink(missing_ok=True)


def same_resolved(stored, expected, event):
    """Older registrations kept the untruncated description; accept only that difference."""
    if stored == expected:
        return True
    return (isinstance(stored, dict) and stored.get("description") == event["description"]
            and dict(stored, description=None) == dict(expected, description=None))


def load_sources(path, bundle):
    require(hashlib.sha256(path.read_bytes()).hexdigest() == bundle["inputSha256"],
            "Snapshot hash differs from P1 input")
    snapshot = read(path)
    require(snapshot["source"] == bundle["source"] and snapshot["schemaVersion"] == 2,
            "Unexpected crawl format")
    ids = {e["sourceId"] for e in bundle["events"]}
    selected = [e for e in snapshot["events"] if str(e.get("sourceId")) in ids]
    sources = {str(e["sourceId"]): e for e in selected}
    require(sources.keys() == ids and len(selected) == len(ids), "Missing or duplicate crawl source")
    return sources


class Runner:
    def __init__(self, bundle, report, workspace, api, state_path, publish, attempts):
        self.bundle = bundle
        self.report = report
        self.workspace = workspace
        self.api = api
        self.path = state_path
        self.publish = publish
        self.attempts = attempts
        self.orgs = {o["organizerKey"]: o for o in bundle["organizations"]}
        self.venues = {v["venueClientId"]: v for v in bundle["venues"]}
        self.assets = {a["assetKey"]: a for a in bundle["assets"]}
        self.layouts = {m["showClientId"]: m for m in bundle["showMaps"]}
        self.reviews = {x["sourceId"]: x["reasons"] for x in report["needsReview"]}
        self.state = dict(bundleSha256=digest(bundle), datasetId=bundle["datasetId"],
                          origin=api.origin if api else None, events={})

    def save(self):
        write_file(self.path, json.dumps(self.state, indent=2) + "\n")

    def load_checkpoint(self):
        saved = read(self.path)
        require(isinstance(saved, dict) and all(saved.get(k) == self.state[k]
                for k in ("origin", "bundleSha256", "datasetId")),
                "Checkpoint belongs to a different bundle or API")
        entries = saved.get("events")
        events = self.bundle["events"]
        require(isinstance(entries, dict) and entries.keys() == {e["sourceId"] for e in events}
                and all(isinstance(e, dict) and isinstance(e.get("media"), dict) for e in entries.values())
                and all(entries[e["sourceId"]].get("clientId") == e["clientId"] for e in events),
                "Invalid checkpoint events")
        return saved

    def run(self, sources, execute, *, verify_only=False):
        events = self.bundle["events"]
        ids = [e["sourceId"] for e in events]
        require(all(re.fullmatch(r"[1-9][0-9]{0,19}", source) for source in ids),
                "Invalid Ticketbox source ID")
        if verify_only:
            require(not execute and not self.publish and self.api and sources,
                    "Verification requires --base-url and --snapshot and cannot write")
        elif execute:
            require(self.api and sources, "Execution requires --base-url and --snapshot")
            require(all(b.get("code") == "catalog_media_upload_pending" for b in self.report["blockers"]),
                    "Unresolved bundle blockers")
            if self.path.exists():
                self.state = self.load_checkpoint()
        registered = self.api.call(CAT + "/imports/sources/lookup", ids) if self.api else []
        require(isinstance(registered, list) and set(registered) <= set(ids), "Invalid source lookup")
        registrations = {}
        for event in events:
            source = event["sourceId"]
            if sources:
                registrations[source] = registration(self.bundle["datasetId"], sources[source], event, self.layouts)
            if not execute and not verify_only:
                self.state["events"][source] = dict(clientId=event["clientId"], draftOnly=event["draftOnly"],
                    registered=source in registered if self.api else None, needsReview=self.reviews.get(source, []),
                    inventoryVerified=False)
        if not execute and not verify_only:
            runtime_issues = self.runtime_issues(events)
            for source, issues in runtime_issues.items():
                self.state["events"][source]["runtimeIssues"] = issues
            if getattr(self.api, "as_admin", False) is True:
                for binding in self.orgs.values():
                    require(binding.get("organizationId") and binding.get("ownerUserId"), "Missing owner binding")
                    self.api.bind(binding["organizationId"], binding["ownerUserId"])
                self.state["checkedOrganizations"] = len(self.orgs)
            return dict(self.state, dryRun=True, snapshotChecked=bool(sources), summary=self.report["summary"],
                        blockers=self.report["blockers"])
        active = []
        owners = {}
        for event in events:
            source = event["sourceId"]
            entry = self.state["events"].setdefault(source, dict(clientId=event["clientId"], media={},
                                                      status="pending", inventoryVerified=False))
            require(entry["clientId"] == event["clientId"], "Checkpoint event ID mismatch")
            require(source in registered or not entry.get("draftCreated"), "Registered source disappeared")
            binding = self.orgs[event["targetOrganizerKey"]]
            org, owner = binding["organizationId"], binding["ownerUserId"]
            require(event["targetOwnerUserId"] == owner, "Conflicting organizer binding")
            require(owners.setdefault(org, owner) == owner, "Multiple owners for one organization")
            active.append((event, org, entry))
        for org, owner in owners.items():
            self.api.bind(org, owner)
        if execute:
            # Include interrupted imports before the first write anywhere in the batch.
            # Complete sources can still be read back after their sale windows close.
            incomplete = []
            for event, org, _ in active:
                source = event["sourceId"]
                if source not in registered:
                    incomplete.append(event)
                    continue
                stored = self.api.call(
                    f"{EVENTS}/by-source?provider=ticketbox.vn&sourceId={source}", org=org, optional=True)
                if stored and stored["status"] == "partial":
                    incomplete.append(event)
            issues = self.runtime_issues(incomplete)
            require(not issues, "Batch preflight failed: " + "; ".join(
                f"{source}: {', '.join(reasons)}" for source, reasons in issues.items()))
        if execute:
            self.save()
        for event, org, entry in active:
            source = event["sourceId"]
            entry.update(inventoryVerified=False, status="pending", stage="source")
            for key in ("error", "needsReview", "showId"):
                entry.pop(key, None)
            try:
                entry["status"] = self.import_event(event, org, entry, registrations[source],
                                                    source in registered, verify_only)
            except (ImportFailure, KeyError, ValueError, TypeError, OSError) as exc:
                entry["status"] = "failed"
                entry["error"] = str(exc) if isinstance(exc, ImportFailure) else type(exc).__name__
                if execute:
                    raise ImportFailure(f"{source} at {entry.get('stage')}: {entry['error']}") from exc
            finally:
                if execute:
                    self.save()
        return self.state

    @staticmethod
    def runtime_issues(events):
        issues = {}
        for event in events:
            try:
                check_time(event)
            except ImportFailure as exc:
                issues[event["sourceId"]] = [str(exc)]
        return issues

    def import_event(self, event, org, entry, external, registered, verify_only=False):
        call = self.api.call
        eid, source = event["clientId"], event["sourceId"]
        owner = event["targetOwnerUserId"]
        mine = f"{EVENTS}/mine/{eid}"
        if verify_only and not registered:
            return "not_registered"
        previous = None
        partial = True
        if registered:
            stored = call(f"{EVENTS}/by-source?provider=ticketbox.vn&sourceId={source}", org=org, optional=True)
            if not entry.get("draftRequested") and (stored is None or stored["status"] == "unverified"
                    or stored["eventId"] != eid or stored["datasetId"] != external["datasetId"]):
                return "skip_registered"
            require(stored is not None, "Cannot resume the registered source")
            require(stored["eventId"] == eid and stored["organizationId"] == org
                    and stored["status"] in ("partial", "complete")
                    and all(stored[k] == external[k] for k in ("provider", "sourceId", "datasetId",
                            "payloadSha256", "entityManifest"))
                    and same_resolved(stored["resolvedPayload"], external["resolvedPayload"], event),
                    "Source registry mismatch")
            partial = stored["status"] == "partial"
            if verify_only and partial:
                return "partial"
            # A previous machine may have created this exact draft. Recover the
            # bound media from Catalog before retrying any upload or mutation.
            previous = call(mine, org=org)
            media = dict(banner=previous["bannerMediaId"])
            if event.get("organizerLogoAssetKey"):
                media["logo"] = previous["organizerLogoMediaId"]
            require(all(media.values()) and (not entry["media"] or entry["media"] == media),
                    "Media binding differs from checkpoint")
            check_event(previous, event, owner, media)
            entry.update(media=media, draftRequested=True, draftCreated=True)
            if not verify_only:
                self.save()
        if partial or (self.publish and previous["status"] in (0, 1) and source not in self.reviews):
            check_time(event)
            entry["stage"] = "media"
            for role, key in [("banner", event["bannerAssetKey"]), ("logo", event.get("organizerLogoAssetKey"))]:
                if key:
                    self.ensure_media(entry, role, self.assets[key], org, eid)
        if partial:
            if not registered:
                entry["stage"] = "venue"
                venue = self.venues[event["venueClientId"]]
                payload = fields(venue, "name province district ward addressDetail")
                saved = call(CAT + "/venues", dict(payload, clientId=venue["venueClientId"]), org)
                require(saved["id"] == venue["venueClientId"] and all(
                    (saved.get(k) or "").strip() == (v or "").strip() for k, v in payload.items()),
                    "Venue differs from bundle")
                entry.update(stage="draft", draftRequested=True)
                self.save()
                draft = fields(external["resolvedPayload"], "clientId title description categorySlugs organizerName organizerInfo startAt endAt currency")
                draft.update(mode=0, venueId=event["venueClientId"], bannerMediaId=entry["media"]["banner"],
                             organizerLogoMediaId=entry["media"].get("logo"), externalSource=external)
                previous = call(EVENTS, draft, org)
                check_event(previous, event, owner, entry["media"])
                entry["draftCreated"] = True
                self.save()
            require(previous["status"] == 0, "Partial source is no longer a draft")
            self.build_shows(event, org, entry, previous)
        entry["stage"] = "readback"
        current = call(mine, org=org) if partial else previous
        check_event(current, event, owner, entry["media"])
        self.verify_graph(event, org, current)
        if verify_only:
            if current["status"] in (0, 1):
                return "draft" if current["status"] == 0 else "pending_review"
            return self.verify_published(event, entry, current, save=False)
        if partial:
            entry["stage"] = "complete"
            completed = call(f"{EVENTS}/{eid}/source/complete", fields(external, "provider sourceId"), org)
            require(completed["status"] == "complete" and completed["eventId"] == eid, "Source incomplete")
            self.save()
        if current["status"] in (0, 1):
            entry["stage"] = "publish"
            if source in self.reviews or event["draftOnly"]:
                entry["needsReview"] = self.reviews.get(source, ["draft_only"])
                return "needs_review"
            if not self.publish:
                return "draft" if current["status"] == 0 else "pending_review"
            check_time(event)
            if current["status"] == 0:
                current = call(f"{EVENTS}/{eid}/submit", {}, org)
                require(current["id"] == eid, "Unexpected submit response")
            if current["status"] == 1:
                check_event(current, event, owner, entry["media"])
                self.verify_graph(event, org, current)
                require(current["updatedAt"], "Missing review version")
                current = call(f"{EVENTS}/{eid}/review", dict(approve=True, expectedUpdatedAt=current["updatedAt"]))
            check_event(current, event, owner, entry["media"])
            self.verify_graph(event, org, current)
        return self.verify_published(event, entry, current, save=True)

    def verify_published(self, event, entry, current, *, save):
        require(current["id"] == event["clientId"] and current["status"] == 2, "Event is not Published")
        entry["stage"] = "inventory"
        if save:
            self.save()
        plans = [p for p in self.report["expectedInventory"] if p["sourceId"] == event["sourceId"]]
        for attempt in range(self.attempts):
            try:
                check_inventory(self.api, event, plans)
                entry["inventoryVerified"] = True
                return "verified"
            except RequestFailure:
                raise
            except ImportFailure:
                if attempt + 1 == self.attempts:
                    raise
                time.sleep(2)

    def ensure_media(self, entry, role, asset, org, eid):
        media = entry.setdefault("media", {})
        if role not in media:
            media[role] = self.api.upload(self.workspace, asset, org)
            self.save()
        mid = str(UUID(media[role]))
        for attempt in range(self.attempts):
            item = self.api.call("/api/media/" + mid, org=org)
            require(item["id"] == mid and item["ownerModule"] == "Catalog" and item["kind"] == 0
                    and item["fileName"].split(".")[0] == asset["sha256"]
                    and item.get("ownerEntityId") in (None, eid), "Unexpected media ownership or type")
            if item["status"] == 3:
                return
            require(item["status"] in (0, 1, 2) and attempt + 1 < self.attempts, "Media is not Ready")
            time.sleep(2)

    def build_shows(self, event, org, entry, dto):
        eid = event["clientId"]
        call = self.api.call
        existing = {s["id"]: s for s in dto["shows"]}
        require(existing.keys() <= {s["clientId"] for s in event["shows"]}, "Unexpected show")
        for show in event["shows"]:
            sid = show["clientId"]
            path = CAT + "/shows/" + sid
            entry.update(stage="shows", showId=sid)
            saved = existing.get(sid) or call(f"{EVENTS}/{eid}/shows", fields(show, "clientId startAt endAt"), org)
            require(saved["id"] == sid and saved["eventId"] == eid, "Unexpected show ID")
            ids = {t["id"] for t in saved["ticketTypes"]}
            require(ids <= {t["clientId"] for t in show["tickets"]}, "Unexpected ticket")
            entry["stage"] = "tickets"
            revision = saved["configRevision"]
            for ticket in show["tickets"]:
                if ticket["clientId"] in ids:
                    continue
                payload = fields(ticket, "clientId name description capacity minPerOrder maxPerOrder saleStartAt saleEndAt")
                payload.update(salesMode=0, plannedCapacity=ticket["capacity"], price=ticket["price"])
                created = call(path + "/ticket-types", payload, org)
                require(created["id"] == ticket["clientId"] and created["showId"] == sid, "Unexpected ticket ID")
                revision += 1
            if event["draftOnly"]:
                continue
            entry["stage"] = "map"
            layout = self.layouts[sid]
            current_map = call(path + "/map/edit", org=org, optional=True)
            snapshot = map_snapshot(event["venueClientId"], layout)
            if current_map is not None:
                require(current_map["showId"] == sid and all(
                    current_map["map"].get(k) == v for k, v in snapshot.items()),
                    "Map snapshot mismatch " + sid)
            configured = False
            if current_map is not None and ids == {t["clientId"] for t in show["tickets"]}:
                check_show(saved, show, None)
                try:
                    check_show(saved, show, True)
                    configured = True
                except ImportFailure:
                    # Same map, but a prior editor save may have left tickets unconfigured.
                    pass
            if not configured:
                assignments = [dict(ticketTypeId=t["clientId"], salesMode=MODES[t["salesMode"]],
                                    sectionId=t["seatMapSectionId"], overrideCapacity=t["capacity"])
                               for t in show["tickets"]]
                result = call(path + "/configuration", dict(expectedShowRevision=revision,
                    idempotencyKey=layout["mapVersionClientId"], mapSnapshot=snapshot,
                    ticketAssignments=assignments), org)
                require(result["showId"] == sid and result["configRevision"] == revision + 1,
                        "Unexpected configuration revision")
            self.save()

    def verify_graph(self, event, org, dto):
        shows = {s["id"]: s for s in dto["shows"]}
        require(len(shows) == len(dto["shows"]) == len(event["shows"]), "Show count mismatch")
        for show in event["shows"]:
            sid = show["clientId"]
            check_show(shows[sid], show, not event["draftOnly"])
            if not event["draftOnly"]:
                saved = self.api.call(f"{CAT}/shows/{sid}/map/edit", org=org)
                snapshot = map_snapshot(event["venueClientId"], self.layouts[sid])
                require(saved["showId"] == sid and all(saved["map"].get(k) == v for k, v in snapshot.items()),
                        "Map snapshot mismatch " + sid)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", type=Path)
    for name in ("workspace", "state", "snapshot"):
        parser.add_argument("--" + name, type=Path)
    parser.add_argument("--base-url")
    parser.add_argument("--execute", action="store_true")
    parser.add_argument("--ack-publish", action="store_true")
    parser.add_argument("--attempts", type=int, default=10)
    args = parser.parse_args(argv)
    try:
        require(1 <= args.attempts <= 60, "Expected 1 to 60 polling attempts")
        require(not args.ack_publish or args.execute, "Publish requires --execute")
        bundle = read(args.bundle)
        workspace = args.workspace or args.bundle.parent
        report = validate(bundle, read(HERE / "policy.json"), workspace)
        if not report["valid"]:
            print(json.dumps(report, indent=2))
            return 2
        path = args.state or args.bundle.with_name("p4-state.json")
        require(all(path.resolve() != p.resolve() for p in (args.bundle, args.snapshot) if p),
                "Checkpoint must be separate from the input files")
        sources = load_sources(args.snapshot, bundle) if args.snapshot else None
        api = Api(args.base_url) if args.base_url else None
        runner = Runner(bundle, report, workspace, api, path, args.ack_publish, args.attempts)
        result = runner.run(sources, args.execute)
        print(json.dumps(result, indent=2))
        if args.ack_publish and any(e["status"] not in ("verified", "skip_registered")
                                    for e in result["events"].values()):
            return 4
        return 0
    except ImportFailure as exc:
        print(str(exc), file=sys.stderr)
        return 3
    except (OSError, ValueError, KeyError, TypeError) as exc:
        print("Invalid input or checkpoint:", type(exc).__name__, file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
