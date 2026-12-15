"""Check prepared data against source identity, money, time, map, and asset rules."""

from __future__ import annotations

import hashlib
import json
from datetime import datetime
from decimal import Decimal
from pathlib import Path
from uuid import UUID


def validate_bundle(bundle: dict, workspace: Path) -> list[dict]:
    errors = []
    def fail(code, **details):
        errors.append({"code": code, **details})
    def time(value):
        try:
            parsed = datetime.fromisoformat(str(value).replace("Z", "+00:00"))
            return parsed if parsed.tzinfo else None
        except (ValueError, TypeError):
            return None
    def length(value):
        return len(str(value or "").encode("utf-16-le")) // 2

    ids = set()
    def identity(value, context):
        try:
            if not UUID(str(value)).int:
                fail("empty_uuid", context=context)
        except (ValueError, TypeError):
            fail("invalid_uuid", context=context, value=value)
        if value in ids:
            fail("reused_entity_id", context=context, value=value)
        ids.add(value)

    organizations = {org["organizerKey"] for org in bundle.get("organizations", [])}
    venues = {venue["venueClientId"]: venue for venue in bundle.get("venues", [])}
    assets = {asset["assetKey"]: asset for asset in bundle.get("assets", [])}
    for asset in bundle["assets"]:
        if asset["assetKey"] != "sha256:" + asset["sha256"]:
            fail("asset_key_mismatch", asset=asset["assetKey"])
        if Path(asset["localPath"]).anchor:
            fail("local_asset_path_invalid", path=asset["localPath"])
            continue
        path = (workspace / asset["localPath"]).resolve()
        if not path.is_relative_to(workspace.resolve()) or not path.is_file():
            fail("local_asset_path_invalid", path=asset["localPath"])
        elif hashlib.sha256(path.read_bytes()).hexdigest() != asset["sha256"]:
            fail("asset_hash_mismatch", path=asset["localPath"])
    if len(venues) != len(bundle["venues"]):
        fail("duplicate_venue_id")
    for venue_id, venue in venues.items():
        identity(venue_id, "venue")
        if not venue.get("name") or not venue.get("addressDetail"):
            fail("offline_venue_missing_address", venue=venue_id)
        for field, limit in (("name", 300), ("addressDetail", 500), ("province", 100), ("district", 100), ("ward", 100)):
            if length(venue.get(field)) > limit:
                fail("venue_field_too_long", venue=venue_id, field=field)

    sections = {}
    maps_by_show = {}
    for show_map in bundle.get("showMaps", []):
        identity(show_map["mapVersionClientId"], "map")
        show_id = show_map["showClientId"]
        if show_id in maps_by_show:
            fail("duplicate_show_map", show=show_id)
        maps_by_show[show_id] = show_map
        request = show_map["mapRequest"]
        map_seat_count = 0
        coordinates = set()
        names = set()
        row_total = 0
        if not 1 <= len(request["sections"]) <= 100:
            fail("map_section_count_invalid", show=show_map["showSourceKey"])
        for section in request["sections"]:
            section_id = section["id"]
            if len(section["points"]) % 2 or len(set(zip(section["points"][::2], section["points"][1::2]))) < 3:
                fail("invalid_section_polygon", section=section_id)
            identity(section_id, "section")
            label = section["name"].casefold().strip()
            if label in names or not label or length(section["name"]) > 200:
                fail("section_name_invalid", section=section_id)
            names.add(label)
            sections[section_id] = {"showId": show_id, "seats": set(), "type": section["type"],
                                    "gaCapacity": section.get("gaCapacity")}
            if section["type"] not in (0, 1):
                fail("section_type_invalid", section=section_id)
            if section["type"] == 0:
                if section.get("rows") or not isinstance(section.get("gaCapacity"), int) or not 0 < section["gaCapacity"] <= 100000:
                    fail("ga_section_invalid", section=section_id)
                continue
            if len(section["rows"]) > 200:
                fail("section_rows_over_limit", section=section_id)
            row_labels = set()
            for row in section["rows"]:
                identity(row["id"], "row")
                row_total += 1
                if not row["rowLabel"] or row["rowLabel"] in row_labels or length(row["rowLabel"]) > 50:
                    fail("row_label_invalid", row=row["id"])
                row_labels.add(row["rowLabel"])
                if not 0 < len(row["seats"]) <= 200 or len(row["seats"]) != row["seatCount"]:
                    fail("row_seat_count_invalid", row=row["id"])
                numbers = set()
                for seat in row["seats"]:
                    identity(seat["id"], "seat")
                    if seat["seatNumber"] in numbers:
                        fail("duplicate_seat_number", row=row["id"])
                    numbers.add(seat["seatNumber"])
                    if not seat["isActive"]:
                        continue
                    position = (seat["positionX"], seat["positionY"])
                    if position in coordinates:
                        fail("overlapping_seats", show=show_map["showSourceKey"], position=position)
                    coordinates.add(position)
                    if any(abs(value) > 100000 for value in position):
                        fail("seat_coordinate_over_limit", seat=seat["id"])
                    sections[section_id]["seats"].add(seat["id"])
                    map_seat_count += 1
        payload_bytes = len(json.dumps(request, ensure_ascii=False).encode("utf-8"))
        if map_seat_count > 50000 or row_total > 2000 or payload_bytes > 8 * 1024 * 1024:
            fail("map_resource_limit", show=show_map["showSourceKey"])

    ticket_keys = set()
    referenced_sections = set()
    for event in bundle.get("events", []):
        identity(event["clientId"], "event")
        key = event["sourceId"]
        if event["targetOrganizerKey"] not in organizations:
            fail("organization_reference_missing", event=key)
        venue = venues.get(event["venueClientId"])
        if not venue or venue["targetOrganizerKey"] != event["targetOrganizerKey"]:
            fail("venue_scope_mismatch", event=key)
        if event["bannerAssetKey"] not in assets:
            fail("banner_asset_missing", event=key)
        for asset_key in event.get("descriptionImageAssetKeys", []) + ([event["organizerLogoAssetKey"]] if event.get("organizerLogoAssetKey") else []):
            if asset_key not in assets:
                fail("optional_asset_reference_missing", event=key, asset=asset_key)
        if not event["title"] or length(event["title"]) > 300 or length(event["description"]) > 4000:
            fail("event_field_limit", event=key)
        if length(event["organizerName"]) > 300 or length(event["organizerInfo"]) > 1000:
            fail("organizer_field_limit", event=key)
        if event["currency"] != "USD" or event["mode"] != "Offline" or event["status"] != "Draft":
            fail("target_policy_mismatch", event=key)
        event_start, event_end = time(event["startAt"]), time(event["endAt"])
        if not event_start or not event_end or event_end <= event_start:
            fail("event_time_invalid", event=key)
        for show in event["shows"]:
            identity(show["clientId"], "show")
            show_map = maps_by_show.get(show["clientId"])
            if show_map and show_map["eventClientId"] != event["clientId"]:
                fail("show_map_event_scope_mismatch", show=show["clientId"])
            if not event.get("draftOnly") and show_map is None:
                fail("offline_show_map_missing", show=show["clientId"])
            start, end = time(show["startAt"]), time(show["endAt"])
            if not start or not end or end <= start or not event_start or not event_end or not event_start <= start < end <= event_end:
                fail("show_outside_event_range", event=key, show=show["sourceKey"])
            for ticket in show["tickets"]:
                identity(ticket["clientId"], "ticket")
                ticket_key = ticket["ticketSourceKey"]
                if ticket_key in ticket_keys:
                    fail("duplicate_ticket_identity", ticket=ticket_key)
                ticket_keys.add(ticket_key)
                if not ticket["name"] or length(ticket["name"]) > 200 or length(ticket["description"]) > 1000:
                    fail("ticket_field_limit", ticket=ticket_key)
                capacity = ticket["capacity"]
                if type(capacity) is not int or capacity <= 0:
                    fail("ticket_capacity_invalid", ticket=ticket_key)
                if not 1 <= ticket["minPerOrder"] <= ticket["maxPerOrder"] <= capacity:
                    fail("ticket_order_limits_invalid", ticket=ticket_key)
                price = Decimal(str(ticket["price"]))
                if not price.is_finite() or price < 0 or price != price.quantize(Decimal("0.01")):
                    fail("usd_precision_invalid", ticket=ticket_key)
                sale_start, sale_end = time(ticket["saleStartAt"]), time(ticket["saleEndAt"])
                if not sale_start or not sale_end or sale_end <= sale_start:
                    fail("sale_window_invalid", ticket=ticket_key)
                if ticket["salesMode"] == "GeneralAdmission":
                    if ticket["seatMapSectionId"] or ticket["seatDefinitionIds"]:
                        fail("ga_has_seat_allocation", ticket=ticket_key)
                elif ticket["salesMode"] == "Mapped":
                    section_id = ticket["seatMapSectionId"]
                    if section_id in referenced_sections:
                        fail("section_shared_by_tickets", section=section_id)
                    referenced_sections.add(section_id)
                    section = sections.get(section_id)
                    if not section or section["showId"] != show["clientId"]:
                        fail("ticket_map_scope_mismatch", ticket=ticket_key)
                    elif section["type"] == 0:
                        if ticket["seatDefinitionIds"] or section["gaCapacity"] != capacity:
                            fail("ticket_ga_capacity_mismatch", ticket=ticket_key)
                    elif section["seats"] != set(ticket["seatDefinitionIds"]) or len(section["seats"]) != capacity:
                        fail("ticket_seat_capacity_mismatch", ticket=ticket_key)
                elif ticket["salesMode"] == "Unconfigured" and event.get("draftOnly"):
                    if ticket["seatMapSectionId"] or ticket["seatDefinitionIds"]:
                        fail("unconfigured_has_allocation", ticket=ticket_key)
                else:
                    fail("ticket_mode_invalid", ticket=ticket_key)
    all_shows = {s["clientId"] for e in bundle.get("events", []) for s in e["shows"]}
    for show_id in maps_by_show:
        if show_id not in all_shows:
            fail("orphan_show_map", show=show_id)
    return errors
