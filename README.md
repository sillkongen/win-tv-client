# Windows TV Client

A dark-themed IPTV player for Windows built with Python, tkinter, and libmpv. Loads any M3U/M3U8 playlist and plays live streams with channel browsing, search, and health checking.

## Features

- **Channel list** with group filtering, search, and live/dead indicators
- **Background health checking** — dead streams are greyed out automatically
- **Mini/popout mode** — small always-on-top window (P key)
- **Fullscreen** (F key)
- **OSD** — channel name and status flash on-screen
- **Subtitle toggle** (S key or CC button)
- **Persistent state** — remembers last channel, volume and mute across restarts

## Requirements

- Python 3.10+
- `python-mpv` — `pip install python-mpv`
- `mpv-2.dll` or `libmpv-2.dll` placed next to `run.bat`

## Running

```
run.bat
```

or directly:

```
python -m tvclient
python -m tvclient path/to/playlist.m3u8 -c 42
```

## Keyboard shortcuts

| Key | Action |
|-----|--------|
| ↑ / ↓ | Previous / next channel |
| Space | Pause / unpause |
| P | Toggle mini popout (always on top, 552×310) |
| F / F11 | Toggle fullscreen |
| Tab | Toggle channel list |
| M | Mute |
| S | Toggle subtitles |
| / | Focus search |
| 0–9 | Type channel number (commits after 1.5 s) |
| G | Cycle group filter |
| H | Toggle hide dead channels |
| Left / Right | Volume down / up |
| Ctrl+O | Open playlist file |
| Ctrl+R | Reload current playlist |
| Ctrl+Q | Quit |

## How it works

### Architecture

```
tvclient/
  app.py        Entry point — argparse, DLL path setup, launches Window
  window.py     All UI — tkinter Tk subclass, dark theme, layout, key bindings
  player.py     Wraps python-mpv, embeds video into a Win32 HWND
  playlist.py   Pure-Python M3U/M3U8 parser (handles EXTINF, EXTGRP, headers)
  health.py     Background stream prober — 24 threads, per-host concurrency cap
```

### Video embedding

mpv renders directly into a tkinter frame by passing the frame's Win32 window handle (`HWND`) to `mpv.MPV(wid=str(hwnd))`. The HWND is obtained via `widget.winfo_id()` after `update_idletasks()` forces the widget to be realised on-screen. This means no OpenGL render context or separate window is needed — mpv owns the pixels inside the frame.

### Thread safety

mpv fires event callbacks on its own internal thread. All callbacks immediately re-dispatch to the tkinter main thread via `self.after(0, callback)` so no tkinter calls are ever made off the main thread.

### Layout

The root window uses a two-row `grid`: header (row 0) and main area (row 1). Inside the main area, the sidebar and video container are managed with `pack` (sidebar `side=LEFT`, video fills the rest with `expand=True`). Overlays inside the video container (placeholder, OSD label, controls bar) use `place` with relative coordinates so they always cover the full video area regardless of window size.

### Sidebar show/hide

`pack_forget()` and `pack()` on the sidebar frame cause an immediate reflow — the video expands to fill the freed space with no layout artifacts. This is used for Tab (manual toggle), fullscreen entry/exit, and mini mode entry/exit. The sidebar's open/closed state is saved before entering fullscreen or mini mode and restored on exit.

### Health checking

`health.py` runs 24 daemon threads that probe stream URLs with a short HTTP HEAD/GET request. A per-host semaphore (max 4 concurrent) prevents hammering the same server. Results are written to a `SimpleQueue` and polled from the main thread every 500 ms via `after()`. Dead channels get a greyed-out tag in the channel list.

### Playlist parsing

`playlist.py` handles standard M3U attributes (`tvg-id`, `tvg-logo`, `tvg-name`, `group-title`) plus Kodi-style `#EXTVLCOPT` headers for `http-user-agent` and `http-referrer`, and the `url|headers` suffix convention used by some providers.

### State persistence

Window geometry, last channel index, volume, and mute are saved to `%APPDATA%\tv-client\state.json` on exit and restored on the next launch.

## Getting mpv-2.dll

Download a libmpv dev build for Windows (x86\_64) from the [mpv-winbuild-cmake releases](https://github.com/shinchiro/mpv-winbuild-cmake/releases) and place `libmpv-2.dll` (rename to `mpv-2.dll` if needed) next to `run.bat`.
