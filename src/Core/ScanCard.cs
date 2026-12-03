using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AnvilAide.Core
{
    /// <summary>
    /// The short status at the top of the Best pets and Best mount cards (0.6.11, the owner 2026-12-03 about the Mounts card: "This is a huge wall of text that
    /// 0% of people are going to read"). One line says when the list was read, how many there are and how many are locked; the locked list itself sits behind a
    /// "Show locked" toggle; and a problem is a one-line warning only while it still matters (a swap that stopped is shown for a day, until the best is worn).
    /// </summary>
    public static class ScanCard
    {
        /// <summary>How long a stopped Equip is still worth a warning.</summary>
        public static readonly TimeSpan RecentProblem = TimeSpan.FromHours(24);

        /// <summary>"just now", "12m ago", "13h ago", "3d ago": the card's short age (no minutes once it is hours old).</summary>
        public static string Ago(DateTime utc, DateTime nowUtc)
        {
            TimeSpan t = nowUtc - utc;
            if (t.TotalMinutes < 1) return "just now";
            if (t.TotalMinutes < 60) return ((int)t.TotalMinutes) + "m ago";
            if (t.TotalHours < 48) return ((int)t.TotalHours) + "h ago";
            return ((int)t.TotalDays) + "d ago";
        }

        static string Plural(int n, string noun) { return n + " " + noun + (n == 1 ? "" : "s"); }

        public static int LockedCount(PetInventory inv) { return inv == null || inv.Pets == null ? 0 : inv.Pets.Count(p => p != null && p.Locked == true); }

        /// <summary>"Scanned 13h ago · 218 mounts · 40 locked" (plus "2 unreadable" and "list not finished" when they apply).</summary>
        public static string StatusLine(PetInventory inv, string noun, DateTime nowUtc)
        {
            if (inv == null) return null;
            var parts = new List<string> { "Scanned " + Ago(inv.ScannedUtc, nowUtc), Plural(inv.Pets == null ? 0 : inv.Pets.Count, noun) };
            int locked = LockedCount(inv);
            if (locked > 0) parts.Add(locked + " locked");
            if (inv.Unread > 0) parts.Add(inv.Unread + " unreadable");
            if (!inv.Complete) parts.Add("list not finished");
            return string.Join("  ·  ", parts);
        }

        /// <summary>Why the last Equip stopped part way, or null. Files written before 0.6.11 only have the note ("... stopped after 1 of 2 steps: cancelled.").</summary>
        public static string EquipProblem(PetInventory inv)
        {
            if (inv == null) return null;
            if (!string.IsNullOrWhiteSpace(inv.EquipProblem)) return inv.EquipProblem.Trim().TrimEnd('.');
            string note = inv.EquipNote;
            if (string.IsNullOrEmpty(note) || note.IndexOf("stopped", StringComparison.OrdinalIgnoreCase) < 0) return null;
            int colon = note.LastIndexOf(": ", StringComparison.Ordinal);
            return colon < 0 ? "it stopped part way" : note.Substring(colon + 2).Trim().TrimEnd('.');
        }

        /// <summary>
        /// The short warnings worth showing now: a scan that stopped early, a swap that stopped part way in the last day while the best is still not worn
        /// (<paramref name="alreadyBest"/>), and cards Auto lock could not lock. Each is one sentence.
        /// </summary>
        public static List<string> Warnings(PetInventory inv, string noun, bool alreadyBest, DateTime nowUtc)
        {
            var w = new List<string>();
            if (inv == null) return w;
            if (!inv.Complete)
                w.Add("The last scan stopped before the end of the list" + (string.IsNullOrWhiteSpace(inv.Note) ? "" : ": " + Clip(inv.Note.Trim().TrimEnd('.'), 90)) + ".");
            string problem = EquipProblem(inv);
            if (problem != null && !alreadyBest && inv.EquippedUtc.HasValue && nowUtc - inv.EquippedUtc.Value <= RecentProblem && inv.EquippedUtc.Value <= nowUtc.AddMinutes(1))
                w.Add("The last " + noun + " change stopped " + Ago(inv.EquippedUtc.Value, nowUtc) + " (" + Clip(problem, 60) + ").");
            int failed = inv.LockFailed != null ? inv.LockFailed.Count
                : !string.IsNullOrEmpty(inv.LockNote) && inv.LockNote.IndexOf("Not locked:", StringComparison.Ordinal) >= 0 ? -1 : 0;
            if (failed != 0)
                w.Add((failed > 0 ? Plural(failed, noun) + " could" : "Some " + noun + "s could") + " not be locked (see Show locked " + noun + "s).");
            return w;
        }

        /// <summary>One line per locked card for the "Show locked" list: "[Rare] Dino  +18.5% Lifesteal, +9.1% Critical Chance", best rarity first.</summary>
        public static List<string> LockedLines(PetInventory inv)
        {
            if (inv == null || inv.Pets == null) return new List<string>();
            return inv.Pets.Where(p => p != null && p.Locked == true)
                .OrderBy(p => RarityRank(p.Rarity)).ThenBy(p => p.Name ?? "", StringComparer.OrdinalIgnoreCase)
                .Select(p => p.Label() + (p.Stats == null || p.Stats.Count == 0 ? "" : "  " + string.Join(", ", p.Stats.Select(kv =>
                    (kv.Value < 0 ? "-" : "+") + Math.Abs(kv.Value).ToString("0.##", CultureInfo.InvariantCulture) + "% " + kv.Key))))
                .ToList();
        }

        static readonly string[] Rarities = { "ultimate", "mythic", "legendary", "epic", "rare", "common" };

        static int RarityRank(string rarity)
        {
            int i = Array.IndexOf(Rarities, (rarity ?? "").Trim().ToLowerInvariant());
            return i < 0 ? Rarities.Length : i;
        }

        static string Clip(string s, int max) { return s.Length <= max ? s : s.Substring(0, max - 3).TrimEnd() + "..."; }
    }
}
