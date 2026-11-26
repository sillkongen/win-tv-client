using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace WinTvClient.Services;

public sealed class MpvHost : HwndHost
{
    IntPtr _hwnd;
    static bool _classRegistered;
    static WndProcDelegate? _wndProcDelegate; // keep alive — GC must not collect it
    const string ClassName = "MpvRenderHost";

    // Subscribers receive the WPF Key directly on the UI thread — no message queue round-trip
    public static new event Action<Key>? KeyDown;

    // True while the native child HWND holds Win32 keyboard focus
    public static bool HasFocus { get; private set; }

    public IntPtr Hwnd => _hwnd;

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        EnsureClass();
        _hwnd = CreateWindowEx(
            0, ClassName, null,
            WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
            0, 0, 1, 1,
            hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new HandleRef(this, _hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DestroyWindow(hwnd.Handle);
    }

    static void EnsureClass()
    {
        if (_classRegistered) return;

        _wndProcDelegate = MpvWndProc;   // pin before passing to unmanaged code
        var wc = new WNDCLASSEX
        {
            cbSize        = (uint)Marshal.SizeOf<WNDCLASSEX>(),
            style         = 0,
            lpfnWndProc   = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            cbClsExtra    = 0,
            cbWndExtra    = 0,
            hInstance     = IntPtr.Zero,
            hIcon         = IntPtr.Zero,
            hCursor       = IntPtr.Zero,
            hbrBackground = GetStockObject(4), // BLACK_BRUSH
            lpszMenuName  = null,
            lpszClassName = ClassName,
            hIconSm       = IntPtr.Zero,
        };
        RegisterClassEx(ref wc);
        _classRegistered = true;
    }

    // WndProc runs on the UI thread — invoke the key handler directly,
    // no PostMessage round-trip, no message queue latency.
    static IntPtr MpvWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        const uint WM_KEYDOWN    = 0x0100;
        const uint WM_SYSKEYDOWN = 0x0104;
        const uint WM_SETFOCUS   = 0x0007;
        const uint WM_KILLFOCUS  = 0x0008;

        switch (msg)
        {
            case WM_SETFOCUS:
                HasFocus = true;
                return DefWindowProc(hWnd, msg, wParam, lParam);
            case WM_KILLFOCUS:
                HasFocus = false;
                return DefWindowProc(hWnd, msg, wParam, lParam);
            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:
                var key = KeyInterop.KeyFromVirtualKey((int)wParam);
                KeyDown?.Invoke(key);
                return IntPtr.Zero;
        }
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    // ── constants ─────────────────────────────────────────────────────────
    const int WS_CHILD        = 0x40000000;
    const int WS_VISIBLE      = 0x10000000;
    const int WS_CLIPSIBLINGS = 0x04000000;
    const int WS_CLIPCHILDREN = 0x02000000;

    // ── structs ───────────────────────────────────────────────────────────
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX
    {
        public uint    cbSize;
        public uint    style;
        public IntPtr  lpfnWndProc;
        public int     cbClsExtra;
        public int     cbWndExtra;
        public IntPtr  hInstance;
        public IntPtr  hIcon;
        public IntPtr  hCursor;
        public IntPtr  hbrBackground;
        public string? lpszMenuName;
        public string  lpszClassName;
        public IntPtr  hIconSm;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    // ── P/Invoke ──────────────────────────────────────────────────────────
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WNDCLASSEX wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("gdi32.dll")]
    static extern IntPtr GetStockObject(int fnObject);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(
        int exStyle, string className, string? windowName, int style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DestroyWindow(IntPtr hwnd);
}
