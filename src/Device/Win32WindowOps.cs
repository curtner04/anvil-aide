using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Device
{
    /// <summary>
    /// The real <see cref="IWindowOps"/>: Win32 window enumeration, PrintWindow capture and posted mouse messages, plus process
    /// handling. Tests never use it (it touches live windows and processes); <see cref="InstanceCloser"/> is tested with fakes.
    /// It never moves the real mouse and never sends keystrokes.
    /// </summary>
    public sealed class Win32WindowOps : IWindowOps, IButtonInvoker
    {
        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }

        const uint WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
        const uint PW_CLIENTONLY = 1, PW_RENDERFULLCONTENT = 2;

        // Start times of the players we handed out, so a recycled process id is never mistaken for the player.
        readonly Dictionary<int, DateTime> started = new Dictionary<int, DateTime>();

        public IList<PlayerProcess> FindPlayers(BlueStacksInstanceInfo instance)
        {
            var list = new List<PlayerProcess>();
            foreach (Process p in BlueStacksInstance.FindPlayers(instance))
            {
                using (p)
                {
                    string title = "";
                    try { title = p.MainWindowTitle ?? ""; started[p.Id] = p.StartTime.ToUniversalTime(); }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
                    list.Add(new PlayerProcess { Pid = p.Id, Title = title });
                }
            }
            return list;
        }

        Process Get(int pid)
        {
            try
            {
                Process p = Process.GetProcessById(pid);
                DateTime when;
                if (started.TryGetValue(pid, out when))
                {
                    try { if (p.StartTime.ToUniversalTime() != when) { p.Dispose(); return null; } }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { p.Dispose(); return null; }
                }
                return p;
            }
            catch (ArgumentException) { return null; }   // no such process
        }

        public bool RequestClose(int pid)
        {
            using (Process p = Get(pid))
            {
                if (p == null) return false;
                try { return p.CloseMainWindow(); }
                catch (InvalidOperationException) { return false; }
            }
        }

        public bool HasExited(int pid)
        {
            using (Process p = Get(pid))
            {
                if (p == null) return true;
                try { return p.HasExited; }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { return true; }
            }
        }

        public bool Kill(int pid, bool force)
        {
            // Re-check identity first: never signal a process id that is no longer our player.
            using (Process p = Get(pid)) { if (p == null) return false; }
            try
            {
                var info = new ProcessStartInfo("taskkill.exe", "/PID " + pid + (force ? " /F" : ""))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var kill = Process.Start(info))
                {
                    kill.StandardOutput.ReadToEnd();
                    kill.WaitForExit(10000);
                    return kill.HasExited && kill.ExitCode == 0;
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { return false; }
        }

        public IList<TopLevelWindow> WindowsOf(int pid)
        {
            var found = new List<TopLevelWindow>();
            EnumWindows((hwnd, lParam) =>
            {
                uint owner;
                GetWindowThreadProcessId(hwnd, out owner);
                if (owner != (uint)pid) return true;
                var title = new StringBuilder(256);
                var cls = new StringBuilder(256);
                GetWindowText(hwnd, title, title.Capacity);
                GetClassName(hwnd, cls, cls.Capacity);
                RECT r;
                GetWindowRect(hwnd, out r);
                found.Add(new TopLevelWindow
                {
                    Handle = hwnd, Pid = pid, Title = title.ToString(), ClassName = cls.ToString(),
                    Width = r.Right - r.Left, Height = r.Bottom - r.Top, Visible = IsWindowVisible(hwnd)
                });
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public Frame CaptureClient(IntPtr window)
        {
            if (!IsWindow(window)) return null;
            RECT client, outer;
            if (!GetClientRect(window, out client) || !GetWindowRect(window, out outer)) return null;
            int cw = client.Right - client.Left, ch = client.Bottom - client.Top;
            if (cw < 20 || ch < 20 || cw > 4000 || ch > 4000) return null;
            var origin = new POINT { X = 0, Y = 0 };
            ClientToScreen(window, ref origin);
            int offsetX = origin.X - outer.Left, offsetY = origin.Y - outer.Top;
            int fullW = outer.Right - outer.Left, fullH = outer.Bottom - outer.Top;

            // Qt draws through the compositor: PW_RENDERFULLCONTENT is needed for a non-blank picture. Try the client-only form first.
            foreach (uint flags in new[] { PW_CLIENTONLY | PW_RENDERFULLCONTENT, PW_RENDERFULLCONTENT, 0u })
            {
                bool clientOnly = (flags & PW_CLIENTONLY) != 0;
                int w = clientOnly ? cw : fullW, h = clientOnly ? ch : fullH;
                using (var bitmap = new Bitmap(w, h))
                {
                    bool ok;
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        IntPtr hdc = g.GetHdc();
                        try { ok = PrintWindow(window, hdc, flags); }
                        finally { g.ReleaseHdc(hdc); }
                    }
                    if (!ok) continue;
                    Frame frame = Frame.FromBitmap(bitmap);
                    if (IsBlank(frame)) continue;
                    if (clientOnly) return frame;
                    return frame.Crop(new Rect(Math.Max(0, offsetX), Math.Max(0, offsetY), cw, ch).Intersect(frame.Bounds));
                }
            }
            return null;
        }

        static bool IsBlank(Frame f)
        {
            // A failed PrintWindow gives a uniformly black (or white) picture.
            byte[] p = f.Bgra;
            int step = Math.Max(4, (p.Length / 4 / 400) * 4);
            byte b0 = p[0], g0 = p[1], r0 = p[2];
            for (int i = 0; i + 2 < p.Length; i += step)
                if (Math.Abs(p[i] - b0) > 6 || Math.Abs(p[i + 1] - g0) > 6 || Math.Abs(p[i + 2] - r0) > 6) return false;
            return true;
        }

        public bool InvokeButton(IntPtr window, string name, out string detail)
        {
            detail = null;
            if (!IsWindow(window)) { detail = "the window is gone"; return false; }
            var element = System.Windows.Automation.AutomationElement.FromHandle(window);
            if (element == null) { detail = "no automation element"; return false; }
            var condition = new System.Windows.Automation.AndCondition(
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Button),
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.NameProperty, name));
            var buttons = element.FindAll(System.Windows.Automation.TreeScope.Descendants, condition);
            if (buttons.Count != 1) { detail = buttons.Count + " buttons named '" + name + "'"; return false; }
            object pattern;
            if (!buttons[0].TryGetCurrentPattern(System.Windows.Automation.InvokePattern.Pattern, out pattern)) { detail = "the button cannot be invoked"; return false; }
            ((System.Windows.Automation.InvokePattern)pattern).Invoke();
            detail = "invoked";
            return true;
        }

        public bool PostClick(IntPtr window, int clientX, int clientY)
        {
            if (!IsWindow(window)) return false;
            IntPtr lParam = (IntPtr)((clientY << 16) | (clientX & 0xFFFF));
            bool ok = PostMessage(window, WM_MOUSEMOVE, IntPtr.Zero, lParam);
            ok &= PostMessage(window, WM_LBUTTONDOWN, (IntPtr)1, lParam);
            ok &= PostMessage(window, WM_LBUTTONUP, IntPtr.Zero, lParam);
            return ok;
        }
    }
}
