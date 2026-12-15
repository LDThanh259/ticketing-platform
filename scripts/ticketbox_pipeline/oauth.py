"""Interactive Authorization Code + PKCE for the Windows Ticketbox CLI."""
import base64
import hashlib
import json
import os
import secrets
import sys
import time
import webbrowser
from http.client import HTTPException
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlencode, urlsplit

from .p4_api import Api, ImportFailure, require

CLIENT = "ticketbox-pipeline"
ADDRESS = ("127.0.0.1", 48763)
REDIRECT = f"http://{ADDRESS[0]}:{ADDRESS[1]}/callback"


def cache_path(origin):
    name = hashlib.sha256(origin.encode()).hexdigest()
    return Path(os.environ["LOCALAPPDATA"]) / "Vemoi" / CLIENT / name


def protect(origin, data, *, decrypt=False):
    try:
        import win32crypt
        import pywintypes
    except ImportError:
        raise ImportFailure("Install scripts/ticketbox_pipeline/requirements.txt on Windows") from None
    try:
        if decrypt:
            return win32crypt.CryptUnprotectData(data, origin.encode(), None, None, 1)[1]
        return win32crypt.CryptProtectData(data, CLIENT, origin.encode(), None, None, 1)
    except pywintypes.error:
        raise ImportFailure("Windows could not access the login cache. Run login again.") from None


def cached_token(origin):
    if sys.platform != "win32" or not os.getenv("LOCALAPPDATA"):
        return None
    path = cache_path(origin)
    if not path.is_file():
        return None
    data = json.loads(protect(origin, path.read_bytes(), decrypt=True))
    require(data["expires"] > time.time(), "Login expired. Run login again.")
    return data["token"]


class Callback(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass  # The callback URL contains a one-time code.

    def do_GET(self):
        url = urlsplit(self.path)
        params = parse_qs(url.query, keep_blank_values=True)
        if (self.headers.get("Host") != urlsplit(REDIRECT).netloc or url.path != "/callback"
                or params.get("state") != [self.server.state]):
            self.send_error(400)
            return
        codes = params.get("code", [])
        self.server.code = codes[0] if len(codes) == 1 and "error" not in params else ""
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.send_header("Referrer-Policy", "no-referrer")
        self.end_headers()
        self.wfile.write("Bạn có thể đóng tab này và xem kết quả trong PowerShell.".encode())


class Listener(HTTPServer):
    allow_reuse_address = False

    def get_request(self):
        sock, addr = super().get_request()
        sock.settimeout(3)
        return sock, addr


def authorize(origin, verifier):
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
    try:
        listener = Listener(ADDRESS, Callback)
    except OSError:
        raise ImportFailure("Cannot listen on 127.0.0.1:48763. Close any other login and retry.") from None
    with listener:
        listener.state = secrets.token_urlsafe(32)
        listener.code = None
        query = urlencode(dict(client_id=CLIENT, redirect_uri=REDIRECT, response_type="code",
                               scope="ticketing-api", state=listener.state,
                               code_challenge=challenge, code_challenge_method="S256"))
        print(f"Confirm Ticketbox Pipeline access at {origin} in your browser.", file=sys.stderr)
        require(webbrowser.open(origin + "/connect/authorize?" + query), "Cannot open a browser")
        deadline = time.monotonic() + 300
        while listener.code is None:
            listener.timeout = deadline - time.monotonic()
            require(listener.timeout > 0, "Login timed out. Run login again.")
            listener.handle_request()
        require(listener.code, "Authorization cancelled or denied")
        return listener.code


def exchange(api, code, verifier):
    body = urlencode(dict(client_id=CLIENT, grant_type="authorization_code", code=code,
                          redirect_uri=REDIRECT, code_verifier=verifier))
    conn = api.connection(api.host, api.port, timeout=20)
    try:
        conn.request("POST", "/connect/token", body, {"Content-Type": "application/x-www-form-urlencoded"})
        response = conn.getresponse()
        require(response.status == 200, f"Token exchange failed (HTTP {response.status})")
        data = json.loads(response.read())
        require(data["token_type"].lower() == "bearer" and int(data["expires_in"]) > 0,
                "Invalid OAuth response")
        return data["access_token"], int(data["expires_in"])
    except (OSError, HTTPException, ValueError, KeyError, TypeError, AttributeError):
        raise ImportFailure("Could not obtain an access token") from None
    finally:
        conn.close()


def authenticate(target, command):
    require(sys.platform == "win32", "Interactive login requires Windows")
    url = os.getenv(f"TICKETBOX_{target.upper()}_BASE_URL")
    require(url, f"Set TICKETBOX_{target.upper()}_BASE_URL")
    api = Api(url)
    require(target == "local" or api.origin.startswith("https://"), "HTTPS required")
    path = cache_path(api.origin)
    if command == "logout":
        path.unlink(missing_ok=True)
        return dict(target=target, status="local_login_removed")
    require(not os.getenv("TICKETBOX_ADMIN_TOKEN"), "Unset TICKETBOX_ADMIN_TOKEN before browser login")
    verifier = secrets.token_urlsafe(64)
    code = authorize(api.origin, verifier)
    start = time.time()
    token, lifetime = exchange(api, code, verifier)
    api.login_token = token
    api.call("/api/catalog/imports/dashboard")
    payload = json.dumps(dict(token=token, expires=start + lifetime)).encode()
    encrypted = protect(api.origin, payload)
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_suffix("." + secrets.token_hex(8))
    try:
        temp.write_bytes(encrypted)
        temp.replace(path)
    finally:
        temp.unlink(missing_ok=True)
    return dict(status="authenticated", target=target, expiresIn=lifetime)
