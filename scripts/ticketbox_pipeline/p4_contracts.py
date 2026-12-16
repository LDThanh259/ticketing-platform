"""Conversions and read-back checks for the Catalog and Inventory APIs."""
from collections import Counter
from datetime import datetime, timezone
from decimal import Decimal

from .p4_api import digest, encode, require

MODES = {"Unconfigured": 0, "GeneralAdmission": 1, "Mapped": 2}


def instant(value):
    dt = datetime.fromisoformat(value.replace("Z", "+00:00"))
    return dt if dt.tzinfo else dt.replace(tzinfo=timezone.utc)


def check_time(event):
    now = datetime.now(timezone.utc)
    for show in event["shows"]:
        require(instant(show["endAt"]) > now, "Show has ended")
        require(all(instant(t["saleEndAt"]) > now for t in show["tickets"]), "Sale window expired")


def fields(item, names):
    return {k: item.get(k) for k in names.split()}


def catalog_description(text):
    """Budget for Catalog's HTML serialization of Ticketbox plain text."""
    if not text:
        return text
    # Match Catalog's UTF-16 length guard after HTML sanitization.
    # &amp; &lt; &gt; &nbsp; expand even when the input contains no markup.
    widths = {"&": 5, "<": 4, ">": 4, "\u00a0": 6}
    def width(char):
        return widths.get(char, 2 if ord(char) > 0xffff else 1)
    size = sum(width(char) for char in text)
    if size <= 4000:
        return text
    end = len(text)
    while size > 3999:  # Reserve one character for the ellipsis.
        end -= 1
        size -= width(text[end])
    # Prefer a nearby word boundary over a partial word.
    for i in range(end, max(0, end - 32), -1):
        if text[i].isspace():
            end = i
            break
    return text[:end].rstrip() + "…"


def registration(dataset, raw, event, layouts):
    manifest = dict(eventId=event["clientId"], shows=[
        dict(id=s["clientId"], sourceKey=s["sourceKey"], tickets=[
            dict(id=t["clientId"], sourceKey=t["ticketSourceKey"]) for t in s["tickets"]])
        for s in event["shows"]])
    resolved = dict(event, mapHashes={s["clientId"]: digest(layouts[s["clientId"]]["mapRequest"])
                                      for s in event["shows"] if s["clientId"] in layouts})
    resolved["description"] = catalog_description(event["description"])
    require(len(encode(raw)) <= 2**21 and len(encode(resolved)) <= 2**21
            and len(encode(manifest)) <= 2**19, "Source metadata too large")
    return dict(provider="ticketbox.vn", sourceId=event["sourceId"], datasetId=dataset,
                payloadSha256=digest(raw), sourceUrl=event.get("sourceUrl"), sourcePayload=raw,
                resolvedPayload=resolved, entityManifest=manifest)


def map_snapshot(venue_id, layout):
    data = layout["mapRequest"]
    sections = []
    for section in data["sections"]:
        rows = []
        for index, row in enumerate(section["rows"]):
            seats = [dict(fields(seat, "id positionX positionY isActive"), seatNumber=str(seat["seatNumber"]))
                     for seat in row["seats"]]
            rows.append(dict(fields(row, "id rowLabel"), displayOrder=row.get("displayOrder", index),
                             seatCount=sum(s["isActive"] for s in seats),
                             isGenerated=row.get("isGenerated", False), seats=seats))
        sections.append(dict(fields(section, "id name type points color gaCapacity"),
                             seatCount=sum(r["seatCount"] for r in rows), rows=rows))
    return dict(venueId=venue_id, mapImageUrl=data.get("mapImageUrl"),
                mapImageRotation=data.get("mapImageRotation", 0), sections=sections)


def check_event(dto, event, owner, media):
    require(dto["id"] == event["clientId"] and dto["organizerId"] == owner
            and dto["venueId"] == event["venueClientId"] and dto["mode"] == 0
            and dto["currency"] == event["currency"] and dto["title"] == event["title"].strip()
            and sorted(dto["categorySlugs"]) == sorted(event["categorySlugs"])
            and dto["bannerMediaId"] == media["banner"] and dto.get("organizerLogoMediaId") == media.get("logo")
            and all(instant(dto[k]) == instant(event[k]) for k in ("startAt", "endAt")),
            "Event differs from bundle")


def check_show(dto, show, configured):
    require(dto["id"] == show["clientId"] and dto["status"] in (0, 1)
            and all(instant(dto[k]) == instant(show[k]) for k in ("startAt", "endAt")), "Show mismatch")
    tickets = {t["id"]: t for t in dto["ticketTypes"]}
    require(len(dto["ticketTypes"]) == len(tickets) == len(show["tickets"]), "Ticket count mismatch")
    for ticket in show["tickets"]:
        actual = tickets[ticket["clientId"]]
        require(actual["status"] in (0, 1, 2) and actual["name"] == ticket["name"].strip()
                and Decimal(str(actual["price"])) == Decimal(ticket["price"])
                and all(actual[k] == ticket[k] for k in ("capacity", "minPerOrder", "maxPerOrder", "currency"))
                and all(instant(actual[k]) == instant(ticket[k]) for k in ("saleStartAt", "saleEndAt")),
                "Ticket mismatch " + ticket["clientId"])
        if configured is None:
            continue
        require(actual["salesMode"] == (MODES[ticket["salesMode"]] if configured else 0)
                and actual.get("seatMapSectionId") == (ticket["seatMapSectionId"] if configured else None)
                and sorted(actual["seatDefinitionIds"]) == (sorted(ticket["seatDefinitionIds"]) if configured else []),
                "Ticket mismatch " + ticket["clientId"])


def check_inventory(api, event, plans):
    eid = event["clientId"]
    report = api.call("/api/catalog/imports/inventory?eventId=" + eid)
    require(report["issueRows"] == 0 and not report.get("nextAfter"), "Inventory audit has issues")
    expected = {(p["showClientId"], p["ticketClientId"]): p for p in plans}
    require(expected and len(report["rows"]) == len(expected), "Inventory row count mismatch")
    for row in report["rows"]:
        plan = expected.pop((row["showId"], row["ticketTypeId"]), None)
        require(plan and row["eventId"] == eid and row["sourceId"] == event["sourceId"]
                and row["issues"] == [] and row["capacity"] == plan["capacity"], "Inventory identity mismatch")
        bucket = plan["kind"] == "bucket"
        require(row["layout"] == ("Ga" if bucket else "Seated")
                and row.get("bucketCapacity") == (plan["capacity"] if bucket else None)
                and row["unitCount"] == len(plan["seatIds"]), "Inventory capacity or layout mismatch")
    for show in event["shows"]:
        sid = show["clientId"]
        avail = api.call(f"/api/inventory/shows/{sid}/availability", public=True)
        tickets = [p for p in plans if p["showClientId"] == sid]
        buckets = {p["ticketClientId"]: p["capacity"] for p in tickets if p["kind"] == "bucket"}
        seats = Counter((p["ticketClientId"], seat) for p in tickets for seat in p["seatIds"])
        require(avail["showId"] == sid and len(avail["buckets"]) == len(buckets)
                and {b["ticketTypeId"] for b in avail["buckets"]} == buckets.keys()
                and all(0 <= b["available"] <= buckets[b["ticketTypeId"]] for b in avail["buckets"])
                and Counter((s["ticketTypeId"], s["seatDefinitionId"]) for s in avail["seats"]) == seats,
                "Public availability mismatch " + sid)
