"""Offline regression tests for the public Ticketbox export tool."""

from contextlib import redirect_stderr, redirect_stdout
from copy import deepcopy
from http.client import IncompleteRead
import importlib.util
from io import StringIO
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import MagicMock, patch
from urllib.parse import parse_qs, urlsplit
from urllib.request import Request


SCRIPT = Path(__file__).resolve().parents[1] / "crawl_ticketbox.py"
SPEC = importlib.util.spec_from_file_location("crawl_ticketbox", SCRIPT)
crawler = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(crawler)


def summary(source_id=123):
    return {
        "id": source_id, "name": "Đêm nhạc & bạn", "price": 0,
        "day": "2027-01-02T12:00:00Z", "url": "dem-nhac",
        "deeplink": f"https://ticketbox.vn/dem-nhac-{source_id}?utm_source=search#tickets",
        "imageUrl": "https://images.example/banner.jpg",
    }


def detail(source_id=123):
    return {
        "id": source_id, "title": "Đêm nhạc &amp; bạn", "url": "dem-nhac",
        "description": '<p>Xin chào <b>Việt Nam</b> &amp; bạn!</p><script>bad()</script>'
                       '<img src="https://images.example/full.jpg">',
        "categoriesV2": ["music", "music", "others"],
        "venue": "Nhà hát", "address": "Số 1, Đường A", "orgName": "Ban tổ chức",
        "orgDescription": "<p>Thông tin ban tổ chức</p>", "minTicketPrice": 0,
        "startTime": "2027-01-02T19:00:00+07:00", "endTime": "2027-01-02T21:00:00+07:00",
        "showings": [{
            "id": 90709071747603, "startTime": "2027-01-02T12:00:00Z",
            "endTime": "2027-01-02T14:00:00Z", "status": "book_now",
            "ticketTypes": [{
                "id": 777, "name": "Vé thường", "description": "<p>Chỗ ngồi &amp; nước</p>",
                "price": 0, "originalPrice": 100000, "minQtyPerOrder": 1, "maxQtyPerOrder": 4,
                "startTime": "2026-12-06T02:00:00Z", "endTime": "2027-01-02T10:00:00Z",
                "availableQuantity": 42, "status": "book_now",
            }],
        }],
    }


def page(results, has_more=False):
    return {"data": {"results": results, "pagination": {"hasMore": has_more}}}


class FakeClient:
    def __init__(self, pages=None, details=None):
        self.pages = pages or {}
        self.details = details or {}
        self.urls = []
        self.requests = 0

    def _check_robots(self, url):
        pass

    def get_json(self, url):
        self.urls.append(url)
        self.requests += 1
        path = urlsplit(url).path
        if path == "/search/v2/events":
            result = self.pages[int(parse_qs(urlsplit(url).query)["page"][0])]
        else:
            source_id = int(path.rsplit("/", 1)[-1])
            result = self.details.get(source_id, {"data": {"result": detail(source_id)}})
        if isinstance(result, BaseException):
            raise result
        return deepcopy(result)


def output_state():
    return {"events": [], "errors": [], "stats": {"pagesFetched": 0, "duplicatesSkipped": 0},
            "complete": False, "stopReason": None}


def run_crawl(client, *options):
    args = crawler.build_parser().parse_args(list(options))
    output = output_state()
    with redirect_stderr(StringIO()):
        crawler.crawl(args, client, output)
    return output


class NormalizationTests(unittest.TestCase):
    def test_money_preserves_zero_and_rejects_missing_negative_or_nonfinite(self):
        self.assertEqual(crawler.money(0), 0)
        self.assertEqual(crawler.money("100000"), 100000)
        self.assertEqual(crawler.money("1.25"), 1.25)
        for value in [None, "", True, False, -1, "NaN", "Infinity", float("nan")]:
            with self.subTest(value=value):
                self.assertIsNone(crawler.money(value))

    def test_timestamp_normalizes_offset_to_utc_and_warns_for_naive(self):
        warnings = []
        self.assertEqual(crawler.timestamp("2027-01-02T19:00:00+07:00", warnings, "start"),
                         "2027-01-02T12:00:00Z")
        self.assertIsNone(crawler.timestamp(None, warnings, "missing"))
        self.assertEqual(warnings, [])
        self.assertIsNone(crawler.timestamp("2027-01-02T19:00:00", warnings, "start"))
        self.assertEqual(len(warnings), 1)
        self.assertIn("timezone", warnings[0])

    def test_html_text_ignores_active_content_and_deduplicates_images(self):
        value = '<p>Xin&nbsp; chào &amp; bạn</p><style>bad css</style><script>bad js</script>'
        value += '<noscript>fallback</noscript><p>Dòng 2<br/>Dòng 3</p>'
        value += '<img src="https://images.example/a.png"><img src="https://images.example/a.png">'
        value += '<img src="javascript:bad()"><img src="data:text/plain,abc">'
        rendered, images = crawler.parse_description(value)
        self.assertEqual(rendered, "Xin chào & bạn\nDòng 2\nDòng 3")
        self.assertEqual(images, ["https://images.example/a.png"])

    def test_event_retains_source_html_and_full_text_while_bounding_draft(self):
        source = detail()
        source["description"] = "<p>" + "ấ" * 4500 + "</p>"
        source["title"] = "A" * 350
        source["orgDescription"] = "B" * 1200
        event = crawler.normalize_event(summary(), source)
        self.assertEqual(event["descriptionHtml"], source["description"])
        self.assertEqual(len(event["descriptionText"]), 4500)
        self.assertEqual(len(event["title"]), 350)
        self.assertEqual(len(event["catalogDraft"]["description"]), 4000)
        self.assertEqual(len(event["catalogDraft"]["title"]), 300)
        self.assertEqual(len(event["catalogDraft"]["organizerInfo"]), 1000)
        self.assertGreaterEqual(sum("truncated" in w for w in event["warnings"]), 3)

    def test_category_mapping_preserves_unknown_category_and_emits_warning(self):
        event = crawler.normalize_event(summary(), detail())
        self.assertEqual(event["sourceCategories"], ["music", "others"])
        self.assertEqual(event["categorySlugs"], ["live-music"])
        self.assertTrue(any("others" in w for w in event["warnings"]))
        self.assertEqual(event["catalogDraft"]["currency"], "VND")
        self.assertFalse(event["catalogDraft"]["readyToImport"])
        self.assertIn("bannerMediaId", event["catalogDraft"]["missingRequirements"])

    def test_ids_are_strings_and_public_quantity_is_not_capacity(self):
        event = crawler.normalize_event(summary(), detail())
        show = event["shows"][0]
        ticket = show["ticketTypes"][0]
        self.assertEqual(event["sourceId"], "123")
        self.assertEqual(show["sourceId"], "90709071747603")
        self.assertEqual(ticket["sourceId"], "777")
        self.assertIsNone(ticket["capacity"])
        self.assertEqual(ticket["price"], 0)
        self.assertEqual(ticket["saleStartAt"], "2026-12-06T02:00:00Z")
        self.assertEqual(ticket["saleEndAt"], "2027-01-02T10:00:00Z")
        self.assertEqual(event["startAt"], "2027-01-02T12:00:00Z")
        self.assertEqual(event["sourceUrl"], "https://ticketbox.vn/dem-nhac-123")

    def test_numeric_source_type_does_not_define_catalog_mode(self):
        source = detail()
        source.pop("venue")
        source["type"] = 1
        event = crawler.normalize_event(summary(), source)
        self.assertIsNone(event["catalogDraft"]["mode"])
        self.assertIn("mode", event["catalogDraft"]["missingRequirements"])
        source["isOnline"] = True
        self.assertEqual(crawler.normalize_event(summary(), source)["catalogDraft"]["mode"], 1)

    def test_venue_string_is_not_an_authoritative_online_offline_flag(self):
        for venue in ["Online", "Trực tuyến", "Nhà hát"]:
            with self.subTest(venue=venue):
                source = detail()
                source["venue"] = venue
                event = crawler.normalize_event(summary(), source)
                self.assertIsNone(event["catalogDraft"]["mode"])
                self.assertIn("mode", event["catalogDraft"]["missingRequirements"])
                source["isOnline"] = False
                offline = crawler.normalize_event(summary(), source)
                self.assertEqual(offline["catalogDraft"]["mode"], 0)
                self.assertIn("localVenueId", offline["catalogDraft"]["missingRequirements"])

    def test_time_range_compares_instants_with_mixed_fractional_precision(self):
        source = detail()
        source["startTime"] = "2027-01-02T12:00:00Z"
        source["endTime"] = "2027-01-02T12:00:00.100000Z"
        event = crawler.normalize_event(summary(), source)
        self.assertFalse(any("not after" in w for w in event["warnings"]))
        source["startTime"], source["endTime"] = source["endTime"], source["startTime"]
        event = crawler.normalize_event(summary(), source)
        self.assertTrue(any("not after" in w for w in event["warnings"]))

    def test_source_ticket_groups_are_merged_without_duplicate_ids(self):
        source = detail()
        ticket = source["showings"][0]["ticketTypes"][0]
        source["showings"][0]["ticketTypeGroups"] = [{"ticketTypes": [deepcopy(ticket), {"id": 888, "name": "VIP", "price": 200000}]}]
        event = crawler.normalize_event(summary(), source)
        self.assertEqual([t["sourceId"] for t in event["shows"][0]["ticketTypes"]], ["777", "888"])

    def test_image_only_description_is_explicitly_warned(self):
        source = detail()
        source["description"] = '<img src="https://images.example/poster.jpg">'
        event = crawler.normalize_event(summary(), source)
        self.assertEqual(event["descriptionText"], "")
        self.assertTrue(any("images only" in w for w in event["warnings"]))

    def test_legacy_event_retains_internal_id_but_uses_public_original_id(self):
        listing = summary(939)
        listing["originalId"] = 88435
        listing["deeplink"] = "https://ticketbox.vn/dem-nhac-88435?utm_source=search"
        source = detail(939)
        source["originalId"] = 88435
        event = crawler.normalize_event(listing, source)
        self.assertEqual(event["sourceId"], "88435")
        self.assertEqual(event["sourceOriginalId"], "88435")
        self.assertEqual(event["sourceInternalId"], "939")
        self.assertEqual(event["sourceApiUrl"], f"{crawler.API}/gin/api/v2/events/88435")
        self.assertEqual(event["sourceUrl"], "https://ticketbox.vn/dem-nhac-88435")
        fallback = crawler.normalize_event(listing, detail_status="failed")
        self.assertEqual(fallback["sourceId"], "88435")
        self.assertEqual(fallback["sourceInternalId"], "939")


class UrlTests(unittest.TestCase):
    def test_event_url_removes_query_fragment_and_trailing_slash(self):
        self.assertEqual(crawler.event_url("https://ticketbox.vn/dem-nhac-123/?utm_source=x#tickets"),
                         ("123", "https://ticketbox.vn/dem-nhac-123"))

    def test_event_url_rejects_non_public_or_non_event_addresses(self):
        invalid = ["http://ticketbox.vn/dem-nhac-123", "https://evil.example/dem-nhac-123",
                   "https://ticketbox.vn.evil.example/dem-nhac-123", "https://user:pass@ticketbox.vn/dem-nhac-123",
                   "https://ticketbox.vn:8080/dem-nhac-123", "https://api-v2.ticketbox.vn/dem-nhac-123",
                   "https://ticketbox.vn/search", "https://ticketbox.vn/nested/event-123",
                   "https://ticketbox.vn/dem-nhac-no-id"]
        for url in invalid:
            with self.subTest(url=url), self.assertRaises(crawler.CrawlError):
                crawler.event_url(url)

    def test_redirect_handler_blocks_redirect_to_other_origins(self):
        handler = crawler.SourceRedirectHandler()
        request = Request("https://ticketbox.vn/dem-nhac-123")
        with self.assertRaises(crawler.CrawlError):
            handler.redirect_request(request, None, 302, "Found", {}, "https://127.0.0.1/private")


class CrawlTests(unittest.TestCase):
    def test_legacy_detail_request_uses_original_id_and_accepts_internal_response_id(self):
        listing = summary(939)
        listing["originalId"] = 88435
        source = detail(939)
        source["originalId"] = 88435
        client = FakeClient(details={88435: {"data": {"result": source}}})
        result = crawler.fetch_detail(client, listing)
        self.assertEqual(result["id"], 939)
        self.assertEqual(client.urls, [f"{crawler.API}/gin/api/v2/events/88435"])

    def test_legacy_detail_original_id_mismatch_is_rejected(self):
        listing = summary(939)
        listing["originalId"] = 88435
        source = detail(939)
        source["originalId"] = 88436
        client = FakeClient(details={88435: {"data": {"result": source}}})
        with self.assertRaisesRegex(crawler.CrawlError, "mismatched event id"):
            crawler.fetch_detail(client, listing)

    def test_dedup_uses_legacy_original_id_across_different_internal_ids(self):
        first, duplicate = summary(939), summary(940)
        first["originalId"] = duplicate["originalId"] = 88435
        source = detail(939)
        source["originalId"] = 88435
        client = FakeClient({1: page([first, duplicate])}, {88435: {"data": {"result": source}}})
        output = run_crawl(client)
        self.assertTrue(output["complete"])
        self.assertEqual([e["sourceId"] for e in output["events"]], ["88435"])
        self.assertEqual(output["stats"]["duplicatesSkipped"], 1)
        self.assertEqual(sum("/gin/" in u for u in client.urls), 1)

    def test_multiple_pages_deduplicate_by_event_id(self):
        client = FakeClient({1: page([summary(1), summary(2)], True),
                             2: page([summary(2), summary(3)])})
        output = run_crawl(client, "--limit", "0")
        self.assertEqual([e["sourceId"] for e in output["events"]], ["1", "2", "3"])
        self.assertEqual(output["stats"]["duplicatesSkipped"], 1)
        self.assertEqual(output["stats"]["pagesFetched"], 2)
        self.assertTrue(output["complete"])
        self.assertEqual(output["stopReason"], "source_exhausted")
        self.assertEqual(sum("/gin/" in u for u in client.urls), 3)

    def test_limit_stops_before_fetching_another_detail(self):
        client = FakeClient({1: page([summary(1), summary(2), summary(3)], True)})
        output = run_crawl(client, "--limit", "2")
        self.assertEqual(len(output["events"]), 2)
        self.assertEqual(len(client.urls), 3)
        self.assertFalse(output["complete"])
        self.assertEqual(output["stopReason"], "limit_reached")

    def test_exact_limit_can_be_complete_when_final_page_is_exhausted(self):
        output = run_crawl(FakeClient({1: page([summary(1), summary(2)])}), "--limit", "2")
        self.assertTrue(output["complete"])

    def test_max_pages_is_reported_as_partial(self):
        output = run_crawl(FakeClient({1: page([summary(1)], True)}), "--limit", "0", "--max-pages", "1")
        self.assertFalse(output["complete"])
        self.assertEqual(output["stopReason"], "max_pages_reached")

    def test_repeated_page_with_has_more_fails_instead_of_looping(self):
        client = FakeClient({1: page([summary(1)], True), 2: page([summary(1)], True)})
        output = run_crawl(client, "--limit", "0")
        self.assertEqual(output["stopReason"], "search_failed")
        self.assertIn("no new events", output["errors"][0]["message"])
        self.assertEqual(len(output["events"]), 1)

    def test_empty_page_with_has_more_is_not_marked_complete(self):
        output = run_crawl(FakeClient({1: page([], True)}))
        self.assertFalse(output["complete"])
        self.assertEqual(output["stopReason"], "search_failed")

    def test_missing_pagination_is_not_silently_treated_as_finished(self):
        output = run_crawl(FakeClient({1: {"data": {"results": [summary()]}}}))
        self.assertEqual(output["events"], [])
        self.assertEqual(output["stopReason"], "search_failed")
        self.assertIn("pagination", output["errors"][0]["message"])

    def test_search_filters_are_urlencoded_and_dates_explicit(self):
        client = FakeClient({1: page([])})
        run_crawl(client, "--query", "nhạc & bạn", "--category", "music,sport",
                  "--from-date", "2026-12-01", "--to-date", "2026-12-31")
        params = parse_qs(urlsplit(client.urls[0]).query)
        self.assertEqual(params["q"], ["nhạc & bạn"])
        self.assertEqual(params["cate"], ["music,sport"])
        self.assertEqual(params["from"], ["2026-12-01"])
        self.assertEqual(params["to"], ["2026-12-31"])
        self.assertEqual(params["at"], ["custom-date"])

    def test_detail_failure_keeps_summary_and_marks_export_partial(self):
        client = FakeClient({1: page([summary()])}, {123: crawler.CrawlError("HTTP 503")})
        output = run_crawl(client)
        self.assertEqual(len(output["events"]), 1)
        self.assertEqual(output["events"][0]["detailStatus"], "failed")
        self.assertEqual(output["events"][0]["title"], summary()["name"])
        self.assertEqual(output["events"][0]["shows"], [])
        self.assertFalse(output["complete"])
        self.assertEqual(output["errors"][0]["stage"], "detail")

    def test_mismatched_detail_id_is_reported_without_using_wrong_event(self):
        client = FakeClient({1: page([summary()])}, {123: {"data": {"result": detail(999)}}})
        output = run_crawl(client)
        self.assertEqual(output["events"][0]["sourceId"], "123")
        self.assertEqual(output["events"][0]["detailStatus"], "failed")
        self.assertIn("mismatched", output["errors"][0]["message"])

    def test_summary_only_avoids_detail_requests(self):
        client = FakeClient({1: page([summary()])})
        output = run_crawl(client, "--summary-only")
        self.assertEqual(len(client.urls), 1)
        self.assertEqual(output["events"][0]["detailStatus"], "skipped")
        self.assertEqual(output["events"][0]["minPrice"], 0)
        self.assertTrue(output["complete"])

    def test_explicit_urls_deduplicate_and_do_not_call_search(self):
        client = FakeClient()
        output = run_crawl(client, "--event-url", "https://ticketbox.vn/dem-nhac-123",
                           "--event-url", "https://ticketbox.vn/dem-nhac-123?utm_source=x")
        self.assertEqual(len(client.urls), 1)
        self.assertEqual(output["stats"]["duplicatesSkipped"], 1)
        self.assertTrue(output["complete"])
        self.assertEqual(output["stopReason"], "explicit_urls_complete")


class FileAndCliTests(unittest.TestCase):
    def invoke(self, client, path, *options):
        stdout, stderr = StringIO(), StringIO()
        with patch.object(crawler, "PublicClient", return_value=client), redirect_stdout(stdout), redirect_stderr(stderr):
            code = crawler.main(["--output", str(path), *options])
        return code, stdout.getvalue(), stderr.getvalue()

    def test_atomic_json_roundtrip_preserves_vietnamese_and_zero(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "nested" / "events.json"
            crawler.atomic_write_json(path, {"title": "Nhạc Việt", "price": 0})
            self.assertEqual(json.loads(path.read_text(encoding="utf-8")), {"title": "Nhạc Việt", "price": 0})
            self.assertIn("Nhạc Việt", path.read_text(encoding="utf-8"))

    def test_failed_atomic_replace_preserves_existing_file_and_cleans_temp(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "events.json"
            path.write_text('{"old": true}', encoding="utf-8")
            with patch.object(crawler.os, "replace", side_effect=PermissionError("locked")):
                with self.assertRaises(PermissionError):
                    crawler.atomic_write_json(path, {"new": True})
            self.assertEqual(json.loads(path.read_text(encoding="utf-8")), {"old": True})
            self.assertEqual(list(Path(folder).iterdir()), [path])

    def test_failure_before_first_event_does_not_overwrite_previous_file(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "events.json"
            path.write_text('{"old": true}', encoding="utf-8")
            code, _, stderr = self.invoke(FakeClient({1: crawler.CrawlError("offline")}), path)
            self.assertEqual(code, 1)
            self.assertIn("preserved", stderr)
            self.assertEqual(json.loads(path.read_text(encoding="utf-8")), {"old": True})

    def test_complete_export_has_correct_stats_and_zero_exit(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "events.json"
            code, stdout, _ = self.invoke(FakeClient({1: page([summary()])}), path, "--strict")
            self.assertEqual(code, 0)
            output = json.loads(path.read_text(encoding="utf-8"))
            self.assertTrue(output["complete"])
            self.assertEqual(output["stats"]["eventsExported"], 1)
            self.assertEqual(output["stats"]["detailsFetched"], 1)
            self.assertEqual(output["stats"]["showsExported"], 1)
            self.assertEqual(output["stats"]["ticketTypesExported"], 1)
            self.assertEqual(json.loads(stdout)["eventsExported"], 1)

    def test_limit_is_success_by_default_but_nonzero_with_strict(self):
        with tempfile.TemporaryDirectory() as folder:
            for strict, expected in [(False, 0), (True, 1)]:
                # Independent stores test strict exit semantics rather than
                # duplicate skipping across two intentionally repeated runs.
                path = Path(folder) / f"events-{strict}.json"
                second = {**summary(2), "name": "Một sự kiện khác"}
                options = ["--limit", "1"] + (["--strict"] if strict else [])
                code, _, _ = self.invoke(FakeClient({1: page([summary(1), second], True)}), path, *options)
                self.assertEqual(code, expected)
                output = json.loads(path.read_text(encoding="utf-8"))
                self.assertFalse(output["complete"])
                self.assertEqual(output["stopReason"], "limit_reached")

    def test_partial_detail_error_writes_diagnostics_and_returns_nonzero(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "events.json"
            client = FakeClient({1: page([summary()])}, {123: crawler.CrawlError("HTTP 503")})
            code, _, _ = self.invoke(client, path)
            output = json.loads(path.read_text(encoding="utf-8"))
            self.assertEqual(code, 1)
            self.assertEqual(output["stats"]["detailsFetched"], 0)
            self.assertEqual(len(output["errors"]), 1)

    def test_invalid_cli_inputs_fail_before_creating_client(self):
        cases = [["--delay", "0"], ["--delay", "nan"], ["--timeout", "inf"], ["--limit", "-1"],
                 ["--page-size", "101"], ["--retries", "6"], ["--from-date", "2026-12-01"],
                 ["--from-date", "2026-12-31", "--to-date", "2026-12-01"],
                 ["--event-url", "https://ticketbox.vn/event-123", "--summary-only"]]
        for options in cases:
            with self.subTest(options=options), patch.object(crawler, "PublicClient") as factory, redirect_stderr(StringIO()):
                with self.assertRaises(SystemExit) as raised:
                    crawler.main(options)
                self.assertEqual(raised.exception.code, 2)
                factory.assert_not_called()


class RobotsTests(unittest.TestCase):
    def test_denied_path_is_not_fetched(self):
        client = crawler.PublicClient()
        with patch.object(client, "_read", return_value="User-agent: *\nDisallow: /private") as read:
            with self.assertRaises(crawler.CrawlError):
                client.get_text("https://ticketbox.vn/private/data")
            read.assert_called_once_with("https://ticketbox.vn/robots.txt")

    def test_missing_robots_is_allowed_but_forbidden_robots_is_fail_closed(self):
        for status, allowed in [(404, True), (410, True), (403, False), (503, False)]:
            with self.subTest(status=status):
                client = crawler.PublicClient()
                with patch.object(client, "_read", side_effect=crawler.CrawlError(f"HTTP {status}: https://ticketbox.vn/robots.txt")):
                    if allowed:
                        client._check_robots("https://ticketbox.vn/search")
                    else:
                        with self.assertRaises(crawler.CrawlError):
                            client._check_robots("https://ticketbox.vn/search")

    def test_published_crawl_delay_increases_configured_delay(self):
        client = crawler.PublicClient(delay=0.5)
        with patch.object(client, "_read", return_value="User-agent: *\nAllow: /\nCrawl-delay: 3"):
            client._check_robots("https://ticketbox.vn/search")
        self.assertEqual(client.delay, 3)


class TransportTests(unittest.TestCase):
    def test_truncated_http_response_is_retried(self):
        client = crawler.PublicClient(retries=1)
        response = MagicMock()
        response.__enter__.return_value = response
        response.read.return_value = b'{"data": {}}'
        response.headers.get_content_charset.return_value = "utf-8"
        client.opener = MagicMock()
        client.opener.open.side_effect = [IncompleteRead(b"partial", 100), response]
        with patch.object(crawler.time, "sleep"):
            result = client._read("https://api-v2.ticketbox.vn/search/v2/events")
        self.assertEqual(result, '{"data": {}}')
        self.assertEqual(client.requests, 2)

    def test_truncated_http_response_exhaustion_is_a_crawl_error(self):
        client = crawler.PublicClient(retries=0)
        client.opener = MagicMock()
        client.opener.open.side_effect = IncompleteRead(b"partial", 100)
        with patch.object(crawler.time, "sleep"), self.assertRaises(crawler.CrawlError):
            client._read("https://api-v2.ticketbox.vn/search/v2/events")


if __name__ == "__main__":
    unittest.main()
