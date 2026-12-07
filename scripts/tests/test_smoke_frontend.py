import importlib.util
from pathlib import Path
import unittest
from unittest import mock


SPEC = importlib.util.spec_from_file_location("smoke_frontend", Path(__file__).resolve().parents[1] / "smoke-frontend.py")
smoke = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(smoke)
ORIGIN = "http://127.0.0.1:8081"
INDEX = b'<!doctype html><div id="root"></div><script src="/assets/app.js"></script><link rel="stylesheet" href="/assets/app.css">'


class FrontendSmokeTests(unittest.TestCase):
    def responses(self, url):
        if url.endswith(".js"):
            return "application/javascript", b"console.log('frontend')"
        if url.endswith(".css"):
            return "text/css", b"body {color:black}"
        return "text/html", INDEX

    def test_static_assets_and_spa_routes_only_never_backend_requests(self):
        with mock.patch.object(smoke, "read", side_effect=self.responses) as read:
            smoke.check(ORIGIN)
        paths = [call.args[0].removeprefix(ORIGIN) for call in read.call_args_list]
        self.assertEqual(["/", "/assets/app.js", "/assets/app.css", "/admin/dashboard", "/admin/orders", "/auth", "/auth/reset-password"], paths)
        self.assertFalse(any(path.startswith(("/api/", "/health/")) for path in paths))

    def test_missing_bundle_or_root_is_rejected(self):
        for index in (b'<div id="root"></div>', b'<script src="/assets/app.js"></script>'):
            with self.subTest(index=index), mock.patch.object(smoke, "read", return_value=("text/html", index)):
                with self.assertRaisesRegex(ValueError, "root/bundle"):
                    smoke.check(ORIGIN)

    def test_spa_html_fallback_cannot_masquerade_as_bundle(self):
        with mock.patch.object(smoke, "read", return_value=("text/html", INDEX)):
            with self.assertRaisesRegex(ValueError, "incorrectly served"):
                smoke.check(ORIGIN)

    def test_wrong_asset_mime_or_empty_body_is_rejected(self):
        for response in (("text/plain", b"bundle"), ("application/javascript", b"")):
            with self.subTest(response=response), mock.patch.object(smoke, "read", side_effect=[("text/html", INDEX), response]):
                with self.assertRaisesRegex(ValueError, "incorrectly served"):
                    smoke.check(ORIGIN)

    def test_remote_origins_and_assets_are_rejected(self):
        with mock.patch.object(smoke, "read") as read:
            with self.assertRaisesRegex(ValueError, "local HTTP"):
                smoke.check("https://example.com")
            read.assert_not_called()
        index = b'<div id="root"></div><script src="https://external.test/app.js"></script>'
        with mock.patch.object(smoke, "read", return_value=("text/html", index)) as read:
            with self.assertRaisesRegex(ValueError, "external assets"):
                smoke.check(ORIGIN)
            self.assertEqual(1, read.call_count)

    def test_spa_fallback_mismatch_fails(self):
        def responses(url):
            return ("text/html", b"wrong page") if url.endswith("/admin/orders") else self.responses(url)
        with mock.patch.object(smoke, "read", side_effect=responses):
            with self.assertRaisesRegex(ValueError, "SPA fallback"):
                smoke.check(ORIGIN)

    def test_existing_external_font_stylesheet_does_not_require_network_access(self):
        index = INDEX + b'<link rel="stylesheet" href="https://fonts.googleapis.com/css2?family=Inter">'
        def responses(url):
            return self.responses(url) if url.endswith((".js", ".css")) else ("text/html", index)
        with mock.patch.object(smoke, "read", side_effect=responses) as read:
            smoke.check(ORIGIN)
        self.assertTrue(all(call.args[0].startswith(ORIGIN) for call in read.call_args_list))


if __name__ == "__main__":
    unittest.main()
