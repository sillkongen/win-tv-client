using System.Runtime.InteropServices;

namespace WinTvClient.Services;

internal static class MpvNative
{
    const string Lib = "mpv-2.dll";

    public enum MpvFormat { None = 0, String = 1, OsdString = 2, Flag = 3, Int64 = 4, Double = 5, Node = 6 }

    public enum MpvEventId
    {
        None            = 0,
        Shutdown        = 1,
        LogMessage      = 2,
        GetPropertyReply = 3,
        SetPropertyReply = 4,
        CommandReply    = 5,
        StartFile       = 6,
        EndFile         = 7,
        FileLoaded      = 8,
        Idle            = 11,
        Tick            = 14,
        VideoReconfig   = 17,
        AudioReconfig   = 18,
        Seek            = 20,
        PlaybackRestart = 21,
        PropertyChange  = 22,
        QueueOverflow   = 24,
        Hook            = 25,
    }

    public enum MpvEndFileReason { Eof = 0, Stop = 2, Quit = 3, Error = 4, Redirect = 5 }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEvent
    {
        public MpvEventId EventId;
        public int        Error;
        public ulong      ReplyUserData;
        public IntPtr     Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvEventEndFile
    {
        public MpvEndFileReason Reason;
        public int              Error;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mpv_create();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_initialize(IntPtr ctx);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_terminate_destroy(IntPtr ctx);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_option_string(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_option(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        MpvFormat format, ref long data);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_property_string(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string data);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mpv_get_property_string(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_get_property(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        MpvFormat format, out long data);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_set_property(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        MpvFormat format, ref long data);

    // Same entry point, different data type (double instead of long)
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, EntryPoint = "mpv_set_property")]
    public static extern int mpv_set_property_dbl(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        MpvFormat format, ref double data);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, EntryPoint = "mpv_get_property")]
    public static extern int mpv_get_property_dbl(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        MpvFormat format, out double data);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_command_string(IntPtr ctx,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string args);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_free(IntPtr data);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_observe_property(IntPtr ctx, ulong replyUserData,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string name, MpvFormat format);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mpv_wakeup(IntPtr ctx);

    public static string? GetString(IntPtr ctx, string name)
    {
        var ptr = mpv_get_property_string(ctx, name);
        if (ptr == IntPtr.Zero) return null;
        var s = Marshal.PtrToStringUTF8(ptr);
        mpv_free(ptr);
        return s;
    }

    public static bool GetFlag(IntPtr ctx, string name)
    {
        mpv_get_property(ctx, name, MpvFormat.Flag, out long v);
        return v != 0;
    }

    public static long GetInt64(IntPtr ctx, string name)
    {
        mpv_get_property(ctx, name, MpvFormat.Int64, out long v);
        return v;
    }

    public static double GetDouble(IntPtr ctx, string name)
    {
        mpv_get_property_dbl(ctx, name, MpvFormat.Double, out double v);
        return v;
    }

    public static void SetFlag(IntPtr ctx, string name, bool value)
    {
        long v = value ? 1 : 0;
        mpv_set_property(ctx, name, MpvFormat.Flag, ref v);
    }

    public static void SetDouble(IntPtr ctx, string name, double value)
    {
        mpv_set_property_dbl(ctx, name, MpvFormat.Double, ref value);
    }
}
