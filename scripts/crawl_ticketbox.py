#!/usr/bin/env python3
"""Export public Ticketbox events to a local UTF-8 JSON file (Python 3.10+).

No third-party packages, credentials, browser, or application database connection are needed.
See docs/tools/ticketbox-crawler.md for usage and the Catalog mapping contract.
"""

from __future__ import annotations

import argparse
from datetime import date, datetime, timezone
from decimal import Decimal, InvalidOperation
from email.utils import parsedate_to_datetime
from html import unescape
from html.parser import HTMLParser
from http.client import HTTPException
import json
import math
import os
from pathlib import Path
import random
import re
import sqlite3
import socket
import sys
import tempfile
import time
from typing import Any
import unicodedata
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode, urljoin, urlsplit, urlunsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener
from urllib.robotparser import RobotFileParser


ROOT = Path(__file__).resolve().parents[1]
API = "https://api-v2.ticketbox.vn"
SITE = "https://ticketbox.vn"
USER_AGENT = "TicketingPlatformCrawler/1.0"
ALLOWED_HOSTS = {"ticketbox.vn", "api-v2.ticketbox.vn"}
CATEGORY_MAP = {
    "music": "live-music",
    "theatersandart": "stage-art",
    "sport": "sport",
    "seminarsworkshops": "workshop",
    "attractionsexperiences": "travel-experience",
}
BLOCK_TAGS = {"p", "div", "br", "li", "h1", "h2", "h3", "h4", "tr", "section"}


class CrawlError(Exception):
    """A source, transport, or schema error safe to report to the CLI."""


class RateLimitError(CrawlError):
    def __init__(self, message: str, until: float):
        super().__init__(message)
        self.until = until


def sleep_interruptibly(seconds: float) -> None:
    while seconds > 0:
        chunk = min(30.0, seconds)
        time.sleep(chunk)
        seconds -= chunk


def utc_now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


def validate_url(url: str) -> str:
    try:
        parts = urlsplit(url)
        valid = (parts.scheme == "https" and parts.hostname in ALLOWED_HOSTS
                 and parts.port in (None, 443) and not parts.username and not parts.password)
    except ValueError as exc:
        raise CrawlError("Invalid source URL") from exc
    if not valid:
        raise CrawlError("Only HTTPS URLs on ticketbox.vn and api-v2.ticketbox.vn are allowed")
    return url


class SourceRedirectHandler(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        validate_url(newurl)
        return super().redirect_request(req, fp, code, msg, headers, newurl)


class PublicClient:
    """Sequential, rate-limited GET client, including per-origin robots checks."""

    def __init__(self, delay: float = 1.0, timeout: float = 30.0, retries: int = 2,
                 *, delay_max: float | None = None, on_cooldown=None):
        self.delay = delay
        self.delay_max = delay if delay_max is None else delay_max
        self.timeout = timeout
        self.retries = retries
        self.opener = build_opener(SourceRedirectHandler())
        self.robots: dict[str, RobotFileParser] = {}
        self.last_request = 0.0
        self.requests = 0
        self.rate_limits = 0
        self.cooldown_until = 0.0
        self.on_cooldown = on_cooldown

    def _read(self, url: str) -> str:
        validate_url(url)
        for attempt in range(self.retries + 1):
            interval = random.uniform(self.delay, max(self.delay, self.delay_max))
            sleep_interruptibly(max(0, interval - (time.monotonic() - self.last_request),
                                    self.cooldown_until - time.time()))
            self.last_request = time.monotonic()
            self.requests += 1
            req = Request(url, headers={
                "User-Agent": USER_AGENT,
                "Accept": "application/json, text/html, text/plain;q=0.9",
                "Accept-Language": "vi",
                "x-accept-language": "vi",
            })
            try:
                with self.opener.open(req, timeout=self.timeout) as response:
                    # Bound response size to avoid accidental unbounded downloads.
                    payload = response.read(16 * 1024 * 1024 + 1)
                    if len(payload) > 16 * 1024 * 1024:
                        raise CrawlError("Response exceeds 16 MiB")
                    return payload.decode(response.headers.get_content_charset() or "utf-8")
            except HTTPError as exc:
                status = exc.code
                retry_after = exc.headers.get("Retry-After")
                exc.close()
                if status not in {429, 500, 502, 503, 504}:
                    raise CrawlError(f"HTTP {status}: {url}") from exc
                wait = max(self.delay, (15 if status == 429 else 2) * 2 ** attempt)
                wait = random.uniform(wait, wait * 1.5)
                if retry_after:
                    try:
                        wait = max(wait, float(retry_after))
                    except ValueError:
                        try:
                            when = parsedate_to_datetime(retry_after)
                            wait = max(wait, (when - datetime.now(timezone.utc)).total_seconds())
                        except (ValueError, TypeError, OverflowError):
                            pass
                if not math.isfinite(wait):
                    raise CrawlError("Invalid server retry delay") from exc
                if status == 429 or retry_after:
                    self.rate_limits += int(status == 429)
                    self.cooldown_until = max(self.cooldown_until, time.time() + wait)
                    if self.on_cooldown:
                        self.on_cooldown(datetime.fromtimestamp(self.cooldown_until, timezone.utc).isoformat())
                    if wait > 120 or attempt == self.retries:
                        raise RateLimitError(f"HTTP {status}: cooling down before further requests", self.cooldown_until) from exc
                elif attempt == self.retries:
                    raise CrawlError(f"HTTP {status}: {url}") from exc
                else:
                    sleep_interruptibly(wait)
            except (URLError, TimeoutError, socket.timeout, ConnectionError, HTTPException) as exc:
                if attempt == self.retries:
                    raise CrawlError(f"Network error fetching {url}: {exc}") from exc
                wait = max(self.delay, 2 ** attempt)
                sleep_interruptibly(random.uniform(wait, wait * 1.5))
            except (UnicodeError, LookupError) as exc:
                raise CrawlError(f"Invalid text encoding: {url}") from exc
        raise CrawlError("Request retries exhausted")

    def _check_robots(self, url: str) -> None:
        parts = urlsplit(validate_url(url))
        origin = f"{parts.scheme}://{parts.netloc}"
        if origin not in self.robots:
            parser = RobotFileParser(origin + "/robots.txt")
            try:
                content = self._read(origin + "/robots.txt")
            except RateLimitError:
                raise
            except CrawlError as exc:
                # A missing robots file allows crawling; denied/unavailable is fail-closed.
                if str(exc).startswith(("HTTP 404:", "HTTP 410:")):
                    content = "User-agent: *\nAllow: /"
                else:
                    raise CrawlError(f"Cannot verify robots.txt: {exc}") from exc
            parser.parse(content.splitlines())
            self.robots[origin] = parser
            interval = parser.crawl_delay(USER_AGENT)
            rate = parser.request_rate(USER_AGENT)
            self.delay = max(self.delay, interval or 0, rate.seconds / rate.requests if rate else 0)
        if not self.robots[origin].can_fetch(USER_AGENT, url):
            raise CrawlError(f"robots.txt disallows: {url}")

    def get_text(self, url: str) -> str:
        self._check_robots(url)
        return self._read(url)

    def get_json(self, url: str) -> dict[str, Any]:
        try:
            value = json.loads(self.get_text(url), parse_constant=lambda x: None)
        except json.JSONDecodeError as exc:
            raise CrawlError(f"Expected JSON from {url}") from exc
        if not isinstance(value, dict):
            raise CrawlError(f"Expected a JSON object from {url}")
        if value.get("status") == 0 or value.get("code", 200) not in (0, 200):
            raise CrawlError(f"Source API rejected request: {url}")
        return value


class DescriptionParser(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.parts: list[str] = []
        self.images: list[str] = []
        self.hidden = 0

    def handle_starttag(self, tag, attrs):
        if tag in {"script", "style", "noscript"}:
            self.hidden += 1
        if self.hidden:
            return
        if tag in BLOCK_TAGS:
            self.parts.append("\n")
        if tag == "img":
            src = dict(attrs).get("src")
            if src and urlsplit(src).scheme in {"https", "http"} and src not in self.images:
                self.images.append(src)

    def handle_startendtag(self, tag, attrs):
        self.handle_starttag(tag, attrs)
        self.handle_endtag(tag)

    def handle_endtag(self, tag):
        if tag in {"script", "style", "noscript"} and self.hidden:
            self.hidden -= 1
        if not self.hidden and tag in BLOCK_TAGS:
            self.parts.append("\n")

    def handle_data(self, data):
        if not self.hidden:
            self.parts.append(data)


def parse_description(value: Any) -> tuple[str, list[str]]:
    parser = DescriptionParser()
    parser.feed(value if isinstance(value, str) else "")
    lines = [re.sub(r"[\t \r\f\v\xa0]+", " ", x).strip() for x in "".join(parser.parts).split("\n")]
    return "\n".join(x for x in lines if x), parser.images


def text(value: Any) -> str | None:
    if not isinstance(value, str):
        return None
    return unescape(value).strip() or None


def timestamp(value: Any, warnings: list[str], label: str) -> str | None:
    if value in (None, ""):
        return None
    try:
        parsed = datetime.fromisoformat(str(value).replace("Z", "+00:00"))
        if parsed.tzinfo is None:
            raise ValueError("missing UTC offset")
        return parsed.astimezone(timezone.utc).isoformat().replace("+00:00", "Z")
    except (ValueError, TypeError, OverflowError):
        warnings.append(f"{label}: invalid date or missing timezone")
        return None


def money(value: Any) -> int | float | None:
    if value is None or isinstance(value, bool):
        return None
    try:
        number = Decimal(str(value))
        if not number.is_finite() or number < 0:
            return None
        return int(number) if number == number.to_integral_value() else float(number)
    except (ValueError, InvalidOperation):
        return None


def bounded(value: str | None, limit: int, warnings: list[str], field: str) -> str | None:
    if value and len(value) > limit:
        warnings.append(f"catalogDraft.{field} truncated to {limit} characters; full text preserved in source fields")
        return value[:limit]
    return value


def event_url(value: str) -> tuple[str, str]:
    """Validate a public event URL and remove query/fragment tracking values."""
    parts = urlsplit(validate_url(value))
    match = re.fullmatch(r"/([\w%-]+)-(\d+)/?", parts.path)
    if parts.hostname != "ticketbox.vn" or not match:
        raise CrawlError("Event URL must be https://ticketbox.vn/<event-slug>-<numeric-id>")
    return match.group(2), urlunsplit(("https", "ticketbox.vn", parts.path.rstrip("/"), "", ""))


def canonical_url(summary: dict[str, Any], detail: dict[str, Any]) -> str | None:
    if summary.get("deeplink"):
        try:
            return event_url(summary["deeplink"])[1]
        except (CrawlError, TypeError):
            pass
    slug = detail.get("url") or summary.get("url")
    source_id = detail.get("originalId") or summary.get("originalId") or detail.get("id") or summary.get("id")
    if isinstance(slug, str) and source_id:
        try:
            return event_url(urljoin(SITE + "/", f"{slug}-{source_id}"))[1]
        except CrawlError:
            pass
    return None


def normalize_event(summary: dict[str, Any], detail: dict[str, Any] | None = None,
                    *, detail_status: str = "complete") -> dict[str, Any]:
    detail = detail or {}
    warnings: list[str] = []
    title = text(detail.get("title")) or text(summary.get("name"))
    # Legacy events have a different internal id; public routes use originalId.
    source_id = detail.get("originalId") or summary.get("originalId") or detail.get("id") or summary.get("id")
    if not title or not source_id:
        raise CrawlError("Event lacks a valid id or title")
    description_html = detail.get("description") or ""
    warnings.extend(str(w) for w in detail.get("_detailWarnings", []))
    description_text, description_images = parse_description(description_html)
    org_description, _ = parse_description(detail.get("orgDescription"))
    categories = detail.get("categoriesV2") or detail.get("categories") or summary.get("categories") or []
    if not isinstance(categories, list):
        categories = [categories]
    codes = list(dict.fromkeys(code for c in categories
                              if (code := c.get("code") if isinstance(c, dict) else c) and isinstance(code, str)))
    mapped = list(dict.fromkeys(CATEGORY_MAP[c] for c in codes if c in CATEGORY_MAP))
    for code in codes:
        if code not in CATEGORY_MAP:
            warnings.append(f"Unmapped Ticketbox category: {code}")
    start = timestamp(detail.get("startTime") or summary.get("day"), warnings, "startAt")
    end = timestamp(detail.get("endTime"), warnings, "endAt")
    venue_name = text(detail.get("venue"))
    # Ticketbox numeric `type` is not the Catalog EventMode enum.
    online = detail.get("isOnline")
    mode = 1 if online is True else 0 if online is False else None
    organizer_name = text(detail.get("orgName"))
    shows = []
    for show in detail.get("showings") or []:
        if not isinstance(show, dict):
            raise CrawlError("Unexpected showing schema")
        show_start = timestamp(show.get("startTime"), warnings, "show.startAt")
        show_id = str(show["id"]) if show.get("id") is not None else None
        show_key = f"{source_id}:{show_id}:{show_start}"
        tickets = []
        # Some source variants organize tickets into named groups.
        source_tickets = []
        ticket_groups = []
        for group in show.get("ticketTypeGroups") or []:
            if isinstance(group, dict):
                children = group.get("ticketTypes") or []
                group_id = str(group["id"]) if group.get("id") is not None else None
                ticket_groups.append({"sourceId": group_id, "name": text(group.get("name")),
                                      "description": parse_description(group.get("description"))[0],
                                      "sourceKind": "ticket-type-group",
                                      "ticketTypeIds": [str(t["id"]) for t in children if isinstance(t, dict) and t.get("id") is not None]})
                source_tickets.extend({**t, "sourceGroupId": group_id,
                                       "sourceGroupName": text(group.get("name"))}
                                      for t in children if isinstance(t, dict))
        source_tickets.extend(show.get("ticketTypes") or [])
        seen_tickets = set()
        for ticket in source_tickets:
            if not isinstance(ticket, dict):
                raise CrawlError("Unexpected ticket type schema")
            tid = str(ticket["id"]) if ticket.get("id") is not None else None
            if tid is not None and tid in seen_tickets:
                continue
            if tid is not None:
                seen_tickets.add(tid)
            description, _ = parse_description(ticket.get("description"))
            tickets.append({
                "sourceId": tid,
                "sourceKey": f"{show_key}:{tid}",
                "sourceKind": "ticket-type",
                "sourceGroupId": ticket.get("sourceGroupId", ticket.get("ticketGroupId")),
                "sourceGroupName": ticket.get("sourceGroupName", ticket.get("ticketGroupName")),
                "sourceGroupIds": [str(g) for g in ticket.get("ticketGroupIds", [])],
                "name": text(ticket.get("name")),
                "description": description,
                "price": money(ticket.get("price")),
                "originalPrice": money(ticket.get("originalPrice")),
                "currency": "VND",
                "capacity": None,
                "minPerOrder": ticket.get("minQtyPerOrder"),
                "maxPerOrder": ticket.get("maxQtyPerOrder"),
                "saleStartAt": timestamp(ticket.get("startTime"), warnings, "ticket.saleStartAt"),
                "saleEndAt": timestamp(ticket.get("endTime"), warnings, "ticket.saleEndAt"),
                "sourceStatus": ticket.get("status"),
            })
        shows.append({
            "sourceId": show_id,
            "sourceKey": show_key,
            "startAt": show_start,
            "endAt": timestamp(show.get("endTime"), warnings, "show.endAt"),
            "sourceStatus": show.get("status"),
            "ticketDetailsComplete": show.get("_ticketDetailsComplete", True),
            "ticketGroups": ticket_groups,
            "sourceTicketDetailStartAt": timestamp(show.get("_ticketDetailStartTime"), warnings, "show.ticketDetailStartAt"),
            "sourceTicketDetailEndAt": timestamp(show.get("_ticketDetailEndTime"), warnings, "show.ticketDetailEndAt"),
            "ticketTypes": tickets,
        })
    if not mapped:
        warnings.append("No local category mapped; choose an active Catalog category before import")
    if description_images and not description_text:
        warnings.append("Description contains images only; no description text extracted")
    if detail_status != "complete":
        warnings.append(f"Event detail {detail_status}; fields may be incomplete")
    if start and end and datetime.fromisoformat(end.replace("Z", "+00:00")) <= datetime.fromisoformat(start.replace("Z", "+00:00")):
        warnings.append("Source endAt is not after startAt; correct before import")
    def instant(value):
        return datetime.fromisoformat(value.replace("Z", "+00:00"))
    starts = [v for v in [start] + [s["startAt"] for s in shows] if v]
    ends = [v for v in [end] + [s["endAt"] for s in shows] if v]
    draft_start = min(starts, key=instant) if starts else None
    draft_end = max(ends, key=instant) if ends else None
    if draft_start != start or draft_end != end:
        warnings.append("catalogDraft time range expanded to cover all source shows; original event times preserved")
    missing = ["organizationContext", "bannerMediaId", "ticketCapacities"]
    if mode == 0:
        missing.append("localVenueId")
    if mode is None:
        missing.append("mode")
    if not start or not end:
        missing.append("eventTimeRange")
    if not mapped:
        missing.append("categorySlugs")
    draft = {
        "readyToImport": False,
        "missingRequirements": missing,
        "title": bounded(title, 300, warnings, "title"),
        "description": bounded(description_text, 4000, warnings, "description"),
        "categorySlugs": mapped,
        "mode": mode,
        "organizerName": bounded(organizer_name, 300, warnings, "organizerName"),
        "organizerInfo": bounded(org_description, 1000, warnings, "organizerInfo"),
        "startAt": draft_start,
        "endAt": draft_end,
        "currency": "VND",
    }
    return {
        "sourceId": str(source_id),
        "sourceKey": f"ticketbox.vn:{source_id}",
        "sourceOriginalId": str(detail.get("originalId") or summary.get("originalId") or source_id),
        "sourceInternalId": str(detail.get("id") or summary.get("id")),
        "sourceUrl": canonical_url(summary, detail),
        "sourceApiUrl": f"{API}/gin/api/v2/events/{source_id}",
        "detailStatus": detail_status,
        "ticketDetailsComplete": detail.get("_ticketDetailsComplete", detail_status == "complete"),
        "title": title,
        "descriptionHtml": description_html,
        "descriptionText": description_text,
        "sourceCategories": codes,
        "categorySlugs": mapped,
        "startAt": start,
        "endAt": end,
        "sourceEventStartAt": start,
        "sourceEventEndAt": end,
        "timezone": "Asia/Ho_Chi_Minh",
        "currency": "VND",
        "minPrice": money(detail.get("minTicketPrice", summary.get("price"))),
        "sourceStatus": detail.get("status"),
        "images": {
            "bannerUrl": detail.get("bannerURL") or summary.get("imageUrl"),
            "thumbnailUrl": summary.get("imageUrl") or detail.get("bannerURL"),
            "organizerLogoUrl": detail.get("orgLogoURL") or summary.get("orgLogoUrl"),
            "descriptionImageUrls": description_images,
        },
        "venue": {"name": venue_name, "province": None, "district": None, "ward": None,
                  "addressDetail": text(detail.get("address")), "sourceLocationId": detail.get("locationId")},
        "organizer": {"name": organizer_name, "description": org_description},
        "shows": shows,
        "catalogDraft": draft,
        "warnings": warnings,
    }


def atomic_write_json(path: Path, data: dict[str, Any]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", newline="\n",
                                         dir=path.parent, prefix=f".{path.name}.", suffix=".tmp", delete=False) as handle:
            temp = Path(handle.name)
            json.dump(data, handle, ensure_ascii=False, indent=2, allow_nan=False)
            handle.write("\n")
            handle.flush()
            os.fsync(handle.fileno())
        os.replace(temp, path)
    finally:
        if temp and temp.exists():
            temp.unlink()


def fetch_detail(client: PublicClient, summary: dict[str, Any]) -> dict[str, Any]:
    source_id = str(summary.get("originalId") or summary.get("id", ""))
    if not source_id.isdigit():
        raise CrawlError("Event id must be numeric")
    response = client.get_json(f"{API}/gin/api/v2/events/{source_id}")
    detail = response.get("data", {}).get("result")
    if (not isinstance(detail, dict) or str(detail.get("originalId") or detail.get("id")) != source_id
            or not detail.get("title")):
        raise CrawlError("Unexpected detail response schema or mismatched event id")
    script_dir = str(Path(__file__).resolve().parent)
    if script_dir not in sys.path:
        sys.path.insert(0, script_dir)
    from ticketbox_details import hydrate_ticket_groups
    return hydrate_ticket_groups(client, detail)


def public_id(summary: dict[str, Any]) -> str:
    value = str(summary.get("originalId") or summary.get("id", ""))
    if not value.isdigit():
        raise CrawlError("Event id must be numeric")
    return value


class KnownEvents:
    """Match completed records before requesting details, without comparing price/inventory."""

    def __init__(self, events):
        self.ids: set[str] = set()
        self.urls: set[str] = set()
        self.basics: dict[tuple[str, str], set[str | None]] = {}
        for event in events:
            self.add(event)

    @staticmethod
    def clean(value):
        value = text(value)
        return " ".join(unicodedata.normalize("NFKC", value).casefold().split()) if value else None

    def add(self, event):
        # Interrupted first-time captures may finish later; summary-only captures
        # can still be enriched by the first full crawl.
        if event.get("detailStatus") != "complete" or event.get("ticketDetailsComplete") is False:
            return
        self.ids.add(str(event["sourceId"]))
        if event.get("sourceUrl"):
            try:
                self.urls.add(event_url(event["sourceUrl"])[1])
            except (CrawlError, ValueError, TypeError):
                pass
        title, start = self.clean(event.get("title")), timestamp(event.get("startAt"), [], "startAt")
        if title and start:
            venue = event.get("venue") or {}
            venue_name = venue.get("name") if isinstance(venue, dict) else venue
            self.basics.setdefault((title, start), set()).add(self.clean(venue_name))

    def match(self, summary):
        if public_id(summary) in self.ids:
            return "id"
        if summary.get("deeplink"):
            try:
                if event_url(summary["deeplink"])[1] in self.urls:
                    return "url"
            except (CrawlError, ValueError, TypeError):
                pass
        title = self.clean(summary.get("name"))
        start = timestamp(summary.get("day"), [], "day")
        venues = self.basics.get((title, start)) if title and start else None
        if venues:
            venue = summary.get("venue")
            venue_name = self.clean(venue.get("name") if isinstance(venue, dict) else venue)
            if not venue_name or None in venues or venue_name in venues:
                return "basic"
        return None


def crawl(args: argparse.Namespace, client: PublicClient, output: dict[str, Any], *,
          on_event=None, on_checkpoint=None, checkpoint=None, on_batch=None, on_known=None) -> None:
    """Walk source pages; checkpoint pending items before processing each batch.

    Limits apply to this invocation, so --resume can advance through another batch.
    Completed entities are saved immediately by on_event, including nested tickets.
    """
    checkpoint = checkpoint or {}
    seen = set(checkpoint.get("seenIds", []))
    attempted = set(seen)
    positions = {e["sourceId"]: i for i, e in enumerate(output["events"])}
    processed = 0
    failed = list(checkpoint.get("failedEvents", []))
    phase = checkpoint.get("phase", "urls" if args.event_url else "search")
    page = checkpoint.get("page", 1)
    pending = checkpoint.get("pendingEvents")
    has_more = checkpoint.get("hasMore", False)
    page_had_new = checkpoint.get("pageHadNew", False)

    def save():
        if on_checkpoint:
            on_checkpoint({"phase": phase, "page": page, "pendingEvents": pending,
                           "hasMore": has_more, "pageHadNew": page_had_new,
                           "seenIds": sorted(seen), "failedEvents": failed,
                           "stats": output["stats"]})

    def append_event(summary):
        nonlocal processed
        if not isinstance(summary, dict) or not summary.get("name"):
            raise CrawlError("Unexpected search event schema (id/name missing)")
        source_id = public_id(summary)
        if source_id in attempted:
            output["stats"]["duplicatesSkipped"] += 1
            return False
        status = "skipped" if args.summary_only else "complete"
        if not args.summary_only:
            try:
                detail = fetch_detail(client, summary)
                if detail.get("_ticketDetailsComplete") is False:
                    status = "partial"
                    output["errors"].append({"stage": "ticket_details", "sourceId": source_id,
                                              "message": "; ".join(detail.get("_detailWarnings", [])) or "Ticket details incomplete"})
                event = normalize_event(summary, detail, detail_status=status)
            except RateLimitError:
                raise
            except (CrawlError, TypeError, AttributeError, ValueError) as exc:
                status = "failed"
                output["errors"].append({"stage": "detail", "sourceId": source_id, "message": str(exc)})
                event = normalize_event(summary, detail_status=status)
        else:
            event = normalize_event(summary, detail_status=status)
        if on_event:
            event = on_event(event) or event
        if source_id in positions:
            output["events"][positions[source_id]] = event
        else:
            positions[source_id] = len(output["events"])
            output["events"].append(event)
        attempted.add(source_id)
        if status not in {"failed", "partial"}:
            seen.add(source_id)
        else:
            failed.append(summary)
        processed += 1
        output["stats"]["eventsCrawled"] = processed
        if status == "complete":
            output["stats"]["detailsFetched"] = output["stats"].get("detailsFetched", 0) + 1
        print(f"[{processed}] {event['title']} ({status})", file=sys.stderr)
        return True

    if phase == "urls" and pending is None:
        pending = []
        for url in args.event_url:
            source_id, canonical = event_url(url)
            pending.append({"id": source_id, "name": canonical.rsplit("/", 1)[-1], "deeplink": canonical})
    if phase == "retry":
        pending = pending if pending is not None else failed
        failed = []
        attempted.difference_update(public_id(e) for e in pending)
    start_page = page
    save()
    while True:
        try:
            if phase == "search" and pending is None:
                if page >= start_page + args.max_pages:
                    output["stopReason"] = "max_pages_reached"
                    save()
                    return
                params: dict[str, Any] = {"page": page, "limit": args.page_size}
                for key, value in (("q", args.query), ("cate", args.category), ("from", args.from_date), ("to", args.to_date)):
                    if value:
                        params[key] = value
                if args.from_date:
                    params["at"] = "custom-date"
                response = client.get_json(f"{API}/search/v2/events?{urlencode(params)}")
                data = response.get("data")
                if not isinstance(data, dict) or not isinstance(data.get("results"), list):
                    raise CrawlError("Unexpected search response schema: data.results missing")
                pagination = data.get("pagination")
                if not isinstance(pagination, dict) or not isinstance(pagination.get("hasMore"), bool):
                    raise CrawlError("Unexpected search pagination: hasMore missing")
                if pagination.get("currentPage", page) != page:
                    raise CrawlError("Source returned the wrong page")
                pending = data["results"]
                has_more = pagination["hasMore"]
                page_had_new = False
                output["stats"]["pagesFetched"] += 1
                save()
            while pending:
                source_id = public_id(pending[0]) if isinstance(pending[0], dict) else None
                if source_id not in attempted and on_known and on_known(pending[0]):
                    seen.add(source_id)
                    attempted.add(source_id)
                    page_had_new = True
                    output["stats"]["knownSkipped"] = output["stats"].get("knownSkipped", 0) + 1
                    output["stats"]["duplicatesSkipped"] += 1
                    pending = pending[1:]
                    save()
                    continue
                if args.limit and processed >= args.limit and source_id not in attempted:
                    output["stopReason"] = "limit_reached"
                    save()
                    return
                page_had_new = append_event(pending[0]) or page_had_new
                pending = pending[1:]
                save()
            if phase != "search" or not has_more:
                if failed:
                    phase, pending = "retry", failed
                    failed = []
                    save()
                    output["stopReason"] = "details_pending"
                    output["complete"] = False
                    if not output["errors"]:
                        output["errors"].append({"stage": "detail", "message": f"{len(pending)} event details pending retry"})
                    return
                else:
                    # A finished checkpoint is never resumed as a fresh partial run.
                    save()
                output["stopReason"] = "explicit_urls_complete" if args.event_url else "source_exhausted"
                output["complete"] = not output["errors"]
                return
            if not page_had_new:
                raise CrawlError("Pagination returned no new events while hasMore=true")
            page += 1
            pending, page_had_new = None, False
            save()
            if args.limit and processed >= args.limit:
                output["stopReason"] = "limit_reached"
                return
            if on_batch:
                on_batch()
        except RateLimitError:
            save()
            raise
        except (CrawlError, TypeError, AttributeError, ValueError) as exc:
            output["errors"].append({"stage": "search" if phase == "search" else "detail",
                                      "page": page, "message": str(exc)})
            output["stopReason"] = "search_failed" if phase == "search" else "detail_failed"
            save()
            return


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--output", type=Path, default=ROOT / "data/ticketbox/events.json")
    parser.add_argument("--limit", type=int, default=50, help="Maximum unique events; 0 = all within max-pages (default: 50)")
    parser.add_argument("--max-pages", type=int, default=100)
    parser.add_argument("--page-size", "--batch-size", dest="page_size", type=int, default=20)
    parser.add_argument("--query", help="Search keyword")
    parser.add_argument("--category", help="Ticketbox category code, e.g. music or sport")
    parser.add_argument("--from-date", help="First event date, YYYY-MM-DD (Vietnam local date)")
    parser.add_argument("--to-date", help="Last event date, YYYY-MM-DD (Vietnam local date)")
    parser.add_argument("--event-url", action="append", default=[], help="Public detail URL; can be repeated")
    parser.add_argument("--summary-only", action="store_true", help="Skip event details, shows and ticket types")
    parser.add_argument("--delay", type=float, help="Use a fixed request interval instead of delay-min/max")
    parser.add_argument("--delay-min", type=float, default=1.0)
    parser.add_argument("--delay-max", type=float, default=3.0)
    parser.add_argument("--batch-pause-min", type=float, default=3.0)
    parser.add_argument("--batch-pause-max", type=float, default=7.0)
    parser.add_argument("--state", type=Path, help="SQLite state path; default: output path with .sqlite3 extension")
    parser.add_argument("--changes-output", type=Path, help="RFC 6902 changes JSON; default: <output-stem>.changes.json")
    parser.add_argument("--resume", action="store_true", help="Continue the latest unfinished matching scan")
    parser.add_argument("--restart-scan", action="store_true", help="Start at page 1, including in watch mode")
    parser.add_argument("--watch", action="store_true", help="Repeat sequentially until Ctrl+C or a limit")
    parser.add_argument("--interval-min", type=float, default=900, help="Minimum seconds between completed runs")
    parser.add_argument("--interval-max", type=float, default=1800, help="Maximum seconds between completed runs")
    parser.add_argument("--at", action="append", default=[], metavar="HH:MM", help="Daily Vietnam time; repeat for multiple slots")
    parser.add_argument("--hours", type=float, help="Run for this many hours; implies watch")
    parser.add_argument("--max-runs", type=int, default=0, help="Stop after N runs; 0 = unlimited in watch mode")
    parser.add_argument("--run-immediately", action="store_true", help="Also run now when using daily --at slots")
    parser.add_argument("--timeout", type=float, default=30.0)
    parser.add_argument("--retries", type=int, default=2)
    parser.add_argument("--strict", action="store_true", help="Exit 1 for any incomplete or partial export")
    return parser


def scan_filters(args) -> dict[str, Any]:
    return {"query": args.query, "category": args.category, "fromDate": args.from_date,
            "toDate": args.to_date, "eventUrls": [event_url(u)[1] for u in args.event_url],
            "pageSize": args.page_size, "summaryOnly": args.summary_only, "existingPolicy": "skip-known"}


def bootstrap_snapshot(store, path: Path) -> None:
    """Migrate an existing v1/v2 JSON snapshot into a fresh state without network."""
    if not path.exists() or store.list_events():
        return
    try:
        snapshot = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        # Never treat arbitrary files as crawler state. A failed crawl leaves it untouched.
        return
    if (not isinstance(snapshot, dict) or snapshot.get("source") != "ticketbox.vn"
            or not isinstance(snapshot.get("events"), list)):
        return
    # Validate the complete input before the first durable mutation.
    for event in snapshot["events"]:
        if not isinstance(event, dict) or not str(event.get("sourceId", "")).isdigit():
            raise CrawlError("Existing JSON contains an invalid event; refusing migration")
        previous_id = str(event["sourceId"])
        public = str(event.get("sourceOriginalId") or previous_id)
        if not public.isdigit():
            raise CrawlError("Existing JSON contains an invalid original event id")
        event["sourceInternalId"] = event.get("sourceInternalId") or previous_id
        event["sourceId"] = public
        event["sourceOriginalId"] = public
        event["sourceKey"] = f"ticketbox.vn:{public}"
        event["sourceApiUrl"] = f"{API}/gin/api/v2/events/{public}"
    json.dumps(snapshot["events"], ensure_ascii=False, allow_nan=False)
    run = store.start_run({"bootstrap": str(path.resolve())})
    for event in snapshot["events"]:
        store.observe(run["id"], event)
    store.finish_run(run["id"], "completed", True, {"imported": len(snapshot["events"])})


def run_once(args, store) -> int:
    filters = scan_filters(args)
    resumed = args.resume or ((args.watch or args.at or args.hours is not None) and not args.restart_scan)
    run = store.start_run(filters, resume=resumed)
    run_id = run["id"]
    checkpoint = run.get("checkpoint") or {}
    stats = {"pagesFetched": 0, "eventsCrawled": 0, "eventsExported": 0, "detailsFetched": 0,
             "duplicatesSkipped": 0, "showsExported": 0, "ticketTypesExported": 0, "httpRequests": 0}
    stats.update(checkpoint.get("stats", {}))
    stats.update(eventsCrawled=0, detailsFetched=0, knownSkipped=0, httpRequests=0)
    output: dict[str, Any] = {
        "schemaVersion": 2, "source": "ticketbox.vn", "crawledAt": utc_now(), "completedAt": None,
        "runId": run_id, "resumed": run["resumed"],
        "filters": {**filters, "limit": args.limit, "maxPages": args.max_pages},
        "stats": stats, "complete": False, "stopReason": None,
        "events": store.run_events(run_id) if run["resumed"] else [], "errors": [],
    }
    low = args.delay if args.delay is not None else args.delay_min
    high = args.delay if args.delay is not None else args.delay_max
    client = PublicClient(low, args.timeout, args.retries, delay_max=high, on_cooldown=store.set_cooldown)
    client.last_request = getattr(args, "_last_request", 0.0)
    interrupted = False
    known = KnownEvents(store.list_events())

    def save_new(event):
        result = store.observe(run_id, event)["event"]
        known.add(result)
        return result
    try:
        cooldown = store.cooldown_until()
        if cooldown:
            until = datetime.fromisoformat(cooldown.replace("Z", "+00:00"))
            if until > datetime.now(timezone.utc):
                raise RateLimitError("Shared cooldown is active; no request was sent", until.timestamp())
        client._check_robots(SITE + "/search")
        crawl(args, client, output,
              checkpoint=checkpoint,
              on_event=save_new, on_known=known.match,
              on_checkpoint=lambda cursor: store.save_checkpoint(run_id, cursor),
              on_batch=lambda: sleep_interruptibly(random.uniform(args.batch_pause_min, args.batch_pause_max)))
    except KeyboardInterrupt:
        interrupted = True
        output["stopReason"] = "interrupted"
        output["errors"].append({"stage": "crawl", "message": "Interrupted by user; checkpoint retained"})
    except RateLimitError as exc:
        retry_at = datetime.fromtimestamp(exc.until, timezone.utc).isoformat()
        store.set_cooldown(retry_at)
        output["stopReason"] = "rate_limited"
        output["errors"].append({"stage": "cooldown", "retryAt": retry_at, "message": str(exc)})
    except CrawlError as exc:
        output["stopReason"] = "crawl_failed"
        output["errors"].append({"stage": "crawl", "message": str(exc)})
    output["completedAt"] = utc_now()
    args._last_request = client.last_request
    observed = output["events"]
    all_events = store.list_events()
    stats["eventsExported"] = len(all_events)
    stats["showsExported"] = sum(len(e["shows"]) for e in all_events)
    stats["ticketTypesExported"] = sum(len(s["ticketTypes"]) for e in all_events for s in e["shows"])
    stats["httpRequests"] = client.requests
    stats["rateLimits"] = getattr(client, "rate_limits", 0)
    stats.update(store.run_counts(run_id))
    status = "completed" if output["complete"] else "interrupted" if interrupted else "partial"
    store.finish_run(run_id, status, output["complete"], stats)
    if output["errors"] and not observed:
        print("Crawl failed before exporting events; existing output file was preserved.", file=sys.stderr)
        for error in output["errors"]:
            print(error.get("retryAt", ""), error["message"], file=sys.stderr)
        return 130 if interrupted else 1
    output["events"] = all_events
    output["stateFile"] = str(args.state.resolve())
    output["changesFile"] = str(args.changes_output.resolve())
    try:
        atomic_write_json(args.changes_output, {"schemaVersion": 1, "source": "ticketbox.vn",
                          "runId": run_id, "completedAt": output["completedAt"],
                          "changes": store.run_changes(run_id)})
        atomic_write_json(args.output, output)
    except OSError as exc:
        print(f"Cannot write output file: {exc}; SQLite state was retained", file=sys.stderr)
        return 1
    print(json.dumps({"output": str(args.output.resolve()), "runId": run_id, "resumed": run["resumed"],
                      "complete": output["complete"], "stopReason": output["stopReason"],
                      "errors": len(output["errors"]), **stats}, ensure_ascii=False))
    if interrupted:
        return 130
    return 1 if output["errors"] or (args.strict and not output["complete"]) else 0


def main(argv: list[str] | None = None) -> int:
    # Permit both CLI execution and import-by-path in offline tests from any cwd.
    script_dir = str(Path(__file__).resolve().parent)
    if script_dir not in sys.path:
        sys.path.insert(0, script_dir)
    from contextlib import ExitStack
    from ticketbox_schedule import parse_times, run_loop
    from ticketbox_state import StateStore, RunLock

    parser = build_parser()
    args = parser.parse_args(argv)
    if args.limit < 0 or args.max_pages < 1 or not 1 <= args.page_size <= 100:
        parser.error("limit >= 0, max-pages >= 1, and page-size between 1 and 100 are required")
    low = args.delay if args.delay is not None else args.delay_min
    high = args.delay if args.delay is not None else args.delay_max
    if (not math.isfinite(low) or low < 0.5 or not math.isfinite(high) or high < low
            or not math.isfinite(args.timeout) or args.timeout <= 0):
        parser.error("delay range must be finite with 0.5 <= min <= max; timeout must be finite and > 0")
    if (not math.isfinite(args.batch_pause_min) or args.batch_pause_min < 0
            or not math.isfinite(args.batch_pause_max) or args.batch_pause_max < args.batch_pause_min):
        parser.error("batch pause range must be finite with 0 <= min <= max")
    if not 0 <= args.retries <= 5:
        parser.error("retries must be between 0 and 5")
    if bool(args.from_date) != bool(args.to_date):
        parser.error("from-date and to-date must be supplied together")
    if args.from_date:
        try:
            first, last = date.fromisoformat(args.from_date), date.fromisoformat(args.to_date)
            if first > last:
                raise ValueError("from-date must not be after to-date")
        except ValueError as exc:
            parser.error(f"Invalid date range: {exc}")
    if args.event_url and (args.summary_only or args.query or args.category or args.from_date):
        parser.error("event-url cannot be combined with summary-only or search filters")
    if args.resume and args.restart_scan:
        parser.error("resume and restart-scan cannot be combined")
    try:
        for url in args.event_url:
            event_url(url)
        times = parse_times(args.at)
    except (CrawlError, ValueError) as exc:
        parser.error(str(exc))
    if (not math.isfinite(args.interval_min) or args.interval_min <= 0
            or not math.isfinite(args.interval_max) or args.interval_max < args.interval_min):
        parser.error("interval range must be finite with 0 < min <= max")
    if args.hours is not None and (not math.isfinite(args.hours) or args.hours <= 0):
        parser.error("hours must be finite and greater than zero")
    if args.max_runs < 0:
        parser.error("max-runs cannot be negative")
    loop = args.watch or bool(args.at) or args.hours is not None
    if not loop and (args.max_runs or args.run_immediately):
        parser.error("max-runs and run-immediately require watch, at, or hours")
    args.state = args.state or args.output.with_suffix(".sqlite3")
    args.changes_output = args.changes_output or args.output.with_name(args.output.stem + ".changes.json")
    if len({str(p.resolve()).casefold() for p in (args.output, args.state, args.changes_output)}) != 3:
        parser.error("output, state, and changes-output must be different files")
    try:
        with ExitStack() as stack:
            for path in (args.state, args.output):
                stack.enter_context(RunLock(Path(str(path) + ".lock")))
            store = stack.enter_context(StateStore(args.state))
            bootstrap_snapshot(store, args.output)
            if not loop:
                return run_once(args, store)
            def cooldown():
                value = store.cooldown_until()
                return datetime.fromisoformat(value.replace("Z", "+00:00")) if value else None
            return run_loop(lambda: run_once(args, store), interval_min=args.interval_min,
                            interval_max=args.interval_max, at_times=times or None,
                            duration_hours=args.hours, max_runs=args.max_runs,
                            run_immediately=args.run_immediately, cooldown_until=cooldown,
                            on_wait=lambda seconds: print(f"Next crawl in {seconds:.1f}s", file=sys.stderr))
    except KeyboardInterrupt:
        return 130
    except (OSError, sqlite3.Error, ValueError, RuntimeError, CrawlError) as exc:
        print(f"Crawler stopped: {exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
