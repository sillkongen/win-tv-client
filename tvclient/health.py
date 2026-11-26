"""Background liveness checks for channels. Free of UI imports."""

from __future__ import annotations

import http.client
import queue
import ssl
import threading
import urllib.request
from collections import defaultdict
from urllib.parse import urlsplit

UNKNOWN = "unknown"
ALIVE = "alive"
DEAD = "dead"

PROBE_TIMEOUT = 8
PROBE_BYTES = 2048

# mpv does not verify TLS certificates by default; a probe that did would call
# channels dead that play fine.
_SSL = ssl._create_unverified_context()


def probe(channel, default_user_agent, timeout=PROBE_TIMEOUT) -> bool:
    """Fetch the start of the stream URL the way the player would."""
    headers = {"User-Agent": channel.user_agent or default_user_agent, "Accept": "*/*"}
    if channel.referrer:
        headers["Referer"] = channel.referrer
    try:
        request = urllib.request.Request(channel.url, headers=headers)
        with urllib.request.urlopen(request, timeout=timeout, context=_SSL) as response:
            head = response.read(PROBE_BYTES)
    except (OSError, ValueError, http.client.HTTPException):
        return False
    if not head:
        return False
    # Dead streams are often answered with a 200 and an HTML error page.
    start = head.lstrip()[:64].lower()
    return not start.startswith((b"<!doctype html", b"<html"))


class Checker:
    """Probes channels on daemon threads; results are collected with drain().

    start(), drain() and pending are meant for one (the main) thread.
    """

    def __init__(self, default_user_agent, workers=24, per_host=4):
        self.default_user_agent = default_user_agent
        self.pending = 0
        self._per_host = per_host
        self._generation = 0
        self._jobs = queue.SimpleQueue()
        self._results = queue.SimpleQueue()
        self._lock = threading.Lock()
        self._host_slots = defaultdict(lambda: threading.Semaphore(self._per_host))
        for _ in range(workers):
            threading.Thread(target=self._work, daemon=True).start()

    def start(self, channels):
        """Check these channels, abandoning any run still in progress."""
        self._generation += 1
        self.pending = len(channels)
        for index, channel in enumerate(channels):
            self._jobs.put((self._generation, index, channel))

    def drain(self):
        """Return finished (index, alive) results of the current run."""
        results = []
        while True:
            try:
                generation, index, alive = self._results.get_nowait()
            except queue.Empty:
                return results
            if generation == self._generation:
                results.append((index, alive))
                self.pending -= 1

    def _work(self):
        while True:
            generation, index, channel = self._jobs.get()
            if generation != self._generation:
                continue
            # Many channels share a host; don't hammer it with every worker.
            with self._lock:
                slot = self._host_slots[urlsplit(channel.url).netloc]
            with slot:
                try:
                    alive = probe(channel, self.default_user_agent)
                except Exception:  # a worker must survive anything a server sends
                    alive = False
            self._results.put((generation, index, alive))
