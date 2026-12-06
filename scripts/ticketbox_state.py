"""Durable local state for the Ticketbox crawler, using only Python's stdlib.

The SQLite file is separate from the Ticketing Platform database. Callers should
hold RunLock for the whole crawl when using one state file across processes.
"""

from __future__ import annotations

from copy import deepcopy
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import sqlite3
from typing import Any
import uuid


APPLICATION_ID = 1413630018
SCHEMA_VERSION = 1
SOURCE = "ticketbox.vn"
ACTIONS = ("added", "updated", "unchanged", "preserved")


class StateError(RuntimeError):
    """A local state file or lock cannot safely be used."""


def utc_now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="microseconds").replace("+00:00", "Z")


def _dump(value: Any) -> str:
    try:
        return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False)
    except (ValueError, TypeError) as exc:
        raise StateError(f"State value is not valid JSON: {exc}") from exc


def _canonical(value: Any) -> Any:
    """Sort entity arrays for comparison without modifying their saved payload."""
    if isinstance(value, dict):
        return {key: _canonical(item) for key, item in value.items()}
    if isinstance(value, list):
        items = [_canonical(item) for item in value]
        if items and all(isinstance(item, dict) and (item.get("sourceKey") is not None or item.get("sourceId") is not None) for item in items):
            # Ticketbox can reuse one showing ID on several dates. sourceKey
            # includes event/show/date; legacy payloads use the equivalent pair.
            return sorted(items, key=lambda item: (
                str(item.get("sourceKey") or f"{item.get('sourceId')}:{item.get('startAt') or ''}"),
                _dump(item),
            ))
        return items
    return value


def _hash(payload: dict[str, Any]) -> str:
    return hashlib.sha256(_dump(_canonical(payload)).encode("utf-8")).hexdigest()


def _pointer(key: str) -> str:
    return key.replace("~", "~0").replace("/", "~1")


def json_patch(before: Any, after: Any, path: str = "") -> list[dict[str, Any]]:
    """Return an RFC 6902 patch; arrays are replaced atomically when changed."""
    if isinstance(before, dict) and isinstance(after, dict):
        result = []
        for key in sorted(before.keys() - after.keys()):
            result.append({"op": "remove", "path": f"{path}/{_pointer(key)}"})
        for key in sorted(after.keys() - before.keys()):
            result.append({"op": "add", "path": f"{path}/{_pointer(key)}", "value": deepcopy(after[key])})
        for key in sorted(before.keys() & after.keys()):
            result.extend(json_patch(before[key], after[key], f"{path}/{_pointer(key)}"))
        return result
    if _dump(before) == _dump(after):
        return []
    return [{"op": "replace", "path": path, "value": deepcopy(after)}]


class StateStore:
    def __init__(self, path: Path):
        self.path = Path(path)
        self.path.parent.mkdir(parents=True, exist_ok=True)
        existed = self.path.exists()
        if existed:
            try:
                with self.path.open("rb") as handle:
                    if handle.read(16) != b"SQLite format 3\x00":
                        raise StateError(f"Existing state is not a SQLite database: {self.path}")
            except OSError as exc:
                raise StateError(f"Cannot read state file: {exc}") from exc
        self.connection: sqlite3.Connection | None = None
        try:
            self.connection = sqlite3.connect(self.path, timeout=5)
            self.connection.row_factory = sqlite3.Row
            self.connection.execute("PRAGMA foreign_keys = ON")
            app_id = self.connection.execute("PRAGMA application_id").fetchone()[0]
            version = self.connection.execute("PRAGMA user_version").fetchone()[0]
            tables = {r[0] for r in self.connection.execute("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'")}
            if app_id not in (0, APPLICATION_ID) or version not in (0, SCHEMA_VERSION):
                raise StateError("State file belongs to another application or uses an unsupported schema")
            if version == 0:
                if tables:
                    raise StateError("Refusing to initialize an existing database with unrelated tables")
                self._initialize()
            else:
                required = {"events", "runs", "changes", "observations", "settings"}
                if app_id != APPLICATION_ID or not required.issubset(tables):
                    raise StateError("State database schema is incomplete or not recognized")
                if self.connection.execute("PRAGMA quick_check").fetchone()[0] != "ok":
                    raise StateError("State database integrity check failed")
                # Fail before mutations when a damaged/wrong schema has familiar table names.
                for table, fields in {
                    "events": {"event_key", "source_id", "content_hash", "payload_json", "metadata_json"},
                    "runs": {"id", "fingerprint", "filters_json", "checkpoint_json", "status", "complete", "stats_json", "started_at", "finished_at"},
                    "changes": {"id", "run_id", "source_id", "action", "patch_json", "event_json", "changed_at"},
                    "observations": {"run_id", "event_key", "action", "event_json", "observed_at"},
                    "settings": {"key", "value"},
                }.items():
                    actual = {r[1] for r in self.connection.execute(f"PRAGMA table_info({table})")}
                    if not fields.issubset(actual):
                        raise StateError(f"State table {table} has an incompatible schema")
            self.connection.execute("PRAGMA journal_mode = WAL")
            self.connection.execute("PRAGMA synchronous = FULL")
        except (sqlite3.Error, OSError) as exc:
            self.close()
            raise StateError(f"Cannot open state database: {exc}") from exc
        except BaseException:
            self.close()
            raise

    def _initialize(self) -> None:
        assert self.connection is not None
        with self.connection:
            self.connection.executescript(f"""
                BEGIN IMMEDIATE;
                CREATE TABLE runs (
                    id TEXT PRIMARY KEY, fingerprint TEXT NOT NULL, filters_json TEXT NOT NULL,
                    checkpoint_json TEXT NOT NULL DEFAULT '{{}}', status TEXT NOT NULL,
                    complete INTEGER NOT NULL DEFAULT 0, stats_json TEXT NOT NULL DEFAULT '{{}}',
                    started_at TEXT NOT NULL, finished_at TEXT
                );
                CREATE INDEX runs_fingerprint ON runs(fingerprint, started_at);
                CREATE TABLE events (
                    event_key TEXT PRIMARY KEY, source_id TEXT NOT NULL UNIQUE,
                    content_hash TEXT NOT NULL, payload_json TEXT NOT NULL, metadata_json TEXT NOT NULL
                );
                CREATE TABLE changes (
                    id INTEGER PRIMARY KEY AUTOINCREMENT, run_id TEXT NOT NULL REFERENCES runs(id),
                    source_id TEXT NOT NULL, action TEXT NOT NULL CHECK(action IN ('added','updated')),
                    patch_json TEXT NOT NULL, event_json TEXT NOT NULL, changed_at TEXT NOT NULL
                );
                CREATE INDEX changes_run ON changes(run_id,id);
                CREATE TABLE observations (
                    run_id TEXT NOT NULL REFERENCES runs(id), event_key TEXT NOT NULL REFERENCES events(event_key),
                    action TEXT NOT NULL CHECK(action IN ('added','updated','unchanged','preserved')),
                    event_json TEXT NOT NULL, observed_at TEXT NOT NULL,
                    PRIMARY KEY(run_id,event_key)
                );
                CREATE TABLE settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
                PRAGMA application_id = {APPLICATION_ID};
                PRAGMA user_version = {SCHEMA_VERSION};
                COMMIT;
            """)

    def __enter__(self) -> StateStore:
        return self

    def __exit__(self, exc_type, exc, tb) -> None:
        self.close()

    def close(self) -> None:
        if self.connection is not None:
            self.connection.close()
            self.connection = None

    def _db(self) -> sqlite3.Connection:
        if self.connection is None:
            raise StateError("State store is closed")
        return self.connection

    def _require_run(self, run_id: str) -> None:
        if self._db().execute("SELECT 1 FROM runs WHERE id=?", (run_id,)).fetchone() is None:
            raise StateError(f"Unknown run id: {run_id}")

    def start_run(self, filters: dict[str, Any], resume: bool = False) -> dict[str, Any]:
        if not isinstance(filters, dict):
            raise StateError("Run filters must be an object")
        filters_json = _dump(filters)
        fingerprint = hashlib.sha256(filters_json.encode("utf-8")).hexdigest()
        db = self._db()
        with db:
            db.execute("BEGIN IMMEDIATE")
            if resume:
                row = db.execute("""SELECT id,checkpoint_json FROM runs
                    WHERE fingerprint=? AND complete=0 AND status NOT IN ('completed','complete','succeeded')
                    ORDER BY started_at DESC,rowid DESC LIMIT 1""", (fingerprint,)).fetchone()
                if row:
                    db.execute("UPDATE runs SET status='running',finished_at=NULL WHERE id=?", (row["id"],))
                    return {"id": row["id"], "checkpoint": json.loads(row["checkpoint_json"]), "resumed": True}
            run_id = str(uuid.uuid4())
            db.execute("INSERT INTO runs(id,fingerprint,filters_json,status,started_at) VALUES(?,?,?,'running',?)",
                       (run_id, fingerprint, filters_json, utc_now()))
        return {"id": run_id, "checkpoint": {}, "resumed": False}

    def observe(self, run_id: str, event: dict[str, Any]) -> dict[str, Any]:
        if not isinstance(event, dict):
            raise StateError("Event must be an object")
        payload = json.loads(_dump({key: value for key, value in event.items() if key != "crawlMetadata"}))
        source_id = payload.get("sourceId")
        if isinstance(source_id, bool) or not isinstance(source_id, (str, int)) or not str(source_id).strip():
            raise StateError("Event sourceId is required")
        source_id = str(source_id).strip()
        payload["sourceId"] = source_id
        event_key = f"{SOURCE}:{source_id}"
        new_hash = _hash(payload)
        now = utc_now()
        attempt_status = payload.get("detailStatus") or "unknown"
        db = self._db()
        with db:
            db.execute("BEGIN IMMEDIATE")
            self._require_run(run_id)
            old = db.execute("SELECT payload_json,metadata_json,content_hash FROM events WHERE event_key=?", (event_key,)).fetchone()
            patch = []
            if old:
                previous = json.loads(old["payload_json"])
                metadata = json.loads(old["metadata_json"])
                if previous.get("detailStatus") == "complete" and attempt_status != "complete":
                    payload = previous
                    new_hash = old["content_hash"]
                    action = "preserved"
                elif old["content_hash"] == new_hash:
                    payload = previous
                    action = "unchanged"
                else:
                    action = "updated"
                    patch = json_patch(previous, payload)
                    metadata["revision"] += 1
                    metadata["lastChangedAt"] = now
            else:
                action = "added"
                patch = [{"op": "add", "path": "", "value": deepcopy(payload)}]
                metadata = {"firstSeenAt": now, "lastChangedAt": now, "revision": 1}
            metadata.update({"lastSeenAt": now, "lastRunId": run_id, "lastAttemptStatus": attempt_status})
            merged = {**payload, "crawlMetadata": metadata}
            event_json = _dump(merged)
            db.execute("""INSERT INTO events(event_key,source_id,content_hash,payload_json,metadata_json)
                VALUES(?,?,?,?,?) ON CONFLICT(event_key) DO UPDATE SET
                content_hash=excluded.content_hash,payload_json=excluded.payload_json,metadata_json=excluded.metadata_json""",
                (event_key, source_id, new_hash, _dump(payload), _dump(metadata)))
            if action in ("added", "updated"):
                db.execute("INSERT INTO changes(run_id,source_id,action,patch_json,event_json,changed_at) VALUES(?,?,?,?,?,?)",
                           (run_id, source_id, action, _dump(patch), event_json, now))
            prior_observation = db.execute("SELECT action FROM observations WHERE run_id=? AND event_key=?", (run_id, event_key)).fetchone()
            aggregate_action = action
            if prior_observation and prior_observation["action"] in ("added", "updated"):
                aggregate_action = prior_observation["action"]
            db.execute("""INSERT INTO observations(run_id,event_key,action,event_json,observed_at) VALUES(?,?,?,?,?)
                ON CONFLICT(run_id,event_key) DO UPDATE SET action=excluded.action,event_json=excluded.event_json,
                observed_at=excluded.observed_at""", (run_id, event_key, aggregate_action, event_json, now))
        return {"action": action, "event": merged, "patch": patch}

    def save_checkpoint(self, run_id: str, checkpoint: dict[str, Any]) -> None:
        if not isinstance(checkpoint, dict):
            raise StateError("Checkpoint must be an object")
        encoded = _dump(checkpoint)
        with self._db() as db:
            self._require_run(run_id)
            db.execute("UPDATE runs SET checkpoint_json=? WHERE id=?", (encoded, run_id))

    def finish_run(self, run_id: str, status: str, complete: bool, stats: dict[str, Any]) -> None:
        if not isinstance(status, str) or not status.strip() or not isinstance(stats, dict):
            raise StateError("Run status must be a nonempty string and stats an object")
        encoded = _dump(stats)
        with self._db() as db:
            self._require_run(run_id)
            db.execute("UPDATE runs SET status=?,complete=?,stats_json=?,finished_at=? WHERE id=?",
                       (status, int(bool(complete)), encoded, utc_now(), run_id))

    def list_events(self) -> list[dict[str, Any]]:
        return [{**json.loads(row["payload_json"]), "crawlMetadata": json.loads(row["metadata_json"])}
                for row in self._db().execute("SELECT payload_json,metadata_json FROM events ORDER BY event_key")]

    def run_events(self, run_id: str) -> list[dict[str, Any]]:
        self._require_run(run_id)
        return [json.loads(row[0]) for row in self._db().execute(
            "SELECT event_json FROM observations WHERE run_id=? ORDER BY event_key", (run_id,))]

    def run_changes(self, run_id: str) -> list[dict[str, Any]]:
        self._require_run(run_id)
        return [{"changeId": row["id"], "sourceId": row["source_id"], "action": row["action"], "patch": json.loads(row["patch_json"]),
                 "event": json.loads(row["event_json"]), "changedAt": row["changed_at"]}
                for row in self._db().execute("SELECT * FROM changes WHERE run_id=? ORDER BY id", (run_id,))]

    def run_counts(self, run_id: str) -> dict[str, int]:
        self._require_run(run_id)
        counts = dict.fromkeys(ACTIONS, 0)
        for row in self._db().execute("SELECT action,COUNT(*) AS total FROM observations WHERE run_id=? GROUP BY action", (run_id,)):
            counts[row["action"]] = row["total"]
        return counts

    def set_cooldown(self, until: str | None) -> None:
        if until is not None:
            try:
                if not isinstance(until, str):
                    raise ValueError("expected ISO 8601 string")
                parsed = datetime.fromisoformat(until.replace("Z", "+00:00"))
                if parsed.tzinfo is None:
                    raise ValueError("timezone is required")
                until = parsed.astimezone(timezone.utc).isoformat().replace("+00:00", "Z")
            except (ValueError, TypeError, OverflowError) as exc:
                raise StateError(f"Invalid cooldown deadline: {exc}") from exc
        with self._db() as db:
            if until is None:
                db.execute("DELETE FROM settings WHERE key='cooldown_until'")
            else:
                db.execute("INSERT INTO settings(key,value) VALUES('cooldown_until',?) ON CONFLICT(key) DO UPDATE SET value=excluded.value", (until,))

    def cooldown_until(self) -> str | None:
        row = self._db().execute("SELECT value FROM settings WHERE key='cooldown_until'").fetchone()
        return row[0] if row else None


class RunLock:
    """Nonblocking OS advisory lock; crash recovery relies on the OS, not a PID."""

    def __init__(self, path: Path):
        self.path = Path(path)
        self.handle = None

    def acquire(self) -> RunLock:
        if self.handle is not None:
            return self
        self.path.parent.mkdir(parents=True, exist_ok=True)
        handle = self.path.open("a+b")
        try:
            handle.seek(0, os.SEEK_END)
            if handle.tell() == 0:
                handle.write(b"\0")
                handle.flush()
            handle.seek(0)
            if os.name == "nt":
                import msvcrt
                msvcrt.locking(handle.fileno(), msvcrt.LK_NBLCK, 1)
            else:
                import fcntl
                fcntl.flock(handle.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
        except OSError as exc:
            handle.close()
            raise StateError(f"Another crawl holds the state lock: {self.path}") from exc
        self.handle = handle
        return self

    def release(self) -> None:
        if self.handle is None:
            return
        handle, self.handle = self.handle, None
        try:
            handle.seek(0)
            if os.name == "nt":
                import msvcrt
                msvcrt.locking(handle.fileno(), msvcrt.LK_UNLCK, 1)
            else:
                import fcntl
                fcntl.flock(handle.fileno(), fcntl.LOCK_UN)
        finally:
            handle.close()

    def __enter__(self) -> RunLock:
        return self.acquire()

    def __exit__(self, exc_type, exc, tb) -> None:
        self.release()
