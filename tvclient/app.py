"""Application entry point."""

import argparse
import os
import sys
from pathlib import Path


def _ensure_mpv_dll():
    """Add the app folder to PATH so mpv-2.dll can be found next to run.bat."""
    app_dir = Path(__file__).resolve().parent.parent
    dll = app_dir / "mpv-2.dll"
    if dll.exists():
        os.environ["PATH"] = str(app_dir) + os.pathsep + os.environ.get("PATH", "")
        return True
    # Also try the directory Python is running from.
    py_dir = Path(sys.executable).parent
    for d in (py_dir, py_dir / "Lib" / "site-packages"):
        if (d / "mpv-2.dll").exists():
            os.environ["PATH"] = str(d) + os.pathsep + os.environ.get("PATH", "")
            return True
    return False


def main(argv=None):
    _ensure_mpv_dll()

    parser = argparse.ArgumentParser(
        prog="tv-client",
        description="Windows TV client for M3U/M3U8 playlists",
    )
    parser.add_argument(
        "playlist", nargs="?",
        help="playlist file or http(s) URL (default: last used)",
    )
    parser.add_argument(
        "-c", "--channel", type=int, metavar="N",
        help="start playing channel number N",
    )
    parser.add_argument(
        "--debug", action="store_true",
        help="print mpv log output to stderr",
    )
    args = parser.parse_args(argv)

    source = args.playlist
    if source and "://" not in source:
        source = str(Path(source).resolve())

    from .window import Window
    app = Window(source=source, channel=args.channel, debug=args.debug)
    app.mainloop()
    return 0
