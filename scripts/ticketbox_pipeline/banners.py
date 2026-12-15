"""Optional banner downloads for scheduled batches. No credentials or redirects."""
import hashlib
from http.client import HTTPException, HTTPSConnection
from urllib.parse import urlsplit

MAX_BYTES = 10 * 1024 * 1024 - 1024  # Leave room for the multipart upload.


def download(url):
    if not isinstance(url, str) or not url.isascii():
        raise ValueError("banner_url_rejected")
    parsed = urlsplit(url)
    if parsed.scheme != "https" or parsed.netloc not in ("salt.tkbcdn.com", "images.tkbcdn.com"):
        raise ValueError("banner_url_rejected")
    conn = HTTPSConnection(parsed.netloc, timeout=30)
    try:
        conn.request("GET", parsed.path + ("?" + parsed.query if parsed.query else ""))
        response = conn.getresponse()
        if response.status != 200 or (response.length is not None and response.length > MAX_BYTES):
            raise ValueError("banner_http_error")
        data = response.read(MAX_BYTES + 1)
    finally:
        conn.close()
    if len(data) > MAX_BYTES:
        raise ValueError("banner_too_large")
    if data.startswith(b"\xff\xd8\xff"):
        return data, "image/jpeg"
    if data.startswith(b"\x89PNG\r\n\x1a\n"):
        return data, "image/png"
    if data.startswith(b"RIFF") and data[8:12] == b"WEBP":
        return data, "image/webp"
    raise ValueError("unsupported_banner")


class Banners:
    def __init__(self, workspace, limit):
        self.workspace = workspace
        self.remaining = limit

    def __call__(self, url):
        if not self.remaining:
            raise ValueError("banner_limit")
        self.remaining -= 1
        try:
            data, mime = download(url)
        except (HTTPException, OSError, ValueError) as exc:
            raise ValueError("banner_download_failed") from exc
        sha = hashlib.sha256(data).hexdigest()
        path = self.workspace / sha
        path.write_bytes(data)
        return dict(assetKey="sha256:" + sha, sha256=sha, mimeType=mime,
                    sourceUrl=url, localPath=path.name)
