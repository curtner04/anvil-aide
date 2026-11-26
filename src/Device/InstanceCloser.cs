using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Device
{
    /// <summary>A BlueStacks player process that belongs to the instance being closed.</summary>
    public sealed class PlayerProcess
    {
        public int Pid;
        public string Title = "";
    }

    /// <summary>One top-level window of a process, as listed by EnumWindows.</summary>
    public sealed class TopLevelWindow
    {
        public IntPtr Handle;
        public int Pid;
        public string Title = "";
        public string ClassName = "";
        public int Width, Height;
        public bool Visible;
        public override string ToString() { return "'" + Title + "' " + ClassName + " " + Width + "x" + Height + " pid " + Pid; }
    }

    /// <summary>
    /// Everything <see cref="InstanceCloser"/> needs from Windows, behind an interface so the closing logic is tested with fakes.
    /// The real implementation (<see cref="Win32WindowOps"/>) is never exercised by tests: it touches live windows and processes.
    /// </summary>
    /// <summary>
    /// Optional extra of an <see cref="IWindowOps"/>: presses a named button inside one window through UI Automation (no mouse,
    /// no coordinates). Verified live 2026-11-05: the "Close Forge Masters" dialog ignores posted mouse messages but exposes
    /// "Close" and "Cancel" buttons with the Invoke pattern, and invoking "Close" exits the instance in about 3 s.
    /// </summary>
    public interface IButtonInvoker
    {
        /// <summary>Presses the ONLY button named exactly <paramref name="name"/> inside <paramref name="window"/>. Returns false (and
        /// presses nothing) when there is no such button or more than one.</summary>
        bool InvokeButton(IntPtr window, string name, out string detail);
    }

    public interface IWindowOps
    {
        /// <summary>The player processes of this instance only (window title equal to its display name, or the process this app started).</summary>
        IList<PlayerProcess> FindPlayers(BlueStacksInstanceInfo instance);
        /// <summary>Asks the process' main window to close (CloseMainWindow). BlueStacks answers with its own exit dialog.</summary>
        bool RequestClose(int pid);
        /// <summary>Every top-level window owned by the process, visible or not, on screen or not.</summary>
        IList<TopLevelWindow> WindowsOf(int pid);
        /// <summary>The window's client area as an image (PrintWindow), in client coordinates; null when it could not be captured.</summary>
        Frame CaptureClient(IntPtr window);
        /// <summary>Posts mouse move, button down and button up at a client point. Never moves the real mouse.</summary>
        bool PostClick(IntPtr window, int clientX, int clientY);
        bool HasExited(int pid);
        /// <summary>taskkill /PID, with /F only when <paramref name="force"/>.</summary>
        bool Kill(int pid, bool force);
    }

    /// <summary>What <see cref="InstanceCloser.Close"/> did.</summary>
    public sealed class CloseResult
    {
        public bool Closed;
        /// <summary>already-closed, window-close, exit-dialog, taskkill, taskkill-force or failed.</summary>
        public string Method = "failed";
        public int Clicks;
        public List<string> Steps = new List<string>();
        public override string ToString() { return (Closed ? "closed (" : "NOT closed (") + Method + "): " + string.Join("; ", Steps); }
    }

    /// <summary>The "BlueStacks Exit Window" that BlueStacks shows when its player window is asked to close (SCREENS.md "Closing and reopening").</summary>
    public static class ExitDialog
    {
        public const string Title = "BlueStacks Exit Window";

        /// <summary>Colour of the Close button (about RGB 235,87,64) and the tolerance per channel.</summary>
        public const int CloseR = 235, CloseG = 87, CloseB = 64, ColourTolerance = 30;

        /// <summary>True when the window looks like the exit dialog: a Qt window with the exit title and a squarish size (390x379, scaled by DPI).</summary>
        public static bool LooksLikeExitDialog(TopLevelWindow w)
        {
            if (w == null || w.Title == null || w.ClassName == null) return false;
            if (!w.Title.StartsWith(Title, StringComparison.Ordinal)) return false;
            if (!(w.ClassName.StartsWith("Qt", StringComparison.Ordinal) && w.ClassName.EndsWith("QWindowIcon", StringComparison.Ordinal))) return false;
            if (w.Width < 250 || w.Width > 900 || w.Height < 250 || w.Height > 900) return false;
            double aspect = (double)w.Width / w.Height;
            return aspect > 0.85 && aspect < 1.25;
        }

        /// <summary>Title prefix of the second exit dialog BlueStacks shows ("Close Forge Masters": "Would you like to exit ...?"
        /// with Cancel and Close), seen live 2026-11-05 03:55 as a Qt672QWindow of about 525x252 with the panel in its top-left part.</summary>
        public const string ConfirmTitlePrefix = "Close ";

        /// <summary>True for the "Close &lt;instance&gt;" confirmation dialog of exactly this instance (the title must name it).</summary>
        public static bool LooksLikeConfirmDialog(TopLevelWindow w, string instanceDisplayName)
        {
            if (w == null || w.Title == null || w.ClassName == null || string.IsNullOrWhiteSpace(instanceDisplayName)) return false;
            if (!string.Equals(w.Title, ConfirmTitlePrefix + instanceDisplayName, StringComparison.Ordinal)) return false;
            if (!w.ClassName.StartsWith("Qt", StringComparison.Ordinal) || !(w.ClassName.EndsWith("QWindow", StringComparison.Ordinal) || w.ClassName.EndsWith("QWindowIcon", StringComparison.Ordinal))) return false;
            return w.Width >= 250 && w.Width <= 1400 && w.Height >= 120 && w.Height <= 900;
        }

        /// <summary>
        /// Picks the exit dialog of our instance: it must belong to one of the instance's own player processes, look like the exit
        /// dialog, and must not name another instance (the title may only carry something after the standard text).
        /// </summary>
        public static TopLevelWindow Find(IEnumerable<TopLevelWindow> windows, ICollection<int> ownPids, IEnumerable<string> otherInstanceNames)
        {
            return Find(windows, ownPids, otherInstanceNames, null);
        }

        /// <summary>As the overload without a name, and also accepts the "Close &lt;instance&gt;" confirmation dialog when its title
        /// names exactly <paramref name="instanceDisplayName"/>.</summary>
        public static TopLevelWindow Find(IEnumerable<TopLevelWindow> windows, ICollection<int> ownPids, IEnumerable<string> otherInstanceNames, string instanceDisplayName)
        {
            var others = (otherInstanceNames ?? new string[0]).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            foreach (var w in windows)
            {
                if (!ownPids.Contains(w.Pid)) continue;
                bool exit = LooksLikeExitDialog(w), confirm = LooksLikeConfirmDialog(w, instanceDisplayName);
                if (!exit && !confirm) continue;
                if (others.Any(n => w.Title.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                return w;
            }
            return null;
        }

        /// <summary>
        /// Finds the Close button of the "Close &lt;instance&gt;" confirmation dialog: a solid orange-red button with white text, and a
        /// solid white Cancel button of the same height on the same row to its left. Anything else gives no click point.
        /// </summary>
        public static bool TryFindConfirmCloseButton(Frame f, out int x, out int y)
        {
            x = y = 0;
            if (f == null || f.Width < 100 || f.Height < 60) return false;
            Rect close;
            if (!BiggestBlob(f, new Rect(0, 0, f.Width, f.Height), IsCloseColour, out close)) return false;
            int area = Count(f, close, IsCloseColour);
            if (close.Width < 30 || close.Height < 14 || close.Width < close.Height * 3 / 2 || area < close.Width * close.Height * 6 / 10) return false;
            // white text inside the orange button ("Close")
            if (Count(f, close, (r, g, b) => r > 220 && g > 220 && b > 220) < close.Width * close.Height / 40) return false;
            // the white Cancel button: same row, to the left, mostly white
            int rowTop = close.Y + close.Height / 4, rowH = Math.Max(1, close.Height / 2);
            int leftX = Math.Max(0, close.X - close.Width * 2);
            var left = new Rect(leftX, rowTop, Math.Max(1, close.X - 4 - leftX), rowH);
            if (left.Width < close.Width / 2) return false;
            int white = Count(f, left, (r, g, b) => r > 235 && g > 235 && b > 235);
            if (white < left.Width * left.Height / 3) return false;
            x = close.X + close.Width / 2;
            y = close.Y + close.Height / 2;
            return true;
        }

        delegate bool ColourTest(byte r, byte g, byte b);

        static int Count(Frame f, Rect r, ColourTest test)
        {
            int n = 0;
            for (int yy = Math.Max(0, r.Y); yy < Math.Min(f.Height, r.Y + r.Height); yy++)
                for (int xx = Math.Max(0, r.X); xx < Math.Min(f.Width, r.X + r.Width); xx++) { var p = f.Px(xx, yy); if (test(p.r, p.g, p.b)) n++; }
            return n;
        }

        static bool BiggestBlob(Frame f, Rect region, ColourTest test, out Rect blob)
        {
            blob = new Rect(0, 0, 0, 0);
            int w = region.Width, h = region.Height;
            var mask = new bool[w * h];
            for (int yy = 0; yy < h; yy++) for (int xx = 0; xx < w; xx++) { var p = f.Px(region.X + xx, region.Y + yy); mask[yy * w + xx] = test(p.r, p.g, p.b); }
            var seen = new bool[mask.Length];
            var stack = new Stack<int>();
            int best = 0;
            for (int start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || seen[start]) continue;
                int area = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                stack.Push(start); seen[start] = true;
                while (stack.Count > 0)
                {
                    int cur = stack.Pop(), cx = cur % w, cy = cur / w;
                    area++;
                    if (cx < minX) minX = cx; if (cx > maxX) maxX = cx; if (cy < minY) minY = cy; if (cy > maxY) maxY = cy;
                    if (cx > 0 && mask[cur - 1] && !seen[cur - 1]) { seen[cur - 1] = true; stack.Push(cur - 1); }
                    if (cx < w - 1 && mask[cur + 1] && !seen[cur + 1]) { seen[cur + 1] = true; stack.Push(cur + 1); }
                    if (cy > 0 && mask[cur - w] && !seen[cur - w]) { seen[cur - w] = true; stack.Push(cur - w); }
                    if (cy < h - 1 && mask[cur + w] && !seen[cur + w]) { seen[cur + w] = true; stack.Push(cur + w); }
                }
                if (area > best) { best = area; blob = new Rect(region.X + minX, region.Y + minY, maxX - minX + 1, maxY - minY + 1); }
            }
            return best > 0;
        }

        static bool IsCloseColour(byte r, byte g, byte b)
        {
            return Math.Abs(r - CloseR) <= ColourTolerance && Math.Abs(g - CloseG) <= ColourTolerance && Math.Abs(b - CloseB) <= ColourTolerance;
        }

        /// <summary>
        /// Finds the orange-red Close button by colour: the biggest orange-red blob in the lower part of the dialog (the ad rows are
        /// above, so they are never searched), wide, solid and big enough. Returns false when nothing looks like the button: the caller
        /// must then NOT click.
        /// </summary>
        public static bool TryFindCloseButton(Frame f, out int x, out int y)
        {
            x = y = 0;
            if (f == null || f.Width < 100 || f.Height < 100) return false;
            int top = f.Height * 70 / 100, left = f.Width * 35 / 100;
            int w = f.Width - left, h = f.Height - top;
            var mask = new bool[w * h];
            byte[] p = f.Bgra;
            for (int yy = 0; yy < h; yy++)
            {
                int i = ((top + yy) * f.Width + left) * 4;
                for (int xx = 0; xx < w; xx++, i += 4) mask[yy * w + xx] = IsCloseColour(p[i + 2], p[i + 1], p[i]);
            }
            // Biggest 4-connected blob.
            var seen = new bool[mask.Length];
            var stack = new Stack<int>();
            int bestArea = 0, bx0 = 0, by0 = 0, bx1 = 0, by1 = 0;
            for (int start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || seen[start]) continue;
                int area = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                stack.Push(start); seen[start] = true;
                while (stack.Count > 0)
                {
                    int cur = stack.Pop();
                    int cx = cur % w, cy = cur / w;
                    area++;
                    if (cx < minX) minX = cx; if (cx > maxX) maxX = cx; if (cy < minY) minY = cy; if (cy > maxY) maxY = cy;
                    if (cx > 0 && mask[cur - 1] && !seen[cur - 1]) { seen[cur - 1] = true; stack.Push(cur - 1); }
                    if (cx < w - 1 && mask[cur + 1] && !seen[cur + 1]) { seen[cur + 1] = true; stack.Push(cur + 1); }
                    if (cy > 0 && mask[cur - w] && !seen[cur - w]) { seen[cur - w] = true; stack.Push(cur - w); }
                    if (cy < h - 1 && mask[cur + w] && !seen[cur + w]) { seen[cur + w] = true; stack.Push(cur + w); }
                }
                if (area > bestArea) { bestArea = area; bx0 = minX; by0 = minY; bx1 = maxX; by1 = maxY; }
            }
            int bw = bx1 - bx0 + 1, bh = by1 - by0 + 1;
            if (bestArea < f.Width * f.Height / 125) return false;            // the real button is about 2.8% of the dialog
            if (bw < f.Width * 15 / 100 || bw < bh * 3 / 2) return false;    // wide, not a speck or a square icon
            if (bestArea < bw * bh * 6 / 10) return false;                    // solid (text inside the button is fine)
            x = left + bx0 + bw / 2;
            y = top + by0 + bh / 2;
            return true;
        }
    }

    /// <summary>
    /// Closes ONE BlueStacks instance politely (SCREENS.md "Closing and reopening", verified live 2026-11-05):
    /// CloseMainWindow, then find the same process' "BlueStacks Exit Window", locate its orange-red Close button by colour in a
    /// PrintWindow capture and post a click to it, then wait for the process to exit. Fallbacks: taskkill without /F after 20 s,
    /// /F only after <c>forceAfter</c> (60 s). Players are identified once, up front; other instances' processes are never touched.
    /// </summary>
    public sealed class InstanceCloser
    {
        public const int PollMs = 500;
        public const int MaxClicks = 3;
        public const int ClickRetrySeconds = 4;

        readonly IWindowOps ops;
        readonly IClock clock;
        readonly Action<int> sleep;

        public InstanceCloser(IWindowOps ops, IClock clock, Action<int> sleep)
        {
            if (ops == null) throw new ArgumentNullException("ops");
            this.ops = ops; this.clock = clock ?? SystemClock.Instance; this.sleep = sleep ?? (ms => System.Threading.Thread.Sleep(ms));
        }

        public CloseResult Close(BlueStacksInstanceInfo instance, IEnumerable<string> otherInstanceNames, TimeSpan forceAfter)
        {
            var result = new CloseResult();
            var players = ops.FindPlayers(instance);
            if (players == null || players.Count == 0) { result.Closed = true; result.Method = "already-closed"; result.Steps.Add("no player process for " + instance.Id); return result; }
            var pids = players.Select(p => p.Pid).ToList();
            var others = (otherInstanceNames ?? new string[0]).ToList();
            result.Steps.Add("players " + string.Join(",", pids));

            foreach (int pid in pids) ops.RequestClose(pid);
            result.Steps.Add("asked the window to close");

            DateTime start = clock.UtcNow, lastClick = DateTime.MinValue;
            TimeSpan politeWait = TimeSpan.FromSeconds(Math.Min(20, forceAfter.TotalSeconds));
            bool softKilled = false;
            while (true)
            {
                if (pids.All(ops.HasExited)) { Finish(result); return result; }
                TimeSpan elapsed = clock.UtcNow - start;

                if (elapsed >= forceAfter)
                {
                    foreach (int pid in pids.Where(p => !ops.HasExited(p))) ops.Kill(pid, true);
                    result.Steps.Add("taskkill /F after " + (int)elapsed.TotalSeconds + " s");
                    result.Method = "taskkill-force";
                    for (int i = 0; i < 20 && !pids.All(ops.HasExited); i++) sleep(PollMs);
                    result.Closed = pids.All(ops.HasExited);
                    return result;
                }
                if (!softKilled && elapsed >= politeWait)
                {
                    foreach (int pid in pids.Where(p => !ops.HasExited(p))) ops.Kill(pid, false);
                    result.Steps.Add("taskkill after " + (int)elapsed.TotalSeconds + " s");
                    result.Method = "taskkill";
                    softKilled = true;
                }
                if (!softKilled && result.Clicks < MaxClicks && (clock.UtcNow - lastClick).TotalSeconds >= ClickRetrySeconds)
                    TryClickClose(pids, others, instance.DisplayName, result, ref lastClick);
                sleep(PollMs);
            }
        }

        void Finish(CloseResult result)
        {
            result.Closed = true;
            if (result.Method == "failed") result.Method = result.Clicks > 0 ? "exit-dialog" : "window-close";
            result.Steps.Add("the instance exited");
        }

        void TryClickClose(List<int> pids, List<string> others, string displayName, CloseResult result, ref DateTime lastClick)
        {
            var windows = new List<TopLevelWindow>();
            foreach (int pid in pids)
            {
                IList<TopLevelWindow> list = null;
                try { list = ops.WindowsOf(pid); } catch (Exception) { }
                if (list != null) windows.AddRange(list);
            }
            TopLevelWindow dialog = ExitDialog.Find(windows, pids, others, displayName);
            if (dialog == null) return;   // not there yet (or only a window that names another instance: never clicked)
            Frame shot = null;
            try { shot = ops.CaptureClient(dialog.Handle); } catch (Exception) { }
            // First choice: press the dialog's own "Close" button through UI Automation (exactly one button of that name).
            var invoker = ops as IButtonInvoker;
            if (invoker != null)
            {
                string detail = null;
                bool pressed = false;
                try { pressed = invoker.InvokeButton(dialog.Handle, "Close", out detail); } catch (Exception ex) { detail = ex.GetType().Name + ": " + ex.Message; }
                if (pressed)
                {
                    result.Clicks++;
                    result.Steps.Add("pressed Close in '" + dialog.Title + "' (UI Automation)");
                    lastClick = clock.UtcNow;
                    return;
                }
                result.Steps.Add("UI Automation did not press Close (" + (detail ?? "?") + "); trying the colour click");
            }
            int x, y;
            bool confirm = ExitDialog.LooksLikeConfirmDialog(dialog, displayName);
            if (shot == null || !(confirm ? ExitDialog.TryFindConfirmCloseButton(shot, out x, out y) : ExitDialog.TryFindCloseButton(shot, out x, out y)))
            {
                result.Steps.Add("the exit dialog is up but no Close button was found by colour: not clicking");
                lastClick = clock.UtcNow;   // look again in a few seconds
                return;
            }
            if (ops.PostClick(dialog.Handle, x, y))
            {
                result.Clicks++;
                result.Steps.Add("posted a click on Close at " + x + "," + y);
            }
            lastClick = clock.UtcNow;
        }
    }
}
