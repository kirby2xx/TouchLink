using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TouchLink
{
    public sealed class Tray
    {
        delegate IntPtr WndProc(IntPtr h, uint m, IntPtr w, IntPtr l);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WC { public uint style; public WndProc proc; public int ce, we; public IntPtr inst, icon, cur, bg; public string menu, cls; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NID { public int cb; public IntPtr hwnd; public uint id, flags, msg; public IntPtr icon; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string tip; public uint state, mask; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string info; public uint ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string title; public uint iflags; public Guid guid; public IntPtr bicon; }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr h; public uint m; public IntPtr w, l; public uint t; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern ushort RegisterClassW(ref WC c);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(uint ex, string c, string n, uint s, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern int GetMessageW(out MSG m, IntPtr h, uint a, uint b);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessageW(ref MSG m);
        [DllImport("user32.dll")] static extern void PostQuitMessage(int c);
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string s);
        [DllImport("user32.dll")] static extern IntPtr LoadIconW(IntPtr i, IntPtr n);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandleW(IntPtr n);
        [DllImport("shell32.dll")] static extern bool Shell_NotifyIconW(uint m, ref NID d);
        [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr m, uint f, IntPtr id, string s);
        [DllImport("user32.dll")] static extern int TrackPopupMenu(IntPtr m, uint f, int x, int y, int r, IntPtr h, IntPtr rc);
        [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        readonly WndProc proc; readonly Action<string> on; readonly Func<bool> startup; IntPtr hwnd; NID nid; uint created;
        public Tray(Action<string> on, Func<bool> startup) { this.on = on; this.startup = startup; proc = Proc; }

        /// <summary>Creates the icon and runs the message loop until <see cref="Quit"/>.</summary>
        public void Run()
        {
            var inst = GetModuleHandleW(IntPtr.Zero); var c = new WC { proc = proc, inst = inst, cls = "TouchLinkTray" }; RegisterClassW(ref c);
            hwnd = CreateWindowExW(0, "TouchLinkTray", "TouchLink", 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, inst, IntPtr.Zero); created = RegisterWindowMessageW("TaskbarCreated");
            var ico = LoadIconW(inst, (IntPtr)32512); if (ico == IntPtr.Zero) ico = LoadIconW(IntPtr.Zero, (IntPtr)32512);
            nid = new NID { cb = Marshal.SizeOf<NID>(), hwnd = hwnd, id = 1, flags = 7, msg = 0x8001, icon = ico, tip = "TouchLink", info = "", title = "" };
            Log.Info("Tray icon added: " + Shell_NotifyIconW(0, ref nid));
            while (GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) DispatchMessageW(ref m);
            Shell_NotifyIconW(2, ref nid);
        }
        public void Quit() { if (hwnd != IntPtr.Zero) PostMessageW(hwnd, 0x8002, IntPtr.Zero, IntPtr.Zero); }
        public void Notify(string title, string text) { if (hwnd == IntPtr.Zero) return; var n = nid; n.flags = 0x10; n.title = title; n.info = text; n.iflags = 1; Shell_NotifyIconW(1, ref n); }
        public void Tip(string s) { if (hwnd == IntPtr.Zero) return; nid.tip = s; Shell_NotifyIconW(1, ref nid); }
        /// <summary>Powers the displays down via our own window, without broadcasting to other programs.</summary>
        public bool DisplaysOff() => hwnd != IntPtr.Zero && PostMessageW(hwnd, 0x112, (IntPtr)0xF170, (IntPtr)2);

        IntPtr Proc(IntPtr h, uint m, IntPtr w, IntPtr l)
        {
            try
            {
                if (m == created && created != 0) Shell_NotifyIconW(0, ref nid);
                else if (m == 0x8002) { PostQuitMessage(0); return IntPtr.Zero; }
                else if (m == 0x8001) { int e = (int)((long)l & 0xffff); if (e == 0x202 || e == 0x405) on("open"); else if (e == 0x205) Menu(); return IntPtr.Zero; }
            }
            catch (Exception e) { Log.Warn("tray: " + e.Message); }
            return DefWindowProcW(h, m, w, l);
        }
        void Menu()
        {
            var m = CreatePopupMenu(); AppendMenuW(m, 0, (IntPtr)1, "Open TouchLink"); AppendMenuW(m, 0, (IntPtr)2, "Pair an iPhone"); AppendMenuW(m, 0x800, IntPtr.Zero, null);
            AppendMenuW(m, startup() ? 8u : 0, (IntPtr)3, "Start with Windows"); AppendMenuW(m, 0, (IntPtr)4, "Quit");
            GetCursorPos(out var p); SetForegroundWindow(hwnd); int r = TrackPopupMenu(m, 0x100 | 2, p.x, p.y, 0, hwnd, IntPtr.Zero); DestroyMenu(m);
            if (r > 0) on(new[] { "", "open", "pair", "startup", "quit" }[r]);
        }
    }
}
