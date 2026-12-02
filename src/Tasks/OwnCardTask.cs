using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Reads the owner's own combat card (DESIGN §9): Home -> "i" -> the profile popup, scrolling the stat list through SafeInput, then the season fairy
    /// popup (read only: it never presses Upgrade, never opens the chooser). The card goes to Knowledge.OwnCard and to history "own-card".
    /// </summary>
    public sealed class OwnCardTask : CoreTask
    {
        /// <summary>A card that could not be read completely is tried again after this long.</summary>
        public static readonly TimeSpan IncompleteRecheck = TimeSpan.FromHours(1);

        public override string Id { get { return TaskIds.OwnCard; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.OwnCard != null && settings.OwnCard.Enabled; }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            DateTime now = TaskHelpers.Now(ctx);
            TimeSpan refresh = TimeSpan.FromHours(Math.Max(1, ctx.Settings.OwnCard.RefreshHours));

            StatCard known = ctx.Knowledge.OwnCard;
            if (!ctx.Forced && known != null && known.Complete && now - known.CapturedUtc < refresh && known.CapturedUtc <= now)
                return TaskOutcome.Nothing("Own card is fresh (read " + TaskHelpers.Duration(now - known.CapturedUtc) + " ago).", known.CapturedUtc + refresh);
            return ReadCard(ctx, Id);
        }

        /// <summary>
        /// Reads the card now, whatever its age, and leaves the game on Home. Read only (navigation, the stat list scroll and the fairy popup), so another
        /// task may call it in the middle of its own work: the forge's Auto Forge run does when a stack of kept items waits on the anvil and the card is too
        /// old to decide them (the owner, 2026-12-02: Forge Upgrade stopped at the stack instead of selling the gear and going on). <paramref name="owner"/> is
        /// the task name every tap carries. Done when the card was read (it is in Knowledge.OwnCard then).
        /// </summary>
        internal static TaskOutcome ReadCard(TaskContext ctx, string owner)
        {
            DateTime now = TaskHelpers.Now(ctx);
            // --- the profile popup
            NavResult nav = TaskHelpers.GoTo(ctx, owner, ScreenId.OwnProfile);
            if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "your profile");

            var scanner = new Readers.ProfileScanner(ctx.Input, ctx.Ocr, ms => TaskHelpers.Pause(ctx, ms), () => TaskHelpers.IsCancelled(ctx));
            ProfileRead read = scanner.ReadFull(true, owner);
            if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();
            if (read == null || read.Card == null || !read.HeaderOk || read.Lines.Count < 3)
            {
                TaskOutcome fail = TaskHelpers.FailWithFrame(ctx, owner, ctx.Input.LastFrame, "Could not read your profile card", read == null ? null : string.Join("; ", read.Notes));
                TaskHelpers.GoHome(ctx, owner);
                return fail;
            }
            StatCard card = read.Card;
            card.Source = "own";
            card.CapturedUtc = now;

            // --- back to Home, then the fairy popup (read only)
            NavResult home = TaskHelpers.GoTo(ctx, owner, ScreenId.Home);
            if (!home.Arrived) return Publish(ctx, now, card, read, "the fairy was not read", TaskHelpers.NavFailure(ctx, home, "the home screen"));
            string fairyNote = ReadFairy(ctx, card, owner);
            TaskHelpers.GoHome(ctx, owner);
            return Publish(ctx, now, card, read, fairyNote, null);
        }

        /// <summary>Opens the fairy popup from Home and copies the equipped fairy's rule onto the card. Returns a short note (empty when it went well).</summary>
        static string ReadFairy(TaskContext ctx, StatCard card, string owner)
        {
            InputResult tap = ctx.Input.Tap(Catalog.Home.Fairy, ScreenId.Home, owner);
            if (!tap.Ok) return "the fairy button is not available (" + tap.Reason + ")";
            if (!tap.Sent) return "dry run: the fairy popup was not opened";
            WaitResult w = TaskHelpers.WaitFor(ctx, 4, ScreenId.FairyPopup);
            if (!w.Matched) return "the fairy popup did not open";
            Frame frame;
            FairyInfo info = TaskHelpers.ReadUntil(ctx, f => Readers.FairyPopup(f, ctx.Ocr), i => i.Effect != null, out frame, 3, 400);
            if (info == null || info.Effect == null) return "the fairy popup could not be read" + (info == null || info.Notes.Count == 0 ? "" : " (" + string.Join("; ", info.Notes) + ")");
            card.Fairy = info.Effect;
            return "";
        }

        static TaskOutcome Publish(TaskContext ctx, DateTime now, StatCard card, ProfileRead read, string fairyNote, TaskOutcome navProblem)
        {
            ctx.Knowledge.OwnCard = card;
            try
            {
                if (ctx.History != null) ctx.History.Append("own-card", card);
            }
            catch (Exception ex) { ctx.Warn("Could not write the own-card history: " + ex.Message); }

            DateTime next = now + (card.Complete ? TimeSpan.FromHours(Math.Max(1, ctx.Settings.OwnCard.RefreshHours)) : IncompleteRecheck);
            string summary = "Read your card: power " + Short(card.Power) + ", forge level " + card.ForgeLevel + ", " + card.Stats.Count + " stats"
                + (card.Fairy != null ? ", fairy " + (card.Fairy.Name ?? "?") : "")
                + (card.Complete ? "" : " (incomplete: " + (read.UnconfirmedPartialLines.Count > 0 ? string.Join(", ", read.UnconfirmedPartialLines) + " not confirmed" : "end of the list not confirmed") + ")")
                + ".";
            if (!string.IsNullOrEmpty(fairyNote)) summary += " Fairy: " + fairyNote + ".";
            if (navProblem != null)
            {
                // The card was read; only the way back failed. Report it, but keep the result.
                navProblem.Summary = summary + " " + navProblem.Summary;
                return navProblem;
            }
            return TaskOutcome.Done(summary, next);
        }

        static string Short(double v)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (v >= 1e12) return (v / 1e12).ToString("0.##", inv) + "t";
            if (v >= 1e9) return (v / 1e9).ToString("0.##", inv) + "b";
            if (v >= 1e6) return (v / 1e6).ToString("0.##", inv) + "m";
            if (v >= 1e3) return (v / 1e3).ToString("0.##", inv) + "k";
            return v.ToString("0.##", inv);
        }
    }
}
