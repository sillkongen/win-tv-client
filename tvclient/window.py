"""Windows TV client — main window using tkinter + python-mpv."""

from __future__ import annotations

import json
import os
import threading
import tkinter as tk
import tkinter.filedialog as filedialog
import tkinter.font as tkfont
import tkinter.ttk as ttk
from pathlib import Path

from . import health, playlist
from .player import Player

# --- paths & defaults -------------------------------------------------------

STATE_FILE = Path(os.environ.get("APPDATA", Path.home())) / "tv-client" / "state.json"
_HERE = Path(__file__).resolve()
DEFAULT_PLAYLIST = (
    _HERE.parent.parent / "linux-tv-client" / "github" / "iptv" / "M3U8" / "TV.m3u8"
)

ALL_GROUPS    = "All channels"
VOLUME_STEP   = 5
OSD_MS        = 3000
CONTROLS_MS   = 3000
DIGIT_MS      = 1500
HEALTH_MS     = 500
REFRESH_MS    = 15 * 60 * 1000
DEFAULT_W     = 1280
DEFAULT_H     = 720
MINI_W        = 552
MINI_H        = 310
SIDEBAR_W     = 300

# --- colour palette ---------------------------------------------------------

C_BG       = "#0d0d0d"
C_HEADER   = "#0a0a0a"
C_SIDEBAR  = "#111111"
C_ITEM     = "#161616"
C_SEL      = "#1e3d6e"
C_TEXT     = "#e0e0e0"
C_MUTED    = "#606060"
C_DEAD     = "#cc4444"
C_ALIVE    = "#55bb55"
C_OSD_BG   = "#1a1a1a"
C_OSD_FG   = "#ffffff"
C_VIDEO    = "#000000"
C_BORDER   = "#222222"
C_BTN      = "#1e1e1e"
C_BTN_HOV  = "#2e2e2e"
C_CTRL_BG  = "#141414"

# --- small helpers ----------------------------------------------------------

def _load_state() -> dict:
    try:
        return json.loads(STATE_FILE.read_text())
    except (OSError, ValueError):
        return {}


def _flat_btn(parent, text: str, tooltip: str, cmd, bg=C_BTN, fg=C_TEXT,
              font=None, padx=8, pady=4) -> tk.Button:
    b = tk.Button(
        parent, text=text, command=cmd, bg=bg, fg=fg,
        activebackground=C_BTN_HOV, activeforeground=C_TEXT,
        relief=tk.FLAT, bd=0, padx=padx, pady=pady,
        cursor="hand2", font=font,
    )
    b.bind("<Enter>", lambda _e: b.config(bg=C_BTN_HOV))
    b.bind("<Leave>", lambda _e: b.config(bg=bg))
    if tooltip:
        _Tooltip(b, tooltip)
    return b


class _Tooltip:
    def __init__(self, widget, text: str):
        self._w, self._text, self._win = widget, text, None
        widget.bind("<Enter>", self._show, add="+")
        widget.bind("<Leave>", self._hide, add="+")

    def _show(self, _e):
        x = self._w.winfo_rootx() + 20
        y = self._w.winfo_rooty() + self._w.winfo_height() + 4
        self._win = tw = tk.Toplevel(self._w)
        tw.wm_overrideredirect(True)
        tw.wm_geometry(f"+{x}+{y}")
        tw.wm_attributes("-topmost", True)
        tk.Label(tw, text=self._text, bg="#ffffe0", fg="#000",
                 relief=tk.SOLID, bd=1, padx=4, pady=2,
                 font=("Segoe UI", 9)).pack()

    def _hide(self, _e):
        if self._win:
            self._win.destroy()
            self._win = None


# ============================================================================

class Window(tk.Tk):
    def __init__(self, source=None, channel: int | None = None, debug=False):
        super().__init__()
        self.title("TV")
        self.configure(bg=C_BG)
        self.geometry(f"{DEFAULT_W}x{DEFAULT_H}")
        self.minsize(480, 320)

        # Fonts
        self._fui   = tkfont.Font(family="Segoe UI", size=10)
        self._fbold = tkfont.Font(family="Segoe UI", size=10, weight="bold")
        self._flg   = tkfont.Font(family="Segoe UI", size=14)
        self._fosd  = tkfont.Font(family="Segoe UI", size=12, weight="bold")
        self._fnum  = tkfont.Font(family="Segoe UI", size=9)

        self._setup_theme()

        # --- persistent state ---
        self._state = _load_state()
        self.source: str | None = source or self._state.get("playlist")
        if not self.source and DEFAULT_PLAYLIST.exists():
            self.source = str(DEFAULT_PLAYLIST)

        # --- playback state ---
        self.current: playlist.Channel | None = None
        self._cur_idx: int | None = None
        self._all: list[tuple[playlist.Channel, str]] = []  # (channel, status)

        # --- UI state ---
        self._mini      = False
        self._fullscreen = False
        self._sidebar_on = True
        self._size_before_mini    = (DEFAULT_W, DEFAULT_H)
        self._sidebar_before_mini = True
        self._sidebar_before_full = True
        self._hide_dead = self._state.get("hide_dead", True)
        self._query     = ""
        self._group     = ""

        # --- timers ---
        self._digits       = ""
        self._digit_id     = None
        self._osd_id       = None
        self._ctrl_id      = None
        self._poll_id      = None

        # --- misc ---
        self._debug        = debug
        self._player: Player | None = None
        self._start_ch     = channel
        self._upd_vol      = False
        self._last_mouse   = (-1, -1)
        self._sq_ph        = True   # search placeholder active

        self._build_ui()
        self.update_idletasks()          # ensure HWNDs exist
        self._init_player(debug)

        self.checker = health.Checker(
            self._player.default_user_agent if self._player else "tv-client/0.1"
        )

        self.protocol("WM_DELETE_WINDOW", self._on_close)
        self.bind("<Key>", self._on_key)

        # Initial volume / mute
        vol   = self._state.get("volume", 100)
        muted = self._state.get("muted", False)
        if self._player:
            self._player.volume = vol
            self._player.muted  = muted
        self._vol_var.set(vol)
        self._sync_vol()

        self._show_status("idle")
        self.after(REFRESH_MS, self._auto_refresh)

        if self.source:
            self.load_playlist(self.source)

    # ------------------------------------------------------------------ #
    #  Theme                                                               #
    # ------------------------------------------------------------------ #

    def _setup_theme(self):
        s = ttk.Style(self)
        s.theme_use("default")
        s.configure("TScrollbar",
                     background=C_BORDER, troughcolor=C_SIDEBAR,
                     arrowcolor=C_MUTED, borderwidth=0)
        s.configure("Treeview",
                     background=C_ITEM, foreground=C_TEXT,
                     fieldbackground=C_ITEM, borderwidth=0,
                     rowheight=26, font=("Segoe UI", 10))
        s.configure("Treeview.Heading",
                     background=C_HEADER, foreground=C_MUTED,
                     relief=tk.FLAT, borderwidth=0)
        s.map("Treeview",
              background=[("selected", C_SEL)],
              foreground=[("selected", "#fff")])
        s.configure("TCombobox",
                     fieldbackground="#1e1e1e", background="#1e1e1e",
                     foreground=C_TEXT, selectbackground=C_SEL,
                     arrowcolor=C_TEXT, borderwidth=0)
        s.map("TCombobox", fieldbackground=[("readonly", "#1e1e1e")])
        self.option_add("*TCombobox*Listbox*Background", "#1e1e1e")
        self.option_add("*TCombobox*Listbox*Foreground", C_TEXT)
        self.option_add("*TCombobox*Listbox*selectBackground", C_SEL)

    # ------------------------------------------------------------------ #
    #  Build UI                                                            #
    # ------------------------------------------------------------------ #

    def _build_ui(self):
        # Row 0: header bar.  Row 1: main (sidebar + video).
        self.grid_rowconfigure(1, weight=1)
        self.grid_columnconfigure(0, weight=1)

        # Header
        self._hdr = tk.Frame(self, bg=C_HEADER, height=36)
        self._hdr.grid(row=0, column=0, sticky="ew")
        self._hdr.grid_propagate(False)
        self._build_header()

        # Main row — use pack so sidebar hide/show causes immediate reflow
        self._main = tk.Frame(self, bg=C_BG)
        self._main.grid(row=1, column=0, sticky="nsew")

        # Sidebar
        self._sb = tk.Frame(self._main, bg=C_SIDEBAR, width=SIDEBAR_W)
        self._sb.pack(side=tk.LEFT, fill=tk.Y)
        self._sb.pack_propagate(False)
        self._build_sidebar()

        # Separator
        self._sep = tk.Frame(self._main, bg=C_BORDER, width=1)
        self._sep.pack(side=tk.LEFT, fill=tk.Y)

        # Video container
        self._vc = tk.Frame(self._main, bg=C_VIDEO)
        self._vc.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        self._build_video_area()

    # --- header -------------------------------------------------------------

    def _build_header(self):
        h = self._hdr

        # Sidebar toggle
        _flat_btn(h, "☰", "Toggle channel list (Tab)",
                  self.toggle_sidebar, bg=C_HEADER, font=self._fui,
                  padx=10).pack(side=tk.LEFT, padx=(4, 0))

        # Title
        self._title_v = tk.StringVar(value="TV")
        tk.Label(h, textvariable=self._title_v, bg=C_HEADER, fg=C_TEXT,
                 font=self._fbold).pack(side=tk.LEFT, padx=(10, 4))
        self._sub_v = tk.StringVar(value="")
        tk.Label(h, textvariable=self._sub_v, bg=C_HEADER, fg=C_MUTED,
                 font=self._fui).pack(side=tk.LEFT)

        # Right buttons: fullscreen, mini/popout
        for text, tip, cmd in (
            ("[  ]",  "Fullscreen (F)",  self.toggle_fullscreen),
            ("\U0001f4cc", "Float/popout (P)", self.toggle_mini),
        ):
            _flat_btn(h, text, tip, cmd, bg=C_HEADER, font=self._fui,
                      padx=10).pack(side=tk.RIGHT, padx=2)

    # --- sidebar ------------------------------------------------------------

    def _build_sidebar(self):
        sb = self._sb

        # Sidebar header
        shdr = tk.Frame(sb, bg=C_HEADER, height=36)
        shdr.pack(fill=tk.X)
        shdr.pack_propagate(False)

        self._count_v = tk.StringVar(value="Channels")
        tk.Label(shdr, textvariable=self._count_v, bg=C_HEADER, fg=C_TEXT,
                 font=self._fbold).pack(side=tk.LEFT, padx=10)

        # Hide-dead checkbox
        self._hd_var = tk.BooleanVar(value=self._hide_dead)
        tk.Checkbutton(
            shdr, text="Hide dead", variable=self._hd_var,
            command=self._on_hide_dead, bg=C_HEADER, fg=C_MUTED,
            selectcolor=C_HEADER, activebackground=C_HEADER,
            activeforeground=C_TEXT, font=self._fnum, bd=0,
            relief=tk.FLAT, cursor="hand2",
        ).pack(side=tk.RIGHT, padx=4)

        # Open / reload
        for text, tip, cmd in (
            ("↻", "Reload (Ctrl+R)",      self.reload_playlist),
            ("\U0001f4c2", "Open playlist (Ctrl+O)", self.open_playlist_dialog),
        ):
            _flat_btn(shdr, text, tip, cmd, bg=C_HEADER, font=self._fui,
                      padx=8).pack(side=tk.RIGHT, padx=2)

        # Search entry with placeholder
        sf = tk.Frame(sb, bg=C_SIDEBAR, padx=8, pady=4)
        sf.pack(fill=tk.X)
        self._sq_var = tk.StringVar()
        self._sq_var.trace_add("write", self._on_search)
        self._sq = tk.Entry(
            sf, textvariable=self._sq_var,
            bg="#1e1e1e", fg=C_MUTED, insertbackground=C_TEXT,
            relief=tk.FLAT, bd=4, font=self._fui,
        )
        self._sq.insert(0, "Search channels")
        self._sq.pack(fill=tk.X)
        self._sq.bind("<FocusIn>",  self._sq_focusin)
        self._sq.bind("<FocusOut>", self._sq_focusout)
        self._sq.bind("<Return>",   lambda _e: self._play_sel())
        self._sq.bind("<Down>",     lambda _e: (self._tree.focus_set(), "break"))
        self._sq.bind("<Up>",       lambda _e: (self._tree.focus_set(), "break"))
        self._sq.bind("<Tab>",      lambda _e: (self._tree.focus_set(), "break"))
        self._sq.bind("<Escape>",   self._sq_clear)

        # Group combo
        gf = tk.Frame(sb, bg=C_SIDEBAR, padx=8, pady=4)
        gf.pack(fill=tk.X)
        self._grp_v = tk.StringVar(value=ALL_GROUPS)
        self._grp_cb = ttk.Combobox(gf, textvariable=self._grp_v,
                                     state="readonly", font=self._fui)
        self._grp_cb["values"] = [ALL_GROUPS]
        self._grp_cb.pack(fill=tk.X)
        self._grp_cb.bind("<<ComboboxSelected>>", self._on_group)

        # Treeview + scrollbar
        lf = tk.Frame(sb, bg=C_SIDEBAR)
        lf.pack(fill=tk.BOTH, expand=True)

        self._tree = ttk.Treeview(lf, columns=("num", "name"),
                                   show="headings", selectmode="browse")
        self._tree.heading("num",  text="#",       anchor=tk.E)
        self._tree.heading("name", text="Channel", anchor=tk.W)
        self._tree.column("num",  width=42, minwidth=42, anchor=tk.E, stretch=False)
        self._tree.column("name", width=SIDEBAR_W - 65, anchor=tk.W)

        vsb = ttk.Scrollbar(lf, orient=tk.VERTICAL, command=self._tree.yview)
        self._tree.configure(yscrollcommand=vsb.set)
        self._tree.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
        vsb.pack(side=tk.RIGHT, fill=tk.Y)

        self._tree.tag_configure("dead",    foreground=C_DEAD)
        self._tree.tag_configure("current", background=C_SEL)

        self._tree.bind("<Return>",          lambda _e: self._play_sel())
        self._tree.bind("<Double-Button-1>", self._on_tree_dbl)
        self._tree.bind("<Button-1>",        self._on_tree_click)

    # --- video area ---------------------------------------------------------

    def _build_video_area(self):
        vc = self._vc

        # Video frame: mpv renders into this HWND.
        self._vf = tk.Frame(vc, bg=C_VIDEO)
        self._vf.place(relx=0, rely=0, relwidth=1, relheight=1)

        # Placeholder (above video frame, z-ordered on top).
        self._ph = tk.Frame(vc, bg=C_VIDEO)
        self._ph.place(relx=0, rely=0, relwidth=1, relheight=1)
        tk.Label(self._ph, text="\U0001f4fa", bg=C_VIDEO,
                 fg="#2a2a2a", font=("Segoe UI Emoji", 72)
                 ).place(relx=0.5, rely=0.38, anchor="center")
        tk.Label(self._ph, text="Nothing playing",
                 bg=C_VIDEO, fg="#555555", font=self._flg
                 ).place(relx=0.5, rely=0.57, anchor="center")
        tk.Label(self._ph, text="Pick a channel and press Enter",
                 bg=C_VIDEO, fg="#383838", font=self._fui
                 ).place(relx=0.5, rely=0.65, anchor="center")

        # Status label (buffering / error) — initially hidden.
        self._st_lbl = tk.Label(
            vc, text="", bg=C_VIDEO, fg=C_TEXT,
            font=self._flg, wraplength=460, justify=tk.CENTER,
        )

        # OSD banner (top-left channel name) — initially hidden.
        self._osd = tk.Label(
            vc, text="", bg=C_OSD_BG, fg=C_OSD_FG,
            font=self._fosd, padx=14, pady=7, bd=0,
        )

        # Controls bar — initially hidden, shown on mouse move.
        self._ctrl = tk.Frame(vc, bg=C_CTRL_BG, padx=10, pady=5)
        self._build_controls()

        # Mouse / click / scroll events on the video area.
        for w in (vc, self._vf):
            w.bind("<Motion>",          self._on_motion)
            w.bind("<Double-Button-1>", self._on_dbl)
            w.bind("<MouseWheel>",      self._on_scroll)

    def _build_controls(self):
        b  = self._ctrl
        col = 0

        def add(text, tip, cmd) -> tk.Button:
            nonlocal col
            btn = _flat_btn(b, text, tip, cmd, bg=C_CTRL_BG,
                            font=self._fui, padx=8, pady=3)
            btn.grid(row=0, column=col, padx=2)
            col += 1
            return btn

        add("☰", "Channel list (Tab)",   self.toggle_sidebar)
        add("◄", "Prev channel (↑)", lambda: self.step_channel(-1))
        add("►", "Next channel (↓)", lambda: self.step_channel(1))
        self._pbtn = add("⏸", "Pause (Space)", self.toggle_pause)
        self._mbtn = add("\U0001f50a", "Mute (M)",  self.toggle_mute)
        add("CC", "Subtitles (S)", self.toggle_subs)

        # Volume slider
        self._vol_var = tk.IntVar(value=100)
        self._vscale = tk.Scale(
            b, from_=0, to=100, orient=tk.HORIZONTAL,
            variable=self._vol_var, length=110,
            bg=C_CTRL_BG, fg=C_TEXT, troughcolor="#303030",
            highlightthickness=0, bd=0, showvalue=False,
            command=self._on_vol_scale,
        )
        self._vscale.grid(row=0, column=col, padx=6)
        col += 1

        add("[  ]",         "Fullscreen (F)", self.toggle_fullscreen)
        add("\U0001f4cc",   "Float (P)",      self.toggle_mini)

        b.bind("<Enter>", lambda _e: self._ctrl_cancel())
        b.bind("<Leave>", lambda _e: self._ctrl_arm())

    # ------------------------------------------------------------------ #
    #  Player initialisation                                               #
    # ------------------------------------------------------------------ #

    def _init_player(self, debug: bool):
        hwnd = self._vf.winfo_id()
        try:
            self._player = Player(
                hwnd=hwnd,
                scheduler=self.after,
                debug=debug,
                on_state=self._on_state,
            )
        except ImportError as exc:
            self._st_lbl.config(text=str(exc), fg=C_DEAD)
            self._st_lbl.place(relx=0.5, rely=0.5, anchor="center")

    # ------------------------------------------------------------------ #
    #  Playlist loading                                                    #
    # ------------------------------------------------------------------ #

    def load_playlist(self, source: str, refresh=False):
        self.source = source

        def _work():
            try:
                channels = playlist.load(source)
                err = None
            except (OSError, ValueError) as e:
                channels = None
                err = str(e)
            self.after(0, lambda: self._playlist_done(source, channels, err, refresh))

        threading.Thread(target=_work, daemon=True).start()

    def reload_playlist(self):
        if self.source:
            self.load_playlist(self.source, refresh=True)

    def _auto_refresh(self):
        self.reload_playlist()
        self.after(REFRESH_MS, self._auto_refresh)

    def _playlist_done(self, source: str, channels, err, refresh: bool):
        if source != self.source:
            return
        if err:
            self._flash_osd(f"Playlist error: {err}", 5)
            return
        if not channels:
            self._flash_osd("No channels found", 5)
            return
        self._set_channels(channels, refresh and bool(self._all))
        self._state["playlist"] = source

    def _set_channels(self, channels: list[playlist.Channel], refresh=False):
        known = {item[0].url: item[1] for item in self._all}
        self._all = [(c, known.get(c.url, health.UNKNOWN)) for c in channels]

        if not refresh:
            self._query = ""
            self._sq_ph = True
            self._sq.delete(0, tk.END)
            self._sq.insert(0, "Search channels")
            self._sq.config(fg=C_MUTED)

        # Update group dropdown.
        names = [ALL_GROUPS] + playlist.groups(channels)
        self._grp_cb["values"] = names
        if self._grp_v.get() not in names:
            self._grp_v.set(ALL_GROUPS)
            self._group = ""

        self._rebuild_tree()
        self._update_counts()

        # Restore selection.
        restore = None
        if self.current:
            restore = self.current.name
        elif not refresh:
            restore = self._state.get("last", {}).get("name")
        if restore:
            self._select_name(restore)

        self._start_check(channels)

        if self._start_ch is not None:
            n, self._start_ch = self._start_ch, None
            self.play_number(n)

    # ------------------------------------------------------------------ #
    #  Channel tree                                                        #
    # ------------------------------------------------------------------ #

    def _matches(self, ch: playlist.Channel, status: str) -> bool:
        if self._hide_dead and status == health.DEAD:
            if self.current is None or ch.name != self.current.name:
                return False
        if self._group and ch.group != self._group:
            return False
        if not self._query:
            return True
        name = ch.name.casefold()
        return all(
            term in name or term == str(ch.number)
            for term in self._query.split()
        )

    def _rebuild_tree(self):
        sel = self._tree.selection()
        old = sel[0] if sel else None

        self._tree.delete(*self._tree.get_children())
        for i, (ch, st) in enumerate(self._all):
            if not self._matches(ch, st):
                continue
            tags: list[str] = []
            if st == health.DEAD:
                tags.append("dead")
            if self._cur_idx == i:
                tags.append("current")
            self._tree.insert("", tk.END, iid=str(i),
                               values=(ch.number or "", ch.name),
                               tags=tags)

        if old and self._tree.exists(old):
            self._tree.selection_set(old)
            self._tree.see(old)
        elif self._cur_idx is not None:
            iid = str(self._cur_idx)
            if self._tree.exists(iid):
                self._tree.selection_set(iid)
                self._tree.see(iid)

    def _select_name(self, name: str):
        for i, (ch, _) in enumerate(self._all):
            if ch.name == name:
                iid = str(i)
                if self._tree.exists(iid):
                    self._tree.selection_set(iid)
                    self._tree.see(iid)
                return

    def _set_item_status(self, idx: int, status: str):
        old_st = self._all[idx][1]
        if old_st == status:
            return
        self._all[idx] = (self._all[idx][0], status)

        iid = str(idx)
        if not self._tree.exists(iid):
            return

        tags: list[str] = []
        if status == health.DEAD:
            tags.append("dead")
        if self._cur_idx == idx:
            tags.append("current")
        self._tree.item(iid, tags=tags)

        if self._hide_dead and status == health.DEAD and self._cur_idx != idx:
            self._tree.delete(iid)

    def _update_counts(self):
        total = len(self._all)
        dead  = sum(1 for _, s in self._all if s == health.DEAD)
        txt   = f"{total - dead} channels"
        if dead:
            txt += f", {dead} dead"
        if self.checker.pending:
            txt += " • checking…"
        self._count_v.set(txt)

    # ------------------------------------------------------------------ #
    #  Channel health                                                      #
    # ------------------------------------------------------------------ #

    def _start_check(self, channels):
        self.checker.start(channels)
        self._update_counts()
        if self._poll_id is None:
            self._poll_id = self.after(HEALTH_MS, self._poll)

    def _poll(self):
        for idx, alive in self.checker.drain():
            if (self._cur_idx == idx and
                    self._player and self._player.state == "playing"):
                continue
            self._set_item_status(idx, health.ALIVE if alive else health.DEAD)
        self._update_counts()
        if self.checker.pending:
            self._poll_id = self.after(HEALTH_MS, self._poll)
        else:
            self._poll_id = None
            if self._hide_dead:
                self._rebuild_tree()

    # ------------------------------------------------------------------ #
    #  Playback                                                            #
    # ------------------------------------------------------------------ #

    def play(self, idx: int):
        if idx < 0 or idx >= len(self._all):
            return
        ch, _ = self._all[idx]

        # Clear "current" tag on old row.
        if self._cur_idx is not None:
            old = str(self._cur_idx)
            if self._tree.exists(old):
                tags = [t for t in self._tree.item(old, "tags") if t != "current"]
                self._tree.item(old, tags=tags)

        self._cur_idx = idx
        self.current  = ch

        # Set "current" tag on new row.
        iid = str(idx)
        if self._tree.exists(iid):
            tags = list(self._tree.item(iid, "tags"))
            if "current" not in tags:
                tags.append("current")
            self._tree.item(iid, tags=tags)
            self._tree.selection_set(iid)
            self._tree.see(iid)

        self._title_v.set(ch.name)
        self._sub_v.set(ch.group)
        self._pbtn.config(text="⏸")
        self._flash_osd(f"{ch.number}   {ch.name}")

        if self._player:
            self._player.play(ch)

    def _play_sel(self):
        sel = self._tree.selection()
        if not sel:
            return
        try:
            self.play(int(sel[0]))
        except ValueError:
            pass

    def _visible(self) -> list[int]:
        return [int(iid) for iid in self._tree.get_children()]

    def step_channel(self, delta: int):
        vis = self._visible()
        if not vis:
            return
        if self._cur_idx in vis:
            pos = vis.index(self._cur_idx)
            new = (pos + delta) % len(vis)
        else:
            new = 0 if delta > 0 else len(vis) - 1
        self.play(vis[new])

    def move_selection(self, delta: int):
        vis = self._visible()
        if not vis:
            return
        sel = self._tree.selection()
        cur = int(sel[0]) if sel else None
        pos = vis.index(cur) if cur in vis else 0
        new = vis[max(0, min(len(vis) - 1, pos + delta))]
        self._tree.selection_set(str(new))
        self._tree.see(str(new))

    def play_number(self, number: int):
        for i, (ch, _) in enumerate(self._all):
            if ch.number == number:
                if not self._tree.exists(str(i)):
                    self._query = ""
                    self._grp_v.set(ALL_GROUPS)
                    self._group = ""
                    self._rebuild_tree()
                self.play(i)
                return
        self._flash_osd(f"No channel {number}", 2)

    # ------------------------------------------------------------------ #
    #  Volume / pause / mute                                               #
    # ------------------------------------------------------------------ #

    def toggle_pause(self):
        if not self.current or not self._player:
            return
        self._player.paused = not self._player.paused
        paused = self._player.paused
        self._pbtn.config(text="▶" if paused else "⏸")
        self._flash_osd("Paused" if paused else self.current.name)

    def toggle_subs(self):
        if not self._player:
            return
        visible = self._player.toggle_subs()
        self._flash_osd("Subtitles on" if visible else "Subtitles off")

    def toggle_mute(self):
        if not self._player:
            return
        self._player.muted = not self._player.muted
        self._sync_vol()
        v = self._player.volume
        self._flash_osd("Muted" if self._player.muted else f"Volume {v}%")

    def change_volume(self, delta: int):
        if not self._player:
            return
        self._player.volume = self._player.volume + delta
        self._player.muted  = False
        self._sync_vol()
        self._flash_osd(f"Volume {self._player.volume}%")

    def _on_vol_scale(self, _v):
        if self._upd_vol or not self._player:
            return
        self._player.volume = self._vol_var.get()
        self._player.muted  = False
        self._sync_vol()

    def _sync_vol(self):
        if not self._player:
            return
        self._upd_vol = True
        self._vol_var.set(self._player.volume)
        self._upd_vol = False
        muted = self._player.muted
        vol   = self._player.volume
        self._mbtn.config(text="\U0001f507" if (muted or vol == 0) else "\U0001f50a")

    # ------------------------------------------------------------------ #
    #  Window chrome                                                       #
    # ------------------------------------------------------------------ #

    def toggle_fullscreen(self):
        if self._fullscreen:
            self._exit_full()
        else:
            if self._mini:
                self.set_mini(False)
            self._enter_full()

    def _enter_full(self):
        self._fullscreen = True
        self._sidebar_before_full = self._sidebar_on
        self._hdr.grid_remove()
        if self._sidebar_on:
            self._sb.pack_forget()
            self._sep.pack_forget()
            self._sidebar_on = False
        self.wm_attributes("-fullscreen", True)

    def _exit_full(self):
        self._fullscreen = False
        self.wm_attributes("-fullscreen", False)
        self._hdr.grid(row=0, column=0, sticky="ew")
        if self._sidebar_before_full and not self._sidebar_on:
            self._sb.pack(side=tk.LEFT, fill=tk.Y, before=self._vc)
            self._sep.pack(side=tk.LEFT, fill=tk.Y, before=self._vc)
            self._sidebar_on = True

    def toggle_mini(self):
        self.set_mini(not self._mini)

    def set_mini(self, mini: bool):
        if mini == self._mini:
            return
        self._mini = mini
        if mini:
            if self._fullscreen:
                self._exit_full()
            self._size_before_mini = (self.winfo_width(), self.winfo_height())
            self._sidebar_before_mini = self._sidebar_on
            self._hdr.grid_remove()
            if self._sidebar_on:
                self._sb.pack_forget()
                self._sep.pack_forget()
                self._sidebar_on = False
            self.geometry(f"{MINI_W}x{MINI_H}")
            self.wm_attributes("-topmost", True)
        else:
            w, h = self._size_before_mini
            self._hdr.grid(row=0, column=0, sticky="ew")
            if self._sidebar_before_mini and not self._sidebar_on:
                self._sb.pack(side=tk.LEFT, fill=tk.Y, before=self._vc)
                self._sep.pack(side=tk.LEFT, fill=tk.Y, before=self._vc)
                self._sidebar_on = True
            self.geometry(f"{w}x{h}")
            self.wm_attributes("-topmost", False)
        # Hide volume slider in mini mode (too cramped).
        self._vscale.grid_remove() if mini else self._vscale.grid()

    def toggle_sidebar(self):
        self.show_sidebar(not self._sidebar_on)

    def show_sidebar(self, show=True):
        if show == self._sidebar_on:
            return
        self._sidebar_on = show
        if show:
            self._sb.pack(side=tk.LEFT, fill=tk.Y, before=self._vc)
            self._sep.pack(side=tk.LEFT, fill=tk.Y, before=self._vc)
            self._tree.focus_set()
        else:
            self._sb.pack_forget()
            self._sep.pack_forget()

    def focus_search(self):
        self.show_sidebar(True)
        if self._sq_ph:
            self._sq.delete(0, tk.END)
            self._sq.config(fg=C_TEXT)
            self._sq_ph = False
        self._sq.focus_set()

    def toggle_hide_dead(self):
        self._hide_dead = not self._hide_dead
        self._hd_var.set(self._hide_dead)
        self._rebuild_tree()
        self._flash_osd(
            "Dead channels hidden" if self._hide_dead else "Dead channels shown"
        )

    def cycle_group(self):
        values = list(self._grp_cb["values"])
        if not values:
            return
        cur = self._grp_v.get()
        idx = values.index(cur) if cur in values else 0
        nxt = values[(idx + 1) % len(values)]
        self._grp_v.set(nxt)
        self._group = "" if nxt == ALL_GROUPS else nxt
        self._rebuild_tree()
        self._flash_osd(nxt)

    # ------------------------------------------------------------------ #
    #  Player state → UI                                                   #
    # ------------------------------------------------------------------ #

    def _on_state(self, state: str, message: str):
        if self._cur_idx is not None and state in ("playing", "error"):
            st = health.ALIVE if state == "playing" else health.DEAD
            self._set_item_status(self._cur_idx, st)
            self._update_counts()
        self._show_status(state, message)

    def _show_status(self, state: str, message: str = ""):
        self._ph.place_forget()
        self._st_lbl.place_forget()

        if state == "idle":
            self._ph.place(relx=0, rely=0, relwidth=1, relheight=1)
        elif state == "loading":
            self._st_lbl.config(text="Buffering…", fg=C_MUTED)
            self._st_lbl.place(relx=0.5, rely=0.5, anchor="center")
        elif state == "error":
            name = self.current.name if self.current else ""
            text = f"{name}\n{message}".strip()
            self._st_lbl.config(text=text, fg=C_DEAD)
            self._st_lbl.place(relx=0.5, rely=0.5, anchor="center")
        # "playing": clear everything, mpv fills the frame.

    # ------------------------------------------------------------------ #
    #  OSD                                                                 #
    # ------------------------------------------------------------------ #

    def _flash_osd(self, text: str, seconds: int = 3):
        self._osd.config(text=text)
        self._osd.place(x=20, y=20)
        self._osd.lift()
        if self._osd_id:
            self.after_cancel(self._osd_id)
        self._osd_id = self.after(seconds * 1000, self._hide_osd)

    def _hide_osd(self):
        self._osd.place_forget()
        self._osd_id = None

    # ------------------------------------------------------------------ #
    #  Controls hover                                                      #
    # ------------------------------------------------------------------ #

    def _ctrl_show(self):
        self._ctrl.place(relx=0.5, rely=1.0, anchor="s", y=-16)
        self._ctrl.lift()

    def _ctrl_arm(self):
        if self._ctrl_id:
            self.after_cancel(self._ctrl_id)
        self._ctrl_id = self.after(CONTROLS_MS, self._ctrl_hide)

    def _ctrl_cancel(self):
        if self._ctrl_id:
            self.after_cancel(self._ctrl_id)
            self._ctrl_id = None

    def _ctrl_hide(self):
        self._ctrl.place_forget()
        self._ctrl_id = None

    def _on_motion(self, event):
        x, y = event.x_root, event.y_root
        if (x, y) == self._last_mouse:
            return
        self._last_mouse = (x, y)
        self._ctrl_show()
        self._ctrl_arm()

    def _on_dbl(self, _event):
        if self._mini:
            self.set_mini(False)
        else:
            self.toggle_fullscreen()

    def _on_scroll(self, event):
        if event.delta:
            self.change_volume(VOLUME_STEP if event.delta > 0 else -VOLUME_STEP)

    # ------------------------------------------------------------------ #
    #  Keyboard                                                            #
    # ------------------------------------------------------------------ #

    def _on_key(self, event):
        key    = event.keysym
        ctrl   = bool(event.state & 0x4)
        focus  = self.focus_get()
        in_sq  = focus is self._sq
        in_lst = focus is self._tree

        if ctrl:
            {
                "Up":  lambda: self.step_channel(-1),
                "Down":lambda: self.step_channel(1),
                "o":   self.open_playlist_dialog,
                "O":   self.open_playlist_dialog,
                "r":   self.reload_playlist,
                "R":   self.reload_playlist,
                "q":   self._on_close,
                "Q":   self._on_close,
            }.get(key, lambda: None)()
            return

        if key == "Escape":
            if in_sq:
                self._sq_clear()
            elif self._fullscreen:
                self._exit_full()
            elif self._mini:
                self.set_mini(False)
            return

        # Let search entry handle character input.
        if in_sq:
            if key in ("Return", "KP_Enter"):
                self._tree.focus_set()
                self._play_sel()
                return "break"
            if key in ("Down", "Up", "Tab"):
                self._tree.focus_set()
                return "break"
            return  # pass to entry

        # Digit accumulation for channel number entry.
        if len(key) == 1 and key.isdigit():
            self._type_digit(key)
            return "break"

        # Up/Down: navigate list when list is focused + visible; step channel otherwise.
        if key in ("Up", "Down", "Prior", "Next", "Home", "End"):
            if in_lst and self._sidebar_on:
                return  # native treeview navigation
            self.show_sidebar(True)
            if key == "Up":
                self.move_selection(-1)
            elif key == "Down":
                self.move_selection(1)
            return "break"

        if key in ("Return", "KP_Enter"):
            if not in_lst:
                self._play_sel()
            return

        {
            "f":     self.toggle_fullscreen,
            "F":     self.toggle_fullscreen,
            "F11":   self.toggle_fullscreen,
            "Tab":   self.toggle_sidebar,
            "F9":    self.toggle_sidebar,
            "space": self.toggle_pause,
            "m":     self.toggle_mute,
            "M":     self.toggle_mute,
            "g":     self.cycle_group,
            "G":     self.cycle_group,
            "p":     self.toggle_mini,
            "P":     self.toggle_mini,
            "h":     self.toggle_hide_dead,
            "H":     self.toggle_hide_dead,
            "s":     self.toggle_subs,
            "S":     self.toggle_subs,
            "slash": self.focus_search,
            "Left":  lambda: self.change_volume(-VOLUME_STEP),
            "Right": lambda: self.change_volume(VOLUME_STEP),
        }.get(key, lambda: None)()

    def _type_digit(self, digit: str):
        self._digits = (self._digits + digit)[-4:]
        self._flash_osd(f"{self._digits}_")
        if self._digit_id:
            self.after_cancel(self._digit_id)
        self._digit_id = self.after(DIGIT_MS, self._commit_digits)

    def _commit_digits(self):
        n, self._digits, self._digit_id = int(self._digits), "", None
        self.play_number(n)

    # ------------------------------------------------------------------ #
    #  Search / group event handlers                                       #
    # ------------------------------------------------------------------ #

    def _sq_focusin(self, _e):
        if self._sq_ph:
            self._sq.delete(0, tk.END)
            self._sq.config(fg=C_TEXT)
            self._sq_ph = False

    def _sq_focusout(self, _e):
        if not self._sq_var.get():
            self._sq.insert(0, "Search channels")
            self._sq.config(fg=C_MUTED)
            self._sq_ph = True

    def _sq_clear(self, _e=None):
        self._sq.delete(0, tk.END)
        self._sq_ph = True
        self._sq.insert(0, "Search channels")
        self._sq.config(fg=C_MUTED)
        self._query = ""
        self._rebuild_tree()
        self._tree.focus_set()

    def _on_search(self, *_args):
        if self._sq_ph:
            return
        self._query = self._sq_var.get().casefold().strip()
        self._rebuild_tree()

    def _on_group(self, _e=None):
        val = self._grp_v.get()
        self._group = "" if val == ALL_GROUPS else val
        self._rebuild_tree()

    def _on_hide_dead(self):
        self._hide_dead = self._hd_var.get()
        self._rebuild_tree()
        self._flash_osd(
            "Dead channels hidden" if self._hide_dead else "Dead channels shown"
        )

    def _on_tree_click(self, event):
        item = self._tree.identify_row(event.y)
        if item:
            self._tree.selection_set(item)
            self._tree.focus_set()

    def _on_tree_dbl(self, event):
        item = self._tree.identify_row(event.y)
        if item:
            self._tree.selection_set(item)
            self._play_sel()

    # ------------------------------------------------------------------ #
    #  Playlist dialog                                                     #
    # ------------------------------------------------------------------ #

    def open_playlist_dialog(self):
        path = filedialog.askopenfilename(
            title="Open playlist",
            filetypes=[("Playlists", "*.m3u *.m3u8"), ("All files", "*.*")],
        )
        if path:
            self.load_playlist(path)

    # ------------------------------------------------------------------ #
    #  Shutdown                                                            #
    # ------------------------------------------------------------------ #

    def _on_close(self):
        if self._player:
            self._state["volume"] = self._player.volume
            self._state["muted"]  = self._player.muted
        self._state["hide_dead"] = self._hide_dead
        if self.current:
            self._state["last"] = {"name": self.current.name}
        try:
            STATE_FILE.parent.mkdir(parents=True, exist_ok=True)
            STATE_FILE.write_text(json.dumps(self._state, indent=2))
        except OSError:
            pass
        if self._player:
            self._player.shutdown()
        self.destroy()
