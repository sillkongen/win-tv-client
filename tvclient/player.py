"""Windows mpv video player — renders into a Win32 HWND via python-mpv."""

import sys

try:
    import mpv as _mpv
    _AVAILABLE = True
except ImportError:
    _AVAILABLE = False


class Player:
    """Wraps libmpv, rendering into a given HWND.

    on_state(state, message) is called on the main thread when state changes:
        state = 'idle' | 'loading' | 'playing' | 'error'

    scheduler: a callable like tkinter's widget.after(delay_ms, callback).
    """

    def __init__(self, hwnd: int, scheduler, debug: bool = False, on_state=None):
        if not _AVAILABLE:
            raise ImportError(
                "python-mpv not installed.\n"
                "Run: pip install python-mpv\n"
                "Also place mpv-2.dll in the app folder or on PATH.\n"
                "Download mpv from: https://mpv.io/installation/"
            )

        self._scheduler = scheduler
        self._on_state = on_state or (lambda state, msg: None)
        self._started = False
        self.state = "idle"
        self._destroyed = False

        options = {
            "wid": str(hwnd),
            "ytdl": False,
            "osc": False,
            "input_default_bindings": False,
            "input_vo_keyboard": False,
            "network_timeout": 15,
            "cache": True,
            "sub_visibility": False,
            "demuxer_max_bytes": "512MiB",
            "demuxer_max_back_bytes": "50MiB",
        }
        if debug:
            options["log_handler"] = self._log_handler
            options["loglevel"] = "info"

        self._mpv = _mpv.MPV(**options)
        self.default_user_agent = self._mpv["user-agent"]

        @self._mpv.event_callback("playback-restart")
        def _on_restart(_event):
            self._post(self._on_playback_started)

        @self._mpv.event_callback("end-file")
        def _on_end(event):
            reason = event.data.reason
            error = event.data.error
            self._post(lambda: self._handle_end_file(reason, error))

        self._mpv.observe_property(
            "paused-for-cache",
            lambda _name, value: self._post(lambda: self._on_buffering(bool(value))),
        )

    # --- public API ---

    def play(self, channel):
        self._started = False
        try:
            self._mpv["user-agent"] = channel.user_agent or self.default_user_agent
            self._mpv["referrer"] = channel.referrer
            self._mpv.pause = False
            self._mpv.play(channel.url)
        except Exception:
            pass
        self._set_state("loading")

    def stop(self):
        try:
            self._mpv.command("stop")
        except Exception:
            pass
        self._set_state("idle")

    @property
    def paused(self) -> bool:
        try:
            return bool(self._mpv.pause)
        except Exception:
            return False

    @paused.setter
    def paused(self, value: bool):
        try:
            self._mpv.pause = bool(value)
        except Exception:
            pass

    @property
    def volume(self) -> int:
        try:
            return int(round(self._mpv.volume or 0))
        except Exception:
            return 100

    @volume.setter
    def volume(self, value: int):
        try:
            self._mpv.volume = max(0, min(100, int(value)))
        except Exception:
            pass

    @property
    def muted(self) -> bool:
        try:
            return bool(self._mpv.mute)
        except Exception:
            return False

    @muted.setter
    def muted(self, value: bool):
        try:
            self._mpv.mute = bool(value)
        except Exception:
            pass

    def toggle_subs(self) -> bool:
        """Toggle subtitle visibility; returns the new state (True = visible)."""
        try:
            current = bool(self._mpv["sub-visibility"])
            self._mpv["sub-visibility"] = not current
            return not current
        except Exception:
            return False

    def shutdown(self):
        self._destroyed = True
        try:
            self._mpv.terminate()
        except Exception:
            pass

    # --- internal ---

    def _post(self, callback):
        if self._destroyed:
            return
        try:
            self._scheduler(0, callback)
        except Exception:
            pass

    def _set_state(self, state, message=""):
        self.state = state
        self._on_state(state, message)

    def _on_playback_started(self):
        self._started = True
        self._set_state("playing")

    def _on_buffering(self, buffering):
        if self._started and self.state in ("loading", "playing"):
            self._set_state("loading" if buffering else "playing")

    def _handle_end_file(self, reason, error):
        try:
            if reason == _mpv.MpvEventEndFile.ERROR:
                self._set_state("error", f"Stream unavailable (error {error})")
            elif reason == _mpv.MpvEventEndFile.EOF:
                self._set_state("error", "The stream ended")
            # stop / quit / redirect: something else took over
        except Exception:
            pass

    @staticmethod
    def _log_handler(level, component, message):
        print(f"[mpv/{component}] {level}: {message}", end="", file=sys.stderr, flush=True)
