"""Deterministic scheduler tests; no real waits, network or OS tasks."""

from datetime import datetime, time, timedelta, timezone
import importlib.util
from pathlib import Path
import unittest


SCRIPT = Path(__file__).resolve().parents[1] / "ticketbox_schedule.py"
SPEC = importlib.util.spec_from_file_location("ticketbox_schedule", SCRIPT)
schedule = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(schedule)


class Clock:
    def __init__(self, now=None):
        self.value = now or datetime(2026, 12, 6, 9, 0, tzinfo=schedule.VIETNAM_TZ)
        self.elapsed = 0.0
        self.waits = []

    def now(self):
        return self.value

    def monotonic(self):
        return self.elapsed

    def advance(self, seconds):
        self.elapsed += seconds
        self.value += timedelta(seconds=seconds)

    def sleep(self, seconds):
        assert 0 < seconds <= 30
        self.waits.append(seconds)
        self.advance(seconds)

    def kwargs(self):
        return {"now": self.now, "monotonic": self.monotonic, "sleep": self.sleep}


class TimeParsingTests(unittest.TestCase):
    def test_strict_times_are_sorted_and_deduplicated(self):
        self.assertEqual(schedule.parse_times(["18:30", "00:00", "09:05", "18:30", "23:59"]),
                         [time(0, 0), time(9, 5), time(18, 30), time(23, 59)])
        self.assertEqual(schedule.parse_times([]), [])

    def test_invalid_or_non_padded_times_are_rejected(self):
        for value in ["9:00", "09:0", "24:00", "23:60", "-1:00", " 09:00", "09:00 ",
                      "09:00:00", "09:00Z", "09：00", "", None]:
            with self.subTest(value=value), self.assertRaises(ValueError):
                schedule.parse_times([value])

    def test_next_slot_is_strictly_future_and_vietnam_local(self):
        now = datetime(2026, 12, 6, 2, 0, tzinfo=timezone.utc)  # Vietnam 09:00
        result = schedule.next_scheduled_at(now, [time(9), time(18)])
        self.assertEqual(result, datetime(2026, 12, 6, 18, tzinfo=schedule.VIETNAM_TZ))
        self.assertEqual(result.utcoffset(), timedelta(hours=7))

    def test_slots_roll_over_vietnam_midnight_even_when_utc_date_differs(self):
        now = datetime(2026, 12, 6, 17, 30, tzinfo=timezone.utc)  # Vietnam Dec 7 00:30
        result = schedule.next_scheduled_at(now, [time(0, 15)])
        self.assertEqual(result, datetime(2026, 12, 8, 0, 15, tzinfo=schedule.VIETNAM_TZ))

    def test_unordered_duplicate_slots_are_accepted(self):
        now = datetime(2026, 12, 6, 8, 0, tzinfo=schedule.VIETNAM_TZ)
        result = schedule.next_scheduled_at(now, [time(18), time(9), time(9)])
        self.assertEqual(result.hour, 9)

    def test_naive_clock_and_empty_or_aware_slots_are_rejected(self):
        with self.assertRaises(ValueError):
            schedule.next_scheduled_at(datetime(2026, 12, 6, 8), [time(9)])
        now = datetime(2026, 12, 6, 8, tzinfo=timezone.utc)
        for slots in [[], [time(9, tzinfo=timezone.utc)], ["09:00"]]:
            with self.subTest(slots=slots), self.assertRaises(ValueError):
                schedule.next_scheduled_at(now, slots)


class IntervalTests(unittest.TestCase):
    def test_interval_first_run_is_immediate_and_waits_follow_completion(self):
        clock, starts = Clock(), []

        def task():
            starts.append(clock.elapsed)
            clock.advance(5)
            return 0

        result = schedule.run_loop(task, interval_min=10, interval_max=10, max_runs=3, **clock.kwargs())
        self.assertEqual(result, 0)
        self.assertEqual(starts, [0, 15, 30])
        self.assertEqual(clock.waits, [10, 10])

    def test_jitter_uses_configured_boundaries_and_a_new_draw_per_wait(self):
        clock, starts, draws = Clock(), [], []
        chosen = iter([10, 20])

        def uniform(low, high):
            draws.append((low, high))
            return next(chosen)

        result = schedule.run_loop(lambda: starts.append(clock.elapsed) or 0,
                                   interval_min=10, interval_max=20, max_runs=3,
                                   uniform=uniform, **clock.kwargs())
        self.assertEqual(result, 0)
        self.assertEqual(starts, [0, 10, 30])
        self.assertEqual(draws, [(10, 20), (10, 20)])

    def test_consecutive_failures_back_off_and_success_resets(self):
        clock, starts, codes = Clock(), [], iter([1, 2, 0, 7])

        def task():
            starts.append(clock.elapsed)
            return next(codes)

        result = schedule.run_loop(task, interval_min=10, interval_max=10, max_runs=4, **clock.kwargs())
        self.assertEqual(starts, [0, 20, 60, 70])
        self.assertEqual(result, 7)

    def test_failure_backoff_is_capped_at_one_hour_for_short_intervals(self):
        clock, starts = Clock(), []
        result = schedule.run_loop(lambda: starts.append(clock.elapsed) or 1,
                                   interval_min=2000, interval_max=2000, max_runs=3,
                                   **clock.kwargs())
        self.assertEqual(starts, [0, 3600, 7200])
        self.assertEqual(result, 1)
        self.assertTrue(all(0 < wait <= 30 for wait in clock.waits))

    def test_backoff_cap_can_exceed_one_hour_when_max_interval_is_larger(self):
        clock, starts = Clock(), []
        schedule.run_loop(lambda: starts.append(clock.elapsed) or 1,
                          interval_min=4000, interval_max=4000, max_runs=2, **clock.kwargs())
        self.assertEqual(starts, [0, 4000])

    def test_on_wait_announces_once_per_cycle_and_sleeps_are_chunked(self):
        clock, notices = Clock(), []
        schedule.run_loop(lambda: 0, interval_min=75, interval_max=75, max_runs=2,
                          on_wait=notices.append, **clock.kwargs())
        self.assertEqual(notices, [75])
        self.assertEqual(clock.waits, [30, 30, 15])


class DailyTests(unittest.TestCase):
    def test_daily_mode_waits_for_next_slot_by_default(self):
        clock, starts = Clock(), []
        schedule.run_loop(lambda: starts.append(clock.now()) or 0,
                          at_times=schedule.parse_times(["09:01"]), max_runs=1, **clock.kwargs())
        self.assertEqual(starts, [datetime(2026, 12, 6, 9, 1, tzinfo=schedule.VIETNAM_TZ)])

    def test_daily_mode_run_immediately_then_uses_future_slots(self):
        clock, starts = Clock(), []
        schedule.run_loop(lambda: starts.append(clock.elapsed) or 0,
                          at_times=schedule.parse_times(["09:01"]), max_runs=2,
                          run_immediately=True, **clock.kwargs())
        self.assertEqual(starts, [0, 60])

    def test_long_task_skips_missed_slots_without_catchup_burst(self):
        clock = Clock(datetime(2026, 12, 6, 10, 0, tzinfo=schedule.VIETNAM_TZ))
        starts = []

        def task():
            starts.append(clock.now())
            clock.advance(150)
            return 0

        schedule.run_loop(task, at_times=schedule.parse_times(["10:01", "10:02", "10:03", "10:05"]),
                          max_runs=2, **clock.kwargs())
        self.assertEqual([(value.hour, value.minute) for value in starts], [(10, 1), (10, 5)])

    def test_daily_failures_use_next_slot_instead_of_interval_retry(self):
        clock, starts = Clock(), []
        result = schedule.run_loop(lambda: starts.append(clock.elapsed) or 9,
                                   at_times=schedule.parse_times(["09:01", "09:02"]),
                                   max_runs=2, **clock.kwargs())
        self.assertEqual(starts, [60, 120])
        self.assertEqual(result, 9)


class CooldownAndLimitsTests(unittest.TestCase):
    def test_cooldown_later_than_daily_slot_postpones_task(self):
        clock, starts = Clock(), []
        cooldown = clock.now() + timedelta(minutes=2)
        schedule.run_loop(lambda: starts.append(clock.elapsed) or 0,
                          at_times=schedule.parse_times(["09:01", "09:03"]), max_runs=2,
                          cooldown_until=lambda: cooldown, **clock.kwargs())
        self.assertEqual(starts, [120, 180])

    def test_dynamic_cooldown_extension_is_rechecked_during_waits(self):
        clock, starts = Clock(), []
        initial = clock.now()

        def cooldown():
            return initial + timedelta(seconds=90 if clock.elapsed < 30 else 150)

        schedule.run_loop(lambda: starts.append(clock.elapsed) or 0, max_runs=1,
                          cooldown_until=cooldown, **clock.kwargs())
        self.assertEqual(starts, [150])

    def test_cooldown_and_failure_backoff_are_both_honored(self):
        clock, starts = Clock(), []
        initial = clock.now()

        def task():
            starts.append(clock.elapsed)
            return 1

        def cooldown():
            return initial + timedelta(seconds=100) if starts else None

        schedule.run_loop(task, interval_min=10, interval_max=10, max_runs=2,
                          cooldown_until=cooldown, **clock.kwargs())
        self.assertEqual(starts, [0, 100])

    def test_duration_deadline_while_waiting_prevents_first_task(self):
        clock, starts, notices = Clock(), [], []
        cooldown = clock.now() + timedelta(minutes=5)
        result = schedule.run_loop(lambda: starts.append(clock.elapsed) or 1,
                                   duration_hours=2 / 60, cooldown_until=lambda: cooldown,
                                   on_wait=notices.append, **clock.kwargs())
        self.assertEqual(result, 0)
        self.assertEqual(starts, [])
        self.assertEqual(clock.elapsed, 120)
        self.assertEqual(notices, [120])

    def test_duration_includes_running_task_without_interrupting_it(self):
        clock, starts = Clock(), []

        def task():
            starts.append(clock.elapsed)
            clock.advance(100)
            return 6

        result = schedule.run_loop(task, duration_hours=1 / 60, **clock.kwargs())
        self.assertEqual(result, 6)
        self.assertEqual(starts, [0])
        self.assertEqual(clock.elapsed, 100)

    def test_duration_expiring_exactly_when_next_task_is_due_prevents_run(self):
        clock, starts = Clock(), []
        result = schedule.run_loop(lambda: starts.append(clock.elapsed) or 0,
                                   interval_min=60, interval_max=60, duration_hours=1 / 60,
                                   **clock.kwargs())
        self.assertEqual(result, 0)
        self.assertEqual(starts, [0])
        self.assertEqual(clock.elapsed, 60)

    def test_max_runs_stops_without_an_extra_wait(self):
        clock, calls = Clock(), []
        result = schedule.run_loop(lambda: calls.append(1) or 3, max_runs=1, **clock.kwargs())
        self.assertEqual(result, 3)
        self.assertEqual(len(calls), 1)
        self.assertEqual(clock.waits, [])

    def test_keyboard_interrupt_in_task_returns_130(self):
        def task():
            raise KeyboardInterrupt

        self.assertEqual(schedule.run_loop(task, **Clock().kwargs()), 130)

    def test_task_returning_130_stops_without_scheduling_a_retry(self):
        clock, calls = Clock(), []
        result = schedule.run_loop(lambda: calls.append(1) or 130, max_runs=5, **clock.kwargs())
        self.assertEqual(result, 130)
        self.assertEqual(calls, [1])
        self.assertEqual(clock.waits, [])

    def test_keyboard_interrupt_while_sleeping_returns_130(self):
        clock = Clock()

        def interrupted_sleep(seconds):
            raise KeyboardInterrupt

        options = clock.kwargs()
        options["sleep"] = interrupted_sleep
        self.assertEqual(schedule.run_loop(lambda: 0, **options), 130)

    def test_invalid_intervals_and_limits_are_rejected(self):
        cases = [{"interval_min": 0}, {"interval_min": float("nan")}, {"interval_max": float("inf")},
                 {"interval_min": 20, "interval_max": 10}, {"max_runs": -1}, {"max_runs": 1.2},
                 {"max_runs": True}, {"duration_hours": 0}, {"duration_hours": -1},
                 {"duration_hours": float("nan")}, {"duration_hours": float("inf")}, {"at_times": []}]
        for options in cases:
            with self.subTest(options=options), self.assertRaises(ValueError):
                schedule.run_loop(lambda: 0, **options, **Clock().kwargs())

    def test_invalid_injected_jitter_is_rejected(self):
        clock = Clock()
        with self.assertRaises(ValueError):
            schedule.run_loop(lambda: 0, max_runs=2, uniform=lambda low, high: high + 1, **clock.kwargs())


if __name__ == "__main__":
    unittest.main()
