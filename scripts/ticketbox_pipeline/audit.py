"""Read the live state of every source, including drafts awaiting configuration."""
from collections import Counter
from datetime import datetime, timezone

from .p4_api import ImportFailure, digest, require
from .p4_contracts import check_event, check_inventory, check_show, map_snapshot, registration
from .p4_runner import Runner


def configuration_issues(show, snapshot):
    issues = []
    tickets = [t for t in show["ticketTypes"] if t["status"] != 3]
    if not tickets:
        issues.append("No active ticket types")
    if snapshot is None:
        issues.append("Missing show map")
    sections = {s["id"]: s for s in snapshot["sections"]} if snapshot else {}
    used_sections, used_seats = set(), set()
    for ticket in tickets:
        label = ticket["name"]
        mode, section_id = ticket["salesMode"], ticket.get("seatMapSectionId")
        seats = ticket.get("seatDefinitionIds") or []
        if mode == 0:
            issues.append(f"{label}: Unconfigured")
        elif mode == 1:
            if ticket["capacity"] <= 0 or section_id or seats:
                issues.append(f"{label}: invalid GA configuration")
        elif mode == 2:
            section = sections.get(section_id)
            if section is None:
                issues.append(f"{label}: missing map section")
                continue
            if section_id in used_sections:
                issues.append(f"{label}: section shared by ticket types")
            used_sections.add(section_id)
            if section["type"] == 1:
                active = {s["id"] for r in section["rows"] for s in r["seats"] if s["isActive"]}
                if (not seats or len(seats) != len(set(seats)) or len(seats) != ticket["capacity"]
                        or not set(seats) <= active or used_seats.intersection(seats)):
                    issues.append(f"{label}: seated capacity or allocation mismatch")
                used_seats.update(seats)
            elif (ticket["capacity"] <= 0 or seats or
                  (section.get("gaCapacity") and ticket["capacity"] > section["gaCapacity"])):
                issues.append(f"{label}: mapped GA capacity or allocation mismatch")
        else:
            issues.append(f"{label}: unknown sales mode")
    return issues


def audit(bundle, report, sources, api, effective=None):
    ids = [e["sourceId"] for e in bundle["events"]]
    registered = api.call("/api/catalog/imports/sources/lookup", ids)
    require(isinstance(registered, list) and set(registered) <= set(ids), "Invalid source lookup")
    orgs = {o["organizerKey"]: o for o in bundle["organizations"]}
    layouts = {m["showClientId"]: m for m in bundle["showMaps"]}
    reviews = {r["sourceId"]: r["reasons"] for r in report["needsReview"]}
    expected_events = {e["sourceId"]: e for e in (effective or bundle)["events"]}
    expected_layouts = {m["showClientId"]: m for m in (effective or bundle)["showMaps"]}
    result = dict(command="audit", origin=api.origin, datasetId=bundle["datasetId"],
                  bundleSha256=digest(bundle), checkedAt=datetime.now(timezone.utc).isoformat(), events={})
    for event in bundle["events"]:
        source, eid = event["sourceId"], event["clientId"]
        entry = dict(clientId=eid, title=event["title"], registered=source in registered,
                     configurationReady=False, readyToSubmit=False, inventoryVerified=False,
                     reviewReasons=reviews.get(source, []), runtimeIssues=[], bundleIssues=[], shows=[])
        result["events"][source] = entry
        try:
            if source not in registered:
                entry["status"] = "not_registered"
                continue
            binding = orgs[event["targetOrganizerKey"]]
            org, owner = binding["organizationId"], binding["ownerUserId"]
            require(owner == event["targetOwnerUserId"], "Conflicting organizer binding")
            api.bind(org, owner)
            stored = api.call(f"/api/catalog/events/by-source?provider=ticketbox.vn&sourceId={source}", org=org)
            require(stored["eventId"] == eid and stored["organizationId"] == org
                    and stored["datasetId"] == bundle["datasetId"], "Source belongs to another import")
            current = api.call("/api/catalog/events/mine/" + eid, org=org)
            entry["eventStatus"] = current["status"]
            external = registration(bundle["datasetId"], sources[source], event, layouts)
            if any(stored.get(k) != external[k] for k in
                   ("provider", "sourceId", "payloadSha256", "resolvedPayload", "entityManifest")):
                entry["bundleIssues"].append("Source registry mismatch")
            if stored["status"] != "complete":
                entry["bundleIssues"].append("Source import incomplete")
            try:
                media = dict(banner=current["bannerMediaId"])
                if event.get("organizerLogoAssetKey"):
                    media["logo"] = current["organizerLogoMediaId"]
                check_event(current, event, owner, media)
            except ImportFailure as exc:
                entry["bundleIssues"].append(str(exc))
            actual_shows = {s["id"]: s for s in current["shows"]}
            if len(actual_shows) != len(current["shows"]) or actual_shows.keys() != {
                    s["clientId"] for s in event["shows"]}:
                entry["bundleIssues"].append("Show count or identity mismatch")
            # Inspect every live show, even if it is absent from the original bundle.
            expected_event = expected_events[source]
            expected_shows = {s["clientId"]: s for s in expected_event["shows"]}
            for sid, show in actual_shows.items():
                saved = api.call(f"/api/catalog/shows/{sid}/map/edit", org=org, optional=True)
                require(saved is None or saved["showId"] == sid, "Map identity mismatch")
                snapshot = saved["map"] if saved else None
                issues = configuration_issues(show, snapshot)
                modes = Counter(t["salesMode"] for t in show["ticketTypes"])
                info = dict(showId=sid, startAt=show["startAt"], configRevision=show["configRevision"],
                            tickets=len(show["ticketTypes"]), unconfiguredTickets=modes[0],
                            mappedTickets=modes[2], seats=sum(len(t.get("seatDefinitionIds") or [])
                                                             for t in show["ticketTypes"]),
                            hasMap=snapshot is not None, configurationReady=not issues, issues=issues)
                entry["shows"].append(info)
                expected = expected_shows.get(sid)
                if expected is None:
                    continue
                try:
                    check_show(show, expected, not expected_event["draftOnly"])
                    if not expected_event["draftOnly"]:
                        expected_map = map_snapshot(event["venueClientId"], expected_layouts[sid])
                        require(snapshot is not None and all(
                            snapshot.get(k) == v for k, v in expected_map.items()),
                            "Map snapshot mismatch " + sid)
                except ImportFailure as exc:
                    entry["bundleIssues"].append(str(exc))
            if current["status"] in (0, 1):
                entry["runtimeIssues"] = Runner.runtime_issues([event]).get(source, [])
            entry["configurationReady"] = bool(entry["shows"]) and all(
                s["configurationReady"] for s in entry["shows"])
            entry["readyToSubmit"] = (current["status"] == 0 and entry["configurationReady"]
                                     and not any(entry[k] for k in
                                                 ("reviewReasons", "runtimeIssues", "bundleIssues")))
            entry["status"] = {0: "draft", 1: "pending_review", 2: "published",
                               3: "completed", 4: "cancelled"}.get(current["status"], "unknown")
            if current["status"] == 2 and not entry["bundleIssues"] and not expected_event["draftOnly"]:
                plans = [p for p in report["expectedInventory"] if p["sourceId"] == source]
                check_inventory(api, expected_event, plans)
                entry["inventoryVerified"] = True
        except (ImportFailure, KeyError, TypeError, ValueError) as exc:
            entry.update(status="failed", readyToSubmit=False,
                         error=str(exc) if isinstance(exc, ImportFailure) else "Invalid API response")
    entries = list(result["events"].values())
    shows = [s for e in entries for s in e["shows"]]
    result["summary"] = dict(
        events=len(entries), statuses=dict(Counter(e["status"] for e in entries)), shows=len(shows),
        tickets=sum(s["tickets"] for s in shows), maps=sum(s["hasMap"] for s in shows),
        seats=sum(s["seats"] for s in shows), unconfiguredTickets=sum(s["unconfiguredTickets"] for s in shows),
        configurationReadyEvents=sum(e["configurationReady"] for e in entries),
        readyToSubmitEvents=sum(e["readyToSubmit"] for e in entries),
        eventsWithBundleDrift=sum(bool(e["bundleIssues"]) for e in entries),
        eventsWithExpiredWindows=sum(bool(e["runtimeIssues"]) for e in entries),
        verifiedEvents=sum(e["inventoryVerified"] for e in entries))
    return result
