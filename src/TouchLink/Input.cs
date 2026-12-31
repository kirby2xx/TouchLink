using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace TouchLink
{
    /// <summary>Remote mouse, keyboard and macros through the standard Windows SendInput call. Every path is behind Game Guard.</summary>
    public sealed class Input
    {
        [StructLayout(LayoutKind.Sequential)] struct MI { public int dx, dy; public int data; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] struct KI { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MI m; [FieldOffset(0)] public KI k; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public U u; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int cb);
        [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint c, uint t);
        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string c, string t);
        [DllImport("user32.dll")] static extern bool SendNotifyMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);

        public static readonly Dictionary<string, ushort> Keys = Build();
        static readonly HashSet<ushort> Ext = new HashSet<ushort> { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3 };
        static Dictionary<string, ushort> Build()
        {
            var d = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
            {
                ["ctrl"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B, ["enter"] = 0x0D, ["esc"] = 0x1B, ["tab"] = 9, ["space"] = 0x20, ["backspace"] = 8, ["delete"] = 0x2E, ["insert"] = 0x2D,
                ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22, ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28, ["printscreen"] = 0x2C, ["pause"] = 0x13, ["capslock"] = 0x14, ["menu"] = 0x5D,
                [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0, ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE
            };
            for (char c = 'a'; c <= 'z'; c++) d[c.ToString()] = (ushort)(c - 32);
            for (char c = '0'; c <= '9'; c++) d[c.ToString()] = c;
            for (int i = 1; i <= 24; i++) d["f" + i] = (ushort)(0x6F + i);
            return d;
        }

        readonly Guard guard;
        public Input(Guard g) { guard = g; }

        static INPUT M(uint f, int x = 0, int y = 0, int data = 0) => new INPUT { type = 0, u = new U { m = new MI { dx = x, dy = y, data = data, flags = f } } };
        static INPUT K(ushort vk, bool up) => new INPUT { type = 1, u = new U { k = new KI { vk = vk, scan = (ushort)MapVirtualKeyW(vk, 0), flags = (up ? 2u : 0) | (Ext.Contains(vk) ? 1u : 0) } } };
        static void Send(params INPUT[] i)
        {
            if (i.Length == 0) return;
            if (SendInput((uint)i.Length, i, Marshal.SizeOf<INPUT>()) == 0) throw new UserError("Windows blocked the input. The PC may be locked, or an administrator window is in front");
        }

        public void Move(int x, int y) { guard.Demand(); Send(M(1, Cl(x, 2000), Cl(y, 2000))); }
        public void Wheel(int x, int y)
        {
            guard.Demand(); var l = new List<INPUT>();
            if (y != 0) l.Add(M(0x800, data: Cl(y, 2400))); if (x != 0) l.Add(M(0x1000, data: Cl(x, 2400)));
            Send(l.ToArray());
        }
        static int Cl(int v, int m) => Math.Max(-m, Math.Min(m, v));
        static uint Btn(string b, bool up) => b == "right" ? (up ? 0x10u : 8u) : b == "middle" ? (up ? 0x40u : 0x20u) : (up ? 4u : 2u);
        public void Button(string b, bool down) { if (down) guard.Demand(); Send(M(Btn(b, !down))); } // releasing is always allowed, so nothing sticks
        public void Click(string b, int n = 1) { guard.Demand(); for (int i = 0; i < Math.Max(1, Math.Min(3, n)); i++) Send(M(Btn(b, false)), M(Btn(b, true))); }

        public void Text(string s)
        {
            guard.Demand(); if (s.Length > 2000) throw new UserError("Text is too long");
            var l = new List<INPUT>();
            foreach (char c in s.Replace("\r\n", "\n"))
            {
                if (c == '\n') { l.Add(K(0x0D, false)); l.Add(K(0x0D, true)); continue; }
                foreach (var up in new[] { false, true }) l.Add(new INPUT { type = 1, u = new U { k = new KI { scan = c, flags = 4u | (up ? 2u : 0) } } });
            }
            Send(l.ToArray());
        }

        public static ushort[] Parse(IEnumerable<object> keys)
        {
            var v = keys.Select(k => k is string s && Keys.TryGetValue(s, out var x) ? x : throw new UserError("Unknown key: " + k)).ToArray();
            if (v.Length == 0 || v.Length > 6) throw new UserError("A shortcut needs 1 to 6 keys");
            return v;
        }
        public void Chord(IEnumerable<object> keys)
        {
            var v = Parse(keys); guard.Demand();
            if (v.Contains((ushort)0x5B) && v.Contains((ushort)'L') && v.Length == 2) { LockWorkStation(); return; } // Windows ignores a synthetic Win+L
            Send(v.Select(k => K(k, false)).ToArray()); Thread.Sleep(25); Send(v.Reverse().Select(k => K(k, true)).ToArray());
        }

        static readonly Dictionary<string, Tuple<ushort, int>> MediaKeys = new Dictionary<string, Tuple<ushort, int>>
        { ["playpause"] = Tuple.Create((ushort)0xB3, 14), ["next"] = Tuple.Create((ushort)0xB0, 11), ["prev"] = Tuple.Create((ushort)0xB1, 12), ["stop"] = Tuple.Create((ushort)0xB2, 13) };

        /// <summary>Media control. While Game Guard is on this uses a Windows app command sent to the taskbar instead of a key press.</summary>
        public void Media(string k)
        {
            if (!MediaKeys.TryGetValue(k, out var t)) throw new UserError("Unknown media command");
            if (guard.Reason == null) { Send(K(t.Item1, false), K(t.Item1, true)); return; }
            var h = FindWindowW("Shell_TrayWnd", null); if (h == IntPtr.Zero) throw new UserError("Windows taskbar not found");
            SendNotifyMessageW(h, 0x319, h, new IntPtr(t.Item2 << 16));
        }
        public static void Lock() { if (!LockWorkStation()) throw new UserError("Windows refused to lock"); }
    }
}
