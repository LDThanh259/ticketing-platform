#!/usr/bin/env python3
"""Check only the frontend container's static assets and SPA fallback routes."""
from html.parser import HTMLParser
import os
import time
from urllib.request import urlopen
from urllib.parse import urljoin, urlsplit


class Assets(HTMLParser):
    def __init__(self):
        super().__init__()
        self.assets = []
        self.root = False

    def handle_starttag(self, tag, attributes):
        attrs = dict(attributes)
        if attrs.get("id") == "root":
            self.root = True
        if tag == "script" and attrs.get("src"):
            self.assets.append((attrs["src"], "javascript"))
        if tag == "link" and attrs.get("rel") == "stylesheet" and attrs.get("href"):
            self.assets.append((attrs["href"], "text/css"))


def read(url):
    with urlopen(url, timeout=5) as response:
        return response.headers.get_content_type(), response.read()


def check(origin):
    parts = urlsplit(origin)
    if parts.scheme != "http" or parts.hostname not in {"localhost", "127.0.0.1"} or parts.path not in {"", "/"}:
        raise ValueError("Frontend smoke only accepts a local HTTP origin")
    content_type, index = read(origin + "/")
    if content_type != "text/html":
        raise ValueError("Frontend root is not HTML")
    parser = Assets()
    parser.feed(index.decode("utf-8"))
    if not parser.root or not any(kind == "javascript" for _, kind in parser.assets):
        raise ValueError("Frontend root/bundle is missing")
    checked = 0
    for path, kind in parser.assets:
        url = urljoin(origin + "/", path)
        if urlsplit(url).netloc != parts.netloc:
            # Fonts/CDN styles are not packaged image inputs. Do not fetch them
            # or couple this local packaging check to an external service.
            if kind == "text/css":
                continue
            raise ValueError("Smoke must not fetch external assets")
        media, data = read(url)
        if not data or kind not in media or data.lstrip().lower().startswith((b"<!doctype html", b"<html")):
            raise ValueError("Frontend asset is missing or incorrectly served: " + path)
        checked += 1
    for path in ("/admin/dashboard", "/admin/orders", "/auth", "/auth/reset-password"):
        media, data = read(origin + path)
        if media != "text/html" or data != index:
            raise ValueError("SPA fallback failed: " + path)
    print(f"Frontend smoke passed: {checked} local assets, 4 SPA routes; no backend requests")


if __name__ == "__main__":
    origin = os.environ.get("SMOKE_FRONTEND_URL", "http://127.0.0.1:8081").rstrip("/")
    for attempt in range(20):
        try:
            check(origin)
            break
        except OSError:
            if attempt == 19:
                raise
            time.sleep(1)
