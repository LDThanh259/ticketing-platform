import io
import json
import unittest
from contextlib import redirect_stderr, redirect_stdout
from copy import deepcopy
from pathlib import Path
from unittest.mock import Mock, patch

from scripts.tests import test_ticketbox_p4
from scripts.tests.test_ticketbox_p5 import command
from scripts.ticketbox_pipeline import banners, cli, scheduler
from scripts.ticketbox_pipeline.p4_api import ImportFailure, encode
from scripts.ticketbox_pipeline.validation import read
from scripts.ticketbox_state import RunLock


class ScheduledImport(unittest.TestCase):
    def setUp(self):
        f = self.f = test_ticketbox_p4.TestRunner()
        f.setUp()
        self.addCleanup(f.doCleanups)
        self.job = f.root / "job"
        self.snapshot = f.root / "input.json"
        self.data = dict(schemaVersion=2, source="ticketbox.vn", complete=True, errors=[],
                         crawledAt="2026-12-14T00:00:00Z", events=[f.sources["12"]])
        self.snapshot.write_bytes(encode(self.data))
        bindings = f.root / "bindings.json"
        bindings.write_bytes(encode(dict(organizations={"org": dict(organizationId=f.org, ownerUserId=f.owner)})))
        decisions = f.root / "decisions.json"
        decisions.write_bytes(encode(dict(events={"12": dict(mode="mappedGA")})))
        media = f.root / "06-asset-manifest.json"
        media.write_bytes(encode(dict(assets=f.bundle["assets"])))
        self.base = ("schedule", "--job-dir", self.job, "--bindings", bindings, "--decisions", decisions)
        self.source = ("--snapshot", self.snapshot, "--workspace", f.root)
        self.once = (*self.base, "--once", *self.source)
        self.execute = ("--execute", "--base-url", f.api.origin)
        api = patch.object(scheduler, "Api", return_value=f.api)
        self.api = api.start()
        self.addCleanup(api.stop)

    def test_dry_run_frozen_input_is_usable_by_p5(self):
        code, info = command(*self.once)
        self.assertEqual(0, code, info)
        self.assertEqual("prepared", info["status"])
        self.assertEqual(info, read(self.job / "last.json"))
        self.assertTrue(Path(info["preview"]).is_file())
        self.snapshot.unlink()
        self.assertEqual(0, command("apply", "--batch", info["directory"])[0])
        self.assertFalse((self.job / "pending.json").exists())
        self.api.assert_not_called()

    def test_incomplete_or_errored_snapshot_never_reaches_api(self):
        for complete, errors in [(False, []), (True, [{}])]:
            self.snapshot.write_bytes(encode(dict(self.data, complete=complete, errors=errors)))
            self.assertEqual(3, command(*self.once, *self.execute)[0])
            self.assertEqual(0, command(*self.once)[0])
        self.f.api.call.assert_not_called()

    def test_require_explicit_destination_and_exclusive_job(self):
        self.assertEqual(3, command(*self.once, "--execute")[0])
        with RunLock(self.job / "job.lock"):
            self.assertEqual(3, command(*self.once)[0])
        self.assertFalse((self.job / "last.json").exists())
        self.f.api.call.assert_not_called()

    def test_no_publish_and_dedup_on_second_run(self):
        code, info = command(*self.once, *self.execute)
        self.assertEqual(0, code, info)
        self.assertEqual({"needs_review": 1}, info["summary"]["statuses"])
        self.assertEqual(0, info["summary"]["verifiedEvents"])
        writes = list(self.f.writes)
        self.assertIn("complete", writes)
        self.assertNotIn("submit", writes)
        self.assertNotIn("review", writes)
        code, info = command(*self.once, *self.execute)
        self.assertEqual((0, "no_new_events"), (code, info["status"]))
        self.assertEqual(writes, self.f.writes)
        self.assertFalse((self.job / "pending.json").exists())

    def test_resume_before_new_snapshot_even_after_lost_write(self):
        self.f.lose_config = True
        code, first = command(*self.once, *self.execute)
        self.assertEqual(3, code, first)
        self.assertTrue((self.job / "pending.json").is_file())
        self.snapshot.write_text("changed", encoding="utf8")
        self.assertEqual(3, command(*self.once)[0])
        self.f.lose_config = False
        code, info = command(*self.once, *self.execute)
        self.assertEqual(0, code, info)
        self.assertTrue(info["resumed"])
        self.assertEqual(first["directory"], info["directory"])
        self.assertEqual(1, self.f.writes.count("events"))
        self.assertEqual(1, self.f.writes.count("configuration"))
        self.f.api.upload.assert_called_once()
        self.assertFalse((self.job / "pending.json").exists())

    def test_pending_batch_cannot_switch_api_or_bundle(self):
        self.f.lose_config = True
        code, first = command(*self.once, *self.execute)
        self.assertEqual(3, code)
        calls = self.f.api.call.call_count
        with patch.object(self.f.api, "origin", "https://other.invalid"):
            self.assertEqual(3, command(*self.once, *self.execute)[0])
        bundle = Path(first["directory"]) / "bundle.json"
        bundle.write_bytes(encode(dict(read(bundle), datasetId="another")))
        self.assertEqual(3, command(*self.once, *self.execute)[0])
        self.assertEqual(calls, self.f.api.call.call_count)

    def test_registry_filters_before_selection_limit(self):
        self.data["events"].append(dict(deepcopy(self.f.sources["12"]), sourceId=13))
        self.snapshot.write_bytes(encode(self.data))
        self.f.api.call.side_effect = lambda path, ids: ["12"]
        code, info = command(*self.once, "--limit", 1, "--base-url", self.f.api.origin)
        self.assertEqual(0, code, info)
        self.assertEqual(1, info["registered"])
        self.assertEqual("13", read(Path(info["directory"]) / "bundle.json")["events"][0]["sourceId"])
        self.assertEqual(1, self.f.api.call.call_count)
        self.f.api.upload.assert_not_called()

    def test_expired_sale_at_run_time(self):
        self.f.sources["12"]["shows"][0]["ticketTypes"][0]["saleEndAt"] = "2020-01-01T00:00:00Z"
        self.snapshot.write_bytes(encode(self.data))
        code, info = command(*self.once, *self.execute)
        self.assertEqual(0, code, info)
        self.assertEqual({"expired_sale": 1}, info["exclusions"])
        self.assertFalse(self.f.writes)

    def test_verify_follows_manual_publication_and_reports_inventory_gap(self):
        code, info = command(*self.once, *self.execute)
        self.assertEqual(0, code, info)
        args = ("schedule", "--once", "--job-dir", self.job / "verify", "--base-url",
                self.f.api.origin, "--verify-batch", info["directory"])
        state = Path(info["directory"]) / "p4-state.json"
        before, writes = state.read_bytes(), list(self.f.writes)
        self.assertEqual(3, command(*args, "--execute")[0])
        self.assertEqual(4, command(*args)[0])
        self.f.saved["status"] = 2
        code, verified = command(*args)
        self.assertEqual(0, code, verified)
        self.assertEqual(1, verified["summary"]["verifiedBuckets"])
        self.f.availability["buckets"].clear()
        code, failed = command(*args)
        self.assertEqual(3, code, failed)
        self.assertEqual(0, failed["summary"]["verifiedEvents"])
        self.assertEqual(before, state.read_bytes())
        self.assertEqual(writes, self.f.writes)

    def test_crawl_failure_does_not_use_previous_export(self):
        args = (*self.base, "--once", "--crawl", "--workspace", self.f.root)
        def crawl(argv, **kwargs):
            self.assertIn("--resume", argv)
            Path(argv[argv.index("--output") + 1]).write_bytes(encode(self.data))
            return 0
        with patch.object(scheduler.subprocess, "call", side_effect=crawl):
            self.assertEqual(0, command(*args)[0])
        with patch.object(scheduler.subprocess, "call", return_value=1):
            self.assertEqual(3, command(*args, *self.execute)[0])
        self.f.api.call.assert_not_called()

    def test_two_interval_ticks_and_invalid_daily_time(self):
        self.assertEqual(2, command(*self.base, *self.source, "--at", "25:00")[0])
        stdout = io.StringIO()
        with redirect_stdout(stdout), redirect_stderr(io.StringIO()):
            code = cli.main(list(map(str, (*self.base, *self.source, "--interval", 1, "--max-runs", 2))))
        self.assertEqual(0, code)
        runs = [json.loads(line) for line in stdout.getvalue().splitlines()]
        self.assertEqual(2, len(runs))
        self.assertNotEqual(runs[0]["directory"], runs[1]["directory"])
        self.assertEqual(runs[1], read(self.job / "last.json"))

    def test_daily_slots_and_early_stop(self):
        with patch.object(scheduler, "run_loop", return_value=130) as loop:
            code, _ = command(*self.base, *self.source, "--at", "18:00", "--at", "07:30",
                              "--run-immediately", "--max-runs", 3)
        self.assertEqual(130, code)
        opts = loop.call_args.kwargs
        self.assertEqual(["07:30", "18:00"], [slot.strftime("%H:%M") for slot in opts["at_times"]])
        self.assertTrue(opts["run_immediately"])
        self.assertEqual(3, opts["max_runs"])

    def test_failed_lookup_does_not_start_import(self):
        self.f.api.call.side_effect = ImportFailure("Lookup unavailable")
        code, info = command(*self.once, *self.execute)
        self.assertEqual((3, "lookup"), (code, info["stage"]))
        self.assertFalse((self.job / "pending.json").exists())
        self.f.api.upload.assert_not_called()
        self.f.api.call.side_effect = self.f.respond
        self.assertEqual(0, command(*self.once, *self.execute)[0])

    def test_online_banner_stays_in_job_workspace(self):
        args = (*self.base, "--once", "--snapshot", self.snapshot, "--fetch-banners")
        with patch.object(banners, "HTTPSConnection") as conn:
            self.assertEqual(4, command(*args)[0])
            conn.assert_not_called()
            self.f.sources["12"]["images"]["bannerUrl"] = "https://salt.tkbcdn.com/1.png"
            self.snapshot.write_bytes(encode(self.data))
            response = conn.return_value.getresponse.return_value
            response.status = 302
            response.length = None
            self.assertEqual(4, command(*args)[0])
            response.status = 200
            response.read.return_value = b"not an image"
            self.assertEqual(4, command(*args)[0])
            response.read.return_value = b"\x89PNG\r\n\x1a\nimage"
            code, info = command(*args)
            self.assertEqual(0, code, info)
            self.assertIn("data:image/png", Path(info["preview"]).read_text(encoding="utf8"))
            self.assertEqual(0, command("apply", "--batch", info["directory"])[0])

    def test_lookup_chunks_and_unrequested_ids(self):
        api = Mock()
        events = [dict(sourceId=i) for i in range(1, 1002)]
        api.call.side_effect = lambda path, ids: ids
        self.assertEqual(1001, len(scheduler.lookup(api, events)))
        self.assertEqual([1000, 1], [len(c.args[1]) for c in api.call.call_args_list])
        api.call.side_effect = lambda path, ids: ["999999"]
        with self.assertRaises(ImportFailure):
            scheduler.lookup(api, events)
