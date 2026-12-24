import unittest
from copy import deepcopy
from unittest.mock import patch

from scripts.tests import test_ticketbox_p4
from scripts.ticketbox_pipeline.audit import audit, configuration_issues
from scripts.ticketbox_pipeline.configure import approved_bundle, configure
from scripts.ticketbox_pipeline.layouts import layout
from scripts.ticketbox_pipeline.p4_api import ImportFailure, digest
from scripts.ticketbox_pipeline.p4_contracts import map_snapshot
from scripts.ticketbox_pipeline.validation import validate


class AuditTests(unittest.TestCase):
    def setUp(self):
        f = self.f = test_ticketbox_p4.TestRunner()
        f.setUp()
        self.addCleanup(f.doCleanups)

    def run_audit(self, effective=None, report=None):
        f = self.f
        return audit(f.bundle, report or validate(f.bundle, f.policy, f.root),
                     f.sources, f.api, effective)

    def test_audit_reads_complete_draft_and_never_writes(self):
        f = self.f
        f.run_import(False)
        before, writes = f.state.read_bytes(), list(f.writes)
        result = self.run_audit()
        self.assertEqual({"draft": 1}, result["summary"]["statuses"])
        self.assertEqual(1, result["summary"]["configurationReadyEvents"])
        self.assertEqual(1, result["summary"]["readyToSubmitEvents"])
        self.assertFalse(result["events"]["12"]["inventoryVerified"])
        self.assertEqual(before, f.state.read_bytes())
        self.assertEqual(writes, f.writes)

    def test_audit_collects_all_sources_after_one_failure(self):
        f = self.f
        f.run_import(False)
        e = deepcopy(f.event)
        e["sourceId"] = "13"
        f.bundle["events"].append(e)
        f.sources["13"] = deepcopy(f.sources["12"])
        f.api.bind.side_effect = [ImportFailure("HTTP 403"), None]
        respond = f.respond
        f.api.call.side_effect = lambda path, *a, **k: ["12", "13"] if path.endswith("/lookup") else respond(path, *a, **k)
        result = self.run_audit(report={"needsReview": [], "expectedInventory": []})
        self.assertEqual("failed", result["events"]["12"]["status"])
        self.assertIn("13", result["events"])
        self.assertEqual("draft", result["events"]["13"]["status"])
        self.assertEqual(["Source registry mismatch"], result["events"]["13"]["bundleIssues"])

    def test_audit_reports_live_drift_and_expired_window(self):
        f = self.f
        f.run_import(False)
        f.layout["map"]["sections"][0]["name"] = "edited"
        with patch("scripts.ticketbox_pipeline.p4_runner.check_time", side_effect=ImportFailure("Sale window expired")):
            result = self.run_audit()
        self.assertEqual(1, result["summary"]["eventsWithBundleDrift"])
        self.assertEqual(1, result["summary"]["eventsWithExpiredWindows"])
        self.assertEqual(0, result["summary"]["readyToSubmitEvents"])

    def test_configuration_checks_allocations_and_duplicate_sections(self):
        snapshot = {"sections": [dict(id="section", type=1, rows=[
            dict(seats=[dict(id="a", isActive=True), dict(id="b", isActive=True)])])]}
        ticket = dict(name="Seat", status=0, capacity=2, salesMode=2,
                      seatMapSectionId="section", seatDefinitionIds=["a", "b"])
        show = dict(ticketTypes=[ticket])
        self.assertFalse(configuration_issues(show, snapshot))
        ticket["seatDefinitionIds"] = ["a", "a"]
        self.assertTrue(configuration_issues(show, snapshot))
        ticket["seatDefinitionIds"] = ["a", "b"]
        show["ticketTypes"].append(deepcopy(ticket))
        self.assertEqual(2, len(configuration_issues(show, snapshot)))


class ConfigureTests(unittest.TestCase):
    def setUp(self):
        AuditTests.setUp(self)
        f = self.f
        f.event.update(draftOnly=True, mapStatus="Proposal")
        f.bundle["showMaps"] = []
        f.ticket.update(salesMode="Unconfigured", seatMapSectionId=None, seatDefinitionIds=[])
        proposal = layout(f.event, f.show, "mappedSeat")
        snapshot = map_snapshot(f.event["venueClientId"], proposal)
        self.decisions = dict(schemaVersion=1, bundleSha256=digest(f.bundle), approved=True,
                              approvedBy="test-user", approvedAt="2026-12-16T00:00:00Z",
                              rationale="Approved synthetic map for demo",
                              plans=[dict(eventId=f.eid, showId=f.sid, snapshot=snapshot,
                                          bindings=[dict(ticketTypeId=f.tid, sectionId=snapshot["sections"][0]["id"])])])

    def approve(self):
        f = self.f
        return approved_bundle(f.bundle, self.decisions, f.policy, f.root)

    def test_approval_does_not_modify_input_or_global_policy(self):
        f = self.f
        before, policy = deepcopy(f.bundle), deepcopy(f.policy)
        effective, report, approved = self.approve()
        self.assertEqual({"12"}, approved)
        self.assertEqual(30, report["summary"]["expectedUnits"])
        self.assertFalse(effective["events"][0]["draftOnly"])
        self.assertEqual(before, f.bundle)
        self.assertEqual(policy, f.policy)
        self.decisions["approved"] = False
        with self.assertRaises(ImportFailure):
            self.approve()

    def test_approval_rejects_changed_capacity_and_unknown_show(self):
        self.decisions["plans"][0]["snapshot"]["sections"][0]["rows"][0]["seats"].pop()
        with self.assertRaisesRegex(ImportFailure, "capacity"):
            self.approve()
        self.decisions["plans"][0]["showId"] = "other"
        with self.assertRaisesRegex(ImportFailure, "Unknown show"):
            self.approve()

    def test_configure_recovery_readback_and_effective_audit(self):
        f = self.f
        f.run_import(False)
        effective, report, approved = self.approve()
        before_source, before_state = deepcopy(f.source), f.state.read_bytes()
        original_respond = f.respond
        def respond(path, body=None, org=None, **kwargs):
            result = original_respond(path, body, org, **kwargs)
            if path.endswith("/configuration"):
                t = f.saved["shows"][0]["ticketTypes"][0]
                t["seatDefinitionIds"] = [s["id"] for r in body["mapSnapshot"]["sections"][0]["rows"] for s in r["seats"]]
                raise ImportFailure("Lost response")
            return result
        f.api.call.side_effect = respond
        result = configure(f.bundle, effective, approved, f.sources, f.api, False)
        self.assertEqual("pending", result["shows"][0]["status"])
        self.assertNotIn("configuration", f.writes)
        with self.assertRaisesRegex(ImportFailure, "Lost response"):
            configure(f.bundle, effective, approved, f.sources, f.api, True)
        f.api.call.side_effect = f.respond
        self.assertEqual("configured", configure(f.bundle, effective, approved, f.sources, f.api, True)["shows"][0]["status"])
        self.assertEqual(1, f.writes.count("configuration"))
        self.assertNotIn("submit", f.writes)
        self.assertEqual(before_source, f.source)
        self.assertEqual(before_state, f.state.read_bytes())
        audited = AuditTests.run_audit(self, effective, report)
        self.assertEqual(30, audited["summary"]["seats"])
        self.assertEqual(0, audited["summary"]["eventsWithBundleDrift"])
        self.assertEqual(1, audited["summary"]["readyToSubmitEvents"])
        f.layout["map"]["sections"][0]["name"] = "different"
        with self.assertRaisesRegex(ImportFailure, "Different map"):
            configure(f.bundle, effective, approved, f.sources, f.api, True)

    def test_existing_approved_map_with_unconfigured_tickets_is_repaired(self):
        f = self.f
        f.run_import(False)
        effective, _, approved = self.approve()
        f.layout = dict(showId=f.sid, map=deepcopy(self.decisions["plans"][0]["snapshot"]))
        original_respond = f.respond
        def respond(path, *args, **kwargs):
            result = original_respond(path, *args, **kwargs)
            if path.endswith("/configuration"):
                f.saved["shows"][0]["ticketTypes"][0]["seatDefinitionIds"] = [
                    s["id"] for r in f.layout["map"]["sections"][0]["rows"] for s in r["seats"]]
            return result
        f.api.call.side_effect = respond
        result = configure(f.bundle, effective, approved, f.sources, f.api, True)
        self.assertEqual("configured", result["shows"][0]["status"])
        self.assertEqual(1, f.writes.count("configuration"))

    def test_price_drift_and_non_draft_are_rejected_before_writes(self):
        f = self.f
        f.run_import(False)
        effective, _, approved = self.approve()
        writes = list(f.writes)
        f.saved["shows"][0]["ticketTypes"][0]["price"] = "999"
        with self.assertRaisesRegex(ImportFailure, "Ticket mismatch"):
            configure(f.bundle, effective, approved, f.sources, f.api, True)
        f.saved["status"] = 1
        with self.assertRaisesRegex(ImportFailure, "Only Draft"):
            configure(f.bundle, effective, approved, f.sources, f.api, True)
        self.assertEqual(writes, f.writes)
