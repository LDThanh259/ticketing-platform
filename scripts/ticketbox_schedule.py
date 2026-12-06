"""In-process scheduling helpers for the Ticketbox crawler (Python 3.10+).

No OS jobs or background processes are created. Vietnam time is fixed UTC+7,
so scheduling also works on Windows installations without an IANA tz database.
"""

from __future__ import annotations

from collections.abc import Callable
from datetime import datetime, time as Time, timedelta, timezone
import math
import random
import re
import time


VIETNAM_TZ = timezone(timedelta(hours=7), name="Asia/Ho_Chi_Minh")


def parse_times(values: list[str]) -> list[Time]:
    """Parse strictly zero-padded HH:MM values, returning sorted unique slots."""
    slots = set()
    for value in values:
        if not isinstance(value, str) or not re.fullmatch(r"(?:[01][0-9]|2[0-3]):[0-5][0-9]", value):
            raise ValueError(f"Invalid schedule time {value!r}; expected HH:MM (00:00 to 23:59)")
        hour, minute = (int(part) for part in value.split(":"))
        slots.add(Time(hour, minute))
    return sorted(slots)


def _local_datetime(value: datetime) -> datetime:
    if not isinstance(value, datetime) or value.tzinfo is None or value.utcoffset() is None:
        raise ValueError("Schedule clocks and cooldown timestamps must be timezone-aware")
    return value.astimezone(VIETNAM_TZ)


def _validate_slots(slots: list[Time]) -> list[Time]:
    if not slots:
        raise ValueError("At least one daily schedule time is required")
    for slot in slots:
        if not isinstance(slot, Time) or slot.tzinfo is not None:
            raise ValueError("Daily slots must be datetime.time values without timezone information")
    return sorted(set(slots))


def next_scheduled_at(now: datetime, slots: list[Time]) -> datetime:
    """Return the first strictly future daily slot as an aware Vietnam datetime."""
    local_now = _local_datetime(now)
    ordered = _validate_slots(slots)
    for slot in ordered:
        candidate = datetime.combine(local_now.date(), slot, VIETNAM_TZ)
        if candidate > local_now:
            return candidate
    return datetime.combine(local_now.date() + timedelta(days=1), ordered[0], VIETNAM_TZ)


def run_loop(
    task: Callable[[], int],
    *,
    interval_min: float = 900,
    interval_max: float = 1800,
    at_times: list[Time] | None = None,
    max_runs: int = 0,
    duration_hours: float | None = None,
    run_immediately: bool = False,
    cooldown_until: Callable[[], datetime | None] | None = None,
    on_wait: Callable[[float], None] | None = None,
    now: Callable[[], datetime] | None = None,
    monotonic: Callable[[], float] | None = None,
    sleep: Callable[[float], None] | None = None,
    uniform: Callable[[float, float], float] | None = None,
) -> int:
    """Run tasks sequentially until a run/time limit or Ctrl+C.

    Interval mode starts immediately, then draws a new delay after each task.
    Each consecutive nonzero exit doubles that delay, capped at the greater of
    interval_max and one hour. Daily mode waits for the next future Vietnam
    slot unless run_immediately is set; missed slots are skipped after tasks.

    Cooldowns are rechecked while waiting and may postpone either mode beyond
    its original target. Waits use <=30-second chunks. on_wait receives the
    planned wait once per cycle, bounded by any remaining duration limit.
    Task exceptions propagate, except KeyboardInterrupt which returns 130.
    """
    if (not math.isfinite(interval_min) or interval_min <= 0
            or not math.isfinite(interval_max) or interval_max < interval_min):
        raise ValueError("Intervals must be finite, interval_min > 0, interval_max >= interval_min")
    if not isinstance(max_runs, int) or isinstance(max_runs, bool) or max_runs < 0:
        raise ValueError("max_runs must be a nonnegative integer (0 means unlimited)")
    duration_seconds = None
    if duration_hours is not None:
        duration_seconds = duration_hours * 3600
        if not math.isfinite(duration_seconds) or duration_seconds <= 0:
            raise ValueError("duration_hours must be finite and greater than zero")
    slots = _validate_slots(at_times) if at_times is not None else None
    wall_clock = now or (lambda: datetime.now(VIETNAM_TZ))
    elapsed_clock = monotonic or time.monotonic
    pause = sleep or time.sleep
    choose_interval = uniform or random.uniform

    last_code = 0
    try:
        started = elapsed_clock()
        deadline = started + duration_seconds if duration_seconds is not None else None
        completed_runs = 0
        consecutive_failures = 0
        target_elapsed = started
        target_wall = next_scheduled_at(wall_clock(), slots) if slots and not run_immediately else None

        while True:
            announced_wait = False
            while True:
                current_elapsed = elapsed_clock()
                remaining_duration = deadline - current_elapsed if deadline is not None else None
                if remaining_duration is not None and remaining_duration <= 0:
                    return last_code
                current_wall = _local_datetime(wall_clock())
                remaining = ((target_wall - current_wall).total_seconds() if target_wall is not None
                             else target_elapsed - current_elapsed)
                cooldown = cooldown_until() if cooldown_until is not None else None
                if cooldown is not None:
                    remaining = max(remaining, (_local_datetime(cooldown) - current_wall).total_seconds())
                remaining = max(0.0, remaining)
                if remaining <= 0:
                    break
                if remaining_duration is not None:
                    remaining = min(remaining, remaining_duration)
                if on_wait is not None and not announced_wait:
                    on_wait(remaining)
                    announced_wait = True
                pause(min(30.0, remaining))

            # Synchronous execution prevents overlapping crawls. A task already
            # running may finish after the deadline; no later task is started.
            last_code = task()
            if not isinstance(last_code, int):
                raise TypeError("Scheduled task must return an integer exit code")
            if last_code == 130:
                # The task may catch Ctrl+C itself to persist a checkpoint.
                return 130
            completed_runs += 1
            consecutive_failures = consecutive_failures + 1 if last_code else 0
            if max_runs and completed_runs >= max_runs:
                return last_code
            if deadline is not None and elapsed_clock() >= deadline:
                return last_code
            if slots is not None:
                target_wall = next_scheduled_at(wall_clock(), slots)
            else:
                delay = choose_interval(interval_min, interval_max)
                if not math.isfinite(delay) or not interval_min <= delay <= interval_max:
                    raise ValueError("Injected uniform function returned a value outside the interval bounds")
                if consecutive_failures:
                    cap = max(interval_max, 3600)
                    try:
                        delay = min(cap, math.ldexp(delay, consecutive_failures))
                    except OverflowError:
                        delay = cap
                target_elapsed = elapsed_clock() + delay
    except KeyboardInterrupt:
        return 130
