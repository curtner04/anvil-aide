using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AnvilAide.Tasks
{
    /// <summary>One power reading of a member.</summary>
    public sealed class ClanPowerPoint
    {
        public DateTime Utc;
        public double Power;
    }

    /// <summary>One member as merged over every snapshot (DESIGN section 11).</summary>
    public sealed class ClanMemberHistory
    {
        public string Name;
        /// <summary>Role, power and "last active" text of the newest snapshot that listed the member.</summary>
        public string Role;
        public double Power;
        public string LastActiveText;
        /// <summary>Best estimate of the last time the member was active; null when no snapshot gave a readable "last active".</summary>
        public DateTime? LastSeenUtc;
        public DateTime FirstScanUtc;
        public DateTime LastScanUtc;
        public int Scans;
        /// <summary>The member is in the newest snapshot (false: left the clan, or was missed by the scan).</summary>
        public bool InLatest;
        public List<ClanPowerPoint> PowerHistory = new List<ClanPowerPoint>();

        /// <summary>Power now minus the first power seen (0 with a single reading).</summary>
        public double PowerChange { get { return PowerHistory.Count < 2 ? 0 : PowerHistory[PowerHistory.Count - 1].Power - PowerHistory[0].Power; } }

        /// <summary>Change in percent of the first reading (0 with a single reading or a first reading of 0).</summary>
        public double PowerChangePercent
        {
            get { return PowerHistory.Count < 2 || PowerHistory[0].Power <= 0 ? 0 : PowerChange / PowerHistory[0].Power * 100; }
        }

        /// <summary>"new" (one reading), "up", "down" or "flat" (within half a percent).</summary>
        public string PowerTrend
        {
            get
            {
                if (PowerHistory.Count < 2) return "new";
                double pct = PowerChangePercent;
                return pct > 0.5 ? "up" : pct < -0.5 ? "down" : "flat";
            }
        }

        /// <summary>How long the member has been inactive as of <paramref name="asOfUtc"/>; null when the last activity is unknown.</summary>
        public TimeSpan? InactiveFor(DateTime asOfUtc)
        {
            if (!LastSeenUtc.HasValue) return null;
            TimeSpan t = asOfUtc - LastSeenUtc.Value;
            return t < TimeSpan.Zero ? TimeSpan.Zero : t;
        }
    }

    /// <summary>
    /// The clan activity record: merges member-list snapshots into per-member last-active times and power trends, lists the inactive
    /// members and exports CSV. Pure data logic (no game, no clock): the scan itself is <see cref="ClanTask"/>.
    /// <para>
    /// Last active: a snapshot taken at time S that shows "3h ago" says the member was last active at about S - 3h (the game rounds the
    /// age, so the true time lies up to one unit earlier). Snapshots of one inactive stretch agree, and the tightest estimate is the
    /// minimum over them (<c>LastSeenUtc = scanTime - age, min over snapshots</c>). When a later snapshot shows the member was active
    /// again (its estimate is later than everything the earlier ones allow), the new activity replaces the old estimate: a plain
    /// minimum over all snapshots would report a member who was online this morning as inactive since last week.
    /// </para>
    /// </summary>
    public sealed class ClanHistory
    {
        public const int InactiveDaysDefault = 3;

        /// <summary>The oldest "last active" age that is believed (ten years); anything older is treated as unreadable.</summary>
        public const double MaxAgeDays = 3650;

        /// <summary>A snapshot of only the first page of the member list (scrolling is not available): members missing from it are not "left".</summary>
        public const string PartialNote = "partial: first page of the member list only";

        /// <summary>The "last active" text recorded for the player's own row (the game prints none on it): active at the time of the scan.</summary>
        public const string SelfText = "self";

        public static bool IsPartial(ClanSnapshot s)
        {
            return s != null && s.Note != null && s.Note.StartsWith("partial", StringComparison.OrdinalIgnoreCase);
        }

        readonly List<ClanSnapshot> snapshots = new List<ClanSnapshot>();
        List<ClanMemberHistory> members;

        public int SnapshotCount { get { return snapshots.Count; } }
        public DateTime? LatestScanUtc { get { return snapshots.Count == 0 ? (DateTime?)null : snapshots.Max(s => s.ScannedUtc); } }

        // ================================================================ age text

        /// <summary>
        /// Parses a "last active" text: "Online", "15m ago", "3h ago", "2d ago" (also "2 days ago", "1w ago", "Just now", and "self" for the own row).
        /// A bare "Offline" (no age) is not an age: false, so nobody is called inactive on it.
        /// <paramref name="age"/> is the displayed age; <paramref name="slack"/> is the display's rounding (the true age is up to
        /// that much more): 1 minute, 1 hour, 1 day...; zero for "Online".
        /// </summary>
        public static bool TryParseAge(string text, out TimeSpan age, out TimeSpan slack)
        {
            age = TimeSpan.Zero; slack = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            // The own row of the member list has no last-active line (the player is the one signed in): it counts as active at the scan.
            if (string.Equals(t, SelfText, StringComparison.OrdinalIgnoreCase)) return true;
            if (Regex.IsMatch(t, @"^\W*(online|active\s+now|just\s+now|now|on\s*line)\W*$", RegexOptions.IgnoreCase)) return true;
            Match m = Regex.Match(t, @"(\d{1,4})\s*(mo|mon|month|months|min|mins|minute|minutes|m|hr|hrs|hour|hours|h|day|days|d|week|weeks|wk|w|year|years|yr|y)\b", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            double n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            string unit = m.Groups[2].Value.ToLowerInvariant();
            TimeSpan one;
            switch (unit)
            {
                case "m": case "min": case "mins": case "minute": case "minutes": one = TimeSpan.FromMinutes(1); break;
                case "h": case "hr": case "hrs": case "hour": case "hours": one = TimeSpan.FromHours(1); break;
                case "d": case "day": case "days": one = TimeSpan.FromDays(1); break;
                case "w": case "wk": case "week": case "weeks": one = TimeSpan.FromDays(7); break;
                case "mo": case "mon": case "month": case "months": one = TimeSpan.FromDays(30); break;
                default: one = TimeSpan.FromDays(365); break;   // y, yr, year, years
            }
            // A garbled number (OCR slip such as "9999y") must not push the estimate out of the range DateTime can hold.
            double ageDays = one.TotalDays * n;
            if (ageDays > MaxAgeDays) { age = TimeSpan.Zero; slack = TimeSpan.Zero; return false; }
            age = TimeSpan.FromTicks((long)(one.Ticks * n));
            slack = one;
            return true;
        }

        /// <summary>The single-snapshot estimate "scan time minus age" (null when the text cannot be parsed).</summary>
        public static DateTime? LastSeenFromText(DateTime scanUtc, string text)
        {
            TimeSpan age, slack;
            return TryParseAge(text, out age, out slack) ? scanUtc - age : (DateTime?)null;
        }

        static string Key(string name) { return (name ?? "").Trim().ToLowerInvariant(); }

        static DateTime Utc(DateTime d) { return d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc); }

        // ================================================================ building

        public static ClanHistory FromSnapshots(IEnumerable<ClanSnapshot> source)
        {
            var h = new ClanHistory();
            if (source != null) foreach (ClanSnapshot s in source) h.Add(s);
            return h;
        }

        /// <summary>Adds one scan (a snapshot with no members is kept out: a failed read must not erase anybody's history).</summary>
        public void Add(ClanSnapshot snapshot)
        {
            if (snapshot == null || snapshot.Members == null || snapshot.Members.Count == 0) return;
            DateTime at = Utc(snapshot.ScannedUtc);
            // The same scan read back twice. JSON keeps whole milliseconds only, so a snapshot that went through the history file
            // differs from the original by less than a millisecond.
            if (snapshots.Any(s => Math.Abs((Utc(s.ScannedUtc) - at).TotalMilliseconds) < 2)) return;
            snapshots.Add(snapshot);
            members = null;
        }

        /// <summary>Every member ever seen, current members first, then by name.</summary>
        public IReadOnlyList<ClanMemberHistory> Members
        {
            get { if (members == null) members = Build(); return members; }
        }

        public ClanMemberHistory Find(string name)
        {
            string k = Key(name);
            return Members.FirstOrDefault(m => Key(m.Name) == k);
        }

        List<ClanMemberHistory> Build()
        {
            var ordered = snapshots.OrderBy(s => Utc(s.ScannedUtc)).ToList();
            // The newest complete scan decides who is "in the clan"; partial scans after it only add what they show.
            ClanSnapshot newestComplete = ordered.LastOrDefault(s => !IsPartial(s));
            var byKey = new Dictionary<string, ClanMemberHistory>();
            var span = new Dictionary<string, KeyValuePair<DateTime, DateTime>>();   // current last-active interval (lo, hi)
            DateTime latest = ordered.Count == 0 ? DateTime.MinValue : Utc((newestComplete ?? ordered[ordered.Count - 1]).ScannedUtc);
            foreach (ClanSnapshot s in ordered)
            {
                DateTime at = Utc(s.ScannedUtc);
                foreach (ClanMember cm in s.Members)
                {
                    if (cm == null || string.IsNullOrWhiteSpace(cm.Name)) continue;
                    string key = Key(cm.Name);
                    ClanMemberHistory m;
                    if (!byKey.TryGetValue(key, out m))
                    {
                        m = new ClanMemberHistory { Name = cm.Name.Trim(), FirstScanUtc = at };
                        byKey[key] = m;
                    }
                    m.Role = string.IsNullOrWhiteSpace(cm.Role) ? m.Role : cm.Role;
                    m.LastActiveText = cm.LastActiveText;
                    m.LastScanUtc = at;
                    m.Scans++;
                    m.InLatest = at >= latest;
                    if (cm.Power > 0) { m.Power = cm.Power; m.PowerHistory.Add(new ClanPowerPoint { Utc = at, Power = cm.Power }); }

                    // last active: an interval [lo, hi] per snapshot
                    DateTime lo, hi;
                    TimeSpan age, slack;
                    if (TryParseAge(cm.LastActiveText, out age, out slack)) { hi = at - age; lo = hi - slack; }
                    else if (cm.LastSeenUtc.HasValue) { hi = lo = Utc(cm.LastSeenUtc.Value); }
                    else continue;
                    KeyValuePair<DateTime, DateTime> cur;
                    if (!span.TryGetValue(key, out cur)) span[key] = new KeyValuePair<DateTime, DateTime>(lo, hi);
                    else if (hi >= cur.Key && lo <= cur.Value) span[key] = new KeyValuePair<DateTime, DateTime>(lo > cur.Key ? lo : cur.Key, hi < cur.Value ? hi : cur.Value);   // same stretch: tighten
                    else if (lo > cur.Value) span[key] = new KeyValuePair<DateTime, DateTime>(lo, hi);                                                                                  // active again: newer wins
                    // else: it claims an earlier time than already known: keep what we have
                }
            }
            foreach (var kv in byKey)
            {
                KeyValuePair<DateTime, DateTime> cur;
                if (span.TryGetValue(kv.Key, out cur)) kv.Value.LastSeenUtc = cur.Value;
            }
            return byKey.Values.OrderByDescending(m => m.InLatest).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ================================================================ reports

        /// <summary>Current members (in the newest snapshot) inactive for at least <paramref name="days"/>, longest inactive first.</summary>
        public List<ClanMemberHistory> Inactive(DateTime asOfUtc, double days)
        {
            TimeSpan limit = TimeSpan.FromDays(Math.Max(0, days));
            return Members.Where(m => m.InLatest && m.InactiveFor(asOfUtc).HasValue && m.InactiveFor(asOfUtc).Value >= limit)
                .OrderByDescending(m => m.InactiveFor(asOfUtc).Value).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Current members whose last activity could not be worked out (no readable "last active" in any snapshot).</summary>
        public List<ClanMemberHistory> Unknown()
        {
            return Members.Where(m => m.InLatest && !m.LastSeenUtc.HasValue).ToList();
        }

        /// <summary>The newest snapshot with each member's merged <see cref="ClanMember.LastSeenUtc"/>; null when there is no snapshot.</summary>
        public ClanSnapshot ToMergedSnapshot()
        {
            if (snapshots.Count == 0) return null;
            ClanSnapshot newest = snapshots.OrderByDescending(s => Utc(s.ScannedUtc)).First();
            var result = new ClanSnapshot { ScannedUtc = Utc(newest.ScannedUtc), ClanName = newest.ClanName, Note = newest.Note };
            foreach (ClanMemberHistory m in Members.Where(x => x.InLatest))
                result.Members.Add(new ClanMember { Name = m.Name, Role = m.Role, Power = m.Power, LastActiveText = m.LastActiveText, LastSeenUtc = m.LastSeenUtc });
            return result;
        }

        const string CsvHeader = "Name,Role,Power,LastSeenUtc,InactiveDays,LastActive,PowerChange,PowerChangePercent,Status";

        /// <summary>
        /// The report as CSV (invariant culture, ISO times, CRLF lines): current members first, longest inactive first; members who
        /// left follow with the status "left". Text cells that start with = + - @ are prefixed with an apostrophe so a spreadsheet
        /// never runs a player name as a formula.
        /// </summary>
        public string ToCsv(DateTime asOfUtc, double inactiveDays)
        {
            var sb = new StringBuilder();
            sb.Append(CsvHeader).Append("\r\n");
            Func<ClanMemberHistory, double> rank = m => m.InactiveFor(asOfUtc).HasValue ? m.InactiveFor(asOfUtc).Value.TotalDays : -1;
            foreach (ClanMemberHistory m in Members.OrderByDescending(x => x.InLatest).ThenByDescending(rank).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                TimeSpan? idle = m.InactiveFor(asOfUtc);
                string status = !m.InLatest ? "left" : !idle.HasValue ? "unknown" : idle.Value.TotalDays >= inactiveDays ? "inactive" : "active";
                sb.Append(Cell(m.Name)).Append(',')
                  .Append(Cell(m.Role)).Append(',')
                  .Append(m.Power.ToString("0", CultureInfo.InvariantCulture)).Append(',')
                  .Append(m.LastSeenUtc.HasValue ? m.LastSeenUtc.Value.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture) : "").Append(',')
                  .Append(idle.HasValue ? idle.Value.TotalDays.ToString("0.0", CultureInfo.InvariantCulture) : "").Append(',')
                  .Append(Cell(m.LastActiveText)).Append(',')
                  .Append(m.PowerChange.ToString("0", CultureInfo.InvariantCulture)).Append(',')
                  .Append(m.PowerChangePercent.ToString("0.0", CultureInfo.InvariantCulture)).Append(',')
                  .Append(status).Append("\r\n");
            }
            return sb.ToString();
        }

        static string Cell(string text)
        {
            text = text ?? "";
            if (text.Length > 0 && "=+-@\t\r".IndexOf(text[0]) >= 0) text = "'" + text;
            if (text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0) text = "\"" + text.Replace("\"", "\"\"") + "\"";
            return text;
        }

        // ================================================================ persistence (IHistory "clan/<yyyy-MM>")

        /// <summary>The history file of the month a scan belongs to ("clan/2026-11").</summary>
        public static string HistoryName(DateTime utc)
        {
            return "clan/" + Utc(utc).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        }

        /// <summary>Appends a scan to its month's file. Each member's own single-scan estimate is stored in <see cref="ClanMember.LastSeenUtc"/>.</summary>
        public static void Save(IHistory history, ClanSnapshot snapshot)
        {
            if (history == null || snapshot == null) return;
            var record = new ClanSnapshot { ScannedUtc = Utc(snapshot.ScannedUtc), ClanName = snapshot.ClanName, Note = snapshot.Note };
            foreach (ClanMember m in snapshot.Members ?? new List<ClanMember>())
            {
                if (m == null) continue;
                record.Members.Add(new ClanMember
                {
                    Name = m.Name, Role = m.Role, Power = m.Power, LastActiveText = m.LastActiveText,
                    LastSeenUtc = m.LastSeenUtc ?? LastSeenFromText(record.ScannedUtc, m.LastActiveText)
                });
            }
            history.Append(HistoryName(record.ScannedUtc), record);
        }

        /// <summary>Reads the newest snapshots of the last <paramref name="months"/> months (this one included).</summary>
        public static ClanHistory Load(IHistory history, DateTime nowUtc, int months = 3, int maxPerMonth = 500)
        {
            var h = new ClanHistory();
            if (history == null) return h;
            DateTime month = new DateTime(Utc(nowUtc).Year, Utc(nowUtc).Month, 1, 0, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < Math.Max(1, months); i++)
            {
                IList<ClanSnapshot> list;
                try { list = history.Read<ClanSnapshot>(HistoryName(month.AddMonths(-i)), maxPerMonth); }
                catch (Exception) { list = null; }
                if (list == null) continue;
                foreach (ClanSnapshot s in list) h.Add(s);
            }
            return h;
        }
    }
}
