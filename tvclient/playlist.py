"""M3U / M3U8 channel playlist parsing. Deliberately free of UI imports."""

from __future__ import annotations

import re
import urllib.parse
import urllib.request
from dataclasses import dataclass, replace

_ATTR = re.compile(r'([\w-]+)="([^"]*)"')
_FETCH_USER_AGENT = "tv-client/0.1"


@dataclass(frozen=True)
class Channel:
    name: str
    url: str
    group: str = ""
    number: int | None = None
    logo: str = ""
    tvg_id: str = ""
    user_agent: str = ""
    referrer: str = ""


def _parse_extinf(line: str) -> dict:
    """Parse '#EXTINF:-1 key="value" ...,Display name'."""
    body = line.split(":", 1)[1] if ":" in line else ""
    attrs = {}
    end = 0
    for match in _ATTR.finditer(body):
        attrs[match.group(1).lower()] = match.group(2)
        end = match.end()
    # The display name follows the first comma after the last attribute, so
    # commas inside quoted attribute values or in the name itself are safe.
    comma = body.find(",", end)
    name = body[comma + 1:].strip() if comma != -1 else ""
    number = None
    if attrs.get("tvg-chno", "").isdigit():
        number = int(attrs["tvg-chno"])
    return {
        "name": name or attrs.get("tvg-name", ""),
        "group": attrs.get("group-title", ""),
        "number": number,
        "logo": attrs.get("tvg-logo", ""),
        "tvg_id": attrs.get("tvg-id", ""),
    }


def _split_kodi_headers(url: str) -> tuple[str, dict]:
    """Split Kodi style 'url|User-Agent=...&Referer=...' suffixes."""
    if "|" not in url:
        return url, {}
    url, _, suffix = url.partition("|")
    headers = {}
    for key, values in urllib.parse.parse_qs(suffix).items():
        headers[key.lower()] = values[-1]
    return url, headers


def parse_m3u(text: str) -> list[Channel]:
    channels: list[Channel] = []
    pending: dict = {}
    for raw in text.splitlines():
        line = raw.strip()
        if not line:
            continue
        if line.startswith("#EXTINF"):
            pending = _parse_extinf(line)
        elif line.startswith("#EXTVLCOPT:"):
            key, _, value = line[len("#EXTVLCOPT:"):].partition("=")
            key = key.strip().lower()
            if key == "http-user-agent":
                pending["user_agent"] = value.strip()
            elif key in ("http-referrer", "http-referer"):
                pending["referrer"] = value.strip()
        elif line.startswith("#EXTGRP:"):
            pending.setdefault("group", "")
            pending["group"] = pending["group"] or line[len("#EXTGRP:"):].strip()
        elif line.startswith("#"):
            continue
        else:
            url, headers = _split_kodi_headers(line)
            pending.setdefault("user_agent", headers.get("user-agent", ""))
            pending.setdefault("referrer", headers.get("referer", headers.get("referrer", "")))
            if not pending.get("name"):
                pending["name"] = url.rsplit("/", 1)[-1] or url
            channels.append(Channel(url=url, **pending))
            pending = {}
    # Playlists without channel numbers still get stable ones for number entry.
    return [c if c.number is not None else replace(c, number=i)
            for i, c in enumerate(channels, 1)]


def is_url(source: str) -> bool:
    return source.startswith(("http://", "https://"))


def load(source: str) -> list[Channel]:
    """Load a playlist from a file path or an http(s) URL."""
    if is_url(source):
        request = urllib.request.Request(source, headers={"User-Agent": _FETCH_USER_AGENT})
        with urllib.request.urlopen(request, timeout=20) as response:
            data = response.read()
    else:
        with open(source, "rb") as handle:
            data = handle.read()
    return parse_m3u(data.decode("utf-8-sig", errors="replace"))


def groups(channels: list[Channel]) -> list[str]:
    """Group names in first-seen order."""
    return list(dict.fromkeys(c.group for c in channels if c.group))
