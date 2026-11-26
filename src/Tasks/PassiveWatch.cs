using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>What a passive inspection did (read only: it never taps).</summary>
    public sealed class PassiveResult
    {
        /// <summary>True when the frame showed something passive watch understands (forged item, opponent profile, PvP result).</summary>
        public bool Handled;
        public string Summary = "";
    }

    /// <summary>
    /// Wave 3 contract. Called by the engine, when idle with the instance open and AutomationSettings.PassiveWatch on, with a
    /// fresh frame and its classification. MUST NOT tap, swipe or navigate (ctx.Input may only be used for Capture/Look).
    /// Publishes into ctx.Knowledge (Gear for a forged item, odds for an opponent profile) and history.
    /// <para>
    /// This implementation never touches <see cref="TaskContext.Input"/> at all: it works from the frame it is given.
    /// <list type="bullet">
    /// <item><b>Forged item</b>: both cards are compared with the equipped piece against the own card (the same code as ForgeTask), published to
    /// Knowledge.Gear with <c>Passive = true</c> and appended to the "gear" history. The same popup is compared once however many polls see it.</item>
    /// <item><b>Opponent profile</b>: the visible page of the profile is read (no scrolling: that would be input) and the odds against the own card
    /// are published to Knowledge.Pvp as a single-candidate scan whose note starts with "Passive". When the owner scrolls the stat list himself the
    /// lines he reveals are added to the same opponent and the odds are refreshed.</item>
    /// <item><b>PvP result</b>: appended to the "pvp-fights" history (with the odds we had for that opponent when one was scanned).</item>
    /// </list>
    /// State that makes polls idempotent is kept per <see cref="Knowledge"/> and cleared when a different known screen shows.
    /// </para>
    /// </summary>
    public static class PassiveWatch
    {
        /// <summary>Simulator options for the passive odds (null = defaults). A test seam; tests lower the seed counts.</summary>
        public static OddsOptions Odds;

        sealed class State
        {
            public readonly object Gate = new object();
            public string ForgedSignature;
            public string OpponentKey;
            public Dictionary<string, double> OpponentLines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            public string OwnStamp;
            public string ResultSignature;
        }

        static readonly ConditionalWeakTable<Knowledge, State> states = new ConditionalWeakTable<Knowledge, State>();

        /// <summary>
        /// Marks the forged-item popup with this <see cref="BattleGear.Signature"/> as already compared, so passive watch does not compare it again
        /// (Auto forge gear compared and decided it itself; a second, "passive" comparison would add a duplicate history row and say the owner forged it).
        /// Cleared like any other seen popup once a different known screen shows.
        /// </summary>
        public static void MarkSeen(Knowledge knowledge, string forgedSignature)
        {
            if (knowledge == null) return;
            State st = states.GetValue(knowledge, k => new State());
            lock (st.Gate) st.ForgedSignature = forgedSignature;
        }

        public static PassiveResult Inspect(TaskContext ctx, Frame frame, Classification classification)
        {
            var result = new PassiveResult();
            if (ctx == null || frame == null || classification == null || ctx.Knowledge == null) return result;
            // Home with the blue Auto button: no run is going, so an Auto Forge run interrupted by a closed game did not resume and a later spinner is not Anvil Aide's
            if (classification.Id == ScreenId.Home && classification.Confidence >= ScreenClassifier.Trusted) ctx.Knowledge.AutoForgeInterruptedUtc = null;
            try
            {
                if (ctx.Settings != null && !ctx.Settings.PassiveWatch) return result;
                State st = states.GetValue(ctx.Knowledge, k => new State());
                lock (st.Gate)
                {
                    // A different known screen ends whatever popup was being watched, so the next one is handled afresh.
                    if (classification.Confidence >= ScreenClassifier.Trusted && classification.Id != ScreenId.Unknown)
                    {
                        if (classification.Id != ScreenId.ForgedItem) st.ForgedSignature = null;
                        if (classification.Id != ScreenId.OpponentProfile) { st.OpponentKey = null; st.OpponentLines.Clear(); st.OwnStamp = null; }
                        if (classification.Id != ScreenId.PvpResult) st.ResultSignature = null;
                    }
                    if (classification.Confidence < ScreenClassifier.Trusted) return result;
                    switch (classification.Id)
                    {
                        case ScreenId.ForgedItem: return Forged(ctx, frame, st, result);
                        case ScreenId.OpponentProfile: return Opponent(ctx, frame, st, result);
                        case ScreenId.PvpResult: return Fight(ctx, frame, st, result);
                        case ScreenId.Home: if (classification.ItemWaiting) return WaitingOnAnvil(ctx, result); break;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Passive watch failed: " + ex.GetType().Name + ": " + ex.Message);
                result.Summary = "Passive watch could not read the screen: " + ex.Message;
            }
            return result;
        }

        // ================================================================ an item waiting on the anvil

        /// <summary>
        /// Home shows an item card where the anvil and its hammer count belong (the game kept it, e.g. after a crash in the middle of an Auto Forge run). Passive watch never taps: it
        /// only says so, once. Auto forge gear (or forging gear for crowns for the forge upgrade) opens it in its next run; with both off it stays.
        /// </summary>
        static PassiveResult WaitingOnAnvil(TaskContext ctx, PassiveResult result)
        {
            result.Handled = true;
            bool gear = ctx.Settings != null && ctx.Settings.Forge != null && ctx.Settings.Forge.AutoForgeGear;
            bool crowns = ctx.Settings != null && ctx.Settings.ForgeUpgrade != null && ctx.Settings.ForgeUpgrade.Enabled && ctx.Settings.ForgeUpgrade.ForgeForCrowns;
            result.Summary = "A forged item is waiting on the anvil (the hammer count is hidden under it). "
                + (gear || crowns ? (gear ? "Auto forge gear" : "Forging gear for crowns") + " opens it on its next run." : "Auto forge gear and forging gear for crowns are off, so it is left alone: tap it to open it.");
            return result;
        }

        // ================================================================ forged item

        static PassiveResult Forged(TaskContext ctx, Frame frame, State st, PassiveResult result)
        {
            result.Handled = true;
            if (ctx.Settings != null && ctx.Settings.Forge != null && !ctx.Settings.Forge.Compare) { result.Summary = "A forged item is on screen; comparing it is switched off."; return result; }
            ForgedItemInfo info = Readers.ForgedItem(frame, ctx.Ocr);
            if (!BattleGear.Readable(info)) { result.Summary = "A forged item is on screen but it could not be read yet."; return result; }
            // After an Equip the game keeps the popup with the cards swapped: the "new" card is then the item that was worn, so comparing the pair says nothing.
            if (BattleGear.LooksSwapped(info)) { result.Summary = "A forged item popup shows an item that was just equipped; nothing to compare."; return result; }
            string sig = BattleGear.Signature(info, ctx.Knowledge.OwnCard);
            if (sig == st.ForgedSignature) { result.Summary = "Forged item already compared."; return result; }
            string note;
            GearCompare gear = BattleGear.Compare(ctx, info, true, out note);
            st.ForgedSignature = sig;
            BattleGear.Record(ctx, gear);
            result.Summary = BattleGear.Describe(gear) + (note == null ? "" : " (" + note + ")");
            return result;
        }

        // ================================================================ opponent profile

        static PassiveResult Opponent(TaskContext ctx, Frame frame, State st, PassiveResult result)
        {
            result.Handled = true;
            DateTime now = ctx.Clock.UtcNow;
            StatCard own = ctx.Knowledge.OwnCard;
            string problem = BattlePvp.OwnCardProblem(own, now, ctx.Settings);
            if (problem != null) { result.Summary = "An opponent's profile is open; odds need my stats first (" + problem + ")."; return result; }

            ProfileRead read = Readers.Profile(frame, ctx.Ocr, false);
            if (read == null || read.Card == null || !read.HeaderOk || !(read.Card.TotalDamage > 0) || !(read.Card.TotalHealth > 0))
            { result.Summary = "An opponent's profile is open but its header could not be read yet."; return result; }

            StatCard card = read.Card;
            string key = (card.Name ?? "") + "|" + card.Power.ToString("R", CultureInfo.InvariantCulture) + "|" + card.TotalDamage.ToString("R", CultureInfo.InvariantCulture)
                + "|" + card.TotalHealth.ToString("R", CultureInfo.InvariantCulture);
            string ownStamp = own.CapturedUtc.Ticks + "/" + own.TotalDamage.ToString("R", CultureInfo.InvariantCulture) + "/" + own.TotalHealth.ToString("R", CultureInfo.InvariantCulture);
            bool newOpponent = key != st.OpponentKey;
            if (newOpponent) { st.OpponentKey = key; st.OpponentLines.Clear(); st.OwnStamp = null; }

            // Lines that are fully visible are kept; the owner may scroll the list himself and reveal more.
            bool grew = newOpponent;
            foreach (StatLine l in read.Lines)
            {
                if (!l.FullyVisible) continue;
                double old;
                if (!st.OpponentLines.TryGetValue(l.Stat, out old) || Math.Abs(old - l.Percent) > 1e-9) { st.OpponentLines[l.Stat] = l.Percent; grew = true; }
            }
            if (!grew && st.OwnStamp == ownStamp) { result.Summary = "Opponent's odds already shown."; return result; }
            st.OwnStamp = ownStamp;

            StatCard merged = card.Clone();
            merged.Stats = new Dictionary<string, double>(st.OpponentLines, StringComparer.OrdinalIgnoreCase);
            bool ranged = merged.Stats.ContainsKey("Ranged Damage"), melee = merged.Stats.ContainsKey("Melee Damage");
            merged.Weapon = ranged && !melee ? WeaponKind.Ranged : melee && !ranged ? WeaponKind.Melee : WeaponKind.Unknown;
            merged.Source = "opponent";
            merged.CapturedUtc = now;
            merged.Complete = false;   // the visible page only

            OddsResult odds = Combat.Odds.Estimate(own, merged, Odds);
            var candidate = new PvpCandidate
            {
                Row = -1, Card = merged, Stars = 0, Odds = odds,
                WinProbability = odds.Valid ? odds.WinProbability : 0, WinLow = odds.Valid ? odds.WinLow : 0, WinHigh = odds.Valid ? odds.WinHigh : 0
            };
            var scan = new PvpScan
            {
                ScannedUtc = now, Own = own, Candidates = new List<PvpCandidate> { candidate }, Tickets = -1, Rank = -1,
                Note = "Passive: " + (merged.Name ?? "an opponent") + " from the visible page of their profile (" + merged.Stats.Count
                    + " stat line(s) seen; scroll the list to add more). " + (odds.Valid ? BattleSupport.Pct(odds.WinProbability) + " to win, between " + BattleSupport.Pct(odds.WinLow) + " and " + BattleSupport.Pct(odds.WinHigh) + "." : "No odds: " + odds.Summary)
            };
            BattlePvp.Record(ctx, scan);
            result.Summary = scan.Note;
            return result;
        }

        // ================================================================ PvP result

        static PassiveResult Fight(TaskContext ctx, Frame frame, State st, PassiveResult result)
        {
            result.Handled = true;
            PvpResultInfo r = Readers.PvpResult(frame, ctx.Ocr);
            if (r == null || r.Confidence < 0.5 || r.Outcome == Game.FightOutcome.Unknown) { result.Summary = "A PvP result is on screen but could not be read yet."; return result; }
            string sig = r.Outcome + "|" + (r.Stars.HasValue ? r.Stars.Value.ToString(CultureInfo.InvariantCulture) : "") + "|" + r.OwnName + "|" + r.OpponentName;
            if (sig == st.ResultSignature) { result.Summary = "PvP result already recorded."; return result; }
            st.ResultSignature = sig;

            PvpCandidate known = null;
            PvpScan scan = ctx.Knowledge.Pvp;
            if (scan != null && scan.Candidates != null && !string.IsNullOrEmpty(r.OpponentName))
                known = scan.Candidates.FirstOrDefault(c => c.Card != null && BattleSupport.SameName(c.Card.Name, r.OpponentName));
            BattlePvp.RecordFight(ctx, new PvpFightRecord
            {
                Utc = ctx.Clock.UtcNow, Passive = true, Row = known == null ? -1 : known.Row, Opponent = r.OpponentName, Outcome = r.Outcome.ToString(), Stars = r.Stars ?? 0,
                PredictedWin = known != null && known.Odds != null && known.Odds.Valid ? known.WinProbability : (double?)null,
                PredictedLow = known != null && known.Odds != null && known.Odds.Valid ? known.WinLow : (double?)null,
                PredictedHigh = known != null && known.Odds != null && known.Odds.Valid ? known.WinHigh : (double?)null,
                Own = ctx.Knowledge.OwnCard, OpponentCard = known == null ? null : known.Card, Note = "watched, not fought by Anvil Aide"
            });
            result.Summary = "PvP result recorded: " + r.Outcome + (r.Stars.HasValue ? " " + (r.Stars.Value >= 0 ? "+" : "") + r.Stars.Value + " stars" : "") + (r.OpponentName == null ? "" : " vs " + r.OpponentName)
                + (known != null && known.Odds != null && known.Odds.Valid ? " (we gave " + BattleSupport.Pct(known.WinProbability) + " to win)" : "") + ".";
            return result;
        }
    }
}
