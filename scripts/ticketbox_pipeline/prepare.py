"""Build a v1 Draft bundle from a v2 crawl and local media metadata."""
import json
from datetime import datetime, timezone
from decimal import Decimal, ROUND_HALF_UP

from .layouts import layout, uid

CAPACITY = {"workshop": 32, "live-music": 480, "stage-art": 180, "sport": 600,
            "travel-experience": 100, "festival-market": 500, "exhibition": 200,
            "food": 60, "family-kids": 90}
KEYWORDS = {"stage-art": ("kịch", "sân khấu", "ballet", "nhà hát"),
            "workshop": ("workshop", "lớp học"), "live-music": ("concert", "nhạc", "music"),
            "sport": ("marathon", "bóng đá"), "festival-market": ("festival", "lễ hội")}


def utc(value):
    dt = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if not dt.tzinfo:
        raise ValueError("timezone_missing")
    return dt.astimezone(timezone.utc).isoformat().replace("+00:00", "Z")


def clip(text, size):
    return (text or "").strip().encode("utf-16-le")[:size*2].decode("utf-16-le", "ignore")


def classify(raw, decision, policy):
    title = raw["title"].casefold()
    category = decision.get("category") or next(
        (c for c in raw.get("categorySlugs", []) if c in CAPACITY), None)
    if not category:
        category = next((k for k, words in KEYWORDS.items() if any(w in title for w in words)), None)
    if category not in CAPACITY:
        raise ValueError("category_review")
    tiers = max(len(s["ticketTypes"]) for s in raw["shows"])
    text = (title + " " + (raw.get("descriptionText") or "")).casefold()
    free = any(w in text for w in ("không chọn ghế", "tự do chỗ ngồi", "first come", "không đánh số"))
    numbered = any(w in text for w in ("ghế đánh số", "chọn ghế", "số ghế", "reserved seating"))
    if str(raw["sourceId"]) in policy["proposalOnly"]:
        mode = "mappedSeat"
    elif "mode" in decision:
        mode = decision["mode"]
    elif not free and (numbered or (category == "stage-art" and len(raw["shows"]) > 1 and tiers >= 3)):
        mode = "mappedSeat"
    elif tiers > 1 and category in ("stage-art", "live-music", "festival-market", "sport"):
        mode = "mappedGA"
    else:
        mode = "generalAdmission"
    if mode not in policy["preferredDistribution"]:
        raise ValueError("map_mode_review")
    return category, mode


def make_ticket(raw, show, category, rate, prior, draft):
    key = raw.get("sourceKey") or f'{show["sourceKey"]}:{raw["sourceId"]}'
    if raw.get("currency") != "VND" or not str(raw["price"]).isdigit():
        raise ValueError("invalid_vnd")
    price = (Decimal(str(raw["price"])) / rate).quantize(Decimal(".01"), rounding=ROUND_HALF_UP)
    capacity = raw.get("capacity")
    evidence = "SourceVerified"
    if capacity is None:
        capacity = prior.get("capacity", max(10, CAPACITY[category] // len(show["ticketTypes"])))
        evidence = prior.get("capacitySource", "Estimated")
    if type(capacity) is not int or not 0 < capacity <= 100000:
        raise ValueError("invalid_capacity")
    return dict(clientId=prior.get("clientId", uid("ticket", key)), ticketSourceKey=key,
                ticketSourceId=str(raw["sourceId"]), name=clip(raw["name"], 200),
                description=clip(raw.get("description"), 1000), price=str(price),
                sourcePriceVnd=str(raw["price"]), currency="USD", capacity=capacity,
                capacitySource=evidence, minPerOrder=raw.get("minPerOrder") or 1,
                maxPerOrder=raw.get("maxPerOrder") or min(10, capacity),
                saleStartAt=utc(raw["saleStartAt"]), saleEndAt=utc(raw["saleEndAt"]),
                salesMode="Unconfigured" if draft else "GeneralAdmission",
                seatMapSectionId=None, seatDefinitionIds=[])


def build(raw, decision, bindings, assets, target, policy, as_of, old, old_maps, *, defer_banner=False):
    source = str(raw["sourceId"])
    draft = raw.get("catalogDraft") or {}
    if raw.get("detailStatus") != "complete" or raw.get("ticketDetailsComplete") is not True:
        raise ValueError("incomplete_event")
    if not raw.get("shows") or any(s.get("ticketDetailsComplete") is not True or not s.get("ticketTypes")
                                    for s in raw["shows"]):
        raise ValueError("incomplete_show")
    if (draft.get("mode") not in (None, "Offline", 0) or raw.get("mode") not in (None, "Offline", 0)
            or raw.get("currency") != "VND"):
        raise ValueError("unsupported_target")
    category, mode = classify(raw, decision, policy)
    proposal = mode == "mappedSeat"
    organizer = draft.get("organizerName") or (raw.get("organizer") or {}).get("name") or ""
    org = decision.get("organizer", organizer.strip().casefold())
    if org not in bindings:
        raise ValueError("missing_binding")
    binding = bindings[org]
    if not binding.get("ownerUserId") or not binding.get("organizationId"):
        raise ValueError("missing_owner")
    organization = dict(organizerKey=org, externalKey=old.get("targetOrganizationExternalKey", uid("org", org)),
                        organizationId=binding["organizationId"], ownerUserId=binding["ownerUserId"])
    v = raw["venue"]
    venue_key = json.dumps([org, v["name"], v["addressDetail"]])
    venue = dict(venueClientId=old.get("venueClientId", uid("venue", venue_key)),
                 targetOrganizerKey=org, name=v["name"], addressDetail=v["addressDetail"],
                 province=v.get("province"), district=v.get("district"), ward=v.get("ward"))
    images = raw["images"]
    banner = images["bannerUrl"]
    if not defer_banner and banner not in assets:
        raise ValueError("banner_pending")
    logo = images.get("organizerLogoUrl")
    photos = [url for url in images.get("descriptionImageUrls") or [] if url in assets]
    used = [banner, *photos]
    if logo in assets:
        used.append(logo)
    event = dict(clientId=old.get("clientId", uid("event", source)), sourceId=source,
                 sourceKey="ticketbox.vn:" + source, sourceUrl=raw.get("sourceUrl"),
                 targetOrganizerKey=org, targetOrganizationExternalKey=organization["externalKey"],
                 targetOwnerUserId=binding["ownerUserId"], venueClientId=venue["venueClientId"],
                 title=clip(raw["title"], 300), description=clip(raw.get("descriptionText"), 4000),
                 organizerName=clip(organizer, 300), organizerInfo=clip(draft.get("organizerInfo"), 1000),
                 categorySlugs=[category], status="Draft", sourceDetailStatus="complete",
                 sourceTicketDetailsComplete=True, draftOnly=proposal, mapMode=mode,
                 mapStatus="Proposal" if proposal else "Estimated", bannerAssetKey=assets.get(banner, {}).get("assetKey"),
                 organizerLogoAssetKey=assets[logo]["assetKey"] if logo in assets else None,
                 descriptionImageAssetKeys=[assets[u]["assetKey"] for u in photos], shows=[], **target)
    previous = {s["sourceKey"]: s for s in old.get("shows", [])}
    maps = []
    for data in raw["shows"]:
        start, end = utc(data["startAt"]), utc(data["endAt"])
        if datetime.fromisoformat(end.replace("Z", "+00:00")) <= as_of:
            raise ValueError("expired_show")
        key = data.get("sourceKey") or f'{source}:{data["sourceId"]}:{start}'
        prev = previous.get(key, {})
        tickets = {t["ticketSourceKey"]: t for t in prev.get("tickets", [])}
        show = dict(clientId=prev.get("clientId", uid("show", key)), sourceKey=key,
                    sourceId=str(data["sourceId"]), startAt=start, endAt=end, ticketDetailsComplete=True, tickets=[])
        for t in data["ticketTypes"]:
            ticket = make_ticket(t, dict(data, sourceKey=key), category, policy["exchangeRateVndPerUsd"],
                                 tickets.get(t.get("sourceKey"), {}), proposal)
            show["tickets"].append(ticket)
        event["shows"].append(show)
        prior_map = old_maps.get(show["clientId"])
        if old and not proposal and not prior_map:
            raise ValueError("previous_layout_missing")
        if prior_map and not proposal:
            if len(tickets) != len(show["tickets"]):
                raise ValueError("previous_layout_changed")
            for t in show["tickets"]:
                prior = tickets[t["ticketSourceKey"]]
                if prior["capacity"] != t["capacity"] or prior["name"] != t["name"]:
                    raise ValueError("previous_layout_changed")
                for field in ("salesMode", "seatMapSectionId", "seatDefinitionIds"):
                    t[field] = prior[field]
            maps.append(prior_map)
        else:
            maps.append(layout(event, show, mode))
    event.update(startAt=min(s["startAt"] for s in event["shows"]), endAt=max(s["endAt"] for s in event["shows"]))
    return event, organization, venue, maps, used
