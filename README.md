# Win TV Client

A lightweight native Windows TV player built with WPF and [libmpv](https://mpv.io/).

> **Proof of concept.** This is an early-stage build. Expect rough edges.

---

## Requirements

- Windows 10 or 11 (x64)
- No separate installation required — all dependencies are bundled

## Running

1. Download and extract the zip from the [latest release](../../releases/latest)
2. Run `WinTvClient.exe`

> **Note:** Because this build is unsigned, Windows SmartScreen may show a warning on first run. Click "More info" → "Run anyway" to proceed. The SHA256 hash in the release notes lets you verify the download is unmodified.

## Keyboard shortcuts

| Key | Action |
|-----|--------|
| Up / Down | Move selection in channel list |
| Enter | Play selected channel |
| Space | Pause / Resume |
| F or F11 | Fullscreen |
| P | Mini / popout mode |
| M | Mute |
| S | Toggle subtitles |
| Tab | Show / hide channel list |
| Left / Right | Volume −5 / +5 |
| Ctrl+O | Open playlist file |
| / | Focus search |
| Escape | Exit fullscreen / mini, or clear search |

Double-clicking a channel in the list plays it immediately.

## Content

This application is a player only. It does not include, distribute, or provide access to any content. Providing a compatible playlist file is the responsibility of the user.

## Third-party components

The release zip includes **mpv-2.dll**, the shared library build of [mpv](https://mpv.io/), licensed under LGPL 2.1+. Source and license: https://github.com/mpv-player/mpv

## License

MIT — see [LICENSE](LICENSE)
