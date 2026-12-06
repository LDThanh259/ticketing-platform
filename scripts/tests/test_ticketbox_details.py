"""Offline regressions for the public Ticketbox showing/date response contract."""

from copy import deepcopy
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from ticketbox_details import API, hydrate_ticket_groups


def ticket(identifier=1059147, name="Adult", price=450000):
    return {"id": identifier, "name": name, "price": price, "minQtyPerOrder": 1,
            "maxQtyPerOrder": 100, "startTime": "2026-02-26T02:00:06Z",
            "endTime": "2100-01-01T00:00:00Z"}


def show(day=6, identifier=64515471173974, **extra):
    return {"id": identifier, "isLazy": True,
            "startTime": f"2026-12-{day:02d}T00:00:00Z",
            "endTime": f"2026-12-{day:02d}T16:59:00Z", **extra}


def detail(*shows):
    return {"id": 25703, "originalId": 99999, "title": "Park", "showings": list(shows)}


def response(day=6, *, identifier=64515471173974, direct=None, groups=None):
    # Mirrors the real public API: eventId is a zero sentinel, event.id is real,
    # dates cover local midnight, and actual variants live inside groups.
    return {"status": 1, "data": {"result": {
        "id": identifier, "eventId": 0, "event": {"id": 25703},
        "startTime": f"2026-12-{day - 1:02d}T17:00:00Z",
        "endTime": f"2026-12-{day:02d}T16:59:59Z",
        "ticketTypes": [] if direct is None else direct,
        "ticketTypeGroups": [{"id": 61, "name": "After 14h", "price": 340000,
                              "ticketTypes": [ticket(), ticket(1059148, "Child", 340000)]}]
        if groups is None else groups,
    }}}


class FakeClient:
    def __init__(self, *responses):
        self.responses = list(responses)
        self.urls = []

    def get_json(self, url):
        self.urls.append(url)
        if not self.responses:
            raise AssertionError("Unexpected network request")
        value = self.responses.pop(0)
        if isinstance(value, Exception):
            raise value
        return deepcopy(value)


class HydrationTests(unittest.TestCase):
    def test_existing_nonlazy_tickets_make_no_request_and_deepcopy(self):
        source = detail(show(isLazy=False, ticketTypes=[ticket()]))
        client = FakeClient()
        hydrated = hydrate_ticket_groups(client, source)
        self.assertTrue(hydrated["_ticketDetailsComplete"])
        self.assertEqual([], client.urls)
        hydrated["showings"][0]["ticketTypes"][0]["name"] = "changed"
        self.assertEqual("Adult", source["showings"][0]["ticketTypes"][0]["name"])

    def test_native_group_children_are_actual_types_not_summary_prices(self):
        source = detail(show())
        client = FakeClient(response())
        result = hydrate_ticket_groups(client, source)
        self.assertEqual([f"{API}/gin/api/v2/events/showings/64515471173974?date=2026-12-06"], client.urls)
        sh = result["showings"][0]
        self.assertEqual([1059147, 1059148], [t["id"] for t in sh["ticketTypes"]])
        self.assertEqual(450000, sh["ticketTypes"][0]["price"])
        self.assertNotIn(61, [t["id"] for t in sh["ticketTypes"]])
        self.assertEqual(61, sh["ticketTypes"][0]["ticketGroupId"])
        self.assertEqual("ticket-type-group", sh["ticketTypeGroups"][0]["sourceKind"])
        self.assertTrue(result["_ticketDetailsComplete"])
        self.assertEqual(source["showings"][0]["startTime"], sh["startTime"])
        self.assertEqual("2026-12-05T17:00:00Z", sh["_ticketDetailStartTime"])
        self.assertNotIn("ticketTypes", source["showings"][0])

    def test_repeated_partner_id_stays_separate_by_date(self):
        client = FakeClient(response(), response(7, groups=[{
            "id": 27, "name": "Student", "price": 380000,
            "ticketTypes": [ticket(1059181, "Student", 380000)]}]))
        result = hydrate_ticket_groups(client, detail(show(), show(7)))
        self.assertEqual(2, len(client.urls))
        self.assertTrue(client.urls[0].endswith("date=2026-12-06"))
        self.assertTrue(client.urls[1].endswith("date=2026-12-07"))
        self.assertEqual([1059147, 1059148], [t["id"] for t in result["showings"][0]["ticketTypes"]])
        self.assertEqual([1059181], [t["id"] for t in result["showings"][1]["ticketTypes"]])

    def test_same_id_same_date_is_fetched_once_but_distinct_show_ids_are_not_shared(self):
        client = FakeClient(response(), response(identifier=777))
        result = hydrate_ticket_groups(client, detail(show(), show(), show(identifier=777)))
        self.assertEqual(2, len(client.urls))
        self.assertEqual(3, len(result["showings"]))
        result["showings"][0]["ticketTypes"][0]["price"] = 1
        self.assertEqual(450000, result["showings"][1]["ticketTypes"][0]["price"])

    def test_date_uses_vietnam_offset_not_utc_calendar_date(self):
        client = FakeClient(response(7))
        hydrate_ticket_groups(client, detail(show(startTime="2026-12-06T18:00:00Z")))
        self.assertTrue(client.urls[0].endswith("date=2026-12-07"))

    def test_nonlazy_missing_types_use_native_showing_get_without_date(self):
        client = FakeClient(response())
        result = hydrate_ticket_groups(client, detail(show(isLazy=False)))
        self.assertEqual([f"{API}/gin/api/v2/events/showings/64515471173974"], client.urls)
        self.assertTrue(result["_ticketDetailsComplete"])

    def test_group_only_summaries_are_preserved_but_marked_partial(self):
        groups = [{"id": 61, "name": "After 14h", "price": 340000}]
        client = FakeClient(response(groups=groups))
        result = hydrate_ticket_groups(client, detail(show()))
        self.assertFalse(result["_ticketDetailsComplete"])
        self.assertEqual([], result["showings"][0]["ticketTypes"])
        self.assertEqual(61, result["showings"][0]["ticketTypeGroups"][0]["id"])
        self.assertIn("without complete actual ticket variants", result["_detailWarnings"][0])

    def test_empty_response_ticket_lists_are_partial(self):
        result = hydrate_ticket_groups(FakeClient(response(groups=[])), detail(show()))
        self.assertFalse(result["_ticketDetailsComplete"])

    def test_deduplicate_identical_direct_and_group_child_types(self):
        result = hydrate_ticket_groups(FakeClient(response(direct=[ticket()])), detail(show()))
        types = result["showings"][0]["ticketTypes"]
        self.assertEqual([1059147, 1059148], [t["id"] for t in types])
        self.assertEqual([61], types[0]["ticketGroupIds"])

    def test_conflicting_duplicate_child_types_fail(self):
        with self.assertRaisesRegex(ValueError, "Conflicting duplicate"):
            hydrate_ticket_groups(FakeClient(response(direct=[ticket(price=1)])), detail(show()))

    def test_other_show_or_event_or_date_cannot_be_attached(self):
        for field, value in (("id", 777), ("event", {"id": 888}),
                             ("startTime", "2026-12-07T00:00:00Z")):
            with self.subTest(field=field):
                body = response()
                body["data"]["result"][field] = value
                with self.assertRaisesRegex(ValueError, "Mismatched"):
                    hydrate_ticket_groups(FakeClient(body), detail(show()))

    def test_explicit_unhandled_pagination_fails_instead_of_marking_complete(self):
        for metadata in ({"pagination": {"hasMore": True}}, {"nextPage": 2},
                         {"pagination": {"nextCursor": "abc"}}, {"hasMore": "false"}):
            with self.subTest(metadata=metadata):
                body = response()
                body["data"]["result"].update(metadata)
                with self.assertRaises(ValueError):
                    hydrate_ticket_groups(FakeClient(body), detail(show()))
        src = detail(show())
        src["pagination"] = {"hasMore": True}
        client = FakeClient()
        with self.assertRaisesRegex(ValueError, "no verified"):
            hydrate_ticket_groups(client, src)
        self.assertEqual([], client.urls)

    def test_terminal_pagination_metadata_is_accepted(self):
        body = response()
        body["data"]["result"]["pagination"] = {"hasMore": False, "nextPage": None}
        self.assertTrue(hydrate_ticket_groups(FakeClient(body), detail(show()))["_ticketDetailsComplete"])

    def test_bad_nested_schema_rejected(self):
        for groups in (None, {}, [1], [{"id": 61, "ticketTypes": None}],
                       [{"id": 61, "ticketTypeGroups": []}],
                       [{"id": 61, "ticketTypes": [{"id": 1, "name": "bad", "price": 1,
                                                   "ticketTypes": []}]}]):
            with self.subTest(groups=groups):
                body = response()
                body["data"]["result"]["ticketTypeGroups"] = groups
                with self.assertRaises(ValueError):
                    hydrate_ticket_groups(FakeClient(body), detail(show()))

    def test_missing_tickets_zero_showing_id_is_partial_without_request(self):
        client = FakeClient()
        result = hydrate_ticket_groups(client, detail(show(identifier=0, isLazy=False)))
        self.assertFalse(result["_ticketDetailsComplete"])
        self.assertEqual([], client.urls)

    def test_unknown_timezone_and_invalid_prices_fail(self):
        with self.assertRaisesRegex(ValueError, "timezone"):
            hydrate_ticket_groups(FakeClient(), detail(show(startTime="2026-12-06T07:00:00")))
        for price in (None, True, -1, float("inf"), "NaN", "not-a-price"):
            with self.subTest(price=price), self.assertRaises(ValueError):
                hydrate_ticket_groups(FakeClient(), detail(show(isLazy=False, ticketTypes=[ticket(price=price)])))

    def test_failed_response_and_missing_lists_fail(self):
        for body in ({"status": 0, "data": {}}, {"status": 1, "data": []}, []):
            with self.subTest(body=body), self.assertRaises(ValueError):
                hydrate_ticket_groups(FakeClient(body), detail(show()))
        body = response()
        del body["data"]["result"]["ticketTypes"]
        with self.assertRaisesRegex(ValueError, "ticket lists are missing"):
            hydrate_ticket_groups(FakeClient(body), detail(show()))

    def test_client_rate_limit_error_propagates_unchanged(self):
        class RateLimitError(Exception):
            pass
        error = RateLimitError("cooldown")
        with self.assertRaises(RateLimitError) as caught:
            hydrate_ticket_groups(FakeClient(error), detail(show()))
        self.assertIs(error, caught.exception)


if __name__ == "__main__":
    unittest.main()
