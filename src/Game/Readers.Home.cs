using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    public static partial class Readers
    {
        /// <summary>The power figure on Home's name plate ("339m", orange, under the player name).</summary>
        public static readonly Rect HomePowerRect = new Rect(190, 68, 160, 44);

        /// <summary>
        /// Reads the power under the player's name on Home ("339m" = 339e6), or null when it cannot be read. It changes when gear changes,
        /// so the engine uses it to notice that "My stats" are out of date. The caller must have classified the frame as Home.
        /// </summary>
        public static double? HomePower(Frame frame, IOcr ocr)
        {
            if (frame == null || ocr == null) return null;
            Frame f = frame.Width == 1080 && frame.Height == 1920 ? frame : null;
            if (f == null && !frame.TryNormalise(out f)) return null;
            foreach (Attempt a in new[] { Attempt.Orange3, Attempt.Plain2, Attempt.Plain3 })
            {
                foreach (OcrLine l in Rd.Lines(ocr, f, HomePowerRect, a))
                {
                    double p;
                    if (Regex.IsMatch(l.Text, @"^\W*\d[\d.,]*\s?[kmbtq]\W*$", RegexOptions.IgnoreCase) && TextUtil.TryFindAmount(l.Text, out p) && p > 0) return p;
                }
            }
            return null;
        }

        /// <summary>The crown balance in the top bar ("3.52k", "14.2k", "1.1m"): white digits with a dark outline on a dark pill, right of the gold crown.</summary>
        public static readonly Rect HomeCrownsRect = new Rect(722, 52, 115, 46);

        /// <summary>
        /// Reads the crown balance in the top bar (it shows on Home with or without a popup, and behind the Auto Forge run). Five readings are voted
        /// (<see cref="VoteShownAmount"/>): a value needs two agreeing readings and no rival. The balance is printed with three digits at most, so
        /// it is only exact to its unit: <see cref="CrownsInfo.CrownsLow"/> is one printed unit less ("14.2k" can mean 14,200 to 14,299; the low end
        /// is what a price is compared with). Null fields and confidence 0 when it could not be read.
        /// </summary>
        public static CrownsInfo HomeCrowns(Frame frame, IOcr ocr)
        {
            var info = new CrownsInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (ocr == null) { info.Note("no text recognition available"); return info; }
            ShownAmountReading r = ReadShownAmount(f, ocr, HomeCrownsRect);
            if (!r.Read) { info.Note("the crown balance in the top bar was not read" + r.WhyNot); return info; }
            info.Crowns = r.Value; info.CrownsLow = Math.Max(0, r.Value - r.Step); info.UnitRead = r.UnitRead; info.Text = r.Text; info.Confidence = 1;
            return info;
        }

        /// <summary>The "Forge Level N" button on Home (with its notification dot) and the strip under it where the upgrade timer is printed.</summary>
        public static readonly Rect HomeForgeButton = new Rect(655, 1495, 185, 108);
        public static readonly Rect HomeForgeTimer = new Rect(690, 1603, 130, 37);
        static readonly Rect HomeForgeDot = new Rect(800, 1486, 52, 42);

        /// <summary>
        /// Reads Home's forge button: the forge level ("Forge Level 19"), the timer printed under it while an upgrade runs ("22h 16m") and
        /// the red notification dot. The caller must know the frame is Home. A timer that is printed but not readable is reported as such
        /// (<see cref="HomeForgeInfo.TimerUnreadable"/>), never as "no timer".
        /// </summary>
        public static HomeForgeInfo HomeForge(Frame frame, IOcr ocr)
        {
            var info = new HomeForgeInfo();
            Frame f = Prep(frame, info);
            if (f == null) return info;
            if (ocr == null) { info.Note("no text recognition available"); info.Confidence = 0; return info; }

            // level
            var level = new Regex(@"L\s*e\s*v\s*e\s*[l1I|]\s*(\d{1,3})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (Attempt a in new[] { Attempt.White2, Attempt.Plain2, Attempt.White3, Attempt.Plain3 })
            {
                Match m = level.Match(Rd.Text(ocr, f, HomeForgeButton, a));
                int n;
                if (m.Success && int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n) && n >= 1) { info.Level = n; break; }
            }
            if (!info.Level.HasValue) info.Note("the forge level was not read");

            // timer under the button: dark digits on the light panel
            int ink = Px.Count(f, HomeForgeTimer, (r, g, b) => r < 90 && g < 90 && b < 90);
            if (ink >= 60)
            {
                // Every attempt is read: one slip of h for d ("22h 16m" as "22d 16m") must not decide a weeks-long wait. Agreeing readings win;
                // on disagreement the SHORTEST wins (waking early only costs one look at the panel).
                var readings = new List<KeyValuePair<TimeSpan, string>>();
                foreach (Attempt a in new[] { Attempt.Plain2, Attempt.Plain3, Attempt.Invert2 })
                {
                    string text = Rd.Text(ocr, f, HomeForgeTimer, a);
                    TimeSpan t;
                    if (TryTimerText(text, out t)) readings.Add(new KeyValuePair<TimeSpan, string>(t, text));
                    else if (info.TimerText == null && text.Length > 0) info.TimerText = text;
                }
                if (readings.Count > 0)
                {
                    var groups = readings.GroupBy(r => r.Key).Select(grp => new { Time = grp.Key, Count = grp.Count(), Text = grp.First().Value }).ToList();
                    int top = groups.Max(grp => grp.Count);
                    var leaders = groups.Where(grp => grp.Count == top).ToList();
                    var pick = top >= 2 && leaders.Count == 1 ? leaders[0] : groups.OrderBy(grp => grp.Time).First();
                    info.Timer = pick.Time; info.TimerText = pick.Text;
                    if (groups.Count > 1) info.Note("the timer under the forge button was read differently by different attempts (" + string.Join(", ", groups.Select(grp => grp.Time + " x" + grp.Count)) + "); " + (top >= 2 && leaders.Count == 1 ? "the agreeing readings win" : "the shortest wins"));
                }
                if (!info.Timer.HasValue) { info.TimerUnreadable = true; info.Note("something is printed under the forge button but it is not a readable timer ('" + info.TimerText + "')"); }
            }

            info.Marker = Px.Count(f, HomeForgeDot, Px.StrongRed) >= 120;
            info.Confidence = info.Level.HasValue ? (info.TimerUnreadable ? 0.6 : 1) : 0.3;
            return info;
        }
    }
}
