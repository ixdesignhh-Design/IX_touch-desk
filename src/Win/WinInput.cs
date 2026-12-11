using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using IXTouchDesk.Core;

namespace IXTouchDesk.Win
{
    /// <summary>
    /// Mouse / keyboard injection with SendInput (replaces the deprecated mouse_event of V4.0).
    /// Remembers what it pressed and releases only that.
    /// </summary>
    public sealed class WinInput : IInputSink
    {
        readonly object sync = new object();
        readonly HashSet<MouseBtn> down = new HashSet<MouseBtn>();
        bool shiftDown, ctrlDown;
        static readonly IntPtr Signature = new IntPtr(0x49585444); // "IXTD" in dwExtraInfo

        public void MoveTo(int x, int y) { NativeMethods.SetCursorPos(x, y); }
        public void MoveBy(int dx, int dy)
        {
            NativeMethods.POINT p;
            if (NativeMethods.GetCursorPos(out p)) NativeMethods.SetCursorPos(p.X + dx, p.Y + dy);
        }
        public bool GetCursor(out int x, out int y)
        {
            NativeMethods.POINT p; bool ok = NativeMethods.GetCursorPos(out p); x = p.X; y = p.Y; return ok;
        }

        public void ButtonDown(MouseBtn b)
        {
            lock (sync) { if (!down.Add(b)) return; }
            Mouse(b == MouseBtn.Left ? 0x0002u : b == MouseBtn.Right ? 0x0008u : 0x0020u, 0);
        }
        public void ButtonUp(MouseBtn b)
        {
            lock (sync) { if (!down.Remove(b)) return; }
            Mouse(b == MouseBtn.Left ? 0x0004u : b == MouseBtn.Right ? 0x0010u : 0x0040u, 0);
        }
        public void Wheel(int delta) { Mouse(0x0800u, delta); }

        public void ModifierDown(bool shift, bool ctrl)
        {
            lock (sync)
            {
                if (shift && !shiftDown) { shiftDown = true; Key(0x10, false); }
                if (ctrl && !ctrlDown) { ctrlDown = true; Key(0x11, false); }
            }
        }
        public void ModifierUp(bool shift, bool ctrl)
        {
            lock (sync)
            {
                if (shift && shiftDown) { shiftDown = false; Key(0x10, true); }
                if (ctrl && ctrlDown) { ctrlDown = false; Key(0x11, true); }
            }
        }

        public void ReleaseAll()
        {
            List<MouseBtn> list;
            lock (sync) list = new List<MouseBtn>(down);
            foreach (var b in list) ButtonUp(b);
            ModifierUp(true, true);
        }
        public bool AnyPressed { get { lock (sync) return down.Count > 0 || shiftDown || ctrlDown; } }

        public bool SendKeys(string combo)
        {
            if (string.IsNullOrWhiteSpace(combo)) return false;
            var keys = new List<ushort>();
            foreach (var part in combo.ToUpperInvariant().Split('+'))
            {
                ushort vk = VkOf(part.Trim());
                if (vk == 0) { Core.Log.Warn("Unknown key in gesture mapping: '" + part + "' (" + combo + ")"); return false; }
                keys.Add(vk);
            }
            foreach (var k in keys) Key(k, false);
            for (int i = keys.Count - 1; i >= 0; i--) Key(keys[i], true);
            return true;
        }

        static ushort VkOf(string k)
        {
            switch (k)
            {
                case "CTRL": case "CONTROL": return 0x11;
                case "SHIFT": return 0x10;
                case "ALT": return 0x12;
                case "WIN": return 0x5B;
                case "ENTER": case "RETURN": return 0x0D;
                case "ESC": case "ESCAPE": return 0x1B;
                case "SPACE": return 0x20;
                case "TAB": return 0x09;
                case "BACKSPACE": return 0x08;
                case "DELETE": case "DEL": return 0x2E;
                case "HOME": return 0x24;
                case "END": return 0x23;
                case "PAGEUP": case "PGUP": return 0x21;
                case "PAGEDOWN": case "PGDN": return 0x22;
                case "LEFT": return 0x25;
                case "UP": return 0x26;
                case "RIGHT": return 0x27;
                case "DOWN": return 0x28;
                case "PLUS": return 0xBB;
                case "MINUS": return 0xBD;
            }
            if (k.Length == 1 && ((k[0] >= 'A' && k[0] <= 'Z') || (k[0] >= '0' && k[0] <= '9'))) return k[0];
            if (k.Length >= 2 && k[0] == 'F') { int n; if (int.TryParse(k.Substring(1), out n) && n >= 1 && n <= 24) return (ushort)(0x70 + n - 1); }
            return 0;
        }

        static void Mouse(uint flags, int data)
        {
            var inp = new NativeMethods.INPUT { type = 0 };
            inp.U.mi = new NativeMethods.MOUSEINPUT { dwFlags = flags, mouseData = unchecked((uint)data), dwExtraInfo = Signature };
            Send(inp);
        }
        static void Key(ushort vk, bool up)
        {
            var inp = new NativeMethods.INPUT { type = 1 };
            uint flags = up ? 0x0002u : 0u;
            if (vk >= 0x21 && vk <= 0x2E) flags |= 0x0001u; // extended keys (arrows, home/end, page, insert/delete)
            inp.U.ki = new NativeMethods.KEYBDINPUT { wVk = vk, dwFlags = flags, dwExtraInfo = Signature };
            Send(inp);
        }
        static void Send(NativeMethods.INPUT inp)
        {
            var arr = new[] { inp };
            uint n = NativeMethods.SendInput(1, arr, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
            if (n != 1) Debug.WriteLine("SendInput failed: " + Marshal.GetLastWin32Error());
        }
    }

    public static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public HARDWAREINPUT hi; }
        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT { public uint type; public InputUnion U; }

        [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr hProcess, uint flags);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int index, int value);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    }
}
