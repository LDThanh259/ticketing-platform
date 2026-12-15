"""HTTP adapter for the Ticketbox importer. Never persist credentials or response bodies."""
import hashlib
import json
import os
import time
from http.client import HTTPConnection, HTTPSConnection, HTTPException, IncompleteRead
from ssl import SSLError
from http.cookies import SimpleCookie
from urllib.parse import unquote, urlsplit
from uuid import UUID, uuid4


class ImportFailure(Exception):
    pass


class RequestFailure(ImportFailure):
    """A failed request must not be retried by the inventory polling loop."""


def require(condition, message):
    if not condition:
        raise ImportFailure(message)


def encode(value):
    # ExternalSourceRegistrationValidator hashes the exact UTF-8 JSON substring.
    return json.dumps(value, ensure_ascii=False, allow_nan=False, sort_keys=True,
                      separators=(",", ":")).encode("utf-8")


def digest(value):
    return hashlib.sha256(encode(value)).hexdigest()


class Api:
    def __init__(self, base_url, retries=2, *, as_admin=False):
        self.as_admin = as_admin
        require(0 <= retries <= 5, "Expected 0 to 5 retries")
        self.retries = retries
        self.retry_count = 0
        url = urlsplit(base_url)
        require(url.hostname and url.username is None and not url.query and not url.fragment
                and url.path in ("", "/") and (url.scheme == "https" or
                (url.scheme == "http" and url.hostname in ("localhost", "127.0.0.1", "::1"))),
                "Expected an HTTPS origin or loopback HTTP origin")
        self.origin = f"{url.scheme}://{url.netloc}"
        self.connection = HTTPSConnection if url.scheme == "https" else HTTPConnection
        self.host, self.port = url.hostname, url.port
        self.xsrf = None
        self.owners = {}
        self.login_token = None

    def bind(self, org, owner):
        require(str(UUID(org)) == org and str(UUID(owner)) == owner, "Invalid organization binding")
        self.owners[org] = owner
        context = self.call("/api/catalog/imports/context", org=org)
        require(context["userId"] == owner and context["organizationId"] == org,
                "Authenticated actor or organization differs from bundle")

    def call(self, path, body=None, org=None, *, public=False, optional=False, content_type=None):
        headers = {"Accept": "application/json"}
        if not public:
            token = self.login_token or os.environ.get("TICKETBOX_ADMIN_TOKEN")
            if org:
                headers["X-Organization-Id"] = org
                if self.as_admin:
                    headers["X-Ticketbox-Owner-Id"] = self.owners[org]
                else:
                    token = os.environ.get("TICKETBOX_OWNER_" + UUID(self.owners[org]).hex.upper(), token)
            if not token:
                from .oauth import cached_token
                token = cached_token(self.origin)
            require(token and token.isascii() and not any(c.isspace() for c in token),
                    "Missing or invalid API bearer token")
            headers["Authorization"] = "Bearer " + token
        if body is not None:
            if self.xsrf is None:
                self.call("/api/catalog/categories", public=True)
            require(self.xsrf, "API did not issue the CSRF cookie")
            headers.update({"Cookie": "XSRF-TOKEN=" + self.xsrf, "X-XSRF-TOKEN": unquote(self.xsrf),
                            "Content-Type": content_type or "application/json"})
            if content_type is None:
                body = encode(body)
        # The registry lookup is a read despite its POST body. Never replay a mutation.
        retries = self.retries if body is None or path == "/api/catalog/imports/sources/lookup" else 0
        endpoint = path.split("?")[0]
        for attempt in range(retries + 1):
            delay = 2 ** attempt
            conn = self.connection(self.host, self.port, timeout=30)
            try:
                conn.request("GET" if body is None else "POST", path, body, headers)
                response = conn.getresponse()
                if optional and response.status == 404:
                    return None
                if response.status == 200:
                    return self.decode(response, public)
                if attempt == retries or response.status not in (408, 429, 500, 502, 503, 504):
                    raise RequestFailure(f"HTTP {response.status} at {endpoint}")
                after = response.getheader("Retry-After")
                if after:
                    if not after.isdecimal() or len(after) > 2 or int(after) > 60:
                        raise RequestFailure(f"Retry later at {endpoint}")
                    delay = max(delay, int(after))
            except (OSError, HTTPException, ValueError) as exc:
                if (attempt == retries or isinstance(exc, SSLError)
                        or not isinstance(exc, (TimeoutError, ConnectionError, IncompleteRead))):
                    raise RequestFailure(f"Transport or JSON failure at {endpoint}") from exc
            finally:
                conn.close()
            self.retry_count += 1
            time.sleep(delay)

    def decode(self, response, public):
        for value in response.headers.get_all("Set-Cookie", []):
            cookies = SimpleCookie(value)
            if "XSRF-TOKEN" in cookies:
                self.xsrf = cookies["XSRF-TOKEN"].value
        data = json.loads(response.read())
        if not isinstance(data, dict):
            raise RequestFailure("Invalid API response")
        if public:
            return data
        if data.get("success") is not True or data.get("data") is None:
            raise RequestFailure("API rejected request")
        return data["data"]

    def upload(self, workspace, asset, org):
        path = (workspace / asset["localPath"]).resolve()
        require(path.is_relative_to(workspace.resolve()), "Invalid media path")
        data = path.read_bytes()
        require(hashlib.sha256(data).hexdigest() == asset["sha256"], "Media changed after validation")
        mime = asset.get("mimeType")
        extension = {"image/png": "png", "image/jpeg": "jpg", "image/webp": "webp"}.get(mime)
        require(extension, "Unsupported media type")
        boundary = uuid4().hex
        body = (f'--{boundary}\r\nContent-Disposition: form-data; name="OwnerModule"\r\n\r\nCatalog\r\n'
                f'--{boundary}\r\nContent-Disposition: form-data; name="File"; filename="{asset["sha256"]}.{extension}"'
                f'\r\nContent-Type: {mime}\r\n\r\n').encode() + data + f"\r\n--{boundary}--\r\n".encode()
        require(len(body) <= 10 * 1024 * 1024, "Media exceeds direct upload limit")
        result = self.call("/api/media", body, org, content_type="multipart/form-data; boundary=" + boundary)
        return str(UUID(result["id"]))
