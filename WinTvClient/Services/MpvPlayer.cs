using System.Runtime.InteropServices;
using WinTvClient.Models;
using static WinTvClient.Services.MpvNative;

namespace WinTvClient.Services;

public enum PlayerState { Idle, Loading, Playing, Paused, Error }

public sealed class MpvPlayer : IDisposable
{
    IntPtr _ctx;
    Thread? _eventThread;
    CancellationTokenSource _cts = new();
    bool _disposed;
    string _defaultUserAgent = "";

    public PlayerState State { get; private set; } = PlayerState.Idle;
    public string StatusMessage { get; private set; } = "";

    public event Action<PlayerState, string>? StateChanged;

    public MpvPlayer(nint hwnd, bool debug = false)
    {
        _ctx = mpv_create();
        if (_ctx == IntPtr.Zero) throw new InvalidOperationException("mpv_create() failed");

        // Embed into our HWND
        long wid = hwnd;
        mpv_set_option(_ctx, "wid", MpvFormat.Int64, ref wid);

        // Low-latency live TV base profile
        mpv_set_option_string(_ctx, "profile",                 "low-latency");
        // Override the profile's demuxer-readahead-secs=0 — zero is too aggressive for
        // HLS: mpv starts mid-GOP, shows one frame, then stalls until the next I-frame.
        // 2 s gives it enough data to find a keyframe boundary before presenting.
        mpv_set_option_string(_ctx, "demuxer-readahead-secs",  "2");
        // Hardware video decoding — GPU path is dramatically faster than CPU
        mpv_set_option_string(_ctx, "hwdec",                   "auto-safe");
        // Tight network buffer — enough to absorb minor jitter, not minutes of content
        mpv_set_option_string(_ctx, "demuxer-max-bytes",       "4MiB");
        mpv_set_option_string(_ctx, "demuxer-max-back-bytes",  "1MiB");
        // Live stream sync — desync lets mpv drop frames to stay at the live edge
        mpv_set_option_string(_ctx, "video-sync",              "desync");
        // Give up on dead streams quickly
        mpv_set_option_string(_ctx, "network-timeout",         "5");
        // No on-screen controls or key capture
        mpv_set_option_string(_ctx, "osc",                     "no");
        mpv_set_option_string(_ctx, "input-default-bindings",  "no");
        mpv_set_option_string(_ctx, "input-vo-keyboard",       "no");
        mpv_set_option_string(_ctx, "ytdl",                    "no");
        mpv_set_option_string(_ctx, "sub-visibility",          "no");

        if (debug)
            mpv_set_option_string(_ctx, "terminal", "yes");

        if (mpv_initialize(_ctx) != 0)
            throw new InvalidOperationException("mpv_initialize() failed");

        _defaultUserAgent = GetString(_ctx, "user-agent") ?? "";

        mpv_observe_property(_ctx, 1, "paused-for-cache", MpvFormat.Flag);
        mpv_observe_property(_ctx, 2, "pause",            MpvFormat.Flag);
        mpv_observe_property(_ctx, 3, "volume",           MpvFormat.Double);

        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "mpv-events" };
        _eventThread.Start();
    }

    // ---- public API --------------------------------------------------------

    public void Play(Channel ch)
    {
        SetState(PlayerState.Loading, ch.Name);
        if (!string.IsNullOrEmpty(ch.UserAgent))
            mpv_set_property_string(_ctx, "user-agent", ch.UserAgent);
        else
            mpv_set_property_string(_ctx, "user-agent", _defaultUserAgent);

        if (!string.IsNullOrEmpty(ch.Referrer))
            mpv_set_property_string(_ctx, "referrer", ch.Referrer);

        SetFlag(_ctx, "pause", false);
        mpv_command_string(_ctx, $"loadfile {EscapeArg(ch.Url)}");
    }

    public void Stop()
    {
        mpv_command_string(_ctx, "stop");
        SetState(PlayerState.Idle, "");
    }

    public bool Paused
    {
        get => GetFlag(_ctx, "pause");
        set => SetFlag(_ctx, "pause", value);
    }

    public void TogglePause() => Paused = !Paused;

    public double Volume
    {
        get => GetDouble(_ctx, "volume");
        set => SetDouble(_ctx, "volume", Math.Clamp(value, 0, 150));
    }

    public bool Muted
    {
        get => GetFlag(_ctx, "mute");
        set => SetFlag(_ctx, "mute", value);
    }

    public void ToggleMute() => Muted = !Muted;

    public bool SubsVisible
    {
        get => GetFlag(_ctx, "sub-visibility");
        set => SetFlag(_ctx, "sub-visibility", value);
    }

    public void ToggleSubs() => SubsVisible = !SubsVisible;

    // ---- internals ---------------------------------------------------------

    void SetState(PlayerState state, string msg = "")
    {
        State         = state;
        StatusMessage = msg;
        StateChanged?.Invoke(state, msg);
    }

    void EventLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            var evPtr = mpv_wait_event(_ctx, 0.5);
            if (evPtr == IntPtr.Zero) continue;
            var ev = Marshal.PtrToStructure<MpvEvent>(evPtr);

            switch (ev.EventId)
            {
                case MpvEventId.Shutdown:
                    return;

                case MpvEventId.PlaybackRestart:
                    SetState(PlayerState.Playing);
                    break;

                case MpvEventId.EndFile when ev.Data != IntPtr.Zero:
                    var eof = Marshal.PtrToStructure<MpvEventEndFile>(ev.Data);
                    if (eof.Reason == MpvEndFileReason.Error)
                        SetState(PlayerState.Error, "Stream unavailable");
                    else if (eof.Reason == MpvEndFileReason.Eof)
                        SetState(PlayerState.Error, "Stream ended");
                    break;

                case MpvEventId.PropertyChange when ev.ReplyUserData == 1:
                    // paused-for-cache
                    if (ev.Data != IntPtr.Zero && State == PlayerState.Playing)
                    {
                        long val = Marshal.ReadInt64(ev.Data + IntPtr.Size); // skip format field
                        // simplistic: treat buffering as Loading visually
                    }
                    break;
            }
        }
    }

    static string EscapeArg(string url)
    {
        // Wrap in quotes and escape inner quotes for mpv command string
        return "\"" + url.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        if (_ctx != IntPtr.Zero)
        {
            mpv_wakeup(_ctx);
            _eventThread?.Join(2000);
            mpv_terminate_destroy(_ctx);
            _ctx = IntPtr.Zero;
        }
        _cts.Dispose();
    }
}
