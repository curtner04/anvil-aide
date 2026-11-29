using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Tree;

namespace AnvilAide.Engine
{
    /// <summary>Maps the engine's knowledge, settings and schedule onto the phone's report shapes (pure functions, easy to test).</summary>
    public static class EngineReports
    {
        // ================================================================ tasks

        public static List<RemoteTask> Tasks(IEnumerable<TaskView> views)
        {
            // Taught routines (0.6.0) live on the Teach tab: they have no switch and never run on a schedule, so the task lists leave them out.
            return views.Where(v => v.Id != TaskIds.Taught).Select(v => new RemoteTask
            {
                Id = v.Id, Name = v.Name, Enabled = v.Enabled, Running = v.Running,
                NextDueMs = v.Enabled ? Epoch.Ms(v.NextDue) : null,
                LastRunMs = Epoch.Ms(v.LastRunUtc), LastResult = v.LastSummary, LastOk = v.LastOk,
                Detail = v.ParkReason ?? (v.LastOk == false ? v.LastDetail : null)
            }).ToList();
        }

        // ================================================================ research

        /// <summary>The goal list entry that drives a tree (the first goal naming it), or null.</summary>
        public static ResearchGoal GoalFor(AutomationSettings s, string tree)
        {
            return s.Research.Goals.FirstOrDefault(g => string.Equals(g.Tree, tree, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The label the phone shows for a node: its learned name, or its id; duplicates get the id appended.</summary>
        public static Dictionary<string, string> NodeLabels(TreeMap map)
        {
            var labels = new Dictionary<string, string>(StringComparer.Ordinal);
            if (map == null) return labels;
            var nodes = map.InOrder();
            foreach (var n in nodes)
            {
                string name = (n.Name ?? "").Trim();
                int same = name.Length == 0 ? 0 : nodes.Count(o => string.Equals((o.Name ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
                labels[n.Id] = name.Length == 0 ? n.Id : same > 1 ? name + " (" + n.Id + ")" : name;
            }
            return labels;
        }

        /// <summary>Resolves what the phone sent (a label, a node name or an id) to a node id of the tree's map; null when it matches nothing.</summary>
        public static string ResolveNode(TreeMap map, string text)
        {
            if (map == null || string.IsNullOrWhiteSpace(text)) return null;
            text = text.Trim();
            var exactId = map.Nodes.FirstOrDefault(n => string.Equals(n.Id, text, StringComparison.OrdinalIgnoreCase));
            if (exactId != null) return exactId.Id;
            foreach (var kv in NodeLabels(map)) if (string.Equals(kv.Value, text, StringComparison.OrdinalIgnoreCase)) return kv.Key;
            var byName = map.Nodes.Where(n => string.Equals((n.Name ?? "").Trim(), text, StringComparison.OrdinalIgnoreCase)).ToList();
            return byName.Count == 1 ? byName[0].Id : null;
        }

        public static RemoteResearch Research(Knowledge k, AutomationSettings s)
        {
            ResearchStatus status = k.Research;
            Dictionary<string, TreeMap> maps = k.TreeMaps;
            var order = new List<string>();
            foreach (var g in s.Research.Goals) if (!order.Contains(g.Tree)) order.Add(g.Tree);
            foreach (string id in TreeIds.All) if (!order.Contains(id)) order.Add(id);
            foreach (string id in maps.Keys) if (!order.Contains(id, StringComparer.OrdinalIgnoreCase)) order.Add(id);

            var result = new RemoteResearch();
            foreach (string tree in order)
            {
                ResearchGoal goal = GoalFor(s, tree);
                TreeMap map; maps.TryGetValue(tree, out map);
                var labels = NodeLabels(map);
                var rt = new RemoteTree
                {
                    Id = tree, Name = TreeIds.DisplayName(tree), Mode = goal == null ? null : goal.Mode,
                    FocusNode = goal != null && goal.FocusNode != null ? (labels.ContainsKey(goal.FocusNode) ? labels[goal.FocusNode] : goal.FocusNode) : null,
                    Nodes = map == null ? new List<string>() : map.InOrder().Select(n => labels[n.Id]).ToList(),
                    Progress = TreeProgress(status, tree, map)
                };
                result.Trees.Add(rt);
            }

            ResearchGoal lead = s.Research.Goals.Count > 0 ? s.Research.Goals[0] : null;
            result.Tree = status != null && status.Active && !string.IsNullOrEmpty(status.Tree) ? status.Tree : null;
            ResearchGoal shown = result.Tree != null ? GoalFor(s, result.Tree) ?? lead : lead;
            result.Mode = shown == null ? null : shown.Mode;
            if (shown != null && shown.FocusNode != null)
            {
                TreeMap m; maps.TryGetValue(shown.Tree, out m);
                var labels = NodeLabels(m);
                result.Target = labels.ContainsKey(shown.FocusNode) ? labels[shown.FocusNode] : shown.FocusNode;
            }
            result.Summary = ResearchSummary(status, shown);
            return result;
        }

        static string TreeProgress(ResearchStatus status, string tree, TreeMap map)
        {
            var parts = new List<string>();
            double pct;
            if (status != null && status.TreePercent != null && status.TreePercent.TryGetValue(tree, out pct)) parts.Add(pct.ToString("0.#", CultureInfo.InvariantCulture) + "%");
            if (map != null)
            {
                var known = map.Nodes.Where(n => n.Level >= 0 && n.Max > 0).ToList();
                if (known.Count > 0) parts.Add(known.Sum(n => n.Level) + " of " + known.Sum(n => n.Max) + " levels");
            }
            return parts.Count == 0 ? null : string.Join(" - ", parts);
        }

        static string ResearchSummary(ResearchStatus st, ResearchGoal goal)
        {
            string goalText = goal == null ? null : TreeIds.DisplayName(goal.Tree) + " tree, " + ModeName(goal.Mode);
            if (st == null) return goalText;
            var sb = new List<string>();
            if (st.Active)
                sb.Add("Researching " + (string.IsNullOrEmpty(st.Node) ? "a node" : st.Node) + (string.IsNullOrEmpty(st.Tree) ? "" : " (" + TreeIds.DisplayName(st.Tree) + ")") +
                    (st.DoneUtc.HasValue ? ", done " + st.DoneUtc.Value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC" : ""));
            else sb.Add("No research running");
            if (!string.IsNullOrEmpty(st.Plan)) sb.Add("Next: " + st.Plan);
            else if (goalText != null) sb.Add("Goal: " + goalText);
            if (!string.IsNullOrEmpty(st.Note)) sb.Add(st.Note);
            return string.Join(". ", sb);
        }

        public static string ModeName(string mode)
        {
            return mode == ResearchModes.Focus ? "focus node" : mode == ResearchModes.Sweep ? "level sweep" : "first available";
        }

        // ================================================================ PvP

        public static PvpReport Pvp(Knowledge k, bool scanning)
        {
            PvpScan scan = k.Pvp;
            var report = new PvpReport { Scanning = scanning };
            if (scan == null)
            {
                report.Own = CardSummary.From(k.OwnCard);
                report.Note = "No PvP scan yet.";
                return report;
            }
            report.HasScan = true;
            report.ScannedMs = Epoch.Ms(scan.ScannedUtc);
            report.Own = CardSummary.From(scan.Own ?? k.OwnCard);
            var candidates = (scan.Candidates ?? new List<PvpCandidate>()).Where(c => c != null).OrderBy(c => c.Row).ToList();
            foreach (var c in candidates)
            {
                bool hasBand = c.WinHigh > 0 || c.WinLow > 0;
                report.Opponents.Add(new PvpRow
                {
                    Name = c.Card != null && !string.IsNullOrEmpty(c.Card.Name) ? c.Card.Name : "Opponent " + (c.Row + 1),
                    Power = c.Card == null ? 0 : c.Card.Power,
                    WinProbability = c.Odds != null && c.WinProbability <= 0 ? c.Odds.WinProbability : c.WinProbability,
                    WinLow = hasBand ? c.WinLow : (c.Odds == null ? (double?)null : c.Odds.WinLow),
                    WinHigh = hasBand ? c.WinHigh : (c.Odds == null ? (double?)null : c.Odds.WinHigh),
                    Stars = c.Stars, ExpectedStars = c.ExpectedStars, Recommended = c.Recommended
                });
            }
            PvpRow best = report.Opponents.FirstOrDefault(r => r.Recommended);
            if (best == null && report.Opponents.Count > 0) { best = report.Opponents.OrderByDescending(r => r.ExpectedStars).First(); }
            report.Recommendation = best == null ? null : best.Name;
            report.Note = !string.IsNullOrEmpty(scan.Note) ? scan.Note : "Estimates from a simulation; skills are not simulated.";
            return report;
        }

        // ================================================================ gear

        public static GearReport Gear(Knowledge k)
        {
            GearCompare g = k.Gear;
            if (g == null || g.New == null) return new GearReport { HasItem = false, Verdict = "unknown", Note = "No forged item has been compared yet." };
            var report = new GearReport
            {
                HasItem = true, CapturedMs = Epoch.Ms(g.CapturedUtc), ItemName = g.New.Name, Age = g.New.Age, Level = g.New.Level,
                PrimaryText = PrimaryText(g.New), Estimate = true
            };
            ItemDeltaResult d = g.Delta;
            if (d != null)
            {
                report.DpsChangePercent = d.DpsChangePercent;
                report.SurvivabilityChangePercent = d.SurvivabilityChangePercent;
                if (d.WinProbabilityBefore.HasValue && d.WinProbabilityAfter.HasValue) report.WinChangePercent = (d.WinProbabilityAfter.Value - d.WinProbabilityBefore.Value) * 100;
            }
            report.Verdict = d != null ? VerdictOf(d.Verdict) : VerdictOf(g.Verdict);
            if (g.Equipped != null)
            {
                var names = new List<string>();
                foreach (string n in (g.Equipped.Stats ?? new Dictionary<string, double>()).Keys.Concat((g.New.Stats ?? new Dictionary<string, double>()).Keys))
                    if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
                foreach (string n in names)
                {
                    double oldValue = Lookup(g.Equipped.Stats, n), newValue = Lookup(g.New.Stats, n);
                    if (Math.Abs(oldValue - newValue) > 1e-9) report.Changes.Add(new GearChange { Stat = n, Old = oldValue, New = newValue });
                }
            }
            var notes = new List<string>();
            if (!string.IsNullOrEmpty(g.Decision)) notes.Add("Decision: " + g.Decision.Replace("for the owner", "for you"));   // "left for the owner" is the log's wording; the phone is read by the user
            if (g.Passive) notes.Add("You forged this one yourself");
            string line = d == null ? null : !string.IsNullOrEmpty(d.Summary) ? d.Summary : (d.Explanation ?? "").Replace("\r", "").Replace("\n", "; ");
            if (!string.IsNullOrEmpty(line)) notes.Add(line.TrimEnd('.', ' ', ';') + (d.Estimate ? " (estimate)" : ""));
            report.Note = notes.Count == 0 ? null : string.Join(". ", notes.Select(n => n.TrimEnd('.', ' ', ';'))) + ".";
            return report;
        }

        static double Lookup(Dictionary<string, double> stats, string name)
        {
            if (stats == null) return 0;
            double v;
            if (stats.TryGetValue(name, out v)) return v;
            foreach (var kv in stats) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return 0;
        }

        static string VerdictOf(ItemVerdict v)
        {
            switch (v)
            {
                case ItemVerdict.Equip: return "equip";
                case ItemVerdict.Mixed: return "mixed";
                default: return "keep";
            }
        }

        static string VerdictOf(string verdict)
        {
            switch ((verdict ?? "").ToLowerInvariant())
            {
                case "better": return "equip";
                case "worse": return "keep";
                case "mixed": return "mixed";
                default: return "unknown";
            }
        }

        public static string PrimaryText(ItemCard c)
        {
            if (c == null || string.IsNullOrEmpty(c.PrimaryStat)) return null;
            string text = Abbreviate(c.PrimaryValue) + " " + c.PrimaryStat;
            if (string.Equals(c.PrimaryStat, "Damage", StringComparison.OrdinalIgnoreCase) && c.Weapon != WeaponKind.Unknown) text += " (" + c.Weapon.ToString().ToLowerInvariant() + ")";
            return text;
        }

        /// <summary>1220000 becomes "1.22m", 226000 "226k", 83500000 "83.5m" (the game's own style).</summary>
        public static string Abbreviate(double v)
        {
            double a = Math.Abs(v);
            Func<double, string> n = x => x.ToString("0.##", CultureInfo.InvariantCulture);
            if (a >= 1e12) return n(v / 1e12) + "t";
            if (a >= 1e9) return n(v / 1e9) + "b";
            if (a >= 1e6) return n(v / 1e6) + "m";
            if (a >= 1e3) return n(v / 1e3) + "k";
            return n(v);
        }

        // ================================================================ clan

        public static ClanReport Clan(Knowledge k, AutomationSettings s, DateTime now)
        {
            ClanSnapshot snap = k.Clan;
            double threshold = s.Clan.InactiveDays;
            var report = new ClanReport { InactiveThresholdDays = threshold };
            if (snap == null)
            {
                report.Note = s.Clan.Enabled ? "The clan has not been scanned yet." : "Clan scanning is off.";
                return report;
            }
            report.Available = true;
            report.ClanName = snap.ClanName;
            report.ScannedMs = Epoch.Ms(snap.ScannedUtc);
            report.Note = snap.Note;
            foreach (var m in (snap.Members ?? new List<ClanMember>()).Where(x => x != null))
            {
                double? days = m.LastSeenUtc.HasValue ? Math.Max(0, Math.Round((now - m.LastSeenUtc.Value).TotalDays, 2)) : (double?)null;
                report.Members.Add(new ClanMemberRow
                {
                    Name = m.Name, Role = m.Role, Power = m.Power, LastActiveMs = Epoch.Ms(m.LastSeenUtc), LastActiveText = m.LastActiveText,
                    InactiveDays = days, Inactive = days.HasValue && days.Value >= threshold
                });
            }
            // The people leadership cares about first: inactive ones, longest away at the top; unknown last.
            report.Members = report.Members.OrderByDescending(r => r.Inactive).ThenByDescending(r => r.InactiveDays ?? -1).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return report;
        }

        /// <summary>Names of the members inactive for at least the threshold (for the "inactive members" push).</summary>
        public static List<string> InactiveNames(ClanSnapshot snap, double thresholdDays, DateTime now)
        {
            if (snap == null || snap.Members == null) return new List<string>();
            return snap.Members.Where(m => m != null && m.LastSeenUtc.HasValue && (now - m.LastSeenUtc.Value).TotalDays >= thresholdDays).Select(m => m.Name ?? "?").ToList();
        }

        // ================================================================ stat ranges

        public static StatRangeTable StatRanges()
        {
            return new StatRangeTable
            {
                GameDataVersion = Combat.StatRanges.DataVersion,
                Source = "1vcian/fm public/parsed_configs SecondaryStatLibrary.json (game data)",
                Rows = Combat.StatRanges.All.Select(r => new StatRangeRow { Stat = r.Stat, Min = r.Min, Max = r.Max, Unit = "%", Confirmed = r.SeenInGame, Note = r.Note }).ToList()
            };
        }
    }
}
