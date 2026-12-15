import hashlib
import io
import json
import os
import unittest
from contextlib import redirect_stderr, redirect_stdout
from http.server import BaseHTTPRequestHandler, HTTPServer
from threading import Thread
from unittest.mock import Mock, call, patch

from scripts.tests import test_ticketbox_batch, test_ticketbox_p4
from scripts.ticketbox_pipeline import cli
from scripts.ticketbox_pipeline.p4_api import Api, ImportFailure, RequestFailure, encode
from scripts.ticketbox_pipeline.validation import read
from scripts.ticketbox_state import RunLock


def command(*args):
    stdout, stderr = io.StringIO(), io.StringIO()
    with redirect_stdout(stdout), redirect_stderr(stderr):
        code = cli.main(list(map(str, args)))
    return code, json.loads(stdout.getvalue()) if stdout.getvalue() else stderr.getvalue()


class Offline(unittest.TestCase):
    def setUp(self):
        f = test_ticketbox_batch.BatchTest()
        f.setUp()
        self.addCleanup(f.doCleanups)
        self.root = f.root
        f.event.update(sourceId=26948, title='Workshop Loạn Triều </summary><script>bad()</script>')
        for name, data in [("crawl", f.snapshot), ("bindings", f.bindings), ("06-asset-manifest", f.media)]:
            (self.root / (name + ".json")).write_bytes(encode(data))
        self.out = self.root / "batch"
        self.args = ("run", self.root / "crawl.json", "--workspace", self.root,
                     "--bindings", self.root / "bindings.json", "--out", self.out)
        self.enter_patch = patch.object(cli, "ROOT", self.root / "batches")
        self.enter_patch.start()
        self.addCleanup(self.enter_patch.stop)

    def test_run_latest_preview_and_legacy_validate(self):
        with patch.object(cli, "Api") as api:
            code, data = command(*self.args, "--limit", "1", "--dry-run")
            self.assertEqual(0, code, data)
            self.assertEqual(1, data["summary"]["draftOnly"])
            self.assertEqual(0, data["summary"]["expectedBuckets"])
            self.assertEqual(0, command("preview", "--batch", "latest")[0])
            html = (self.out / "preview.html").read_text(encoding="utf8")
            self.assertIn("Sơ đồ đề xuất", html)
            self.assertIn("<circle", html)
            self.assertIn("&lt;script&gt;bad()", html)
            self.assertNotIn("<script>bad()", html)
            self.assertEqual([], read(self.out / "bundle.json")["showMaps"])
            self.assertEqual(0, command(self.out / "bundle.json", "--workspace", self.root)[0])
            self.assertEqual(0, command("apply", "--batch", "latest")[0])
            self.assertEqual(3, command("apply", "--batch", "latest", "--ack-publish")[0])
            self.assertEqual(3, command("apply", "--batch", "latest", "--execute")[0])
            self.assertEqual(3, command("resume", "--batch", "latest")[0])
            self.assertFalse((self.out / "p4-state.json").exists())
            api.assert_not_called()

    def test_bad_proposal_does_not_replace_preview(self):
        self.assertEqual(0, command(*self.args)[0])
        before = (self.out / "preview.html").read_bytes()
        path = self.out / "proposals.json"
        proposal = read(path)[0]
        proposal["eventSourceId"] = "12"
        path.write_bytes(encode([proposal]))
        self.assertEqual(3, command("preview", "--batch", self.out)[0])
        self.assertEqual(before, (self.out / "preview.html").read_bytes())

    def test_rerun_preserves_batch_and_latest(self):
        self.assertEqual(0, command(*self.args)[0])
        self.assertEqual(2, command(*self.args)[0])
        self.assertEqual(self.out, cli.resolve_batch("latest"))


class Commands(unittest.TestCase):
    def setUp(self):
        f = self.f = test_ticketbox_p4.TestRunner()
        f.setUp()
        self.addCleanup(f.doCleanups)
        path = f.root / "snapshot.json"
        path.write_bytes(encode(dict(schemaVersion=2, source="ticketbox.vn", events=[f.sources["12"]])))
        f.bundle["inputSha256"] = hashlib.sha256(path.read_bytes()).hexdigest()
        (f.root / "bundle.json").write_bytes(encode(f.bundle))
        f.api.retry_count = 0
        self.args = ("--batch", f.root, "--snapshot", path, "--attempts", 1)
        self.state = f.root / "p4-state.json"

    def run_cli(self, name, *args):
        with patch.object(cli, "Api", return_value=self.f.api):
            return command(name, *self.args, "--base-url", self.f.api.origin, *args)

    def test_lost_review_response_resume_without_republish(self):
        f = self.f

        def lose_review(path, *args, **kwargs):
            result = f.respond(path, *args, **kwargs)
            if path.endswith("/review"):
                raise RequestFailure("lost review response")
            return result

        f.api.call.side_effect = lose_review
        self.assertEqual(3, self.run_cli("apply", "--execute", "--ack-publish")[0])
        self.assertEqual("failed", read(self.state)["events"]["12"]["status"])
        before, writes = self.state.read_bytes(), list(f.writes)
        self.assertEqual(3, self.run_cli("apply", "--execute")[0])
        self.assertEqual(0, self.run_cli("resume")[0])
        self.assertEqual(before, self.state.read_bytes())
        code, data = self.run_cli("resume", "--execute", "--ack-publish")
        self.assertEqual(0, code, data)
        self.assertEqual(1, data["summary"]["verifiedBuckets"])
        self.assertEqual(writes, f.writes)
        f.api.upload.assert_called_once()

    def test_verify_read_only_missing_partial_draft_published_and_gap(self):
        f = self.f
        self.assertEqual(4, self.run_cli("verify")[0])
        self.assertFalse(self.state.exists())
        self.assertEqual([], f.writes)
        f.lose_config = True
        self.assertEqual(3, self.run_cli("apply", "--execute")[0])
        writes = list(f.writes)
        self.assertEqual({"partial": 1}, self.run_cli("verify")[1]["summary"]["statuses"])
        self.assertEqual(writes, f.writes)
        self.assertEqual(0, self.run_cli("resume", "--execute")[0])
        self.assertEqual(1, f.writes.count("events"))
        self.assertEqual(4, self.run_cli("verify")[0])
        self.assertNotIn("submit", f.writes)
        self.assertEqual(0, self.run_cli("resume", "--execute", "--ack-publish")[0])
        before, writes = self.state.read_bytes(), list(f.writes)
        self.assertEqual(0, self.run_cli("verify")[0])
        f.availability["buckets"].clear()
        code, result = self.run_cli("verify")
        self.assertEqual(3, code)
        self.assertEqual(0, result["summary"]["verifiedBuckets"])
        self.assertEqual(writes, f.writes)
        self.assertEqual(before, self.state.read_bytes())

    def test_lock_and_wrong_checkpoint_rejected(self):
        with RunLock(str(self.state) + ".lock"):
            self.assertEqual(3, self.run_cli("apply", "--execute")[0])
        self.assertFalse(self.state.exists())
        self.state.write_text("{}")
        self.assertEqual(3, self.run_cli("resume", "--execute")[0])
        self.f.api.call.assert_not_called()

    def test_loopback_http_retry_then_unregistered(self):
        paths = []

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args):
                pass

            def do_GET(self):
                paths.append(self.path)
                if len(paths) == 1:
                    self.send_error(503)
                    return
                self.send_response(200)
                self.send_header("Set-Cookie", "XSRF-TOKEN=test; Path=/")
                self.end_headers()
                self.wfile.write(b'{}')

            def do_POST(self):
                paths.append(self.path)
                self.send_response(200)
                self.end_headers()
                self.wfile.write(b'{"success":true,"data":[]}')

        with HTTPServer(("127.0.0.1", 0), Handler) as server:
            thread = Thread(target=server.serve_forever, daemon=True)
            thread.start()
            try:
                with patch.dict(os.environ, TICKETBOX_ADMIN_TOKEN="test",
                                TICKETBOX_LOCAL_BASE_URL=f"http://127.0.0.1:{server.server_port}"):
                    code, result = command("apply", *self.args, "--target", "local")
            finally:
                server.shutdown()
                thread.join()
        self.assertEqual(0, code, result)
        self.assertEqual(1, result["retries"])
        self.assertFalse(result["events"]["12"]["registered"])
        self.assertEqual(["/api/catalog/categories"] * 2 + ["/api/catalog/imports/sources/lookup"], paths)


class Retries(unittest.TestCase):
    def setUp(self):
        self.api = Api("http://localhost")
        self.api.xsrf = "test"
        self.conn = Mock()
        self.api.connection = Mock(return_value=self.conn)

    def response(self, status, after=None):
        r = Mock(status=status)
        r.getheader.return_value = after
        r.headers.get_all.return_value = []
        r.read.return_value = b'{"success":true,"data":[]}'
        return r

    @patch("scripts.ticketbox_pipeline.p4_api.time.sleep")
    def test_read_backoff_and_retry_after(self, sleep):
        self.conn.getresponse.side_effect = [TimeoutError(), self.response(429, "4"), self.response(200)]
        with patch.dict(os.environ, TICKETBOX_ADMIN_TOKEN="test"):
            self.assertEqual([], self.api.call("/api/catalog/imports/sources/lookup", ["12"]))
        self.assertEqual([call(1), call(4)], sleep.call_args_list)
        self.assertEqual(3, self.conn.close.call_count)

    @patch("scripts.ticketbox_pipeline.p4_api.time.sleep")
    def test_never_retry_writes_or_auth_errors(self, sleep):
        with patch.dict(os.environ, TICKETBOX_ADMIN_TOKEN="test"):
            for path in ("/api/media", "/submit", "/review", "/configuration"):
                self.conn.getresponse.side_effect = [TimeoutError()]
                with self.assertRaises(RequestFailure):
                    self.api.call(path, {})
            self.conn.getresponse.side_effect = [self.response(403)]
            with self.assertRaises(RequestFailure):
                self.api.call("/api/catalog/imports/context")
        sleep.assert_not_called()

    @patch("scripts.ticketbox_pipeline.p4_api.time.sleep")
    def test_bounded_attempts(self, sleep):
        self.conn.getresponse.side_effect = ConnectionResetError()
        with self.assertRaises(ImportFailure):
            self.api.call("/availability", public=True)
        self.assertEqual([call(1), call(2)], sleep.call_args_list)
        self.assertEqual(3, self.conn.request.call_count)
