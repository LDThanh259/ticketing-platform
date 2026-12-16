"""Apply explicitly approved show designs without rewriting the original import registry."""
from copy import deepcopy
from uuid import UUID, uuid5

from .audit import configuration_issues
from .p4_api import ImportFailure, digest, require
from .p4_contracts import check_event, check_show, map_snapshot, registration
from .validation import validate


def approved_bundle(bundle, decisions, policy, workspace):
    require(decisions.get("schemaVersion") == 1 and decisions.get("approved") is True
            and decisions.get("bundleSha256") == digest(bundle)
            and bool(decisions.get("approvedBy")) and bool(decisions.get("approvedAt"))
            and bool(decisions.get("rationale")), "Missing approval or different bundle")
    effective = deepcopy(bundle)
    selected = decisions["plans"]
    require(isinstance(selected, list) and selected, "No approved plans")
    indexed = {p["showId"]: p for p in selected}
    require(len(indexed) == len(selected), "Duplicate approved show")
    events = []
    for event in effective["events"]:
        chosen = [s for s in event["shows"] if s["clientId"] in indexed]
        if not chosen:
            continue
        require(len(chosen) == len(event["shows"]), "Approve every show of the selected event")
        require(event["draftOnly"], "Use configuration approval only for draft-only events")
        events.append(event)
        event.update(draftOnly=False, mapStatus="Approved")
        for show in chosen:
            sid = show["clientId"]
            plan = indexed.pop(sid)
            require(plan["eventId"] == event["clientId"]
                    and plan["snapshot"]["venueId"] == event["venueClientId"], "Plan scope mismatch")
            bindings = {b["ticketTypeId"]: b["sectionId"] for b in plan["bindings"]}
            sections = {s["id"]: s for s in plan["snapshot"]["sections"]}
            require(len(bindings) == len(plan["bindings"]) == len(show["tickets"])
                    and bindings.keys() == {t["clientId"] for t in show["tickets"]}
                    and len(sections) == len(plan["snapshot"]["sections"])
                    and set(bindings.values()) <= sections.keys(), "Incomplete plan bindings")
            for ticket in show["tickets"]:
                section = sections[bindings[ticket["clientId"]]]
                seats = [s["id"] for r in section["rows"] for s in r["seats"] if s["isActive"]]
                capacity = len(seats) if section["type"] == 1 else section["gaCapacity"]
                require(ticket["capacity"] == capacity and section["name"] == ticket["name"],
                        "Approved capacity or ticket name differs from bundle")
                ticket.update(salesMode="Mapped", seatMapSectionId=section["id"],
                              seatDefinitionIds=seats, capacitySource="Approved")
            effective["showMaps"].append(dict(
                eventSourceId=event["sourceId"], eventClientId=event["clientId"],
                showSourceKey=show["sourceKey"], showClientId=sid,
                mapVersionClientId=str(uuid5(UUID(sid), digest(plan))),
                mapRequest=dict(sections=plan["snapshot"]["sections"],
                                mapImageUrl=plan["snapshot"].get("mapImageUrl"),
                                mapImageRotation=plan["snapshot"].get("mapImageRotation", 0))))
    require(not indexed and events, "Unknown show in approval")
    policy = deepcopy(policy)
    approved = {e["sourceId"] for e in events}
    policy["proposalOnly"] = [s for s in policy["proposalOnly"] if s not in approved]
    report = validate(effective, policy, workspace)
    require(report["valid"], "Invalid approved configuration: " + str(report["errors"]))
    return effective, report, approved


def configure(bundle, effective, approved, sources, api, execute):
    orgs = {o["organizerKey"]: o for o in bundle["organizations"]}
    layouts = {m["showClientId"]: m for m in effective["showMaps"]}
    original_maps = {m["showClientId"]: m for m in bundle["showMaps"]}
    originals = {e["sourceId"]: e for e in bundle["events"]}
    selected = [e for e in effective["events"] if e["sourceId"] in approved]
    pending = []
    def inspect():
        result = []
        for event in selected:
            org = orgs[event["targetOrganizerKey"]]["organizationId"]
            api.bind(org, event["targetOwnerUserId"])
            source = event["sourceId"]
            external = registration(bundle["datasetId"], sources[source], originals[source], original_maps)
            stored = api.call(f"/api/catalog/events/by-source?provider=ticketbox.vn&sourceId={source}", org=org)
            require(stored["eventId"] == event["clientId"] and stored["organizationId"] == org
                    and stored["status"] == "complete" and all(stored[k] == external[k] for k in
                        ("provider", "sourceId", "datasetId", "payloadSha256", "resolvedPayload", "entityManifest")),
                    "Source registry mismatch")
            current = api.call("/api/catalog/events/mine/" + event["clientId"], org=org)
            require(current["status"] == 0, "Only Draft events can be configured")
            check_event(current, event, event["targetOwnerUserId"],
                        dict(banner=current["bannerMediaId"], logo=current.get("organizerLogoMediaId")))
            shows = {s["id"]: s for s in current["shows"]}
            require(len(shows) == len(current["shows"]) == len(event["shows"]), "Show count mismatch")
            for show in event["shows"]:
                sid, live = show["clientId"], shows[show["clientId"]]
                require(live["status"] == 0, "Only scheduled shows can be configured")
                layout = layouts[sid]
                snapshot = map_snapshot(event["venueClientId"], layout)
                check_show(live, show, None)
                saved = api.call(f"/api/catalog/shows/{sid}/map/edit", org=org, optional=True)
                if saved:
                    require(saved["showId"] == sid and all(saved["map"].get(k) == v for k, v in snapshot.items()),
                            "Different map exists, review it before configuring")
                    try:
                        check_show(live, show, True)
                        require(not configuration_issues(live, saved["map"]), "Invalid live configuration")
                        result.append(dict(sourceId=source, showId=sid, status="configured",
                                           seats=sum(len(t["seatDefinitionIds"]) for t in show["tickets"])))
                        continue
                    except ImportFailure:
                        pass
                pending.append((org, sid, dict(expectedShowRevision=live["configRevision"],
                    idempotencyKey=layout["mapVersionClientId"], mapSnapshot=snapshot,
                    ticketAssignments=[dict(ticketTypeId=t["clientId"], salesMode=2,
                                            sectionId=t["seatMapSectionId"]) for t in show["tickets"]])))
                result.append(dict(sourceId=source, showId=sid, status="pending"))
        return result
    result = inspect()  # Check every selected event before the first write.
    if execute:
        for org, sid, payload in pending:
            api.call(f"/api/catalog/shows/{sid}/configuration", payload, org)
        pending.clear()
        result = inspect()
        require(not pending, "Missing configurations after save")
    return dict(command="configure", dryRun=not execute, events=len(selected), shows=result)
