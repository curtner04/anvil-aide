using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;

namespace AnvilAide.Tasks
{
    /// <summary>One item card as stored in the "gear" history.</summary>
    public sealed class GearItemRecord
    {
        public string Name, Age, PrimaryStat, Weapon;
        public int Level;
        public double PrimaryValue;
        public Dictionary<string, double> Stats = new Dictionary<string, double>();
    }

    /// <summary>A forged-item comparison as appended to the "gear" history.</summary>
    public sealed class GearRecord
    {
        public DateTime Utc;
        public bool Passive;
        public GearItemRecord Equipped, New;
        public string Verdict, Decision, Explanation;
        /// <summary>Why Auto forge gear decided as it did (GearPolicy), or why it left the popup alone. Null for a passive comparison.</summary>
        public string Reason;
        public double DpsChangePercent, SurvivabilityChangePercent;
        public double? WinBefore, WinAfter;
        public bool Estimate = true;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// The forged-item comparison shared by ForgeTask (its own Auto Forge run) and PassiveWatch (the owner forged by hand): read both
    /// cards, compare them with the equipped piece through <see cref="ItemDelta"/> against the own card, publish
    /// <see cref="Knowledge.Gear"/> and append the "gear" history. Nothing here taps.
    /// </summary>
    public static class BattleGear
    {
        public const string HistoryName = "gear";

        /// <summary>Test seam: options for the odds against the last scanned opponents (null = ItemDelta's defaults).</summary>
        public static int OddsSeeds = 300;

        /// <summary>True when both cards were read well enough to compare (name-independent: a primary stat and a value each).</summary>
        public static bool Readable(ForgedItemInfo info)
        {
            return info != null && info.Equipped != null && info.New != null
                && !string.IsNullOrEmpty(info.Equipped.PrimaryStat) && info.Equipped.PrimaryValue > 0
                && !string.IsNullOrEmpty(info.New.PrimaryStat) && info.New.PrimaryValue > 0;
        }

        public static string VerdictOf(ItemDeltaResult delta)
        {
            if (delta == null || delta.Hypothetical == null) return "unknown";
            switch (delta.Verdict)
            {
                case ItemVerdict.Equip: return "better";
                case ItemVerdict.Mixed: return "mixed";
                default: return "worse";   // Keep, or Same (no gain: nothing to equip)
            }
        }

        /// <summary>
        /// Builds the comparison. Never throws: an unreadable popup or a missing own card gives verdict "unknown" with a null delta.
        /// </summary>
        public static GearCompare Compare(TaskContext ctx, ForgedItemInfo info, bool passive, out string note)
        {
            note = null;
            var gear = new GearCompare { CapturedUtc = ctx.Clock.UtcNow, Passive = passive, Decision = "left for the owner" };
            if (info != null) { gear.Equipped = info.Equipped; gear.New = info.New; }
            if (!Readable(info)) { note = "the forged item popup could not be read well enough to compare"; return gear; }
            StatCard own = ctx.Knowledge.OwnCard;
            if (own == null || !(own.TotalDamage > 0) || !(own.TotalHealth > 0)) { note = "no own stat card yet (the My stats task has not read it)"; return gear; }
            try
            {
                var options = new ItemDeltaOptions { OddsSeeds = Math.Max(50, OddsSeeds) };
                // the worn item's share of your base, from the base measured on earlier Equips (a narrow band), when one is known
                GearBase.Apply(ctx.Knowledge.GearBase, info.Equipped, ctx.Clock.UtcNow, options);
                PvpScan scan = ctx.Knowledge.Pvp;
                if (scan != null && scan.Candidates != null)
                {
                    var opponents = scan.Candidates.Where(c => c != null && c.Card != null && c.Card.TotalDamage > 0 && c.Card.TotalHealth > 0).Select(c => c.Card).Take(5).ToList();
                    if (opponents.Count > 0) options.Opponents = opponents;
                }
                // The build chosen in Settings > Stat goals (auto: the card's own weapon) decides whether Ranged or Melee Damage counts.
                StatCard judged = ctx.Settings != null && ctx.Settings.Goals != null ? ctx.Settings.Goals.CardFor(own) : own;
                gear.Delta = ItemDelta.Compute(judged, info.Equipped, info.New, options);
                gear.Verdict = VerdictOf(gear.Delta);
                if (gear.Delta.Hypothetical == null) note = gear.Delta.Explanation;
            }
            catch (Exception ex)
            {
                note = "the comparison failed: " + ex.Message;
                gear.Delta = null; gear.Verdict = "unknown";
            }
            return gear;
        }

        /// <summary>One line for the log and the dashboard.</summary>
        public static string Describe(GearCompare g)
        {
            if (g == null) return "";
            string name = g.New != null && !string.IsNullOrEmpty(g.New.Name) ? g.New.Name : "the new item";
            if (g.Delta == null || g.Verdict == "unknown") return "Forged " + name + ": could not compare it with the equipped item.";
            return "Forged " + name + ": " + g.Verdict + " (damage " + ItemSigned(g.Delta.DpsChangePercent) + ", survivability " + ItemSigned(g.Delta.SurvivabilityChangePercent) + ", estimate).";
        }

        static string ItemSigned(double v)
        {
            return (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>
        /// A comparison that was not made (the popup or the own card cannot be trusted): the two cards as read, verdict "unknown", no numbers,
        /// "left for the owner". Used instead of <see cref="Compare"/> so a stale own card never produces a (nonsense) comparison in the history.
        /// </summary>
        public static GearCompare Unjudged(TaskContext ctx, ForgedItemInfo info)
        {
            var gear = new GearCompare { CapturedUtc = ctx.Clock.UtcNow, Passive = false, Decision = "left for the owner" };
            if (info != null) { gear.Equipped = info.Equipped; gear.New = info.New; }
            return gear;
        }

        // ---------------------------------------------------------------- the swap after an Equip

        /// <summary>
        /// In this game version Equip does not close the popup: the new item becomes the equipped one (still marked NEW!) and the item that was worn
        /// moves to the lower card with Sell / Equip. True for that shape (upper card marked NEW, lower card not). Says nothing about whose swap it is.
        /// </summary>
        public static bool LooksSwapped(ForgedItemInfo info)
        {
            return Readable(info) && info.Equipped.IsNew && !info.New.IsNew;
        }

        /// <summary>
        /// Two item cards are the same item: same primary stat and value, same weapon kind (when both are known) and the same substat lines with the
        /// same values. Names and levels are not compared: they are read less reliably than the numbers (a Quantum name may be missing).
        /// </summary>
        public static bool SameItem(ItemCard a, ItemCard b)
        {
            if (a == null || b == null) return false;
            if (string.IsNullOrEmpty(a.PrimaryStat) || !string.Equals(a.PrimaryStat, b.PrimaryStat, StringComparison.OrdinalIgnoreCase)) return false;
            if (!(a.PrimaryValue > 0) || Math.Abs(a.PrimaryValue - b.PrimaryValue) > 0.001 * a.PrimaryValue) return false;
            if (a.Weapon != WeaponKind.Unknown && b.Weapon != WeaponKind.Unknown && a.Weapon != b.Weapon) return false;
            var sa = a.Stats ?? new Dictionary<string, double>(); var sb = b.Stats ?? new Dictionary<string, double>();
            if (sa.Count != sb.Count) return false;
            foreach (var kv in sa)
            {
                double other;
                if (!sb.TryGetValue(kv.Key, out other) || Math.Abs(kv.Value - other) > 0.011) return false;
            }
            return true;
        }

        /// <summary>The same popup read twice: both cards are the same items.</summary>
        public static bool SamePopup(ForgedItemInfo a, ForgedItemInfo b)
        {
            return a != null && b != null && SameItem(a.Equipped, b.Equipped) && SameItem(a.New, b.New);
        }

        /// <summary>
        /// Why <paramref name="after"/> is not the swapped popup of <paramref name="before"/> (the popup an Equip was tapped on), or null when it is:
        /// the upper (equipped) card holds the item that was just equipped and is marked NEW, and the lower card holds the item that was worn.
        /// </summary>
        public static string SwapMismatch(ForgedItemInfo before, ForgedItemInfo after)
        {
            if (before == null || !Readable(before)) return "the popup before the Equip was not read";
            if (!Readable(after) || after.Confidence < 1) return "the swapped popup was not read completely";
            if (!after.Equipped.IsNew || after.New.IsNew) return "the cards are not marked as a swap";
            if (!SameItem(before.New, after.Equipped)) return "the equipped card is not the item that was just equipped";
            if (!SameItem(before.Equipped, after.New)) return "the lower card is not the item that was worn";
            return null;
        }

        sealed class Swap { public ForgedItemInfo Before; }

        static readonly ConditionalWeakTable<Knowledge, Swap> swaps = new ConditionalWeakTable<Knowledge, Swap>();

        /// <summary>Remembers the popup an Equip was just tapped on, so the swapped popup that follows can be verified against it.</summary>
        public static void SetPendingSwap(TaskContext ctx, ForgedItemInfo before)
        {
            Swap s = swaps.GetValue(ctx.Knowledge, k => new Swap());
            lock (s) s.Before = before;
        }

        /// <summary>The popup the last Equip was tapped on while its replaced item is still unsold, or null.</summary>
        public static ForgedItemInfo PendingSwap(TaskContext ctx)
        {
            Swap s;
            if (ctx.Knowledge == null || !swaps.TryGetValue(ctx.Knowledge, out s)) return null;
            lock (s) return s.Before;
        }

        public static void ClearPendingSwap(TaskContext ctx)
        {
            Swap s;
            if (ctx.Knowledge != null && swaps.TryGetValue(ctx.Knowledge, out s)) lock (s) s.Before = null;
        }

        /// <summary>
        /// Appends "Sold the replaced X" to the gear history: the item that was worn before an Equip is sold from the swapped popup. The record
        /// pairs the item now worn (Equipped) with the replaced one (New). The swapped popup is marked seen for passive watch. Does not touch
        /// <see cref="Knowledge.Gear"/>: that stays the comparison the Equip was decided on.
        /// </summary>
        public static void RecordReplacedSale(TaskContext ctx, ForgedItemInfo swapped, string reason)
        {
            PassiveWatch.MarkSeen(ctx.Knowledge, Signature(swapped, ctx.Knowledge.OwnCard));
            var r = new GearRecord
            {
                Utc = ctx.Clock.UtcNow, Passive = false, Equipped = Item(swapped.Equipped), New = Item(swapped.New), Verdict = "worse", Decision = "sold", Reason = reason,
                Explanation = "The item that was worn before Anvil Aide equipped the new one. It was sold without a second decision."
            };
            BattleSupport.TryAppend(ctx, HistoryName, r);
        }

        // ---------------------------------------------------------------- a popup that was left for the owner

        sealed class Waiting { public string Signature, Reason; public bool StatsOnly; }

        static readonly ConditionalWeakTable<Knowledge, Waiting> waiting = new ConditionalWeakTable<Knowledge, Waiting>();

        /// <summary>Remembers that the popup with this <see cref="Signature"/> (and this own card) was left for the owner, so it is not decided and recorded again.</summary>
        public static void Wait(TaskContext ctx, string signature, string reason, bool statsOnly)
        {
            Waiting w = waiting.GetValue(ctx.Knowledge, k => new Waiting());
            lock (w) { w.Signature = signature; w.Reason = reason; w.StatsOnly = statsOnly; }
        }

        /// <summary>True when the popup with this signature is the one last left for the owner and the own card has not changed since (the signature holds the own card).</summary>
        public static bool IsWaiting(TaskContext ctx, string signature, out string reason, out bool statsOnly)
        {
            statsOnly = false;
            reason = null;
            Waiting w;
            if (string.IsNullOrEmpty(signature) || !waiting.TryGetValue(ctx.Knowledge, out w)) return false;
            lock (w) { if (w.Signature != signature) return false; reason = w.Reason; statsOnly = w.StatsOnly; return true; }
        }

        /// <summary>Forgets the popup that was left (it was decided, or the game left the popup).</summary>
        public static void ClearWaiting(TaskContext ctx)
        {
            Waiting w;
            if (ctx.Knowledge != null && waiting.TryGetValue(ctx.Knowledge, out w)) lock (w) { w.Signature = null; w.Reason = null; }
        }

        /// <summary>
        /// The Gear page's Decision line. A green item (verdict "better") that was not equipped says why, so the pill and the decision never
        /// seem to disagree. Other decisions are shown as they are.
        /// </summary>
        public static string DecisionLine(GearCompare g)
        {
            if (g == null || string.IsNullOrWhiteSpace(g.Decision)) return "";
            if (g.Kept == KeptNew) return "You kept the new item: your stats now include it (an estimate until My stats reads your card again), and the next item is compared with it.";
            if (g.Kept == KeptOld) return "You kept your old item: your stats are unchanged.";
            string line = "Decision: " + g.Decision.Replace("the owner", "you").TrimEnd('.', ' ');
            string why = g.Reason;
            if (g.Verdict == "better" && g.Decision != "equipped" && !string.IsNullOrWhiteSpace(why))
            {
                foreach (string prefix in new[] { "left for the owner: ", "sold: " })
                    if (why.StartsWith(prefix, StringComparison.Ordinal)) { why = why.Substring(prefix.Length); break; }
                line += ": " + why.Replace("the owner", "you").Trim().TrimEnd('.');
            }
            return line + ".";
        }

        /// <summary>Publishes the comparison and appends it to the history. A comparison Auto forge gear itself made also marks its popup as seen for passive watch.</summary>
        public static void Record(TaskContext ctx, GearCompare gear, string reason = null)
        {
            gear.Reason = reason;
            ctx.Knowledge.Gear = gear;
            if (!gear.Passive && gear.Equipped != null && gear.New != null)
                PassiveWatch.MarkSeen(ctx.Knowledge, Signature(new ForgedItemInfo { Equipped = gear.Equipped, New = gear.New }, ctx.Knowledge.OwnCard));
            var r = new GearRecord
            {
                Utc = gear.CapturedUtc, Passive = gear.Passive, Equipped = Item(gear.Equipped), New = Item(gear.New), Verdict = gear.Verdict, Decision = gear.Decision, Reason = reason
            };
            if (gear.Delta != null)
            {
                r.DpsChangePercent = gear.Delta.DpsChangePercent;
                r.SurvivabilityChangePercent = gear.Delta.SurvivabilityChangePercent;
                r.WinBefore = gear.Delta.WinProbabilityBefore;
                r.WinAfter = gear.Delta.WinProbabilityAfter;
                r.Explanation = gear.Delta.Explanation;
                r.Estimate = gear.Delta.Estimate;
                r.Warnings.AddRange(gear.Delta.Warnings ?? new List<string>());
            }
            BattleSupport.TryAppend(ctx, HistoryName, r);
        }

        static GearItemRecord Item(ItemCard c)
        {
            if (c == null) return null;
            return new GearItemRecord
            {
                Name = c.Name, Age = c.Age, Level = c.Level, PrimaryStat = c.PrimaryStat, PrimaryValue = c.PrimaryValue, Weapon = c.Weapon.ToString(),
                Stats = new Dictionary<string, double>(c.Stats ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase)
            };
        }

        /// <summary>The <see cref="Signature(ForgedItemInfo, StatCard)"/> of a popup with these two cards.</summary>
        public static string Signature(ItemCard equipped, ItemCard forged, StatCard own)
        {
            return Signature(new ForgedItemInfo { Equipped = equipped, New = forged }, own);
        }

        /// <summary>A key that is the same for the same popup read twice (used to skip a popup that is still on screen).</summary>
        public static string Signature(ForgedItemInfo info, StatCard own, bool waitingOnly = false)
        {
            if (info == null) return "";
            Func<ItemCard, string> one = c => c == null ? "-" : (c.Age + "|" + c.Name + "|" +
                (waitingOnly ? c.Weapon + "/" + c.GameArrow + "/" + c.IsNew : "" + c.Level) + "|" + c.PrimaryStat + "|" + c.PrimaryValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "|"
                + string.Join(",", (c.Stats ?? new Dictionary<string, double>()).OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => k.Key + "=" + k.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture))));
            return one(info.Equipped) + "||" + one(info.New) + "||" + (own == null ? "noown" : own.CapturedUtc.Ticks + "/" + own.TotalDamage.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "/" + own.TotalHealth.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "/" + own.Source);
        }

        public const string KeptNew = "new", KeptOld = "equipped";

        /// <summary>Why "which did you keep" cannot be answered for this comparison now, or null (the Gear page disables its buttons with this text).</summary>
        public static string KeepProblem(GearCompare g)
        {
            if (g == null || g.New == null || g.Equipped == null) return "There is no compared item.";
            if (g.Decision == "equipped") return "Auto forge gear equipped this item itself.";
            if (g.Decision == "sold") return "Auto forge gear sold this item.";
            return null;
        }

        /// <summary>
        /// "Which did you keep?" on the Gear page (0.4.1; the owner, 2026-11-19: "I should be able to pick (in AA) which item I kept and have it automatically
        /// recalculate my stats so I don't have to re-run my stats each time I get a new piece of gear"). <paramref name="keptNew"/>: the comparison's
        /// hypothetical card becomes the own card, exactly as after Auto forge gear's own Equip (<see cref="AfterEquip"/>: Source "hypothetical", not Complete,
        /// the old capture time and power, so Auto forge gear still waits for a real read and My stats reads the card again when it can). When the own card
        /// changed since the comparison (an earlier item kept) the swap is worked out again from the card held now. Keeping the old item changes nothing,
        /// and switching back to it restores the card from before. When My stats has read the card since the item was seen, the card already shows what is
        /// worn and is left alone. Returns an error text, or null with <paramref name="message"/> saying what was done. Never touches the device.
        /// </summary>
        public static string MarkKept(Knowledge k, bool keptNew, DateTime now, out string message, GoalOptions goals = null)
        {
            message = null;
            GearCompare g = k == null ? null : k.Gear;
            string problem = KeepProblem(g);
            if (problem != null) return problem;
            string want = keptNew ? KeptNew : KeptOld;
            if (g.Kept == want) { message = keptNew ? "Already noted: you kept the new item." : "Already noted: you kept your old item."; return null; }

            StatCard own = k.OwnCard;
            GearCompare next = Copy(g);
            next.Kept = want; next.KeptUtc = now;
            if (!keptNew)
            {
                // Switching back from "new": restore the card from before, unless My stats has read a real card since.
                if (g.Kept == KeptNew && g.OwnCardBeforeKept != null && IsHypothetical(own) && own.CapturedUtc == g.OwnCardBeforeKept.CapturedUtc)
                {
                    StatCard back = g.OwnCardBeforeKept.Clone();
                    next.OwnCardBeforeKept = null;
                    k.OwnCard = back;
                    PassiveWatch.MarkSeen(k, Signature(g.Equipped, g.New, back));
                    message = "Noted: you kept your old item. Your stats are back to what they were before.";
                }
                else message = "Noted: you kept your old item. Your stats are unchanged.";
                k.Gear = next;
                return null;
            }

            if (own == null || !(own.TotalDamage > 0) || !(own.TotalHealth > 0)) return "Your stats have not been read yet (My stats), so there is nothing to recalculate.";
            if (!IsHypothetical(own) && own.CapturedUtc > g.CapturedUtc)
            {
                k.Gear = next;
                message = "Noted: you kept the new item. My stats read your card after this item was seen, so your stats already include it.";
                return null;
            }

            ItemDeltaResult delta = g.Delta;
            bool sameCard = delta != null && Close(delta.TotalDamageBefore, own.TotalDamage) && Close(delta.TotalHealthBefore, own.TotalHealth);
            if (!sameCard || delta.Hypothetical == null)
            {
                try { delta = ItemDelta.Compute(goals == null ? own : goals.CardFor(own), g.Equipped, g.New); }
                catch (Exception ex) { return "Your stats could not be recalculated: " + ex.Message; }
            }
            if (delta == null || delta.Hypothetical == null) return "Your stats could not be recalculated" + (delta == null || string.IsNullOrEmpty(delta.Explanation) ? "." : ": " + delta.Explanation);

            StatCard h = delta.Hypothetical.Clone();
            h.Source = "hypothetical"; h.Complete = false; h.CapturedUtc = own.CapturedUtc;
            h.Power = own.Power;
            if (string.IsNullOrEmpty(h.Name)) h.Name = own.Name;
            KeepReadWeapon(h, own, g.New);
            next.OwnCardBeforeKept = own.Clone();
            k.OwnCard = h;
            // The popup may still be on screen: with the new card its signature changes, and passive watch must not compare it again against a card that already wears it.
            PassiveWatch.MarkSeen(k, Signature(g.Equipped, g.New, h));
            k.Gear = next;
            message = "Noted: you kept the new item. Your stats now include it (Total Damage " + BattleSupport.Amount(h.TotalDamage) + ", Total Health " + BattleSupport.Amount(h.TotalHealth)
                + "), an estimate until My stats reads your card again.";
            return null;
        }

        /// <summary>
        /// The comparison judged a card carrying the build chosen in Settings (<see cref="GoalOptions.CardFor"/>); the published card keeps the weapon that
        /// was read, unless the new item is a weapon whose kind was read (then that is the weapon now worn).
        /// </summary>
        static void KeepReadWeapon(StatCard h, StatCard own, ItemCard candidate)
        {
            if (candidate == null || candidate.Weapon == WeaponKind.Unknown) h.Weapon = own.Weapon;
        }

        static bool IsHypothetical(StatCard c) { return c != null && string.Equals(c.Source, "hypothetical", StringComparison.OrdinalIgnoreCase); }

        static bool Close(double a, double b) { return Math.Abs(a - b) <= Math.Max(1e-6, Math.Abs(b) * 1e-6); }

        static GearCompare Copy(GearCompare g)
        {
            return new GearCompare
            {
                CapturedUtc = g.CapturedUtc, Equipped = g.Equipped, New = g.New, Delta = g.Delta, Verdict = g.Verdict, Decision = g.Decision, Reason = g.Reason, Passive = g.Passive,
                Kept = g.Kept, KeptUtc = g.KeptUtc, OwnCardBeforeKept = g.OwnCardBeforeKept
            };
        }

        /// <summary>
        /// After Equip the own card is out of date. Publishes the comparison's hypothetical card (flagged Source "hypothetical", not
        /// Complete, original capture time kept) so later comparisons and odds start from the new gear until the My stats task re-reads it.
        /// </summary>
        public static void AfterEquip(TaskContext ctx, GearCompare gear)
        {
            StatCard own = ctx.Knowledge.OwnCard;
            if (gear != null && own != null) GearBase.NoteEquip(ctx, own, gear.Equipped, gear.New);
            if (gear == null || gear.Delta == null || gear.Delta.Hypothetical == null || own == null) return;
            StatCard h = gear.Delta.Hypothetical.Clone();
            h.Source = "hypothetical"; h.Complete = false; h.CapturedUtc = own.CapturedUtc;
            // The hypothetical card has no power of its own (Analysis clears it). Keeping the last READ power makes the engine's Home power check
            // (CheckHomePower: the name plate against the card) see the new gear and read My stats again soon.
            h.Power = own.Power;
            if (string.IsNullOrEmpty(h.Name)) h.Name = own.Name;
            KeepReadWeapon(h, own, gear.New);
            ctx.Knowledge.OwnCard = h;
        }
    }
}
