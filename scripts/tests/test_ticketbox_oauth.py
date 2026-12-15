import base64
import hashlib
import os
import sys
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from http.client import HTTPConnection
from unittest.mock import patch
from urllib.parse import parse_qs, urlsplit

from scripts.ticketbox_pipeline import oauth


class LoginTests(unittest.TestCase):
    def test_callback_checks_state_and_pkce(self):
        def browser(url):
            params = parse_qs(urlsplit(url).query)
            digest = hashlib.sha256(b"v" * 64).digest()
            self.assertEqual(params["code_challenge"], [base64.urlsafe_b64encode(digest).decode().rstrip("=")])
            self.assertNotIn("code_verifier", params)
            def redirect():
                for state, expected in [("wrong", 400), (params["state"][0], 200)]:
                    conn = HTTPConnection(*oauth.ADDRESS, timeout=3)
                    conn.request("GET", "/callback?code=test&state=" + state)
                    self.assertEqual(conn.getresponse().status, expected)
                    conn.close()
            jobs.append(pool.submit(redirect))
            return True

        jobs = []
        with ThreadPoolExecutor() as pool, patch.object(oauth.webbrowser, "open", browser):
            self.assertEqual(oauth.authorize("https://example.test", "v" * 64), "test")
            jobs[0].result()

    @unittest.skipUnless(sys.platform == "win32", "Windows DPAPI")
    def test_login_cache_is_encrypted_per_origin_and_cleared_on_logout(self):
        origin = "https://example.test"
        with tempfile.TemporaryDirectory() as tmp, patch.dict(os.environ, {
            "LOCALAPPDATA": tmp, "TICKETBOX_ADMIN_TOKEN": "", "TICKETBOX_LOCAL_BASE_URL": origin
        }), patch.object(oauth, "authorize", return_value="test"), patch.object(
            oauth, "exchange", return_value=("dummy-token", 600)
        ), patch.object(oauth.Api, "call") as check:
            check.side_effect = oauth.ImportFailure("denied")
            with self.assertRaises(oauth.ImportFailure):
                oauth.authenticate("local", "login")
            self.assertIsNone(oauth.cached_token(origin))
            check.side_effect = None
            result = oauth.authenticate("local", "login")
            self.assertNotIn("dummy-token", str(result))
            self.assertNotIn(b"dummy-token", oauth.cache_path(origin).read_bytes())
            self.assertEqual(oauth.cached_token(origin), "dummy-token")
            self.assertIsNone(oauth.cached_token("https://other.test"))
            with patch.object(oauth.time, "time", return_value=oauth.time.time() + 601):
                with self.assertRaisesRegex(oauth.ImportFailure, "expired"):
                    oauth.cached_token(origin)
            oauth.authenticate("local", "logout")
            self.assertIsNone(oauth.cached_token(origin))
