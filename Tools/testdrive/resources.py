"""Resource limits used to keep long-running client validation recoverable."""
from __future__ import annotations

import time


def cpu_percent_of_machine(delta_process_seconds: float, elapsed_seconds: float, logical_processors: int) -> float | None:
    """Return process CPU use as a percentage of total logical-CPU capacity over the sample interval."""
    if elapsed_seconds <= 0 or logical_processors <= 0:
        return None
    used = max(0.0, delta_process_seconds) / (elapsed_seconds * logical_processors) * 100.0
    return min(100.0, used)


class CpuLoadGuard:
    """Fire once after CPU stays at/above configured capacity for the full sustained interval."""

    def __init__(self, threshold_percent: float = 80.0, sustained_seconds: float = 60.0):
        if threshold_percent < 0 or sustained_seconds < 0:
            raise ValueError("CPU thresholds cannot be negative")
        self.threshold_percent = threshold_percent
        self.sustained_seconds = sustained_seconds
        self._high_since: float | None = None

    def observe(self, cpu_percent: float | None, now: float | None = None) -> bool:
        current = time.monotonic() if now is None else float(now)
        if cpu_percent is None or cpu_percent < self.threshold_percent:
            self._high_since = None
            return False

        if self._high_since is None or current < self._high_since:
            self._high_since = current
            return self.sustained_seconds == 0

        if current - self._high_since < self.sustained_seconds:
            return False

        self._high_since = current
        return True
