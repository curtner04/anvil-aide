using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Teach
{
    /// <summary>
    /// Records a routine while the owner plays it once in BlueStacks (0.6.0). It only watches: touches come from adb's read-only <c>getevent</c>
    /// (<see cref="ITouchSource"/>) and frames from read-only captures; nothing is ever sent to the game while recording. Each touch keeps the frame
    /// captured just before the finger went down and one from about a second earlier (for steady anchors). The recording is saved after every touch.
    /// </summary>
    public sealed class TeachRecorder : IDisposable
    {
        public const int PauseBetweenCapturesMs = 120;
        public const int KeepFrames = 16;
        /// <summary>A frame counts as "before the touch" when it was finished at least this long before the finger went down.</summary>
        public const int BeforeMarginMs = 40;
        public const int EarlierMs = 900;

        readonly ITouchSource touches;
        readonly Func<Frame> capture;
        readonly TeachStore store;
        readonly IClock clock;
        readonly TeachRecording rec;
        readonly List<KeyValuePair<DateTime, Frame>> ring = new List<KeyValuePair<DateTime, Frame>>();
        readonly object gate = new object();
        Thread thread;
        volatile bool stopping;
        DateTime lastTouchUtc;
        string problem;
        bool stopped;

        TeachRecorder(string name, ITouchSource touches, Func<Frame> capture, TeachStore store, IClock clock)
        {
            this.touches = touches;
            this.capture = capture;
            this.store = store;
            this.clock = clock ?? SystemClock.Instance;
            rec = new TeachRecording { Name = (name ?? "").Trim(), Slug = TeachStore.Slugify(name, store.Slugs()), Started = TeachStore.Now(this.clock.UtcNow) };
            lastTouchUtc = this.clock.UtcNow;
        }

        /// <summary>Starts recording; null with <paramref name="failure"/> set when the touch screen cannot be read.</summary>
        public static TeachRecorder Start(string name, ITouchSource touches, Func<Frame> capture, TeachStore store, IClock clock, out string failure, bool background = true)
        {
            failure = null;
            if (string.IsNullOrWhiteSpace(name)) { failure = "Give the routine a name first."; touches?.Dispose(); return null; }
            if (touches == null) { failure = "Touches cannot be read from this connection."; return null; }
            string started;
            try { started = touches.Start(); }
            catch (Exception ex) { started = ex.Message; }
            if (started != null) { failure = started; touches.Dispose(); return null; }
            var r = new TeachRecorder(name, touches, capture, store, clock);
            store.SaveRecording(r.rec);
            if (background)
            {
                r.thread = new Thread(r.Loop) { IsBackground = true, Name = "Teach recorder", Priority = ThreadPriority.BelowNormal };
                r.thread.Start();
            }
            Log.Info("Teach: recording '" + r.rec.Name + "' (" + r.rec.Slug + "). Only watching: nothing is sent to the game.");
            return r;
        }

        public string Name { get { return rec.Name; } }
        public string Slug { get { return rec.Slug; } }
        public int TouchCount { get { lock (gate) return rec.Touches.Count; } }
        public string Problem { get { lock (gate) return problem; } }
        public DateTime StartedUtc { get { DateTime d; return DateTime.TryParse(rec.Started, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d) ? d : DateTime.MinValue; } }

        void Loop()
        {
            while (!stopping)
            {
                Tick();
                Thread.Sleep(PauseBetweenCapturesMs);
            }
        }

        /// <summary>One capture and one pass over the finished touches (the background loop calls it; tests call it directly).</summary>
        public void Tick()
        {
            try
            {
                Frame f = capture();
                if (f != null)
                    lock (gate)
                    {
                        ring.Add(new KeyValuePair<DateTime, Frame>(clock.UtcNow, f));
                        if (ring.Count > KeepFrames) ring.RemoveAt(0);
                    }
            }
            catch (Exception ex) { lock (gate) problem = "The game picture could not be captured: " + ex.Message; Thread.Sleep(400); }
            Drain();
        }

        void Drain()
        {
            List<Touch> list;
            try { list = touches.Take(); }
            catch (Exception ex) { lock (gate) problem = "Touches could not be read: " + ex.Message; return; }
            foreach (Touch t in list) Add(t);
        }

        void Add(Touch t)
        {
            lock (gate)
            {
                int n = rec.Touches.Count + 1;
                var touch = new RecordedTouch
                {
                    Kind = t.Kind, X = t.X, Y = t.Y, X2 = t.X2, Y2 = t.Y2, Ms = t.Ms,
                    GapMs = (int)Math.Max(0, Math.Min(int.MaxValue, (t.DownUtc - lastTouchUtc).TotalMilliseconds)),
                    Down = TeachStore.Now(t.DownUtc),
                };
                lastTouchUtc = t.UpUtc > t.DownUtc ? t.UpUtc : t.DownUtc;
                int before = -1;
                for (int i = ring.Count - 1; i >= 0; i--)
                    if (ring[i].Key <= t.DownUtc.AddMilliseconds(-BeforeMarginMs)) { before = i; break; }
                if (before >= 0)
                {
                    string stem = n.ToString("000", CultureInfo.InvariantCulture);
                    try
                    {
                        touch.Frame = stem + ".png";
                        store.SaveFrame(rec.Slug, touch.Frame, ring[before].Value);
                        DateTime want = ring[before].Key.AddMilliseconds(-EarlierMs);
                        int earlier = -1;
                        for (int i = before - 1; i >= 0; i--) if (ring[i].Key <= want) { earlier = i; break; }
                        if (earlier < 0 && before > 0) earlier = 0;
                        if (earlier >= 0)
                        {
                            touch.Earlier = stem + "-earlier.png";
                            store.SaveFrame(rec.Slug, touch.Earlier, ring[earlier].Value);
                        }
                    }
                    catch (Exception ex) { problem = "A picture could not be saved: " + ex.Message; }
                }
                rec.Touches.Add(touch);
                try { store.SaveRecording(rec); }
                catch (Exception ex) { problem = "The recording could not be saved: " + ex.Message; }
            }
        }

        /// <summary>Stops watching and saves the recording (safe to call twice).</summary>
        public TeachRecording Stop()
        {
            stopping = true;
            Thread t = thread;
            if (t != null && t != Thread.CurrentThread) t.Join(5000);
            lock (gate)
            {
                if (stopped) return rec;
                stopped = true;
            }
            Thread.Sleep(0);
            Drain();
            try { touches.Dispose(); } catch (Exception) { }
            lock (gate)
            {
                rec.Stopped = TeachStore.Now(clock.UtcNow);
                store.SaveRecording(rec);
            }
            Log.Info("Teach: recording '" + rec.Name + "' stopped with " + rec.Touches.Count + " touch" + (rec.Touches.Count == 1 ? "" : "es") + ".");
            return rec;
        }

        public void Dispose() { Stop(); }
    }
}
