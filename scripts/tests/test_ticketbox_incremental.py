"""Offline checkpoint, incremental collection and polite transport regressions."""

from contextlib import redirect_stderr, redirect_stdout
from copy import deepcopy
from datetime import datetime, timedelta, timezone
from email.message import Message
import importlib.util
from io import StringIO
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import MagicMock, patch
from urllib.error import HTTPError
from urllib.parse import parse_qs, urlsplit


SCRIPT_DIR = Path(__file__).resolve().parents[1]
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))
SPEC = importlib.util.spec_from_file_location("ticketbox_incremental_target", SCRIPT_DIR / "crawl_ticketbox.py")
crawler = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(crawler)
from ticketbox_state import StateStore


def listing(identifier):
    return {"id": identifier, "name": f"Sự kiện {identifier}", "url": f"su-kien-{identifier}",
            "deeplink": f"https://ticketbox.vn/su-kien-{identifier}", "price": 100000,
            "day": "2027-01-02T12:00:00Z"}


def detail(identifier):
    return {"id": identifier, "title": f"Sự kiện {identifier}", "url": "su-kien",
            "startTime": "2027-01-02T12:00:00Z", "endTime": "2027-01-02T14:00:00Z",
            "categoriesV2": ["music"], "description": "<p>Mô tả</p>", "minTicketPrice": 100000,
            "showings": [{"id": identifier * 100, "startTime": "2027-01-02T12:00:00Z",
                          "endTime": "2027-01-02T14:00:00Z",
                          "ticketTypes": [{"id": identifier * 1000, "name": "Vé thường", "price": 100000}]}]}


def page(items, has_more=False, current_page=None):
    pagination = {"hasMore": has_more}
    if current_page is not None:
        pagination["currentPage"] = current_page
    return {"data": {"results": items, "pagination": pagination}}


class Client:
    def __init__(self, pages=None, details=None):
        self.pages = pages or {}
        self.details = details or {}
        self.urls = []
        self.requests = 0
        self.rate_limits = 0
        self.last_request = 0.0
        self.robots_calls = []

    def _check_robots(self, url):
        self.robots_calls.append(url)

    def get_json(self, url):
        self.urls.append(url)
        self.requests += 1
        if urlsplit(url).path == "/search/v2/events":
            result = self.pages[int(parse_qs(urlsplit(url).query)["page"][0])]
        else:
            identifier = int(urlsplit(url).path.rsplit("/", 1)[-1])
            result = self.details.get(identifier, {"data": {"result": detail(identifier)}})
        if isinstance(result, BaseException):
            raise result
        return deepcopy(result)


def fresh_output(events=None):
    return {"events": deepcopy(events or []), "errors": [], "stats": {"pagesFetched": 0, "duplicatesSkipped": 0},
            "complete": False, "stopReason": None}


def crawl(client, *options, checkpoint=None, events=None, **callbacks):
    args = crawler.build_parser().parse_args(list(options))
    output = fresh_output(events)
    checkpoints = []
    with redirect_stderr(StringIO()):
        crawler.crawl(args, client, output, checkpoint=checkpoint,
                      on_checkpoint=lambda value: checkpoints.append(deepcopy(value)), **callbacks)
    return output, checkpoints


class CheckpointTests(unittest.TestCase):
    def test_interrupt_keeps_pending_event_and_already_persisted_event(self):
        client = Client({1: page([listing(1), listing(2), listing(3)])}, {2: KeyboardInterrupt()})
        checkpoints, persisted, output = [], [], fresh_output()
        args = crawler.build_parser().parse_args([])
        with redirect_stderr(StringIO()), self.assertRaises(KeyboardInterrupt):
            crawler.crawl(args, client, output,
                          on_event=lambda event: persisted.append(deepcopy(event)),
                          on_checkpoint=lambda value: checkpoints.append(deepcopy(value)))
        self.assertEqual([e["sourceId"] for e in persisted], ["1"])
        self.assertEqual([e["id"] for e in checkpoints[-1]["pendingEvents"]], [2, 3])
        self.assertEqual(checkpoints[-1]["seenIds"], ["1"])

    def test_resume_pending_does_not_refetch_previous_page_or_details(self):
        first = Client({1: page([listing(1), listing(2), listing(3)])})
        output, checkpoints = crawl(first, "--limit", "1")
        resumed = Client()
        result, _ = crawl(resumed, "--limit", "0", checkpoint=checkpoints[-1], events=output["events"])
        self.assertEqual([url.rsplit("/", 1)[-1] for url in resumed.urls], ["2", "3"])
        self.assertEqual([event["sourceId"] for event in result["events"]], ["1", "2", "3"])
        self.assertTrue(result["complete"])

    def test_limit_is_per_invocation_and_resume_advances_next_batch(self):
        output, checkpoints = crawl(Client({1: page([listing(1), listing(2), listing(3)])}), "--limit", "1")
        second = Client()
        result, second_checkpoints = crawl(second, "--limit", "1", checkpoint=checkpoints[-1], events=output["events"])
        self.assertEqual([e["sourceId"] for e in result["events"]], ["1", "2"])
        self.assertEqual(result["stats"]["eventsCrawled"], 1)
        self.assertEqual([e["id"] for e in second_checkpoints[-1]["pendingEvents"]], [3])
        self.assertEqual(second.urls, [f"{crawler.API}/gin/api/v2/events/2"])

    def test_failed_detail_becomes_retry_checkpoint_and_resume_fetches_only_failure(self):
        output, checkpoints = crawl(Client({1: page([listing(1), listing(2)])},
                                           {2: crawler.CrawlError("HTTP 503")}))
        self.assertEqual(checkpoints[-1]["phase"], "retry")
        self.assertEqual([e["id"] for e in checkpoints[-1]["pendingEvents"]], [2])
        self.assertFalse(output["complete"])
        resumed = Client()
        result, _ = crawl(resumed, checkpoint=checkpoints[-1], events=output["events"])
        self.assertEqual(resumed.urls, [f"{crawler.API}/gin/api/v2/events/2"])
        self.assertEqual(result["events"][1]["detailStatus"], "complete")
        self.assertTrue(result["complete"])

    def test_pending_failure_survives_end_of_source_after_another_invocation(self):
        output, checkpoints = crawl(Client({1: page([listing(1), listing(2)])},
                                           {1: crawler.CrawlError("offline")}), "--limit", "1")
        result, resumed_checkpoints = crawl(Client(), "--limit", "1", checkpoint=checkpoints[-1], events=output["events"])
        self.assertFalse(result["complete"])
        self.assertEqual(result["stopReason"], "details_pending")
        self.assertEqual(resumed_checkpoints[-1]["phase"], "retry")
        self.assertEqual([e["id"] for e in resumed_checkpoints[-1]["pendingEvents"]], [1])

    def test_rate_limit_retains_current_pending_event_and_stops_other_details(self):
        client = Client({1: page([listing(1), listing(2), listing(3)])},
                        {2: crawler.RateLimitError("429", 9999999999)})
        checkpoints, output = [], fresh_output()
        args = crawler.build_parser().parse_args([])
        with redirect_stderr(StringIO()), self.assertRaises(crawler.RateLimitError):
            crawler.crawl(args, client, output,
                          on_checkpoint=lambda value: checkpoints.append(deepcopy(value)))
        self.assertEqual([e["id"] for e in checkpoints[-1]["pendingEvents"]], [2, 3])
        self.assertFalse(any(url.endswith("/3") for url in client.urls))
        self.assertEqual([event["sourceId"] for event in output["events"]], ["1"])

    def test_wrong_source_page_is_diagnostic_not_a_successful_empty_result(self):
        output, _ = crawl(Client({1: page([listing(1)], current_page=2)}))
        self.assertFalse(output["complete"])
        self.assertEqual(output["stopReason"], "search_failed")
        self.assertIn("wrong page", output["errors"][0]["message"])

    def test_new_event_nested_ticket_groups_are_persisted_by_callback(self):
        source = detail(1)
        ticket = source["showings"][0].pop("ticketTypes")[0]
        source["showings"][0]["ticketTypeGroups"] = [{"id": 55, "name": "Nhóm vé", "ticketTypes": [ticket]}]
        persisted = []
        output, _ = crawl(Client({1: page([listing(1)])}, {1: {"data": {"result": source}}}),
                          on_event=lambda event: persisted.append(deepcopy(event)))
        self.assertTrue(output["complete"])
        self.assertEqual(len(persisted), 1)
        self.assertEqual(persisted[0]["shows"][0]["ticketTypes"][0]["sourceId"], "1000")
        self.assertEqual(persisted[0]["shows"][0]["ticketTypes"][0]["price"], 100000)

    def test_known_event_skips_detail_request_and_new_event_still_persists(self):
        client = Client({1: page([listing(1), listing(2)])})
        output, _ = crawl(client, on_known=lambda summary: crawler.public_id(summary) == "1")
        self.assertFalse(any(url.endswith("/events/1") for url in client.urls))
        self.assertTrue(any(url.endswith("/events/2") for url in client.urls))
        self.assertEqual([event["sourceId"] for event in output["events"]], ["2"])
        self.assertTrue(output["complete"])

    def test_pages_of_known_events_advance_to_later_new_events(self):
        client = Client({1: page([listing(1)], True, 1),
                         2: page([listing(2)], True, 2), 3: page([listing(3)], False, 3)})
        output, _ = crawl(client, on_known=lambda summary: crawler.public_id(summary) in {"1", "2"})
        self.assertTrue(output["complete"])
        self.assertEqual([event["sourceId"] for event in output["events"]], ["3"])
        self.assertEqual(sum("/search/" in url for url in client.urls), 3)
        self.assertEqual(sum("/gin/" in url for url in client.urls), 1)


class TransportTests(unittest.TestCase):
    def response(self):
        response = MagicMock()
        response.__enter__.return_value = response
        response.read.return_value = b'{"ok": true}'
        response.headers.get_content_charset.return_value = "utf-8"
        return response

    def error429(self, retry_after):
        headers = Message()
        headers["Retry-After"] = retry_after
        return HTTPError(f"{crawler.API}/search/v2/events", 429, "Too Many Requests", headers, None)

    def test_request_jitter_draws_between_configured_bounds(self):
        client = crawler.PublicClient(1, delay_max=3)
        client.last_request = 100
        client.opener = MagicMock()
        client.opener.open.return_value = self.response()
        with patch.object(crawler.random, "uniform", return_value=2) as uniform, \
             patch.object(crawler.time, "monotonic", return_value=100), \
             patch.object(crawler.time, "time", return_value=1000), \
             patch.object(crawler, "sleep_interruptibly") as sleep:
            client._read(f"{crawler.API}/search/v2/events")
        uniform.assert_called_once_with(1, 3)
        sleep.assert_called_once_with(2)

    def test_429_retry_after_persists_cooldown_and_delays_next_request(self):
        deadlines = []
        client = crawler.PublicClient(1, retries=1, delay_max=3, on_cooldown=deadlines.append)
        client.opener = MagicMock()
        client.opener.open.side_effect = [self.error429("60"), self.response()]
        with patch.object(crawler.random, "uniform", side_effect=lambda low, high: low), \
             patch.object(crawler.time, "monotonic", return_value=100), \
             patch.object(crawler.time, "time", return_value=1000), \
             patch.object(crawler, "sleep_interruptibly") as sleep:
            result = client._read(f"{crawler.API}/search/v2/events")
        self.assertEqual(result, '{"ok": true}')
        self.assertEqual(client.rate_limits, 1)
        self.assertEqual(client.cooldown_until, 1060)
        self.assertEqual(len(deadlines), 1)
        self.assertEqual(datetime.fromisoformat(deadlines[0]).timestamp(), 1060)
        self.assertGreaterEqual(sleep.call_args_list[-1].args[0], 60)
        self.assertEqual(client.opener.open.call_count, 2)

    def test_exhausted_429_stops_with_shared_cooldown(self):
        deadlines = []
        client = crawler.PublicClient(1, retries=0, on_cooldown=deadlines.append)
        client.opener = MagicMock()
        client.opener.open.side_effect = self.error429("300")
        with patch.object(crawler.random, "uniform", side_effect=lambda low, high: low), \
             patch.object(crawler.time, "monotonic", return_value=100), \
             patch.object(crawler.time, "time", return_value=1000), \
             patch.object(crawler, "sleep_interruptibly"), self.assertRaises(crawler.RateLimitError) as raised:
            client._read(f"{crawler.API}/search/v2/events")
        self.assertEqual(raised.exception.until, 1300)
        self.assertEqual(len(deadlines), 1)
        self.assertEqual(client.opener.open.call_count, 1)

    def test_batch_pause_callback_is_called_between_pages_only(self):
        pauses = []
        output, _ = crawl(Client({1: page([listing(1)], True), 2: page([listing(2)])}),
                          on_batch=lambda: pauses.append("batch"))
        self.assertTrue(output["complete"])
        self.assertEqual(pauses, ["batch"])


class StatefulMainTests(unittest.TestCase):
    def args(self, folder, *options):
        output = Path(folder) / "events.json"
        args = crawler.build_parser().parse_args(["--output", str(output), *options])
        args.state = output.with_suffix(".sqlite3")
        args.changes_output = output.with_name("events.changes.json")
        return args

    def once(self, args, store, client):
        with patch.object(crawler, "PublicClient", return_value=client), \
             patch.object(crawler, "sleep_interruptibly"), redirect_stdout(StringIO()), redirect_stderr(StringIO()):
            return crawler.run_once(args, store)

    def test_two_limited_watch_invocations_continue_to_next_page(self):
        with tempfile.TemporaryDirectory() as folder:
            args = self.args(folder, "--watch", "--limit", "2", "--page-size", "2")
            with StateStore(args.state) as store:
                first = Client({1: page([listing(1), listing(2)], True)})
                self.assertEqual(self.once(args, store, first), 0)
                first_export = json.loads(args.output.read_text(encoding="utf-8"))
                second = Client({2: page([listing(3), listing(4)])})
                self.assertEqual(self.once(args, store, second), 0)
                second_export = json.loads(args.output.read_text(encoding="utf-8"))
                self.assertEqual(second_export["runId"], first_export["runId"])
                self.assertTrue(second_export["resumed"])
                self.assertEqual([e["sourceId"] for e in second_export["events"]], ["1", "2", "3", "4"])
                self.assertTrue(second_export["complete"])
                self.assertTrue(all("page=2" in url for url in second.urls if "/search/" in url))

    def test_existing_id_second_scan_skips_detail_and_preserves_nested_data(self):
        with tempfile.TemporaryDirectory() as folder:
            args = self.args(folder)
            with StateStore(args.state) as store:
                self.assertEqual(self.once(args, store, Client({1: page([listing(1)])})), 0)
                before = json.loads(args.output.read_text(encoding="utf-8"))["events"][0]
                second = Client({1: page([listing(1)])})
                self.assertEqual(self.once(args, store, second), 0)
                export = json.loads(args.output.read_text(encoding="utf-8"))
                self.assertEqual(len(export["events"]), 1)
                self.assertFalse(any("/gin/" in url for url in second.urls))
                self.assertEqual(export["events"][0]["shows"], before["shows"])
                self.assertEqual(export["events"][0]["detailStatus"], "complete")
                changes = json.loads(args.changes_output.read_text(encoding="utf-8"))
                self.assertEqual(changes["changes"], [])

    def test_summary_scan_preserves_previously_saved_complete_event(self):
        with tempfile.TemporaryDirectory() as folder:
            args = self.args(folder)
            with StateStore(args.state) as store:
                self.assertEqual(self.once(args, store, Client({1: page([listing(1)])})), 0)
                before = json.loads(args.output.read_text(encoding="utf-8"))["events"][0]
                args.summary_only = True
                self.assertEqual(self.once(args, store, Client({1: page([listing(1)])})), 0)
                after = json.loads(args.output.read_text(encoding="utf-8"))["events"][0]
                self.assertEqual(after["shows"], before["shows"])
                self.assertEqual(after["detailStatus"], "complete")

    def test_shared_cooldown_blocks_even_robots_before_any_get(self):
        with tempfile.TemporaryDirectory() as folder:
            args = self.args(folder)
            with StateStore(args.state) as store:
                store.set_cooldown((datetime.now(timezone.utc) + timedelta(hours=1)).isoformat())
                client = Client()
                self.assertEqual(self.once(args, store, client), 1)
                self.assertEqual(client.urls, [])
                self.assertEqual(client.robots_calls, [])


class KnownEventMatchingTests(unittest.TestCase):
    def test_basic_match_ignores_price_and_normalizes_title_and_timezone(self):
        saved = crawler.normalize_event(listing(1), detail(1))
        known = crawler.KnownEvents([saved])
        candidate = {**listing(999), "name": "  SỰ KIỆN   1 ",
                     "day": "2027-01-02T19:00:00+07:00", "price": 999999}
        self.assertEqual(known.match(candidate), "basic")

    def test_title_alone_or_conflicting_venue_does_not_hide_a_new_event(self):
        saved = crawler.normalize_event(listing(1), {**detail(1), "venue": "Nhà hát A"})
        known = crawler.KnownEvents([saved])
        candidate = {**listing(999), "name": "Sự kiện 1", "venue": "Nhà hát B"}
        self.assertIsNone(known.match(candidate))
        candidate.pop("venue")
        candidate.pop("day")
        self.assertIsNone(known.match(candidate))

    def test_incomplete_first_capture_can_be_completed_on_a_later_run(self):
        for status in ("failed", "partial", "skipped"):
            with self.subTest(status=status):
                saved = crawler.normalize_event(listing(1), detail(1), detail_status=status)
                self.assertIsNone(crawler.KnownEvents([saved]).match(listing(1)))


if __name__ == "__main__":
    unittest.main()
