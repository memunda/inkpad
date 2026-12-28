using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace InkPad.App;

// Direct calls into Windows, for the things Avalonia doesn't cover.
[SupportedOSPlatform("windows")]
public static unsafe partial class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public readonly int Width => Right - Left; public readonly int Height => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public nint Hwnd; public uint Message; public nuint W; public nint L; public uint Time; public POINT Pt; public uint Private; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] struct BITMAPINFO { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant, Colors; }

    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool RegisterHotKey(nint hwnd, int id, uint mods, uint vk);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnregisterHotKey(nint hwnd, int id);
    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")] private static partial int GetMessage(MSG* msg, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll", EntryPoint = "PeekMessageW")] private static partial int PeekMessage(MSG* msg, nint hwnd, uint min, uint max, uint remove);
    [LibraryImport("user32.dll", EntryPoint = "PostThreadMessageW")] private static partial int PostThreadMessage(uint thread, uint msg, nuint w, nint l);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint hwnd, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] private static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [LibraryImport("user32.dll")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetForegroundWindow(nint hwnd);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint hwnd, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static partial int GetMonitorInfo(nint monitor, MONITORINFO* info);

    [LibraryImport("user32.dll")] private static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint dc, BITMAPINFO* info, uint usage, void** bits, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] private static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll", SetLastError = true)] private static partial int BitBlt(nint to, int x, int y, int w, int h, nint from, int sx, int sy, uint op);

    public static int LastError => Marshal.GetLastPInvokeError();

    // ---- overlay window -------------------------------------------------------------------------------------------
    const int ExStyle = -20;
    public const uint Transparent = 0x20, ToolWindow = 0x80, Layered = 0x80000, NoActivate = 0x8000000, AppWindow = 0x40000;

    // View mode: clicks fall through to the game and the overlay never takes focus. Draw mode: a normal window.
    public static uint OverlayStyle(uint ex, bool clickThrough)
    {
        ex = (ex | ToolWindow) & ~AppWindow; // keeps it out of the taskbar and Alt+Tab
        return clickThrough ? ex | Transparent | Layered | NoActivate : ex & ~(Transparent | Layered | NoActivate);
    }

    public static bool SetClickThrough(nint hwnd, bool on)
    {
        uint want = OverlayStyle((uint)GetWindowLongPtr(hwnd, ExStyle), on);
        SetWindowLongPtr(hwnd, ExStyle, (nint)want);
        if (on) SetLayeredWindowAttributes(hwnd, 0, 255, 2);
        SetWindowPos(hwnd, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0020); // stay on top, and apply the new style
        return ((uint)GetWindowLongPtr(hwnd, ExStyle) & Transparent) != 0 == on;
    }

    public static void Cover(nint hwnd, RECT r) => SetWindowPos(hwnd, -1, r.Left, r.Top, r.Width, r.Height, 0x0010);

    // Shows the window on the monitor but leaves it out of recordings and screenshots. Needs Windows 10 version 2004.
    public static bool HideFromCapture(nint hwnd, bool on) => SetWindowDisplayAffinity(hwnd, on ? 0x11u : 0u);

    public static RECT MonitorOf(nint hwnd)
    {
        MONITORINFO i = default; i.Size = sizeof(MONITORINFO);
        GetMonitorInfo(MonitorFromWindow(hwnd, 2), &i);
        return i.Monitor;
    }

    // ---- screenshot -----------------------------------------------------------------------------------------------
    // Copies part of the screen as 32-bit BGRA pixels, top row first.
    public static byte[]? Grab(RECT r)
    {
        nint screen = GetDC(0), mem = CreateCompatibleDC(screen);
        BITMAPINFO b = default; b.Size = 40; b.Width = r.Width; b.Height = -r.Height; b.Planes = 1; b.BitCount = 32;
        void* bits; nint dib = CreateDIBSection(screen, &b, 0, &bits, 0, 0);
        try
        {
            if (dib == 0) return null;
            nint old = SelectObject(mem, dib);
            bool ok = BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.Left, r.Top, 0x00CC0020 | 0x40000000) != 0;
            SelectObject(mem, old);
            if (!ok) return null;
            var o = new byte[r.Width * r.Height * 4];
            Marshal.Copy((nint)bits, o, 0, o.Length);
            for (int i = 3; i < o.Length; i += 4) o[i] = 255;
            return o;
        }
        finally { if (dib != 0) DeleteObject(dib); DeleteDC(mem); ReleaseDC(0, screen); }
    }

    // ---- global hotkeys -------------------------------------------------------------------------------------------
    // Windows delivers hotkeys to the thread that registered them, so they get a small thread of their own.
    public sealed class Hotkeys : IDisposable
    {
        uint _thread; readonly ManualResetEventSlim _ready = new();
        (int Id, uint Mods, uint Key)[] _want = [];
        Action<List<int>>? _done;
        readonly Action<int> _pressed;

        public Hotkeys(Action<int> pressed)
        {
            _pressed = pressed;
            new Thread(Run) { IsBackground = true, Name = "Hotkeys" }.Start();
            _ready.Wait();
        }

        // Replaces all hotkeys. The callback gets the ids another program already owns.
        public void Set((int Id, uint Mods, uint Key)[] keys, Action<List<int>> taken)
        {
            _want = keys; _done = taken; PostThreadMessage(_thread, 0x8001, 0, 0);
        }

        void Run()
        {
            MSG m; PeekMessage(&m, 0, 0, 0, 0); _thread = GetCurrentThreadId(); _ready.Set();
            var mine = new List<int>();
            while (GetMessage(&m, 0, 0, 0) > 0)
            {
                if (m.Message == 0x0312) _pressed((int)m.W);
                else if (m.Message == 0x8001)
                {
                    foreach (var id in mine) UnregisterHotKey(0, id);
                    mine.Clear(); var taken = new List<int>();
                    foreach (var (id, mods, key) in _want) if (RegisterHotKey(0, id, mods | 0x4000, key)) mine.Add(id); else taken.Add(id);
                    _done?.Invoke(taken);
                }
            }
            foreach (var id in mine) UnregisterHotKey(0, id);
        }

        public void Dispose() => PostThreadMessage(_thread, 0x0012, 0, 0);
    }
}
