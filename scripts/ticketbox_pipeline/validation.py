"""Offline validation only. Never authorizes publication."""
import json
import math
from datetime import datetime
from decimal import Decimal, ROUND_HALF_UP
from pathlib import Path

from jsonschema import Draft202012Validator

from .graph import validate_bundle

HERE = Path(__file__).parent
VERIFIED = {"Approved", "SourceVerified"}


def _unique_keys(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate JSON field")
        result[key] = value
    return result


def _finite_number(value):
    number = float(value)
    if not math.isfinite(number):
        raise ValueError("Non-finite JSON number")
    return number


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=_unique_keys,
                      parse_constant=_finite_number, parse_float=_finite_number)


def validate(bundle, policy, workspace):
    errors = []
    report = {"valid": False, "inventoryVerified": False, "errors": errors}
    for name, data in [("policy", policy), ("bundle", bundle)]:
        validator = Draft202012Validator(read(HERE / f"{name}.schema.json"))
        for error in validator.iter_errors(data):
            errors.append({"code": name + "_schema", "path": error.json_path,
                           "rule": error.validator, "expected": error.validator_value})
    if errors:
        return report

    def fail(code, **context):
        errors.append({"code": code, **context})

    if sum(policy["preferredDistribution"].values()) != 100:
        fail("distribution_total_invalid")
    if len(bundle["events"]) > policy["limit"]:
        fail("batch_limit_exceeded")
    rate = policy["exchangeRateVndPerUsd"]
    if bundle["target"]["exchangeRateVndPerUsd"] != str(rate):
        fail("exchange_rate_mismatch")
    errors.extend(validate_bundle(bundle, workspace))
    if errors:
        return report

    def index(items, field):
        indexed = {item[field]: item for item in items}
        if len(indexed) != len(items):
            fail("duplicate_key", field=field)
        return indexed

    index(bundle["events"], "sourceId")
    index(bundle["events"], "sourceKey")
    orgs = index(bundle["organizations"], "organizerKey")
    shows = [s for e in bundle["events"] for s in e["shows"]]
    index(shows, "sourceKey")
    maps = index(bundle["showMaps"], "showClientId")
    plans = []
    reviews = []
    try:
        as_of = datetime.fromisoformat(bundle["asOf"].replace("Z", "+00:00"))
        if not as_of.tzinfo:
            raise ValueError
    except ValueError:
        fail("invalid_as_of")
        return report

    for event in bundle["events"]:
        source = event["sourceId"]
        if event["sourceKey"] != "ticketbox.vn:" + source:
            fail("event_source_mismatch", event=source)
        draft = event["draftOnly"]
        reasons = set()
        if draft:
            reasons.add("draft_only")
        if source in policy["proposalOnly"] or event.get("mapStatus") == "Proposal":
            reasons.add("proposal")
            if not draft:
                fail("proposal_requires_draft", event=source)
        if policy["environment"] == "production" and event.get("mapStatus") not in VERIFIED:
            reasons.add("map_unverified")
        if orgs[event["targetOrganizerKey"]]["externalKey"] != event["targetOrganizationExternalKey"]:
            fail("organization_key_mismatch", event=source)
        if event["exchangeRateVndPerUsd"] != str(rate):
            fail("event_rate_mismatch", event=source)

        for show in event["shows"]:
            sid = show["clientId"]
            if not show["sourceKey"].startswith(source + ":"):
                fail("show_source_mismatch", show=sid)
            layout = maps.get(sid)
            if layout and (layout["eventSourceId"] != source or layout["showSourceKey"] != show["sourceKey"]):
                fail("map_source_mismatch", show=sid)
            if datetime.fromisoformat(show["endAt"].replace("Z", "+00:00")) <= as_of:
                fail("expired_show", show=sid)
            sections = {s["id"]: s for s in layout["mapRequest"]["sections"]} if layout else {}
            for ticket in show["tickets"]:
                tid = ticket["clientId"]
                if not ticket["ticketSourceKey"].startswith(show["sourceKey"] + ":"):
                    fail("ticket_source_mismatch", ticket=tid)
                price = (Decimal(ticket["sourcePriceVnd"]) / rate).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)
                if price != Decimal(ticket["price"]):
                    fail("price_mismatch", ticket=tid)
                if policy["environment"] == "production" and ticket.get("capacitySource") not in VERIFIED:
                    reasons.add("capacity_unverified")
                if draft:
                    continue
                section = sections.get(ticket["seatMapSectionId"])
                seated = section is not None and section["type"] == 1
                plans.append({"sourceId": source, "showClientId": sid, "ticketClientId": tid,
                              "kind": "units" if seated else "bucket", "capacity": ticket["capacity"],
                              "sectionId": ticket["seatMapSectionId"], "seatIds": ticket["seatDefinitionIds"]})
        if reasons:
            reviews.append({"sourceId": source, "reasons": sorted(reasons)})
    if errors:
        return report
    report.update(valid=True, needsReview=reviews, blockers=bundle.get("blockers", []),
                  pendingChecks=["sourceRegistry", "ownership", "mediaReady", "inventory"],
                  summary={"events": len(bundle["events"]), "shows": len(shows), "maps": len(maps),
                           "tickets": sum(len(s["tickets"]) for s in shows),
                           "draftOnly": sum(e["draftOnly"] for e in bundle["events"]),
                           "expectedBuckets": sum(p["kind"] == "bucket" for p in plans),
                           "expectedUnits": sum(len(p["seatIds"]) for p in plans)},
                  expectedInventory=plans)
    return report
