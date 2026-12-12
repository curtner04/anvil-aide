using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AnvilAide.Core;
using AnvilAide.Tasks;
using AnvilAide.Tree;

namespace AnvilAide.Engine
{
    /// <summary>
    /// Saves and loads everything tasks learned (<see cref="Knowledge"/>) to Paths.Data\knowledge.json through <see cref="AtomicFile"/>.
    /// Each part is its own section, so one unreadable part loses only itself. Load never throws: a corrupt file gives an empty
    /// knowledge object and a warning (the damaged file is kept beside it).
    /// </summary>
    public sealed class KnowledgeStore
    {
        public const int FormatVersion = 1;
        public const string FileName = "knowledge.json";

        readonly string pathOverride;

        public KnowledgeStore(string path = null) { pathOverride = path; }

        public string Path { get { return pathOverride ?? System.IO.Path.Combine(Paths.Data, FileName); } }

        /// <summary>The warnings of the last <see cref="Load"/> (empty when everything was read).</summary>
        public List<string> Warnings { get; private set; } = new List<string>();

        // ================================================================ save

        public bool Save(Knowledge knowledge)
        {
            try
            {
                AtomicFile.WriteAllText(Path, ToJson(knowledge));
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("Could not save " + FileName + ": " + ex.Message);
                return false;
            }
        }

        /// <summary>The file text: one section per part.</summary>
        public static string ToJson(Knowledge k)
        {
            var sections = new List<KeyValuePair<string, string>>
            {
                Section("version", FormatVersion.ToString()),
                Section("savedUtc", Part(DateTime.UtcNow.ToString("o"))),
                Section("eggs", Part(k.Eggs)), Section("research", Part(k.Research)), Section("ownCard", Part(k.OwnCard)), Section("pvp", Part(k.Pvp)),
                Section("gear", Part(k.Gear)), Section("clan", Part(k.Clan)), Section("clanWar", Part(k.ClanWar)), Section("dungeons", Part(k.Dungeons)), Section("forgeUpgrade", Part(k.ForgeUpgrade)), Section("calibration", Part(k.Calibration)), Section("announcements", Part(k.Announcements)), Section("offlineReward", Part(k.OfflineReward)), Section("pets", Part(k.Pets)), Section("mounts", Part(k.Mounts)), Section("gearBase", Part(k.GearBase))
            };
            var maps = new List<string>();
            foreach (var kv in k.TreeMaps.OrderBy(m => m.Key, StringComparer.Ordinal))
            {
                if (kv.Value == null) continue;
                maps.Add(Part(kv.Key) + ":" + Sanitize(Json.Serialize(kv.Value)));
            }
            sections.Add(Section("treeMaps", "{" + string.Join(",", maps) + "}"));
            return Json.Indent("{" + string.Join(",", sections.Select(s => Part(s.Key) + ":" + s.Value)) + "}");
        }

        static KeyValuePair<string, string> Section(string name, string json) { return new KeyValuePair<string, string>(name, json); }

        static string Part(object value)
        {
            if (value == null) return "null";
            return Sanitize(Json.Serialize(value));
        }

        // JavaScriptSerializer writes NaN/Infinity as bare words, which no JSON parser (its own included) can read back.
        static readonly Regex BareNumber = new Regex(@"(?<=[:\[,])-?(NaN|Infinity)(?=[,\]}])", RegexOptions.CultureInvariant);
        static string Sanitize(string json) { return json.IndexOf("NaN", StringComparison.Ordinal) >= 0 || json.IndexOf("Infinity", StringComparison.Ordinal) >= 0 ? BareNumber.Replace(json, "0") : json; }

        // ================================================================ load

        /// <summary>Reads the file into <paramref name="knowledge"/>. Returns true when something was loaded.</summary>
        public bool Load(Knowledge knowledge)
        {
            Warnings = new List<string>();
            string path = Path;
            try
            {
                string text = AtomicFile.ReadAllTextOrNull(path);
                if (text == null) return false;
                var warnings = new List<string>();
                if (TryApply(knowledge, text, warnings)) { Warnings = warnings; foreach (string w in warnings) Log.Warn(w); return true; }

                // Unreadable: try the previous copy, keep the damaged file for diagnosis, and carry on empty if both are bad.
                string previous = AtomicFile.ReadAllTextOrNull(AtomicFile.PreviousPath(path));
                string kept = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try { File.Copy(path, kept, true); } catch (Exception) { kept = null; }
                warnings = new List<string>();
                if (previous != null && TryApply(knowledge, previous, warnings))
                {
                    warnings.Insert(0, FileName + " was unreadable; restored the previous copy.");
                    Warnings = warnings; foreach (string w in warnings) Log.Warn(w);
                    return true;
                }
                Warnings.Add(FileName + " was unreadable; starting with empty knowledge" + (kept == null ? "." : " (the damaged file was kept as " + System.IO.Path.GetFileName(kept) + ")."));
                Log.Warn(Warnings[0]);
                return false;
            }
            catch (Exception ex)
            {
                Warnings.Add("Could not read " + FileName + ": " + ex.Message);
                Log.Warn(Warnings[0]);
                return false;
            }
        }

        static bool TryApply(Knowledge k, string text, List<string> warnings)
        {
            Dictionary<string, string> parts = SplitTopLevel(text);
            if (parts == null) return false;
            Set(parts, "eggs", v => k.Eggs = v, (EggStatus v) => v, warnings);
            Set(parts, "research", v => k.Research = v, (ResearchStatus v) => { if (v.TreePercent == null) v.TreePercent = new Dictionary<string, double>(); return v; }, warnings);
            Set(parts, "ownCard", v => k.OwnCard = v, (StatCard v) => FixCard(v), warnings);
            Set(parts, "pvp", v => k.Pvp = v, (PvpScan v) => FixPvp(v), warnings);
            Set(parts, "gear", v => k.Gear = v, (GearCompare v) => FixGear(v), warnings);
            Set(parts, "clan", v => k.Clan = v, (ClanSnapshot v) => { if (v.Members == null) v.Members = new List<ClanMember>(); return v; }, warnings);
            Set(parts, "clanWar", v => k.ClanWar = v, (ClanWarSnapshot v) => FixClanWar(v), warnings);
            Set(parts, "dungeons", v => k.Dungeons = v, (DungeonStatus v) => FixDungeons(v), warnings);
            Set(parts, "forgeUpgrade", v => k.ForgeUpgrade = v, (ForgeUpgradeStatus v) => v, warnings);
            Set(parts, "announcements", v => k.Announcements = v, (AnnouncementLog v) => { if (v.Recent == null) v.Recent = new List<AnnouncementEntry>(); v.Recent = v.Recent.Where(x => x != null).Skip(Math.Max(0, v.Recent.Count - AnnouncementLog.Keep)).ToList(); return v; }, warnings);
            Set(parts, "offlineReward", v => k.OfflineReward = v, (OfflineRewardStatus v) => v, warnings);
            Set(parts, "pets", v => k.Pets = v, (PetInventory v) => FixPets(v), warnings);
            Set(parts, "mounts", v => k.Mounts = v, (PetInventory v) => FixPets(v), warnings);
            Set(parts, "calibration", v => k.Calibration = v, (ScrollCalibration v) => { if (v.Ratios == null) v.Ratios = new List<double>(); return v; }, warnings);
            Set(parts, "gearBase", v => k.GearBase = v, (GearBase v) => { if (v.Pending != null) { FixCard(v.Pending.Before); FixItem(v.Pending.Worn); FixItem(v.Pending.Equipped); if (v.Pending.Before == null || v.Pending.Worn == null || v.Pending.Equipped == null) v.Pending = null; } return v; }, warnings);

            string maps;
            if (parts.TryGetValue("treeMaps", out maps) && maps != "null")
            {
                Dictionary<string, string> byTree = SplitTopLevel(maps);
                if (byTree == null) warnings.Add("The saved tree maps were unreadable and were dropped.");
                else
                    foreach (var kv in byTree)
                    {
                        TreeMap map = TreeMap.FromJson(kv.Value);
                        if (map == null) warnings.Add("The saved map of the '" + kv.Key + "' tree was unreadable and was dropped.");
                        else k.SetTreeMap(kv.Key, map);
                    }
            }
            return true;
        }

        static void Set<T>(Dictionary<string, string> parts, string name, Action<T> assign, Func<T, T> fix, List<string> warnings) where T : class
        {
            string json;
            if (!parts.TryGetValue(name, out json) || json == "null") return;
            T value;
            if (!Json.TryDeserialize(json, out value)) { warnings.Add("The saved '" + name + "' section was unreadable and was dropped."); return; }
            try { assign(fix(value)); }
            catch (Exception ex) { warnings.Add("The saved '" + name + "' section could not be used (" + ex.Message + ") and was dropped."); }
        }

        static StatCard FixCard(StatCard c)
        {
            if (c == null) return null;
            // JavaScriptSerializer builds a case-sensitive dictionary; cards look stats up case-insensitively.
            c.Stats = new Dictionary<string, double>(c.Stats ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
            return c;
        }

        static PetInventory FixPets(PetInventory v)
        {
            if (v == null) return null;
            v.Pets = (v.Pets ?? new List<PetCard>()).Where(p => p != null).ToList();
            for (int i = 0; i < v.Pets.Count; i++)
            {
                PetCard p = v.Pets[i];
                p.Stats = new Dictionary<string, double>(p.Stats ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
                p.Index = i;
            }
            if (v.Plan != null)
            {
                if (v.Plan.Alternatives == null) v.Plan.Alternatives = new List<PetPlanOption>();
                if (v.Plan.Reasons == null) v.Plan.Reasons = new List<string>();
                if (v.Plan.Warnings == null) v.Plan.Warnings = new List<string>();
                if (v.Plan.GoalsUsed == null) v.Plan.GoalsUsed = new List<StatGoal>();
            }
            return v;
        }

        static ItemCard FixItem(ItemCard c)
        {
            if (c == null) return null;
            c.Stats = new Dictionary<string, double>(c.Stats ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
            return c;
        }

        static PvpScan FixPvp(PvpScan p)
        {
            if (p.Candidates == null) p.Candidates = new List<PvpCandidate>();
            FixCard(p.Own);
            foreach (var c in p.Candidates) if (c != null) FixCard(c.Card);
            return p;
        }

        static GearCompare FixGear(GearCompare g)
        {
            FixItem(g.Equipped); FixItem(g.New);
            FixCard(g.OwnCardBeforeKept);
            if (g.Delta != null)
            {
                FixCard(g.Delta.Hypothetical);
                if (g.Delta.Warnings == null) g.Delta.Warnings = new List<string>();
            }
            return g;
        }

        /// <summary>A hand-edited or older file may lack a list or a clan: fill them in so readers never meet a null.</summary>
        static ClanWarSnapshot FixClanWar(ClanWarSnapshot w)
        {
            if (w.Ours == null) w.Ours = new ClanWarClan();
            if (w.Theirs == null) w.Theirs = new ClanWarClan();
            if (w.TodayActions == null) w.TodayActions = new List<ClanWarAction>();
            if (w.Days == null) w.Days = new List<ClanWarDay>();
            if (w.Rewards == null) w.Rewards = new List<ClanWarReward>();
            foreach (ClanWarDay d in w.Days.Where(x => x != null)) if (d.Actions == null) d.Actions = new List<ClanWarAction>();
            w.Days = w.Days.Where(x => x != null).ToList();
            return w;
        }

        static DungeonStatus FixDungeons(DungeonStatus d)
        {
            if (d.Keys == null) d.Keys = new Dictionary<string, int>();
            if (d.Stage == null) d.Stage = new Dictionary<string, string>();
            if (d.FailedToday == null) d.FailedToday = new Dictionary<string, int>();
            return d;
        }

        // ================================================================ a tiny top-level JSON splitter

        /// <summary>Splits a JSON object into its members' raw text without interpreting the values; null when the text is not an object.</summary>
        public static Dictionary<string, string> SplitTopLevel(string json)
        {
            if (json == null) return null;
            try
            {
                var result = new Dictionary<string, string>(StringComparer.Ordinal);
                int i = 0;
                SkipWhite(json, ref i);
                if (i >= json.Length || json[i] != '{') return null;
                i++;
                while (true)
                {
                    SkipWhite(json, ref i);
                    if (i >= json.Length) return null;
                    if (json[i] == '}') { i++; break; }
                    if (json[i] == ',') { i++; continue; }
                    if (json[i] != '"') return null;
                    string key = ReadString(json, ref i);
                    SkipWhite(json, ref i);
                    if (i >= json.Length || json[i] != ':') return null;
                    i++;
                    SkipWhite(json, ref i);
                    int start = i, depth = 0;
                    while (i < json.Length)
                    {
                        char c = json[i];
                        if (c == '"') { ReadString(json, ref i); continue; }
                        if (c == '{' || c == '[') depth++;
                        else if (c == '}' || c == ']') { if (depth == 0) break; depth--; }
                        else if (c == ',' && depth == 0) break;
                        i++;
                    }
                    if (i >= json.Length || depth != 0) return null;
                    result[key] = json.Substring(start, i - start).Trim();
                }
                SkipWhite(json, ref i);
                return i == json.Length ? result : null;
            }
            catch (Exception) { return null; }
        }

        static void SkipWhite(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        /// <summary>Reads a JSON string starting at the opening quote; leaves <paramref name="i"/> after the closing quote.</summary>
        static string ReadString(string s, ref int i)
        {
            var sb = new StringBuilder();
            i++;
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && i < s.Length) { char e = s[i++]; sb.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e); }
                else sb.Append(c);
            }
            throw new FormatException("unterminated string");
        }
    }

    /// <summary>
    /// History files under Paths.History: one JSON record per line. Names may contain sub-folders ("clan/2026-11"). A file is rotated to
    /// "&lt;name&gt;.1.jsonl" when it passes <see cref="MaxBytes"/>, so history can never fill the disk. Thread-safe; never throws.
    /// </summary>
    public sealed class FileHistory : IHistory
    {
        public const long MaxBytes = 4L * 1024 * 1024;
        public const string Extension = ".jsonl";

        readonly string rootOverride;
        readonly object gate = new object();

        public FileHistory(string root = null) { rootOverride = root; }

        public string Root { get { return rootOverride ?? Paths.History; } }

        /// <summary>The file for a record name; unsafe parts of the name (drive letters, "..", odd characters) are neutralised so it stays under the root.</summary>
        public string PathFor(string name)
        {
            var segments = new List<string>();
            foreach (string raw in (name ?? "").Replace('\\', '/').Split('/'))
            {
                string seg = Regex.Replace(raw.Trim(), @"[^A-Za-z0-9._-]", "_");
                if (seg.Length == 0 || seg == "." || seg == "..") continue;
                segments.Add(seg.Length > 80 ? seg.Substring(0, 80) : seg);
                if (segments.Count == 6) break;
            }
            if (segments.Count == 0) segments.Add("history");
            segments[segments.Count - 1] += Extension;
            return System.IO.Path.Combine(new[] { Root }.Concat(segments).ToArray());
        }

        public void Append(string name, object record)
        {
            if (record == null) return;
            try
            {
                string line = Json.Serialize(record).Replace("\r", "").Replace("\n", "");
                string path = PathFor(name);
                lock (gate)
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length >= MaxBytes)
                    {
                        string old = OldPath(path);
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(path, old);
                    }
                    File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
                }
            }
            catch (Exception ex) { Log.Warn("Could not write history '" + name + "': " + ex.Message); }
        }

        static string OldPath(string path) { return path.Substring(0, path.Length - Extension.Length) + ".1" + Extension; }

        public IList<T> Read<T>(string name, int max)
        {
            var result = new List<T>();
            if (max <= 0) return result;
            try
            {
                string path = PathFor(name);
                lock (gate)
                {
                    var records = new List<T>();
                    foreach (string file in new[] { OldPath(path), path })
                    {
                        if (!File.Exists(file)) continue;
                        foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                        {
                            if (line.Length == 0) continue;
                            T value;
                            if (Json.TryDeserialize(line, out value)) records.Add(value);
                        }
                    }
                    return records.Count > max ? records.Skip(records.Count - max).ToList() : records;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read history '" + name + "': " + ex.Message);
                return result;
            }
        }
    }
}
