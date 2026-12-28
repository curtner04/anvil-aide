using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>
    /// The rally icon on Home (live 2026-12-03, research\live-w49\rally\01-home-rally.png): a grey trio of people with a white figure in front, an orange
    /// lightning bolt at its bottom left, a red notification dot at its top right and a countdown under it. It sits in Home's left column of event icons
    /// (under the tech-race icon on the capture), but the column's content changes, so it is looked for anywhere in that column by its red dot and the
    /// people under the dot. The offline-reward hammer lower down has a red dot too; its grey head and orange handle have almost no white, so it never passes.
    /// </summary>
    public sealed class RallyIconInfo
    {
        /// <summary>The icon with its red dot was found: something waits on the Rallies list (a rally to join, a reward, a finished rally).</summary>
        public bool Found;
        /// <summary>The red dot's box.</summary>
        public Rect Dot;
        /// <summary>The people under the dot (the tap goes to their middle).</summary>
        public Rect Body;
        public int TapX, TapY;
        /// <summary>Pixel counts in <see cref="Body"/>, for the log and the tests.</summary>
        public int White, Grey, Orange;

        public override string ToString()
        {
            return Found ? "rally icon at " + TapX + "," + TapY + " (dot " + Dot + ", white " + White + ", grey " + Grey + ", orange " + Orange + ")" : "no rally icon";
        }
    }

    /// <summary>What a button on the Rallies list is, by its colour and its word.</summary>
    public enum RallyButtonKind
    {
        /// <summary>A blue button whose word could not be read (or no OCR): never pressed.</summary>
        Unknown,
        /// <summary>The top right "Collect All" (only while rewards wait).</summary>
        CollectAll,
        /// <summary>"Collect" on a grey reward row ("X completed a Level 26 Mission / Support: you").</summary>
        Collect,
        /// <summary>"Dismiss" on a finished rally's card (Success! or a failure).</summary>
        Dismiss,
        /// <summary>"Join" on an open rally's card ("Rallying... 17s").</summary>
        Join,
        /// <summary>The red "Leave": this player is in that rally. Never pressed; only one rally can be joined at a time.</summary>
        Leave
    }

    public sealed class RallyButton
    {
        public RallyButtonKind Kind;
        /// <summary>The button's face (its coloured pixels, the dark shadow under it left out).</summary>
        public Rect Rect;
        public bool Red;
        /// <summary>For a card's button: the time left on its "Rallying... 2m 46s" line, when read.</summary>
        public TimeSpan? Timer;
        /// <summary>The word OCR read on the button (letters only, lower case).</summary>
        public string Word = "";

        public override string ToString()
        {
            return Kind + " " + Rect + (Timer.HasValue ? " (" + Timer.Value.TotalSeconds + " s left)" : "");
        }
    }

    /// <summary>The Rallies list as read from one frame.</summary>
    public sealed class RalliesInfo
    {
        /// <summary>Every button found, top to bottom (Collect All first when it shows).</summary>
        public List<RallyButton> Buttons = new List<RallyButton>();

        public RallyButton CollectAll { get { return Buttons.FirstOrDefault(b => b.Kind == RallyButtonKind.CollectAll); } }
        public IEnumerable<RallyButton> Of(RallyButtonKind kind) { return Buttons.Where(b => b.Kind == kind); }
        /// <summary>A red Leave shows: this player is in a rally already, so nothing is joined.</summary>
        public bool Joined { get { return Buttons.Any(b => b.Kind == RallyButtonKind.Leave); } }
        /// <summary>The open rally to join: the one with the least time left (the owner, 2026-12-03: "prefer ones with lower timers"); unread timers come last.</summary>
        public RallyButton BestJoin
        {
            get { return Of(RallyButtonKind.Join).OrderBy(b => b.Timer.HasValue ? 0 : 1).ThenBy(b => b.Timer ?? TimeSpan.Zero).ThenBy(b => b.Rect.Y).FirstOrDefault(); }
        }

        public override string ToString()
        {
            return Buttons.Count == 0 ? "an empty Rallies list" : string.Join(", ", Buttons.Select(b => b.ToString()));
        }
    }

    public static partial class Readers
    {
        /// <summary>Where Home's left column of event icons is looked for a rally icon's red dot.</summary>
        public static readonly Rect RallyIconSearch = Rect.FromEdges(0, 250, 300, 940);
        /// <summary>The column of the Rallies list's card and reward buttons (live: x 760..930).</summary>
        public static readonly Rect RallyButtonColumn = Rect.FromEdges(740, 120, 960, 1440);
        /// <summary>Where Collect All sits (live: x 853..1056, y 45..89, its red dot at the top right corner).</summary>
        public static readonly Rect RallyCollectAllArea = Rect.FromEdges(830, 20, 1075, 115);

        static bool RallyWhite(byte r, byte g, byte b) { return r > 225 && g > 225 && b > 225; }
        static bool RallyGrey(byte r, byte g, byte b) { return Math.Abs(r - g) < 12 && Math.Abs(g - b) < 14 && r > 120 && r < 215; }
        static bool RallyOrange(byte r, byte g, byte b) { return r > 220 && g > 110 && g < 200 && b < 70; }

        /// <summary>
        /// Finds the rally icon with its red dot on a Home frame (pixels only). The dot is a round blob of strong red, 15 to 34 px across; under it and to its
        /// left (the people) there must be at least 500 white, 300 grey and 30 orange pixels (live: 1311, 984 and 126; the offline hammer's dot: 32 white).
        /// </summary>
        public static RallyIconInfo HomeRallyIcon(Frame f)
        {
            var info = new RallyIconInfo();
            if (f == null || !f.IsReference) return info;
            foreach (Rect dot in RedBlobs(f, RallyIconSearch, 120, 900))
            {
                if (dot.Width < 15 || dot.Width > 34 || dot.Height < 15 || dot.Height > 34) continue;
                Rect body = Rect.FromEdges(Math.Max(0, dot.CenterX - 90), dot.CenterY + 5, Math.Max(1, dot.CenterX - 5), Math.Min(f.Height, dot.CenterY + 90));
                if (body.Width < 40) continue;
                int white = Px.Count(f, body, RallyWhite), grey = Px.Count(f, body, RallyGrey), orange = Px.Count(f, body, RallyOrange);
                if (white < 500 || grey < 300 || orange < 30) continue;
                info.Found = true; info.Dot = dot; info.Body = body; info.White = white; info.Grey = grey; info.Orange = orange;
                info.TapX = dot.CenterX - 40; info.TapY = dot.CenterY + 45;
                return info;
            }
            return info;
        }

        /// <summary>Connected blobs of strong red in <paramref name="area"/> with <paramref name="minPixels"/>..<paramref name="maxPixels"/> pixels, top to bottom.</summary>
        static List<Rect> RedBlobs(Frame f, Rect area, int minPixels, int maxPixels)
        {
            var found = new List<Rect>();
            Rect a = area.Intersect(f.Bounds);
            if (a.IsEmpty) return found;
            var seen = new bool[a.Width * a.Height];
            var stack = new Stack<int>();
            for (int y = a.Y; y < a.Bottom; y++)
                for (int x = a.X; x < a.Right; x++)
                {
                    int k = (y - a.Y) * a.Width + (x - a.X);
                    if (seen[k] || !StrongRedAt(f, x, y)) continue;
                    seen[k] = true; stack.Push(k);
                    int n = 0, x0 = x, x1 = x, y0 = y, y1 = y;
                    while (stack.Count > 0)
                    {
                        int q = stack.Pop();
                        int qx = a.X + q % a.Width, qy = a.Y + q / a.Width;
                        n++;
                        if (qx < x0) x0 = qx; if (qx > x1) x1 = qx; if (qy < y0) y0 = qy; if (qy > y1) y1 = qy;
                        if (n > maxPixels * 4) continue;   // a big red area (a banner): keep counting cheaply, it is dropped below
                        for (int d = 0; d < 4; d++)
                        {
                            int nx = qx + (d == 0 ? 1 : d == 1 ? -1 : 0), ny = qy + (d == 2 ? 1 : d == 3 ? -1 : 0);
                            if (nx < a.X || ny < a.Y || nx >= a.Right || ny >= a.Bottom) continue;
                            int nk = (ny - a.Y) * a.Width + (nx - a.X);
                            if (seen[nk] || !StrongRedAt(f, nx, ny)) continue;
                            seen[nk] = true; stack.Push(nk);
                        }
                    }
                    if (n >= minPixels && n <= maxPixels) found.Add(Rect.FromEdges(x0, y0, x1 + 1, y1 + 1));
                }
            return found;
        }

        static bool StrongRedAt(Frame f, int x, int y)
        {
            int i = (y * f.Width + x) * 4;
            byte b = f.Bgra[i], g = f.Bgra[i + 1], r = f.Bgra[i + 2];
            return Px.StrongRed(r, g, b);
        }

        // ================================================================ the Rallies list

        /// <summary>
        /// The coloured button faces in <see cref="RallyButtonColumn"/> (pixels only): rows where at least 40% of x 770..925 is bright blue (or strong red),
        /// joined across the white word in the middle (gaps up to 30 px), 50 to 130 px tall and 130 to 210 px wide. The small blue info "i" of a card's header
        /// and the replay icon above a finished rally are far too narrow to count.
        /// </summary>
        public static List<RallyButton> RallyButtonFaces(Frame f)
        {
            var faces = new List<RallyButton>();
            if (f == null || !f.IsReference) return faces;
            foreach (bool red in new[] { false, true })
            {
                PxTest test = red ? (PxTest)Px.StrongRed : Px.BrightBlue;
                int start = -1, last = -1;
                for (int y = RallyButtonColumn.Y; y <= RallyButtonColumn.Bottom; y++)
                {
                    bool row = y < RallyButtonColumn.Bottom && Px.Fraction(f, new Rect(770, y, 155, 1), test) >= 0.4;
                    if (row) { if (start < 0) start = y; last = y; continue; }
                    if (start >= 0 && (y - last > 30 || y == RallyButtonColumn.Bottom))
                    {
                        AddFace(f, faces, test, red, start, last + 1);
                        start = -1;
                    }
                }
            }
            return faces.OrderBy(b => b.Rect.Y).ToList();
        }

        static void AddFace(Frame f, List<RallyButton> faces, PxTest test, bool red, int top, int bottom)
        {
            int h = bottom - top;
            if (h < 50 || h > 130) return;
            int left = -1, right = -1;
            for (int x = RallyButtonColumn.X; x < RallyButtonColumn.Right; x++)
            {
                if (Px.Fraction(f, new Rect(x, top, 1, h), test) < 0.3) continue;
                if (left < 0) left = x;
                right = x + 1;
            }
            if (left < 0 || right - left < 130 || right - left > 210) return;
            faces.Add(new RallyButton { Rect = Rect.FromEdges(left, top, right, bottom), Red = red, Kind = red ? RallyButtonKind.Leave : RallyButtonKind.Unknown });
        }

        /// <summary>
        /// The blue Collect All face, when it shows (pixels only). Its big white words fill the middle rows (live: 10% blue there), so the face is found by
        /// its solid blue top and bottom edges: rows of x 870..1040 at least 80% blue, 30 to 70 px apart, and 160 to 240 px wide along the top edge.
        /// </summary>
        public static Rect? RallyCollectAllFace(Frame f)
        {
            if (f == null || !f.IsReference) return null;
            int top = -1, bottom = -1, left = -1, right = -1;
            for (int y = RallyCollectAllArea.Y; y < RallyCollectAllArea.Bottom; y++)
                if (Px.Fraction(f, new Rect(870, y, 170, 1), Px.BrightBlue) >= 0.8) { if (top < 0) top = y; bottom = y + 1; }
            if (top < 0 || bottom - top < 30 || bottom - top > 70) return null;
            if (Px.Fraction(f, new Rect(870, top, 170, 4), Px.BrightBlue) < 0.8 || Px.Fraction(f, new Rect(870, bottom - 4, 170, 4), Px.BrightBlue) < 0.8) return null;
            for (int x = RallyCollectAllArea.X; x < RallyCollectAllArea.Right; x++)
                if (Px.Fraction(f, new Rect(x, top, 1, 4), Px.BrightBlue) >= 0.5) { if (left < 0) left = x; right = x + 1; }
            if (left < 0 || right - left < 160 || right - left > 240) return null;
            return Rect.FromEdges(left, top, right, bottom);
        }

        /// <summary>The words the Rallies buttons carry (letters only, lower case).</summary>
        static readonly KeyValuePair<string, RallyButtonKind>[] RallyWords =
        {
            new KeyValuePair<string, RallyButtonKind>("collect", RallyButtonKind.Collect),
            new KeyValuePair<string, RallyButtonKind>("dismiss", RallyButtonKind.Dismiss),
            new KeyValuePair<string, RallyButtonKind>("join", RallyButtonKind.Join),
        };

        /// <summary>The word on a blue button (letters only, lower case), read white-on-dark and as it is; empty when nothing reads.</summary>
        public static string RallyButtonWord(Frame f, IOcr ocr, Rect face)
        {
            if (ocr == null) return "";
            var facts = new FrameFacts(f, ocr);
            Rect r = Rect.FromEdges(face.X + 8, face.Y + 4, face.Right - 8, face.Bottom - 4);
            foreach (OcrPreprocess pre in new[] { OcrPreprocess.WhiteTextOnDark, OcrPreprocess.None })
                foreach (int up in new[] { 2, 3 })
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (char ch in facts.Text(r, up, pre) ?? "") if (char.IsLetter(ch)) sb.Append(char.ToLowerInvariant(ch));
                    if (sb.Length > 0) return sb.ToString();
                }
            return "";
        }

        /// <summary>What a blue button's word says: Collect, Dismiss or Join when the whole word matches (one slip allowed), otherwise Unknown.</summary>
        public static RallyButtonKind RallyKindOf(string word)
        {
            if (string.IsNullOrEmpty(word)) return RallyButtonKind.Unknown;
            foreach (var w in RallyWords)
                if (word.Length <= w.Key.Length + 2 && Fuzzy.Whole(word, w.Key) <= (w.Key.Length <= 4 ? 0 : 1)) return w.Value;
            return RallyButtonKind.Unknown;
        }

        /// <summary>"Collect All" (one slip allowed over the whole "collectall").</summary>
        public static bool ReadsCollectAll(string word)
        {
            return !string.IsNullOrEmpty(word) && word.Length <= 12 && Fuzzy.Whole(word, "collectall") <= 1;
        }

        /// <summary>"Collect Rewards" on a finished mission's card (one slip allowed over the whole "collectrewards").</summary>
        public static bool ReadsCollectRewards(string word)
        {
            return !string.IsNullOrEmpty(word) && word.Length <= 16 && Fuzzy.Whole(word, "collectrewards") <= 1;
        }

        /// <summary>"Rally" on a mission's card (one slip allowed): it starts a rally for that mission.</summary>
        public static bool ReadsRally(string word)
        {
            return !string.IsNullOrEmpty(word) && word.Length <= 6 && Fuzzy.Whole(word, "rally") <= 1;
        }

        /// <summary>A mission card's button is 82 px tall (live 2026-12-25 and 12-27); a lower face is cut off by the list's end or by something drawn over it.</summary>
        public const int MissionButtonMinHeight = 70;

        /// <summary>
        /// The clan page's Missions tab is selected and its Missions | Rallies switch is on Missions. <see cref="ScreenId.ClanOtherTab"/> alone does not say so: it
        /// is also the War tab without a war, and any clan page whose tab bar cannot be read.
        /// </summary>
        public static bool MissionsList(FrameFacts f)
        {
            return f.Has(Layout.ClanTabBands[Layout.ClanMissionsTabIndex], Px.BrightBlue, 0.75)
                && f.Has(Layout.RalliesSwitchOff, Px.BrightBlue, 0.5) && f.Has(Layout.RalliesSwitchOn, Px.NearBlack, 0.5);
        }

        /// <summary>
        /// Null when (<paramref name="x"/>, <paramref name="y"/>) is on a blue button of the clan page's Missions tab that a person may press: Collect Rewards of a
        /// finished mission (0.6.27) or Rally, which starts a mission (0.6.30). Otherwise why not. The buttons move with the cards, so the face is found on this very
        /// frame and its word decides. Only <see cref="SafeInput.TapManual"/> asks this: no task presses either button.
        /// </summary>
        public static string MissionTapProblem(FrameFacts f, int x, int y)
        {
            if (f == null || f.Frame == null) return "no frame";
            if (f.Ocr == null) return "no text recognition available to read the button";
            if (!MissionsList(f)) return "the Missions list is not showing";
            RallyButton b = RallyButtonFaces(f.Frame).FirstOrDefault(q => !q.Red && q.Rect.Height >= MissionButtonMinHeight && q.Rect.Contains(x, y));
            if (b == null) return "no whole blue button there";
            string word = RallyButtonWord(f.Frame, f.Ocr, b.Rect);
            return ReadsCollectRewards(word) || ReadsRally(word) ? null : "the button does not read Rally or Collect Rewards (read '" + word + "')";
        }

        /// <summary>
        /// The "Rallying... 2m 46s" line of the card whose button is <paramref name="face"/>: it is on the card's green band, right aligned, about 156..120 px
        /// above the button's top (live: button top 412, the line's ink y 256..292).
        /// </summary>
        public static Rect RallyTimerLine(Rect face) { return Rect.FromEdges(560, Math.Max(0, face.Y - 172), 945, Math.Max(1, face.Y - 104)); }

        /// <summary>The time left on a card's "Rallying..." line, or null.</summary>
        public static TimeSpan? RallyTimer(Frame f, IOcr ocr, Rect face)
        {
            if (ocr == null) return null;
            var facts = new FrameFacts(f, ocr);
            Rect line = RallyTimerLine(face);
            foreach (OcrPreprocess pre in new[] { OcrPreprocess.WhiteTextOnDark, OcrPreprocess.None })
            {
                string text = facts.Text(line, 2, pre) ?? "";
                int at = text.IndexOf("ing", StringComparison.OrdinalIgnoreCase);
                string tail = text;
                if (at >= 0) tail = text.Substring(at + 3);
                tail = tail.Replace("...", " ").Replace("..", " ").Replace("…", " ").Trim(' ', '.', ':');
                TimeSpan d;
                if (TextUtil.TryFindDuration(tail, out d) && d > TimeSpan.Zero && d < TimeSpan.FromHours(2)) return d;
            }
            return null;
        }

        /// <summary>
        /// Reads the Rallies list: Collect All, then every card and reward button top to bottom with its kind (by its colour and word) and, for Join and
        /// Leave, the time left on its card. A blue button whose word is not Collect, Dismiss or Join stays <see cref="RallyButtonKind.Unknown"/>.
        /// </summary>
        public static RalliesInfo Rallies(Frame f, IOcr ocr)
        {
            var info = new RalliesInfo();
            if (f == null || !f.IsReference) return info;
            Rect? all = RallyCollectAllFace(f);
            if (all.HasValue)
            {
                string word = RallyButtonWord(f, ocr, all.Value);
                info.Buttons.Add(new RallyButton { Rect = all.Value, Word = word, Kind = ReadsCollectAll(word) ? RallyButtonKind.CollectAll : RallyButtonKind.Unknown });
            }
            foreach (RallyButton b in RallyButtonFaces(f))
            {
                if (!b.Red)
                {
                    b.Word = RallyButtonWord(f, ocr, b.Rect);
                    b.Kind = RallyKindOf(b.Word);
                }
                if (b.Kind == RallyButtonKind.Join || b.Kind == RallyButtonKind.Leave) b.Timer = RallyTimer(f, ocr, b.Rect);
                info.Buttons.Add(b);
            }
            return info;
        }

        /// <summary>
        /// Null when a blue <paramref name="kind"/> button is on this frame at <paramref name="face"/> (its face found again within 14 px, reading its word),
        /// otherwise why not. The check behind every Rallies tap.
        /// </summary>
        public static string RallyButtonProblem(FrameFacts f, Rect face, RallyButtonKind kind)
        {
            if (f == null || f.Frame == null) return "no frame";
            if (f.Ocr == null) return "no text recognition available to read the button";
            if (kind == RallyButtonKind.CollectAll)
            {
                Rect? all = RallyCollectAllFace(f.Frame);
                if (!all.HasValue || Math.Abs(all.Value.X - face.X) > 14 || Math.Abs(all.Value.Y - face.Y) > 14) return "the blue Collect All button is not at " + face;
                string w = RallyButtonWord(f.Frame, f.Ocr, all.Value);
                return ReadsCollectAll(w) ? null : "the button at " + face + " does not read Collect All (read '" + w + "')";
            }
            if (kind != RallyButtonKind.Collect && kind != RallyButtonKind.Dismiss && kind != RallyButtonKind.Join) return kind + " is never pressed";
            RallyButton b = RallyButtonFaces(f.Frame).FirstOrDefault(x => !x.Red && Math.Abs(x.Rect.Y - face.Y) <= 14 && Math.Abs(x.Rect.X - face.X) <= 14);
            if (b == null) return "no blue button at " + face;
            string word = RallyButtonWord(f.Frame, f.Ocr, b.Rect);
            return RallyKindOf(word) == kind ? null : "the button at " + face + " does not read " + kind + " (read '" + word + "')";
        }
    }
}
