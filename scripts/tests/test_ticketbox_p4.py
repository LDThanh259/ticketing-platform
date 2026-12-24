import hashlib
import os
import unittest
from copy import deepcopy
from unittest.mock import Mock, patch
from uuid import uuid4

from scripts.tests import test_ticketbox_batch
from scripts.ticketbox_pipeline.p4_api import Api, ImportFailure, encode
from scripts.ticketbox_pipeline.p4_contracts import catalog_description, check_inventory
from scripts.ticketbox_pipeline.p4_runner import Runner, load_sources
from scripts.ticketbox_pipeline.validation import read, validate


class TestRunner(unittest.TestCase):
    def setUp(self):
        fixture = test_ticketbox_batch.BatchTest()
        fixture.setUp()
        self.addCleanup(fixture.doCleanups)
        self.root = fixture.root
        self.state = self.root / "state.json"
        self.org, self.owner, self.mid = (str(uuid4()) for _ in range(3))
        fixture.bindings["organizations"]["org"] = dict(organizationId=self.org, ownerUserId=self.owner)
        fixture.ticket["capacity"] = 30
        fixture.ticket["name"] = "Vé đặc biệt"
        fixture.ticket["saleEndAt"] = "2099-01-02T12:00:00Z"
        fixture.event["shows"][0].update(startAt=fixture.ticket["saleEndAt"], endAt="2099-01-02T14:00:00Z")
        self.bundle, _, _ = fixture.batch(events={"12": dict(mode="mappedGA")})
        self.sources = {"12": fixture.event}
        self.event = self.bundle["events"][0]
        self.event["mapStatus"] = "Approved"
        self.policy = fixture.policy
        self.show = self.event["shows"][0]
        self.ticket = self.show["tickets"][0]
        self.eid, self.sid, self.tid = [x["clientId"] for x in (self.event, self.show, self.ticket)]
        self.api = Mock(origin="http://localhost:5000")
        self.api.call.side_effect = self.respond
        self.api.upload.return_value = self.mid
        self.saved = self.source = self.layout = None
        self.writes = []
        self.audit = dict(issueRows=0, rows=[dict(showId=self.sid, ticketTypeId=self.tid,
            eventId=self.eid, sourceId="12", capacity=30, issues=[], layout="Ga", bucketCapacity=30, unitCount=0)])
        self.availability = dict(showId=self.sid, buckets=[dict(ticketTypeId=self.tid, available=0)], seats=[])
        self.lose_config = False

    def respond(self, path, body=None, org=None, **options):
        if path.endswith("/lookup"):
            self.assertIsNone(org)
            return ["12"] if self.source else []
        if path.startswith("/api/catalog/imports/inventory"):
            self.assertIsNone(org)
            return self.audit
        if path.endswith("/availability"):
            self.assertTrue(options["public"])
            return self.availability
        if body is not None:
            self.writes.append(path.rsplit("/", 1)[-1])
        if path.endswith("/review"):
            self.assertIsNone(org)
            self.assertEqual(body, dict(approve=True, expectedUpdatedAt="version"))
            self.saved["status"] = 2
            return self.saved
        self.assertEqual(org, self.org)
        if path.startswith("/api/media/"):
            return dict(id=self.mid, ownerModule="Catalog", kind=0, status=3,
                        fileName=self.bundle["assets"][0]["sha256"] + ".png")
        if path.endswith("/venues"):
            return dict(body, id=body["clientId"])
        if path.endswith("/events"):
            source = body["externalSource"]
            self.assertEqual(source["payloadSha256"], hashlib.sha256(encode(self.sources["12"])).hexdigest())
            if not self.saved:
                self.source = dict(source, status="partial", eventId=self.eid, organizationId=org)
                self.saved = dict(body, id=self.eid, organizerId=self.owner, status=0, shows=[])
            return deepcopy(self.saved)
        if "/by-source?" in path:
            return self.source
        if "/mine/" in path:
            return deepcopy(self.saved)
        if path.endswith("/shows"):
            show = dict(body, id=self.sid, eventId=self.eid, status=0, ticketTypes=[], configRevision=1)
            self.saved["shows"].append(show)
            return deepcopy(show)
        show = self.saved["shows"][0]
        if path.endswith("/ticket-types"):
            self.assertEqual(body["salesMode"], 0)
            ticket = dict(body, id=self.tid, status=1, showId=self.sid, currency="USD", seatDefinitionIds=[])
            show["ticketTypes"].append(ticket)
            show["configRevision"] += 1
            return ticket
        if path.endswith("/map/edit"):
            return self.layout
        if path.endswith("/configuration"):
            self.assertEqual(body["expectedShowRevision"], show["configRevision"])
            self.layout = dict(showId=self.sid, map=deepcopy(body["mapSnapshot"]))
            assignment = body["ticketAssignments"][0]
            show["ticketTypes"][0].update(salesMode=assignment["salesMode"], seatMapSectionId=assignment["sectionId"])
            show["configRevision"] += 1
            if self.lose_config:
                raise ImportFailure("Lost response")
            return dict(showId=self.sid, configRevision=show["configRevision"])
        if path.endswith("/complete"):
            self.source["status"] = "complete"
            return self.source
        if path.endswith("/submit"):
            self.saved.update(status=1, updatedAt="version")
            return deepcopy(self.saved)
        self.fail(path)

    def run_import(self, publish=True, execute=True):
        report = validate(self.bundle, self.policy, self.root)
        self.assertTrue(report["valid"], report["errors"])
        runner = Runner(self.bundle, report, self.root, self.api, self.state, publish, 1)
        return runner.run(self.sources, execute)["events"]["12"]

    def test_draft_then_publish_then_read_only_recheck(self):
        self.assertEqual("draft", self.run_import(False)["status"])
        self.assertNotIn("submit", self.writes)
        state = self.state.read_bytes()
        self.run_import(False, False)
        self.assertEqual(state, self.state.read_bytes())
        self.assertTrue(self.run_import()["inventoryVerified"])
        writes = self.writes.copy()
        self.assertEqual("verified", self.run_import()["status"])
        self.assertEqual(writes, self.writes)
        self.api.upload.assert_called_once()
        self.assertNotIn("Vé đặc biệt", self.state.read_text())

    def test_catalog_description_html_budget(self):
        for char, width in [("&", 5), ("<", 4), (">", 4), ("\u00a0", 6)]:
            with self.subTest(char=char):
                fits = char + "a" * (4000 - width)
                self.assertEqual(fits, catalog_description(fits))
                self.assertEqual(fits[:-1] + "…", catalog_description(fits + "b"))

    def test_catalog_description_budgets_utf16_and_html_expansion_together(self):
        original = "&" + "😀" * 1998
        result = catalog_description(original)
        self.assertNotEqual(original, result)
        serialized = result.replace("&", "&amp;")
        self.assertLessEqual(len(serialized.encode("utf-16-le")) // 2, 4000)

    def test_resume_draft_after_description_overflow(self):
        original = "A & B " + "x" * 3988 + " cuối"
        self.assertEqual(3999, len(original))
        self.event["description"] = original
        self.sources["12"]["descriptionText"] = original
        def fail_draft(path, *args, **kwargs):
            if path.endswith("/events"):
                raise ImportFailure("HTTP 500")
            return self.respond(path, *args, **kwargs)
        self.api.call.side_effect = fail_draft
        with self.assertRaisesRegex(ImportFailure, "at draft: HTTP 500"):
            self.run_import(False)
        self.api.call.side_effect = self.respond
        self.assertEqual("draft", self.run_import(False)["status"])
        self.assertEqual(original[:-5] + "…", self.saved["description"])
        self.assertEqual(self.saved["description"], self.source["resolvedPayload"]["description"])
        self.assertEqual(original, self.source["sourcePayload"]["descriptionText"])
        self.assertEqual(original, self.event["description"])
        self.assertEqual("draft", self.run_import(False)["status"])
        self.api.upload.assert_called_once()
        self.assertNotIn("submit", self.writes)

    def test_resume_accepts_registry_with_untruncated_description(self):
        original = "A & B " + "x" * 3988 + " cuối"
        self.event["description"] = original
        self.sources["12"]["descriptionText"] = original
        self.lose_config = True
        with self.assertRaises(ImportFailure):
            self.run_import(False)
        self.lose_config = False
        # Registered by an older pipeline that kept the full description.
        self.source["resolvedPayload"] = dict(self.source["resolvedPayload"], description=original)
        self.assertEqual("draft", self.run_import(False)["status"])

    def test_resume_rejects_registry_with_other_description(self):
        self.lose_config = True
        with self.assertRaises(ImportFailure):
            self.run_import(False)
        self.lose_config = False
        self.source["resolvedPayload"] = dict(self.source["resolvedPayload"], description="khác")
        with self.assertRaisesRegex(ImportFailure, "Source registry mismatch"):
            self.run_import(False)

    def test_expired_sale_blocks_before_upload(self):
        self.ticket["saleStartAt"] = "2010-01-01T00:00:00Z"
        self.ticket["saleEndAt"] = "2011-01-01T00:00:00Z"
        with self.assertRaisesRegex(ImportFailure, "expired"):
            self.run_import()
        self.api.upload.assert_not_called()

    def test_temporary_inventory_gap_is_polled_without_republishing(self):
        audits = iter([dict(issueRows=1, rows=[]), self.audit])
        def delayed(path, *args, **kwargs):
            if "/imports/inventory" in path:
                return next(audits)
            return self.respond(path, *args, **kwargs)
        self.api.call.side_effect = delayed
        report = validate(self.bundle, self.policy, self.root)
        runner = Runner(self.bundle, report, self.root, self.api, self.state, True, 2)
        with patch("scripts.ticketbox_pipeline.p4_runner.time.sleep") as wait:
            result = runner.run(self.sources, True)
        self.assertTrue(result["events"]["12"]["inventoryVerified"])
        self.assertEqual(self.writes.count("submit"), 1)
        wait.assert_called_once_with(2)

    def test_wrong_actor_rejected_before_upload(self):
        self.event["targetOwnerUserId"] = str(uuid4())
        with self.assertRaisesRegex(ImportFailure, "organizer binding"):
            self.run_import()
        self.api.upload.assert_not_called()

    def test_do_not_publish_estimates(self):
        self.event["mapStatus"] = "Estimated"
        self.assertEqual("needs_review", self.run_import()["status"])
        self.assertNotIn("submit", self.writes)

    def test_preflight_checks_all_events_before_any_write(self):
        other = deepcopy(self.event)
        other.update(sourceId="13", clientId=str(uuid4()))
        other["shows"][0]["tickets"][0]["saleEndAt"] = "2011-01-01T00:00:00Z"
        self.bundle["events"].append(other)
        self.sources["13"] = deepcopy(self.sources["12"])
        report = dict(blockers=[], needsReview=[])
        runner = Runner(self.bundle, report, self.root, self.api, self.state, False, 1)
        with self.assertRaisesRegex(ImportFailure, "13: Sale window expired"):
            runner.run(self.sources, True)
        self.assertFalse(self.writes)
        self.api.upload.assert_not_called()
        self.assertFalse(self.state.exists())

    def test_dry_run_reports_expired_windows_without_writes(self):
        self.ticket["saleEndAt"] = "2011-01-01T00:00:00Z"
        runner = Runner(self.bundle, dict(summary={}, needsReview=[], blockers=[]),
                        self.root, self.api, self.state, False, 1)
        result = runner.run(self.sources, False)
        self.assertEqual(["Sale window expired"], result["events"]["12"]["runtimeIssues"])
        self.assertFalse(self.writes)

    def test_expired_partial_source_blocks_the_whole_batch_before_writes(self):
        self.lose_config = True
        with self.assertRaises(ImportFailure):
            self.run_import(False)
        self.assertEqual("partial", self.source["status"])
        other = deepcopy(self.event)
        other.update(sourceId="13", clientId=str(uuid4()))
        self.bundle["events"].insert(0, other)
        self.sources["13"] = deepcopy(self.sources["12"])
        writes = list(self.writes)
        self.state.unlink()  # Recover from the registry with a different batch manifest.
        self.ticket["saleEndAt"] = "2011-01-01T00:00:00Z"
        runner = Runner(self.bundle, dict(blockers=[], needsReview=[]), self.root,
                        self.api, self.state, False, 1)
        with self.assertRaisesRegex(ImportFailure, "12: Sale window expired"):
            runner.run(self.sources, True)
        self.assertEqual(writes, self.writes)
        self.assertFalse(self.state.exists())

    def test_resume_configures_tickets_when_matching_map_already_exists(self):
        self.lose_config = True
        with self.assertRaises(ImportFailure):
            self.run_import(False)
        self.saved["shows"][0]["ticketTypes"][0].update(salesMode=0, seatMapSectionId=None)
        self.lose_config = False
        self.assertEqual("draft", self.run_import(False)["status"])
        self.assertEqual(2, self.writes.count("configuration"))
        self.assertEqual(2, self.saved["shows"][0]["ticketTypes"][0]["salesMode"])
        self.assertNotIn("submit", self.writes)

    def test_foreign_duplicate_skipped(self):
        self.source = {"status": "unverified"}
        self.assertEqual("skip_registered", self.run_import()["status"])
        self.api.upload.assert_not_called()
        self.assertFalse(self.writes)

    def test_rebuild_lost_checkpoint_from_matching_source(self):
        self.lose_config = True
        with self.assertRaisesRegex(ImportFailure, "Lost response"):
            self.run_import()
        self.state.unlink()
        self.assertEqual("verified", self.run_import()["status"])
        self.api.upload.assert_called_once()
        self.assertEqual(self.writes.count("configuration"), 1)

    def test_proposal_never_sends_map_or_submit(self):
        self.event.update(draftOnly=True, mapStatus="Proposal")
        self.bundle["showMaps"] = []
        self.ticket.update(salesMode="Unconfigured", seatMapSectionId=None)
        self.assertEqual("needs_review", self.run_import()["status"])
        self.assertNotIn("configuration", self.writes)
        self.assertNotIn("submit", self.writes)

    def test_missing_config_response_recovers_without_resaving(self):
        self.lose_config = True
        with self.assertRaisesRegex(ImportFailure, "Lost response"):
            self.run_import()
        self.assertTrue(self.run_import()["inventoryVerified"])
        for name in ("configuration", "shows", "ticket-types"):
            self.assertEqual(self.writes.count(name), 1)

    def test_missing_bucket_never_verified_and_can_recheck_without_republishing(self):
        buckets = self.availability.pop("buckets")
        self.availability["buckets"] = []
        with self.assertRaisesRegex(ImportFailure, "availability"):
            self.run_import()
        self.assertFalse(read(self.state)["events"]["12"]["inventoryVerified"])
        self.availability["buckets"] = buckets
        self.assertTrue(self.run_import()["inventoryVerified"])
        self.assertEqual(self.writes.count("review"), 1)

    def test_seat_identity_checked_even_when_count_correct(self):
        self.audit["rows"][0].update(layout="Seated", bucketCapacity=None, unitCount=1, capacity=1)
        self.availability.update(buckets=[], seats=[dict(ticketTypeId=self.tid, seatDefinitionId="wrong")])
        plans = [dict(showClientId=self.sid, ticketClientId=self.tid, capacity=1, seatIds=["seat"], kind="units")]
        with self.assertRaisesRegex(ImportFailure, "availability"):
            check_inventory(self.api, self.event, plans)
        self.availability["seats"][0]["seatDefinitionId"] = "seat"
        check_inventory(self.api, self.event, plans)

    def test_reject_incomplete_or_inconsistent_audit(self):
        original = deepcopy(self.audit)
        for change in [dict(rows=[]), dict(rows=original["rows"] * 2), dict(issueRows=1),
                       dict(rows=[dict(original["rows"][0], bucketCapacity=5)]),
                       dict(rows=[dict(original["rows"][0], ticketTypeId="other")])]:
            self.audit = dict(original, **change)
            with self.assertRaises(ImportFailure):
                self.run_import()
        self.assertEqual(1, self.writes.count("submit"))

    def test_resume_rejects_changed_map_or_registry(self):
        self.run_import(False)
        self.layout["map"]["sections"][0]["name"] = "changed"
        with self.assertRaisesRegex(ImportFailure, "Map snapshot"):
            self.run_import()
        self.source["datasetId"] = "other"
        with self.assertRaisesRegex(ImportFailure, "registry"):
            self.run_import()
        self.assertNotIn("submit", self.writes)

    def test_checkpoint_cannot_move_between_origins(self):
        self.run_import(False)
        self.api.origin = "https://other.invalid"
        with self.assertRaisesRegex(ImportFailure, "Checkpoint"):
            self.run_import()

    def test_wrong_snapshot(self):
        path = self.root / "snapshot.json"
        path.write_text("{}")
        with self.assertRaisesRegex(ImportFailure, "hash"):
            load_sources(path, self.bundle)

    def test_execute_without_api_fails(self):
        self.api = None
        with self.assertRaisesRegex(ImportFailure, "requires"):
            self.run_import()

    def test_admin_dry_run_checks_owner_without_writes(self):
        self.api.as_admin = True
        self.run_import(publish=False, execute=False)
        self.api.bind.assert_called_once_with(self.org, self.owner)
        self.api.upload.assert_not_called()
        self.assertFalse(self.state.exists())

    def test_admin_uses_single_login_only_for_bound_requests(self):
        api = Api("https://example.test", as_admin=True)
        connection = Mock()
        api.connection = Mock(return_value=connection)
        response = connection.getresponse.return_value
        response.status = 200
        response.headers.get_all.return_value = []
        response.read.return_value = encode(dict(success=True, data=dict(userId=self.owner, organizationId=self.org)))
        with patch.dict(os.environ, {"TICKETBOX_ADMIN_TOKEN": "admin",
                                     "TICKETBOX_OWNER_" + self.owner.replace("-", "").upper(): "owner"}):
            api.bind(self.org, self.owner)
            api.call("/api/catalog/imports/dashboard")
        context, dashboard = [c.args[3] for c in connection.request.call_args_list]
        self.assertEqual(context["Authorization"], "Bearer admin")
        self.assertEqual(context["X-Ticketbox-Owner-Id"], self.owner)
        self.assertNotIn("X-Ticketbox-Owner-Id", dashboard)

    def test_http_scope_csrf_and_upload(self):
        api = Api("http://127.0.0.1:5000")
        connection = Mock()
        api.connection = Mock(return_value=connection)
        response = connection.getresponse.return_value
        response.status = 200
        response.headers.get_all.return_value = ["XSRF-TOKEN=abc%2B%3D; Path=/"]
        response.read.side_effect = [b'{}', b'{"success":true,"data":[]}',
            encode(dict(success=True, data=dict(userId=self.owner, organizationId=self.org))),
            encode(dict(success=True, data=dict(id=self.mid)))]
        with patch.dict(os.environ, {"TICKETBOX_ADMIN_TOKEN": "admin",
                                     "TICKETBOX_OWNER_" + self.owner.replace("-", "").upper(): "owner"}):
            api.call("/api/catalog/imports/sources/lookup", ["12"])
            api.bind(self.org, self.owner)
            asset = dict(self.bundle["assets"][0], mimeType="image/png")
            self.assertEqual(api.upload(self.root, asset, self.org), self.mid)
        public, lookup, context, upload = [c.args for c in connection.request.call_args_list]
        self.assertNotIn("Authorization", public[3])
        self.assertNotIn("X-Organization-Id", lookup[3])
        self.assertEqual(lookup[3]["X-XSRF-TOKEN"], "abc+=")
        self.assertEqual(context[3]["Authorization"], "Bearer owner")
        self.assertEqual(upload[3]["X-Organization-Id"], self.org)
        self.assertIn(b'name="File"', upload[2])
        self.assertIn(b'Catalog', upload[2])

    def test_reject_insecure_remote_origin(self):
        with self.assertRaises(ImportFailure):
            Api("http://example.org")
