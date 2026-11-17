# -*- coding: utf-8 -*-
"""
Chup anh giao dien tu he thong dang chay bang Chrome headless + CDP.

Yeu cau: Chrome da mo voi --remote-debugging-port=9222 (xem pwsh ben ngoai).
Cookie dang nhap doc tu .tmp/datn-cookies.json do pwsh export ra.

Dung:
    python scripts/capture_datn_screenshots.py <targets.json>

targets.json: [{"name": "home", "url": "http://localhost:3000/", "wait": 2500}, ...]
"""

import asyncio
import base64
import json
import sys
import urllib.request
from pathlib import Path

import websockets

DEBUG_PORT = 9222
OUT_DIR = Path(__file__).resolve().parent.parent / "docs" / "datn" / "screenshots"
COOKIE_FILE = Path(__file__).resolve().parent.parent / ".tmp" / "datn-cookies.json"
WIDTH, HEIGHT = 1440, 1000


def http_json(path):
    with urllib.request.urlopen(f"http://127.0.0.1:{DEBUG_PORT}{path}", timeout=10) as r:
        return json.loads(r.read().decode())


class CDP:
    def __init__(self, ws):
        self.ws = ws
        self._id = 0

    async def send(self, method, params=None):
        self._id += 1
        mid = self._id
        await self.ws.send(json.dumps({"id": mid, "method": method, "params": params or {}}))
        while True:
            raw = await asyncio.wait_for(self.ws.recv(), timeout=30)
            msg = json.loads(raw)
            if msg.get("id") == mid:
                if "error" in msg:
                    raise RuntimeError(f"{method}: {msg['error']}")
                return msg.get("result", {})


async def main(targets_file):
    targets = json.loads(Path(targets_file).read_text(encoding="utf-8"))
    cookies = []
    if COOKIE_FILE.exists():
        cookies = json.loads(COOKIE_FILE.read_text(encoding="utf-8-sig"))

    OUT_DIR.mkdir(parents=True, exist_ok=True)

    pages = [t for t in http_json("/json/list") if t.get("type") == "page"]
    if not pages:
        print("ERROR: no page target")
        return 1
    ws_url = pages[0]["webSocketDebuggerUrl"]

    async with websockets.connect(ws_url, max_size=50 * 1024 * 1024) as ws:
        cdp = CDP(ws)
        await cdp.send("Page.enable")
        await cdp.send("Runtime.enable")
        await cdp.send("Network.enable")
        await cdp.send("Emulation.setDeviceMetricsOverride",
                       {"width": WIDTH, "height": HEIGHT, "deviceScaleFactor": 2, "mobile": False})

        for c in cookies:
            try:
                await cdp.send("Network.setCookie", {
                    "name": c["name"],
                    "value": c["value"],
                    "domain": c.get("domain") or "localhost",
                    "path": c.get("path") or "/",
                    "httpOnly": bool(c.get("httpOnly")),
                    "secure": bool(c.get("secure")),
                    "url": "http://localhost:3000/",
                })
            except Exception as exc:  # cookie không hợp lệ thì bỏ qua, không dừng cả loạt
                print(f"  cookie {c['name']} skipped: {exc}")

        for t in targets:
            name, url = t["name"], t["url"]
            wait = int(t.get("wait", 2500))
            await cdp.send("Page.navigate", {"url": url})
            await asyncio.sleep(wait / 1000.0)
            if t.get("scroll_to_bottom"):
                await cdp.send("Runtime.evaluate", {
                    "expression": "window.scrollTo(0, document.body.scrollHeight); 'ok'"})
                await asyncio.sleep(0.8)
                await cdp.send("Runtime.evaluate", {"expression": "window.scrollTo(0,0); 'ok'"})
                await asyncio.sleep(0.3)
            shot = await cdp.send("Page.captureScreenshot", {"format": "png", "captureBeyondViewport": False})
            out = OUT_DIR / f"{name}.png"
            out.write_bytes(base64.b64decode(shot["data"]))
            title = await cdp.send("Runtime.evaluate", {
                "expression": "document.title + ' | ' + location.href", "returnByValue": True})
            print(f"saved {out.name}  <- {title.get('result', {}).get('value', '')[:90]}")
    return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main(sys.argv[1])))