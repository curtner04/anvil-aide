using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Teach
{
    /// <summary>
    /// A popup the owner taught with "Teach this screen" (0.6.0): a screen Anvil Aide does not know, recognised by two or three steady pictures, with ONE
    /// close button he picked. Only <see cref="SafeInput.TapTaughtClose"/> taps it, only while the fresh frame is still unrecognised and every picture
    /// matches; nothing else on it is ever tapped (AGENTS.md, the third exception).
    /// </summary>
    public sealed class TaughtScreen
    {
        public int Version = 1;
        public string Name = "";
        public string Slug = "";
        public string Created = "";
        public List<TaughtPicture> Anchors = new List<TaughtPicture>();
        /// <summary>The close button's picture and the point the owner picked.</summary>
        public TaughtPicture Close;
        public int CloseX, CloseY;
        /// <summary>The example frame's file name (in the screens folder), for the Teach tab.</summary>
        public string Example = "";
        public int Closed;
        public string LastClosed = "";

        /// <summary>Null when the frame shows this screen (every anchor and the close button match), else why not.</summary>
        public string Mismatch(Frame f)
        {
            string why = Pictures.MatchAll(f, Anchors);
            if (why != null) return why;
            PictureMatch m = Pictures.Match(f, Close);
            return m.Found ? null : "the close button: " + m.Why;
        }
    }

    /// <summary>One touch made while recording, with the frame from just before it.</summary>
    public sealed class RecordedTouch
    {
        /// <summary>"tap", "swipe" or "hold" (a long press, never taught).</summary>
        public string Kind = "tap";
        public int X, Y, X2, Y2, Ms;
        /// <summary>Milliseconds since the previous touch (or since Record was pressed).</summary>
        public int GapMs;
        public string Down = "";
        /// <summary>The frame captured just before the finger went down (file name in frames\), and one from about a second earlier.</summary>
        public string Frame = "", Earlier = "";
    }

    public sealed class TeachRecording
    {
        public int Version = 1;
        public string Name = "";
        public string Slug = "";
        public string Started = "";
        public string Stopped = "";
        public List<RecordedTouch> Touches = new List<RecordedTouch>();
    }

    /// <summary>One step of a taught routine.</summary>
    public sealed class TaughtStep
    {
        public bool Enabled = true;
        /// <summary>"tap" or "swipe".</summary>
        public string Kind = "tap";
        /// <summary>The <see cref="ScreenId"/> name of the screen it was recorded on ("Unknown" for a screen Anvil Aide does not know).</summary>
        public string Screen = "Unknown";
        /// <summary>A catalog target name when the tap landed on a button Anvil Aide already knows (it is then tapped by the catalog's own checks).</summary>
        public string Target = "";
        public int X, Y, X2, Y2, Ms;
        public int GapMs;
        /// <summary>The picture under the finger (taps).</summary>
        public TaughtPicture Verify;
        /// <summary>Pictures that name an unknown screen.</summary>
        public List<TaughtPicture> Anchors = new List<TaughtPicture>();
        /// <summary>"" for an ordinary step; "open-shop", "shop-scroll" or "shop-token" for the Shop carve-out (AGENTS.md).</summary>
        public string Carve = "";
        public string Frame = "";
        public string Summary = "";

        public ScreenId ScreenIdValue { get { ScreenId id; return Enum.TryParse(Screen, out id) ? id : ScreenId.Unknown; } }
    }

    /// <summary>A routine taught by showing. Status goes draft, rehearsed, approved; any edit sends it back to draft.</summary>
    public sealed class TaughtRoutine
    {
        public const string Draft = "draft", Rehearsed = "rehearsed", ApprovedStatus = "approved";
        public int Version = 1;
        public string Name = "";
        public string Slug = "";
        public string Created = "";
        public string Status = Draft;
        /// <summary>When it was last rehearsed or approved, and the outcome of the last rehearsal or run.</summary>
        public string Checked = "";
        public string LastResult = "";
        public string LastRun = "";
        public List<TaughtStep> Steps = new List<TaughtStep>();
        /// <summary>Touches left out of the draft, each with its reason.</summary>
        public List<string> Removed = new List<string>();

        public bool Approved { get { return Status == ApprovedStatus; } }
        public int EnabledSteps { get { return Steps.Count(s => s.Enabled); } }

        /// <summary>Any edit (a step switched, reordered, renamed steps) un-approves the routine (AGENTS.md: "Editing a routine un-approves it").</summary>
        public void Changed() { Status = Draft; Checked = ""; }
    }

    /// <summary>
    /// The files of Teach (0.6.0) under <c>data\taught</c>: one folder per routine (routine.json, recording.json, frames\), the run order
    /// (order.json) and the taught screens (screens\screens.json with their example frames). Export / import carries the whole data folder.
    /// </summary>
    public sealed class TeachStore
    {
        public readonly string Root;

        public TeachStore(string root = null)
        {
            Root = root ?? DefaultRoot;
        }

        public static string DefaultRoot { get { return Path.Combine(Paths.Data, "taught"); } }
        public string ScreensFolder { get { return Path.Combine(Root, "screens"); } }
        string ScreensFile { get { return Path.Combine(ScreensFolder, "screens.json"); } }
        string OrderFile { get { return Path.Combine(Root, "order.json"); } }

        public string Folder(string slug) { return Path.Combine(Root, Safe(slug)); }
        public string FramesFolder(string slug) { return Path.Combine(Folder(slug), "frames"); }
        public string FramePath(string slug, string file) { return string.IsNullOrEmpty(file) ? null : Path.Combine(FramesFolder(slug), Path.GetFileName(file)); }

        static string Safe(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug) || slug.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || slug.StartsWith(".", StringComparison.Ordinal) || slug.StartsWith("_", StringComparison.Ordinal) || slug == "screens")
                throw new ArgumentException("not a routine name: " + slug);
            return slug;
        }

        public static string Now(DateTime utc) { return utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); }

        /// <summary>A file-name-safe id from a name ("Shop tokens" -> "shop-tokens"), made unique among existing ones.</summary>
        public static string Slugify(string name, IEnumerable<string> taken)
        {
            var sb = new StringBuilder();
            foreach (char ch in (name ?? "").Trim().ToLowerInvariant())
            {
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')) sb.Append(ch);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            string slug = sb.ToString().Trim('-');
            if (slug.Length > 40) slug = slug.Substring(0, 40).Trim('-');
            if (slug.Length == 0 || slug == "screens") slug = "routine";
            var used = new HashSet<string>(taken ?? new string[0], StringComparer.OrdinalIgnoreCase);
            string unique = slug;
            for (int i = 2; used.Contains(unique); i++) unique = slug + "-" + i.ToString(CultureInfo.InvariantCulture);
            return unique;
        }

        // ---------------------------------------------------------------- routines

        public IList<string> Slugs()
        {
            if (!Directory.Exists(Root)) return new List<string>();
            return Directory.GetDirectories(Root).Select(Path.GetFileName)
                .Where(n => n != "screens" && !n.StartsWith("_", StringComparison.Ordinal) && !n.StartsWith(".", StringComparison.Ordinal)
                    && (File.Exists(Path.Combine(Root, n, "routine.json")) || File.Exists(Path.Combine(Root, n, "recording.json"))))
                .ToList();
        }

        /// <summary>Every routine, in the order the owner arranged (order.json), new ones last.</summary>
        public List<TaughtRoutine> Routines()
        {
            var all = Slugs().Select(Load).Where(r => r != null).ToList();
            List<string> order = Order();
            return all.OrderBy(r => { int i = order.IndexOf(r.Slug); return i < 0 ? int.MaxValue : i; }).ThenBy(r => r.Created, StringComparer.Ordinal).ToList();
        }

        public List<string> Order()
        {
            List<string> order;
            string text = AtomicFile.ReadAllTextOrNull(OrderFile);
            return text != null && Json.TryDeserialize(text, out order) && order != null ? order : new List<string>();
        }

        public void SaveOrder(IEnumerable<string> slugs)
        {
            AtomicFile.WriteAllText(OrderFile, Json.SerializeIndented((slugs ?? new string[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
        }

        public TaughtRoutine Load(string slug)
        {
            TaughtRoutine r;
            string text = AtomicFile.ReadAllTextOrNull(Path.Combine(Folder(slug), "routine.json"));
            if (text == null || !Json.TryDeserialize(text, out r) || r == null) return null;
            r.Slug = slug;
            if (r.Steps == null) r.Steps = new List<TaughtStep>();
            if (r.Removed == null) r.Removed = new List<string>();
            foreach (TaughtStep s in r.Steps) if (s.Anchors == null) s.Anchors = new List<TaughtPicture>();
            return r;
        }

        public void Save(TaughtRoutine routine)
        {
            AtomicFile.WriteAllText(Path.Combine(Folder(routine.Slug), "routine.json"), Json.SerializeIndented(routine));
            List<string> order = Order();
            if (!order.Contains(routine.Slug, StringComparer.OrdinalIgnoreCase)) { order.Add(routine.Slug); SaveOrder(order); }
        }

        public TeachRecording LoadRecording(string slug)
        {
            TeachRecording r;
            string text = AtomicFile.ReadAllTextOrNull(Path.Combine(Folder(slug), "recording.json"));
            if (text == null || !Json.TryDeserialize(text, out r) || r == null) return null;
            if (r.Touches == null) r.Touches = new List<RecordedTouch>();
            r.Slug = slug;
            return r;
        }

        public void SaveRecording(TeachRecording rec)
        {
            AtomicFile.WriteAllText(Path.Combine(Folder(rec.Slug), "recording.json"), Json.SerializeIndented(rec));
        }

        public string SaveFrame(string slug, string file, Frame frame)
        {
            string path = FramePath(slug, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            frame.SavePng(path);
            return path;
        }

        public Frame LoadFrame(string slug, string file)
        {
            string path = FramePath(slug, file);
            if (path == null || !File.Exists(path)) return null;
            try { return Frame.FromPng(path); }
            catch (Exception ex) { Log.Warn("Teach: frame " + path + " could not be read: " + ex.Message); return null; }
        }

        /// <summary>Moves a routine to data\taught\_deleted (never erased outright), and drops it from the order.</summary>
        public void Delete(string slug)
        {
            string from = Folder(slug);
            if (Directory.Exists(from))
            {
                string bin = Path.Combine(Root, "_deleted");
                Directory.CreateDirectory(bin);
                Directory.Move(from, Path.Combine(bin, slug + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
            }
            SaveOrder(Order().Where(s => !string.Equals(s, slug, StringComparison.OrdinalIgnoreCase)));
        }

        // ---------------------------------------------------------------- taught screens

        public List<TaughtScreen> Screens()
        {
            List<TaughtScreen> list;
            string text = AtomicFile.ReadAllTextOrNull(ScreensFile);
            if (text == null || !Json.TryDeserialize(text, out list) || list == null) return new List<TaughtScreen>();
            return list.Where(s => s != null && s.Close != null && s.Anchors != null && s.Anchors.Count >= 2).ToList();
        }

        public void SaveScreens(IEnumerable<TaughtScreen> screens)
        {
            AtomicFile.WriteAllText(ScreensFile, Json.SerializeIndented((screens ?? new TaughtScreen[0]).ToList()));
        }

        public void AddScreen(TaughtScreen screen, Frame example)
        {
            List<TaughtScreen> list = Screens();
            if (example != null)
            {
                screen.Example = screen.Slug + ".png";
                Directory.CreateDirectory(ScreensFolder);
                example.SavePng(Path.Combine(ScreensFolder, screen.Example));
            }
            list.RemoveAll(s => s.Slug == screen.Slug);
            list.Add(screen);
            SaveScreens(list);
        }

        /// <summary>Forgets a taught screen: it is never tapped again. Its example frame is kept in screens\_forgotten.</summary>
        public bool ForgetScreen(string slug)
        {
            List<TaughtScreen> list = Screens();
            TaughtScreen s = list.FirstOrDefault(x => x.Slug == slug);
            if (s == null) return false;
            list.Remove(s);
            SaveScreens(list);
            try
            {
                string example = string.IsNullOrEmpty(s.Example) ? null : Path.Combine(ScreensFolder, Path.GetFileName(s.Example));
                if (example != null && File.Exists(example))
                {
                    string bin = Path.Combine(ScreensFolder, "_forgotten");
                    Directory.CreateDirectory(bin);
                    File.Move(example, Path.Combine(bin, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Path.GetFileName(example)));
                }
            }
            catch (IOException ex) { Log.Warn("Teach: the example of " + slug + " could not be moved: " + ex.Message); }
            return true;
        }

        public void NoteClosed(string slug, DateTime utc)
        {
            List<TaughtScreen> list = Screens();
            TaughtScreen s = list.FirstOrDefault(x => x.Slug == slug);
            if (s == null) return;
            s.Closed++;
            s.LastClosed = Now(utc);
            SaveScreens(list);
        }
    }
}
