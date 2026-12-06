"""Hydrate Ticketbox's public, date-scoped showing/ticket responses.

Verified against the website's native GET in chunk 1109 and public VinWonders
responses on 2026-12-06. No credentials or booking mutations are used. Partner
showing IDs repeat across dates, so a showing ID is never a sufficient cache key.
"""

from __future__ import annotations

from copy import deepcopy
from datetime import datetime, timedelta, timezone
from decimal import Decimal, InvalidOperation
from typing import Any
from urllib.parse import urlencode


API = "https://api-v2.ticketbox.vn"
VIETNAM = timezone(timedelta(hours=7))


def _source_id(value: Any, label: str, *, allow_zero: bool = False) -> str:
    if isinstance(value, bool) or not isinstance(value, (int, str)):
        raise ValueError(f"Invalid {label}: expected a numeric source ID")
    value = str(value)
    if not value.isdigit() or (not allow_zero and int(value) == 0):
        raise ValueError(f"Invalid {label}: expected a positive source ID")
    return value


def _instant(value: Any, label: str) -> datetime:
    if not isinstance(value, str):
        raise ValueError(f"Missing {label}: cannot identify the showing date")
    try:
        parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
    except ValueError as exc:
        raise ValueError(f"Invalid {label}: expected an ISO 8601 timestamp") from exc
    if parsed.tzinfo is None or parsed.utcoffset() is None:
        raise ValueError(f"Invalid {label}: timezone is required")
    return parsed


def _date(value: Any, label: str) -> str:
    # A fixed UTC+07 offset avoids a platform-specific tzdata dependency.
    return _instant(value, label).astimezone(VIETNAM).date().isoformat()


def _no_unhandled_pages(node: dict[str, Any], label: str) -> None:
    """Fail closed if a source advertises continuation we cannot safely follow."""
    nodes = [node]
    if "pagination" in node and node["pagination"] is not None:
        if not isinstance(node["pagination"], dict):
            raise ValueError(f"Unexpected {label} pagination schema")
        nodes.append(node["pagination"])
    for metadata in nodes:
        for key in ("hasMore", "hasNextPage", "hasNext"):
            if key in metadata:
                if not isinstance(metadata[key], bool):
                    raise ValueError(f"Unexpected {label} {key} metadata")
                if metadata[key]:
                    raise ValueError(
                        f"Incomplete {label}: source advertises {key}; "
                        "no verified showing/ticket pagination protocol is available"
                    )
        for key in ("nextPage", "nextCursor", "nextPageToken", "next"):
            if metadata.get(key) not in (None, False, "", 0):
                raise ValueError(
                    f"Incomplete {label}: source advertises {key}; "
                    "no verified showing/ticket pagination protocol is available"
                )


def _ticket(ticket: Any, label: str) -> dict[str, Any]:
    if not isinstance(ticket, dict):
        raise ValueError(f"Unexpected {label}: ticket must be an object")
    _source_id(ticket.get("id"), f"{label} ticket ID")
    if not isinstance(ticket.get("name"), str) or not ticket["name"].strip():
        raise ValueError(f"Unexpected {label}: ticket name is missing")
    if "ticketTypes" in ticket or "ticketTypeGroups" in ticket:
        raise ValueError(f"Unsupported nested {label}: expected an actual ticket type")
    price = ticket.get("price")
    if isinstance(price, bool) or not isinstance(price, (int, float, str, Decimal)):
        raise ValueError(f"Unexpected {label}: ticket price is missing or invalid")
    try:
        amount = Decimal(str(price))
        valid = amount.is_finite() and amount >= 0
    except InvalidOperation:
        valid = False
    if not valid:
        raise ValueError(f"Unexpected {label}: ticket price must be finite and nonnegative")
    _no_unhandled_pages(ticket, label)
    return deepcopy(ticket)


def _flatten(
    showing: dict[str, Any], label: str
) -> tuple[list[dict[str, Any]], list[dict[str, Any]], bool]:
    direct = showing.get("ticketTypes", [])
    groups = showing.get("ticketTypeGroups", [])
    if not isinstance(direct, list) or not isinstance(groups, list):
        raise ValueError(f"Unexpected {label}: ticketTypes/ticketTypeGroups must be lists")
    flattened: list[dict[str, Any]] = []
    fingerprints: dict[str, dict[str, Any]] = {}
    positions: dict[str, int] = {}

    def add(raw: Any, group: dict[str, Any] | None = None) -> None:
        item = _ticket(raw, label)
        identifier = str(item["id"])
        fingerprint = {k: v for k, v in item.items()
                       if k not in {"sourceKind", "ticketGroupId", "ticketGroupName", "ticketGroupIds"}}
        fingerprint["id"] = identifier
        if identifier in fingerprints:
            if fingerprints[identifier] != fingerprint:
                raise ValueError(f"Conflicting duplicate ticket type {identifier} in {label}")
            if group is not None:
                existing = flattened[positions[identifier]]
                ids = existing.setdefault("ticketGroupIds", [])
                if group["id"] not in ids:
                    ids.append(group["id"])
            return
        fingerprints[identifier] = fingerprint
        positions[identifier] = len(flattened)
        item["sourceKind"] = "ticket-type"
        if group is not None:
            item["ticketGroupId"] = group["id"]
            item["ticketGroupName"] = group.get("name")
            item["ticketGroupIds"] = [group["id"]]
        flattened.append(item)

    for raw in direct:
        add(raw)
    copied_groups: list[dict[str, Any]] = []
    all_groups_expanded = True
    group_ids: set[str] = set()
    for group in groups:
        if not isinstance(group, dict):
            raise ValueError(f"Unexpected {label}: ticket group must be an object")
        identifier = _source_id(group.get("id"), f"{label} group ID")
        if identifier in group_ids:
            raise ValueError(f"Duplicate ticket group {identifier} in {label}")
        group_ids.add(identifier)
        _no_unhandled_pages(group, f"{label} group {identifier}")
        if "ticketTypeGroups" in group:
            raise ValueError(f"Unsupported nested groups in {label}")
        copied = deepcopy(group)
        copied["sourceKind"] = "ticket-type-group"
        copied_groups.append(copied)
        if "ticketTypes" not in group:
            # Display summaries do not establish the actual child variants.
            all_groups_expanded = False
            continue
        children = group["ticketTypes"]
        if not isinstance(children, list):
            raise ValueError(f"Unexpected {label}: group ticketTypes must be a list")
        for raw in children:
            add(raw, group)
    return flattened, copied_groups, all_groups_expanded


def hydrate_ticket_groups(client: Any, detail: dict[str, Any]) -> dict[str, Any]:
    """Return an enriched deep copy, scoped by each showing ID and Vietnam date.

    Native event detail omits ticket types for ``isLazy`` partner dates. The
    public showing/date GET supplies actual variants inside ticketTypeGroups.
    A group summary is never promoted to a ticket type. Explicitly incomplete
    data is marked with _ticketDetailsComplete=False and _detailWarnings;
    malformed, mismatched or paginated unknown schemas raise ValueError.

    Transport errors, including the caller's RateLimitError, propagate intact.
    """
    if not isinstance(detail, dict):
        raise ValueError("Event detail must be an object")
    result = deepcopy(detail)
    _no_unhandled_pages(result, "event showings")
    shows = result.get("showings")
    if not isinstance(shows, list):
        raise ValueError("Unexpected event detail: showings must be a list")
    warnings = result.get("_detailWarnings", [])
    if not isinstance(warnings, list):
        raise ValueError("Unexpected event detail warning schema")
    warnings = list(warnings)
    complete = True
    cache: dict[tuple[str, str | None], dict[str, Any]] = {}

    for index, showing in enumerate(shows):
        label = f"showing at index {index}"
        if not isinstance(showing, dict):
            raise ValueError(f"Unexpected {label}: must be an object")
        _no_unhandled_pages(showing, label)
        sid = _source_id(showing.get("id"), label, allow_zero=True)
        if "isLazy" in showing and not isinstance(showing["isLazy"], bool):
            raise ValueError(f"Unexpected {label}: isLazy must be a boolean")
        types, groups, expanded = _flatten(showing, label)
        needs_fetch = (showing.get("isLazy") is True
                       and not showing.get("_ticketDetailsHydrated")) or not types or not expanded
        if not needs_fetch:
            showing["ticketTypes"] = types
            if "ticketTypeGroups" in showing:
                showing["ticketTypeGroups"] = groups
            showing["_ticketDetailsComplete"] = True
            continue

        if sid == "0":
            showing["ticketTypes"] = types
            if groups:
                showing["ticketTypeGroups"] = groups
            showing["_ticketDetailsComplete"] = False
            complete = False
            warnings.append(f"{label}: source has no usable showing ID for missing ticket details")
            continue

        # Only lazy/date-virtualized IDs use ?date in the native frontend. Each
        # ordinary missing showing is fetched by its own ID without inventing a
        # date selector. Date is still checked against the response below.
        day = _date(showing.get("startTime"), f"{label} startTime")
        lazy = showing.get("isLazy") is True
        cache_key = (sid, day if lazy else None)
        if cache_key not in cache:
            query = "?" + urlencode({"date": day}) if lazy else ""
            response = client.get_json(f"{API}/gin/api/v2/events/showings/{sid}{query}")
            if not isinstance(response, dict):
                raise ValueError(f"Unexpected {label} response: must be an object")
            _no_unhandled_pages(response, f"{label} response")
            if response.get("status") != 1 or isinstance(response.get("status"), bool):
                raise ValueError(f"Public ticket details unavailable for showing {sid} on {day}")
            data = response.get("data")
            if not isinstance(data, dict) or not isinstance(data.get("result"), dict):
                raise ValueError(f"Unexpected {label} response: data.result is missing")
            _no_unhandled_pages(data, f"{label} response data")
            source_show = data["result"]
            _no_unhandled_pages(source_show, label)
            if _source_id(source_show.get("id"), f"{label} response ID") != sid:
                raise ValueError(f"Mismatched source showing ID for {sid} on {day}")
            event = source_show.get("event")
            if (not isinstance(event, dict)
                    or _source_id(event.get("id"), "response event ID")
                    != _source_id(result.get("id"), "event detail ID")):
                raise ValueError(f"Mismatched source event for showing {sid} on {day}")
            if _date(source_show.get("startTime"), "response showing startTime") != day:
                raise ValueError(f"Mismatched source showing date for {sid} on {day}")
            if (_instant(source_show.get("endTime"), "response showing endTime")
                    <= _instant(source_show.get("startTime"), "response showing startTime")):
                raise ValueError(f"Invalid source showing interval for {sid} on {day}")
            if "ticketTypes" not in source_show or "ticketTypeGroups" not in source_show:
                raise ValueError(f"Incomplete showing {sid}: ticket lists are missing")
            cache[cache_key] = deepcopy(source_show)

        source_show = cache[cache_key]
        # Even a nonlazy duplicate ID cannot silently supply another day's data.
        if _date(source_show.get("startTime"), "response showing startTime") != day:
            raise ValueError(f"Repeated source showing {sid} has different dates without isLazy")
        types, groups, expanded = _flatten(source_show, f"showing {sid} on {day}")
        showing["ticketTypes"] = types
        showing["ticketTypeGroups"] = groups
        showing["_ticketDetailsHydrated"] = True
        showing["_ticketDetailsComplete"] = expanded and bool(types)
        for key in ("startTime", "endTime"):
            if source_show.get(key) != showing.get(key):
                showing[f"_ticketDetail{key[0].upper()}{key[1:]}"] = source_show[key]
        if not showing["_ticketDetailsComplete"]:
            complete = False
            warnings.append(
                f"Showing {sid} on {day}: public source provides ticket groups or empty lists "
                "without complete actual ticket variants"
            )

    result["_ticketDetailsComplete"] = complete
    result["_detailWarnings"] = list(dict.fromkeys(warnings))
    return result
