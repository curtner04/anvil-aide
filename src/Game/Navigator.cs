using System;
using System.Collections.Generic;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Game
{
    /// <summary>Why <see cref="Navigator.GoTo"/> stopped without arriving. The caller decides what to do (DESIGN.md section 5).</summary>
    public enum Blocker
    {
        None,
        /// <summary>The announcement popup: back off about 30 minutes.</summary>
        Maintenance,
        /// <summary>Servers unavailable: wait 60 s, then <see cref="Navigator.Reconnect"/>.</summary>
        ConnectionLost,
        /// <summary>The account is open on another device: stop and pause; never reconnect (it would sign the phone out).</summary>
        LoggedInElsewhere,
        /// <summary>The BlueStacks launcher or the Play page is showing: the caller launches the game (<see cref="SafeInput.LaunchGame"/>).</summary>
        Landscape,
        /// <summary>The screen could not be recognised: stop, a diagnostics frame is saved by SafeInput on refusals.</summary>
        Unknown,
        /// <summary>A PvP battle is running (it ends by itself within 60 s).</summary>
        BattleInProgress,
        /// <summary>The forged-item popup waits for a Sell/Equip decision that only the forge logic may make.</summary>
        NeedsDecision,
        /// <summary>SafeInput refused a tap (see <see cref="NavResult.Refusal"/>).</summary>
        Refused,
        /// <summary>The screen did not change after a tap, repeatedly.</summary>
        Stuck,
        /// <summary>The requested destination cannot be reached by Navigator (for example a specific tech tree).</summary>
        Unsupported,
        /// <summary>The step limit was reached.</summary>
        TooManySteps,
        /// <summary>
        /// Only for the destination <see cref="ScreenId.ClanMembers"/>: the clan icon opened the "Join a Clan" window, so the player is not in a clan.
        /// The window is left open; the caller closes it (a GoTo to Home does).
        /// </summary>
        NotInClan,
        /// <summary>
        /// The game's forced "Update required!" page (0.3.13, live 2026-11-16): nothing is tapped (neither Update nor Support). The engine pauses the round, tells the
        /// user once and looks again later; only updating the game in BlueStacks gets past it.
        /// </summary>
        UpdateRequired
    }

    public sealed class NavOptions
    {
        /// <summary>Collect the offline reward before closing its popup (on by default: the popup shows on every game start).</summary>
        public bool CollectOfflineReward = true;
        /// <summary>Acknowledge the maintenance announcement (Okay) once, then go on; if it stays up the result is Blocker.Maintenance.</summary>
        public bool DismissAnnouncement = true;
        /// <summary>
        /// Close the game's info announcements (live 2026-11-11 "Skin Giveaway!": one Okay, nothing to buy) with a single verified tap on Okay
        /// (Settings &gt; Safety). Off: the announcement is left alone and the walk stops on it (<see cref="Blocker.Unknown"/>), as for any unknown dialog.
        /// </summary>
        public bool CloseAnnouncements = true;
        /// <summary>
        /// Leave a screen that stays unknown by its red X (the owner, 2026-11-18). One verified tap per screen (<see cref="SafeInput.TapCloseX"/>), at most
        /// <see cref="Navigator.MaxRedXTaps"/> per walk; nothing else on an unknown screen is ever tapped.
        /// </summary>
        public bool LeaveUnknownByRedX = true;
        public int MaxSteps = 12;
        /// <summary>How long to wait for the screen to change after a tap.</summary>
        public TimeSpan StepTimeout = TimeSpan.FromSeconds(4);
        public TimeSpan BattleTimeout = TimeSpan.FromSeconds(90);
        /// <summary>The task name handed to SafeInput (for gem-risk escalation).</summary>
        public string Task;
    }

    public sealed class NavResult
    {
        public bool Arrived { get; internal set; }
        public Blocker Blocker { get; internal set; }
        /// <summary>The last screen seen.</summary>
        public ScreenId Screen { get; internal set; }
        public string Why { get; internal set; }
        public int Taps { get; internal set; }
        public bool OfflineRewardCollected { get; internal set; }
        /// <summary>The blocker is the dark "Servers under maintenance ... Tap to reconnect" screen (see Classification.ServerMaintenance).</summary>
        public bool ServerMaintenance { get; internal set; }
        /// <summary>The maintenance announcement was acknowledged (its Okay tapped) on the way.</summary>
        public bool AnnouncementDismissed { get; internal set; }
        /// <summary>The words of each announcement acknowledged on the way (the game can queue several after a maintenance).</summary>
        public List<string> Announcements { get; private set; } = new List<string>();
        public InputResult Refusal { get; internal set; }
        public List<string> Steps { get; private set; } = new List<string>();
        /// <summary>The game's info announcements (not maintenance notices) closed on the way, each with its title and the picture saved to diagnostics.</summary>
        public List<AnnouncementClosure> ClosedAnnouncements { get; private set; } = new List<AnnouncementClosure>();
        /// <summary>Unknown screens left with their red X on the way.</summary>
        public int LeftByRedX { get; internal set; }

        public override string ToString()
        {
            return (Arrived ? "arrived on " + Screen : "stopped on " + Screen + " (" + Blocker + "): " + Why) + " after " + Taps + " taps";
        }
    }

    /// <summary>One info announcement the navigator closed (live 2026-11-11 "Skin Giveaway!"): what it said and the picture of it saved before the tap.</summary>
    public sealed class AnnouncementClosure
    {
        public DateTime WhenUtc;
        public string Title;
        public string Text;
        /// <summary>The picture saved to diagnostics (file name contains "announce-"), or null when saving is off or failed.</summary>
        public string File;
    }

    /// <summary>
    /// Moves between screens with verified taps only: close X buttons, the bottom navigation and the tab bar, each through
    /// <see cref="SafeInput"/>. Blockers are returned, never worked around.
    /// </summary>
    public sealed class Navigator
    {
        readonly SafeInput input;
        /// <summary>The frame behind the newest classification of <see cref="Look"/> (what was on screen when a decision was made).</summary>
        Frame lookFrame;
        /// <summary>The announcement that stayed on screen after its Okay was tapped (its title and button row): not tapped again until <see cref="NewRound"/>.</summary>
        string announcementStuck;

        public Navigator(SafeInput input)
        {
            if (input == null) throw new ArgumentNullException("input");
            this.input = input;
        }

        /// <summary>
        /// A new round starts: an announcement whose Okay did nothing last time gets one more try (within a round it is never tapped twice).
        /// </summary>
        public void NewRound() { announcementStuck = null; }

        /// <summary>The destinations Navigator can reach (from any known screen).</summary>
        public static bool CanReach(ScreenId target)
        {
            switch (target)
            {
                case ScreenId.Home: case ScreenId.Pets: case ScreenId.Skills: case ScreenId.TechRoot: case ScreenId.Dungeons:
                case ScreenId.PvpLeague: case ScreenId.ChooseOpponent: case ScreenId.OwnProfile: case ScreenId.ClanJoin: case ScreenId.OfflineReward:
                case ScreenId.ClanMembers: case ScreenId.ClanWar: case ScreenId.Mounts:
                    return true;
            }
            return false;
        }

        public NavResult GoTo(ScreenId target, NavOptions options = null)
        {
            options = options ?? new NavOptions();
            var result = new NavResult { Screen = ScreenId.Unknown };
            if (!CanReach(target))
            {
                result.Blocker = Blocker.Unsupported; result.Why = target + " cannot be reached by the navigator";
                return result;
            }

            int stalls = 0, settles = 0, redXTaps = 0;
            string lastRedX = null, lastTaught = null;
            int taughtCloses = 0;
            Rect lastNoticeButton = new Rect(0, 0, 0, 0); int lastNoticeTop = -1;
            for (int step = 0; step <= options.MaxSteps; step++)
            {
                Classification c = Look();
                result.Screen = c.Id;
                result.Steps.Add(step + ": " + c);

                if (c.Id == target && c.Confidence >= ScreenClassifier.Trusted) { result.Arrived = true; result.Why = "on " + target; return result; }
                // The clan icon opens the member list for a clan member and the "Join a Clan" window for everybody else.
                if ((target == ScreenId.ClanMembers || target == ScreenId.ClanWar) && c.Id == ScreenId.ClanJoin && c.Confidence >= ScreenClassifier.Trusted)
                    return Stop(result, Blocker.NotInClan, "the Join a Clan window opened: the player is not in a clan");
                if (step == options.MaxSteps) break;

                // An animation or transition (coins flying after Collect, a popup sliding in) reads as Unknown for a moment:
                // wait for a known screen instead of stopping at once. Still no tap on anything unknown.
                if (c.Id == ScreenId.Unknown && settles < MaxSettles && Settle(options, result)) { settles++; continue; }

                // The maintenance announcement only needs an acknowledgement (live 2026-11-05: it stayed up after a reconnect and would have
                // blocked every round). Once per trip: if it is still there after Okay, it is the Maintenance blocker as before.
                // A queue of different notices is acknowledged one after the other (at most MaxAnnouncements); the same one staying up stops.
                bool sameNotice = lastNoticeTop >= 0 && Math.Abs(c.Button.Y - lastNoticeButton.Y) <= 6 && Math.Abs(c.PanelTop - lastNoticeTop) <= 6;
                if (c.Id == ScreenId.Maintenance && c.Announcement && options.DismissAnnouncement && c.Confidence >= ScreenClassifier.Trusted
                    && result.Announcements.Count < MaxAnnouncements && !sameNotice)
                {
                    lastNoticeButton = c.Button; lastNoticeTop = c.PanelTop;
                    InputResult ok = input.Tap(c.Button.IsEmpty ? Catalog.Maintenance.Okay : Catalog.Maintenance.OkayAt(c.Button), ScreenId.Maintenance, options.Task);
                    if (ok.Ok && !ok.Sent)
                    {
                        // dry run: recorded, nothing sent, the notice cannot go away
                        result.Taps++;
                        result.Steps.Add("would acknowledge an announcement (dry run): " + Short(c.Text));
                        return Stop(result, Blocker.Stuck, "dry run: the announcement's Okay was recorded, not sent");
                    }
                    if (ok.Ok)
                    {
                        result.AnnouncementDismissed = true;
                        result.Announcements.Add(c.Text ?? "");
                        result.Taps++;
                        result.Steps.Add("acknowledged an announcement (Okay): " + Short(c.Text));
                        var notThis = new List<ScreenId>();
                        foreach (ScreenId s in Enum.GetValues(typeof(ScreenId))) if (s != ScreenId.Maintenance && s != ScreenId.Unknown) notThis.Add(s);
                        input.WaitFor(notThis, options.StepTimeout);
                        continue;
                    }
                    result.Steps.Add("the maintenance announcement was not acknowledged: " + ok.Reason);
                }

                // The game's info announcements (one Okay, nothing to buy) sit over whatever is on screen: close, then carry on where the walk was.
                if (c.Id == ScreenId.Announcement && c.Confidence >= ScreenClassifier.Trusted)
                {
                    string title = string.IsNullOrWhiteSpace(c.Title) ? "(no title)" : c.Title.Trim();
                    if (!options.CloseAnnouncements)
                    {
                        result.Steps.Add("an announcement \"" + title + "\" is left alone (closing announcements is off)");
                        return Stop(result, Blocker.Unknown, "the game shows the announcement \"" + title + "\"; closing announcements is switched off in Settings, so it is left alone");
                    }
                    string signature = c.Button.X + "|" + c.Button.Y + "|" + c.PanelTop;   // the place, not the OCR-read title (a misread title must not allow a second tap)
                    if (announcementStuck == signature)
                        return Stop(result, Blocker.Stuck, "the announcement \"" + title + "\" stayed after its Okay was tapped; it is not tapped again in this round");
                    string file = input.SaveFrame(lookFrame, "announce-" + title);
                    InputResult okay = input.Tap(Catalog.Announcement.OkayAt(c.Button), ScreenId.Announcement, options.Task);
                    if (okay.Ok && !okay.Sent)
                    {
                        result.Taps++;
                        result.Steps.Add("would close the announcement \"" + title + "\" (dry run)");
                        return Stop(result, Blocker.Stuck, "dry run: the announcement's Okay was recorded, not sent");
                    }
                    if (!okay.Ok)
                    {
                        result.Refusal = okay;
                        result.Steps.Add("the announcement \"" + title + "\" was not closed: " + okay.Reason);
                        return Stop(result, Blocker.Refused, okay.Reason);
                    }
                    result.Taps++;
                    var gone = new List<ScreenId>();
                    foreach (ScreenId s in Enum.GetValues(typeof(ScreenId))) if (s != ScreenId.Announcement && s != ScreenId.Unknown) gone.Add(s);
                    input.WaitFor(gone, options.StepTimeout);
                    Frame after;
                    Classification now = input.Look(out after);
                    if (now.Id == ScreenId.Announcement)
                    {
                        announcementStuck = signature;
                        result.Steps.Add("the announcement \"" + title + "\" stayed after Okay");
                        return Stop(result, Blocker.Stuck, "the announcement \"" + title + "\" stayed after its Okay was tapped; it is not tapped again in this round");
                    }
                    Log.Info("Closed the game's announcement \"" + title + "\" (Okay)." + (file == null ? "" : " [picture: " + System.IO.Path.GetFileName(file) + "]"));
                    result.ClosedAnnouncements.Add(new AnnouncementClosure { WhenUtc = DateTime.UtcNow, Title = title, Text = c.Text ?? "", File = file });
                    result.Steps.Add("closed the announcement \"" + title + "\" (Okay)");
                    stalls = 0;
                    continue;
                }

                // A dungeon fight's result left on screen (live 2026-11-17 Defeat, 2026-11-19 Complete: a round was stopped on it and every later round
                // failed): one verified Okay (Defeat) or Collect (Complete), once.
                if (c.Id == ScreenId.DungeonResult && c.Confidence >= ScreenClassifier.Trusted)
                {
                    bool won = c.Title == "Complete";
                    string what = won ? "dungeon Complete popup" : "dungeon Defeat popup", label = won ? "Collect" : "Okay";
                    string signature = (won ? "complete|" : "defeat|") + c.Button.X + "|" + c.Button.Y + "|" + c.PanelTop;
                    if (announcementStuck == signature)
                        return Stop(result, Blocker.Stuck, "the " + what + " stayed after its " + label + " was tapped; it is not tapped again in this round");
                    InputResult okay = input.Tap(Catalog.DungeonResult.For(c), ScreenId.DungeonResult, options.Task);
                    if (okay.Ok && !okay.Sent)
                    {
                        result.Taps++;
                        result.Steps.Add("would close the " + what + " (dry run)");
                        return Stop(result, Blocker.Stuck, "dry run: the " + what + "'s " + label + " was recorded, not sent");
                    }
                    if (!okay.Ok)
                    {
                        result.Refusal = okay;
                        result.Steps.Add("the " + what + " was not closed: " + okay.Reason);
                        return Stop(result, Blocker.Refused, okay.Reason);
                    }
                    result.Taps++;
                    var gone = new List<ScreenId>();
                    foreach (ScreenId s in Enum.GetValues(typeof(ScreenId))) if (s != ScreenId.DungeonResult && s != ScreenId.Unknown) gone.Add(s);
                    input.WaitFor(gone, options.StepTimeout);
                    Frame after;
                    if (input.Look(out after).Id == ScreenId.DungeonResult)
                    {
                        announcementStuck = signature;
                        return Stop(result, Blocker.Stuck, "the " + what + " stayed after its " + label + " was tapped; it is not tapped again in this round");
                    }
                    Log.Info("Closed a " + what + " (" + label + ").");
                    result.Steps.Add("closed a " + what + " (" + label + ")");
                    stalls = 0;
                    continue;
                }

                // A screen the owner taught with "Teach this screen" (0.6.0): its one taught close button, once per screen per walk (SafeInput.TapTaughtClose).
                if (c.Id == ScreenId.Unknown && c.Taught != null && taughtCloses < MaxRedXTaps)
                {
                    string signature = "taught|" + c.Taught.Slug;
                    if (lastTaught == signature)
                        return Stop(result, Blocker.Stuck, "the taught screen '" + c.Taught.Name + "' stayed after its close button was tapped; it is not tapped again");
                    InputResult t = input.TapTaughtClose(c.Taught, options.Task);
                    if (t.Ok && !t.Sent)
                    {
                        result.Taps++;
                        result.Steps.Add("would close the taught screen '" + c.Taught.Name + "' (dry run)");
                        return Stop(result, Blocker.Stuck, "dry run: the taught close button was recorded, not sent");
                    }
                    if (t.Ok)
                    {
                        result.Taps++; taughtCloses++; lastTaught = signature;
                        result.Steps.Add("closed the taught screen '" + c.Taught.Name + "'");
                        Log.Info("Closed the taught screen '" + c.Taught.Name + "' with its taught close button.");
                        Settle(options, result);
                        stalls = 0;
                        continue;
                    }
                    result.Steps.Add("the taught screen '" + c.Taught.Name + "' was not closed: " + t.Reason);
                    if (t.Refusal == Refusal.WrongScreen) continue;
                }

                // A screen that stays unknown but shows a red X: the X leaves it (the owner, 2026-11-18: "pressing the red X will leave any screen where a red
                // X is available"). The X only closes. One tap per screen; the same X still there afterwards stops the walk. See SafeInput.TapCloseX.
                if (c.Id == ScreenId.Unknown && options.LeaveUnknownByRedX && lookFrame != null && redXTaps < MaxRedXTaps)
                {
                    var facts = new FrameFacts(lookFrame, null);
                    int cy = facts.CloseButtonY;
                    int slot = cy < 0 ? facts.NavCloseSlot : -1;
                    if (cy >= 0 || slot >= 0)
                    {
                        string signature = cy >= 0 ? "x|" + cy : "nav|" + slot;
                        if (lastRedX == signature)
                            return Stop(result, Blocker.Stuck, "an unknown screen stayed after its red X was tapped; it is not tapped again");
                        string file = input.SaveFrame(lookFrame, "redx-exit");
                        InputResult x = input.TapCloseX(cy, slot, options.Task);
                        if (x.Ok && !x.Sent)
                        {
                            result.Taps++;
                            result.Steps.Add("would leave an unknown screen with its red X (dry run)");
                            return Stop(result, Blocker.Stuck, "dry run: the red X of an unknown screen was recorded, not sent");
                        }
                        if (x.Ok)
                        {
                            result.Taps++; redXTaps++; lastRedX = signature;
                            result.LeftByRedX++;
                            result.Steps.Add("left an unknown screen with its red X");
                            Log.Info("Left a screen Anvil Aide does not know with its red X" + (cy >= 0 ? " (close button at y " + cy + ")" : " (navigation slot " + slot + ")") + "."
                                + (file == null ? "" : " [picture: " + System.IO.Path.GetFileName(file) + "]"));
                            Settle(options, result);
                            stalls = 0;
                            continue;
                        }
                        // the fresh frame was a known screen after all, or the X did not check out: the usual handling below decides
                        result.Steps.Add("the red X of an unknown screen was not tapped: " + x.Reason);
                        if (x.Refusal == Refusal.WrongScreen) continue;
                    }
                }

                Blocker blocker = BlockerOf(c);
                if (blocker == Blocker.ConnectionLost) result.ServerMaintenance = c.ServerMaintenance;
                if (blocker != Blocker.None) return Stop(result, blocker, c.Why);

                if (c.Id == ScreenId.PvpBattle)
                {
                    WaitResult w = input.WaitFor(new[] { ScreenId.PvpResult }, options.BattleTimeout);
                    if (!w.Matched) return Stop(result, Blocker.BattleInProgress, "the battle is still running");
                    result.Steps.Add("battle finished");
                    continue;
                }

                if (c.Id == ScreenId.OfflineReward && target != ScreenId.OfflineReward && options.CollectOfflineReward && !result.OfflineRewardCollected)
                {
                    InputResult collect = input.Tap(Catalog.OfflineReward.Collect, ScreenId.OfflineReward, options.Task);
                    if (collect.Ok)
                    {
                        result.Taps++; result.OfflineRewardCollected = true;
                        result.Steps.Add("collected the offline reward");
                        input.WaitFor(new[] { ScreenId.OfflineReward }, TimeSpan.FromSeconds(1));
                        continue;
                    }
                    // Already collected (grey button) or not collectable: just close it.
                    result.Steps.Add("offline reward not collectable: " + collect.Reason);
                }

                Target tap; ScreenId on;
                if ((c.Id == ScreenId.ForgePanel || c.Id == ScreenId.ForgeUpgrade) && c.CloseY > 0)
                {
                    // The forge panel's close button sits where the classifier measured it on this frame (the panel's height follows its content).
                    tap = c.Id == ScreenId.ForgeUpgrade ? Catalog.ForgeUpgrade.CloseAt(c.CloseY) : Catalog.ForgePanel.CloseAt(c.CloseY);
                    on = c.Id;
                }
                else if (c.Id == ScreenId.AutoRunning) return Stop(result, Blocker.Unsupported, "the game's Auto Forge is running (the Auto button is a spinning icon): only the Auto Forge run stops it, nothing else is tapped");
                else if (!Plan(c.Id, target, out tap, out on, result)) return Stop(result, Blocker.Unsupported, "no way from " + c.Id + " to " + target);

                InputResult r = input.Tap(tap, on, options.Task);
                if (!r.Ok)
                {
                    // The screen changed between the look and the tap's own fresh check (still animating): settle and look again.
                    if (r.Refusal == Refusal.NoTapScreen && r.Screen == ScreenId.Unknown && settles < MaxSettles && Settle(options, result)) { settles++; continue; }
                    result.Refusal = r;
                    return Stop(result, Blocker.Refused, r.Reason);
                }
                result.Taps++;
                result.Steps.Add("tapped " + tap.Name);

                // Wait for the screen to change; a tap that changes nothing is retried a couple of times.
                var others = new List<ScreenId>();
                foreach (ScreenId s in Enum.GetValues(typeof(ScreenId))) if (s != c.Id && s != ScreenId.Unknown && s != ScreenId.Landscape) others.Add(s);
                WaitResult changed = input.WaitFor(others, options.StepTimeout);
                if (!changed.Matched)
                {
                    stalls++;
                    result.Steps.Add("the screen did not change after " + tap.Name);
                    if (stalls >= 3) return Stop(result, Blocker.Stuck, "the screen stayed " + c.Id + " after " + stalls + " taps");
                }
                else stalls = 0;
            }
            return Stop(result, Blocker.TooManySteps, "did not arrive within " + options.MaxSteps + " steps");
        }

        /// <summary>Unknown screens one GoTo may leave with their red X.</summary>
        public const int MaxRedXTaps = 3;

        /// <summary>Announcements one GoTo may acknowledge (the game queued two after the 2026-11-05 maintenance).</summary>
        public const int MaxAnnouncements = 5;

        static string Short(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 80 ? s.Substring(0, 80) + "..." : s;
        }

        /// <summary>How often one GoTo may wait for an Unknown (animating) screen to settle.</summary>
        public const int MaxSettles = 2;

        /// <summary>Polls until a known screen shows (up to the step timeout). Taps nothing.</summary>
        bool Settle(NavOptions options, NavResult result)
        {
            var known = new List<ScreenId>();
            foreach (ScreenId s in Enum.GetValues(typeof(ScreenId))) if (s != ScreenId.Unknown) known.Add(s);
            WaitResult w = input.WaitFor(known, options.StepTimeout);
            result.Steps.Add(w.Matched ? "waited for the screen to settle (" + w.Last + ")" : "the screen stayed unknown");
            return w.Matched;
        }

        /// <summary>Taps "Tap to reconnect" after the caller has waited long enough. Refused unless the screen reads as connection lost.</summary>
        public InputResult Reconnect(string task = null)
        {
            return input.Tap(Catalog.ConnectionLost.Reconnect, ScreenId.ConnectionLost, task);
        }

        // ---------------------------------------------------------------- helpers

        Classification Look()
        {
            Frame frame;
            Classification c = input.Look(out frame);
            if (c.Confidence < ScreenClassifier.Trusted || c.Id == ScreenId.Unknown)
            {
                // A transition (fade, animation) looks like nothing in particular: give it a moment before calling it unknown.
                WaitResult w = input.WaitFor(new[] {
                    ScreenId.Home, ScreenId.OfflineReward, ScreenId.OwnProfile, ScreenId.OpponentProfile, ScreenId.PvpLeague, ScreenId.ChooseOpponent, ScreenId.PvpBattle,
                    ScreenId.PvpResult, ScreenId.Skills, ScreenId.Pets, ScreenId.PetReady, ScreenId.PetInfo, ScreenId.PetReveal, ScreenId.TechRoot, ScreenId.TechTree, ScreenId.TechPanel,
                    ScreenId.Dungeons, ScreenId.DungeonModal, ScreenId.ForgePanel, ScreenId.ForgeUpgrade, ScreenId.ForgedItem, ScreenId.AutoForge, ScreenId.AutoRunning, ScreenId.ClanJoin,
                    ScreenId.ClanMembers, ScreenId.ClanOtherTab, ScreenId.ClanWar, ScreenId.WarResults, ScreenId.WarDay, ScreenId.WarRewards, ScreenId.Shop,
                    ScreenId.Maintenance, ScreenId.ConnectionLost, ScreenId.LoggedInElsewhere, ScreenId.Landscape, ScreenId.FairyPopup, ScreenId.FairyChooser, ScreenId.ProgressPass, ScreenId.Announcement,
                    ScreenId.UpdateRequired, ScreenId.DungeonResult, ScreenId.Mounts, ScreenId.MountInfo, ScreenId.PetMerge, ScreenId.MountMerge, ScreenId.ClanRallies },
                    TimeSpan.FromSeconds(2.5));
                if (w.Last != null) { c = w.Last; if (w.Frame != null) frame = w.Frame; }
            }
            lookFrame = frame;
            return c;
        }

        static Blocker BlockerOf(Classification c)
        {
            if (c.Confidence < ScreenClassifier.Trusted && c.Id != ScreenId.Unknown && c.Id != ScreenId.Landscape) return Blocker.Unknown;
            switch (c.Id)
            {
                case ScreenId.Maintenance: return Blocker.Maintenance;
                case ScreenId.ConnectionLost: return Blocker.ConnectionLost;
                case ScreenId.LoggedInElsewhere: return Blocker.LoggedInElsewhere;
                case ScreenId.UpdateRequired: return Blocker.UpdateRequired;
                case ScreenId.Landscape: return Blocker.Landscape;
                case ScreenId.ForgedItem: return Blocker.NeedsDecision;
                case ScreenId.Unknown:
                case ScreenId.Loading:
                case ScreenId.Ad:
                case ScreenId.DungeonBattle:
                case ScreenId.DungeonResult:
                case ScreenId.ClanMemberPopup:
                    return Blocker.Unknown;
            }
            return Blocker.None;
        }

        static NavResult Stop(NavResult result, Blocker blocker, string why)
        {
            result.Blocker = blocker; result.Why = why;
            return result;
        }

        static ScreenId[] Chain(ScreenId target)
        {
            switch (target)
            {
                case ScreenId.Home: return new[] { ScreenId.Home };
                case ScreenId.ChooseOpponent: return new[] { ScreenId.Home, ScreenId.PvpLeague, ScreenId.ChooseOpponent };
                default: return new[] { ScreenId.Home, target };
            }
        }

        static bool IsPanel(ScreenId s) { return s == ScreenId.Skills || s == ScreenId.Pets || s == ScreenId.TechRoot || s == ScreenId.TechTree; }

        /// <summary>Chooses the next tap from <paramref name="cur"/> towards <paramref name="target"/>.</summary>
        static bool Plan(ScreenId cur, ScreenId target, out Target tap, out ScreenId on, NavResult result)
        {
            tap = null; on = cur;
            // Within the Skills / Pets / Tech panel the tab bar switches directly.
            if (IsPanel(cur) && (target == ScreenId.Skills || target == ScreenId.Pets || target == ScreenId.TechRoot))
            {
                if (cur == ScreenId.TechTree && target == ScreenId.TechRoot) { tap = Catalog.TechRoot.Back; return true; }
                tap = target == ScreenId.Skills ? Catalog.Tabs.Skills : target == ScreenId.Pets ? Catalog.Tabs.Pets : Catalog.Tabs.Tech;
                return true;
            }

            // The clan page: another tab selected goes back to Members by its tab; the Join a Clan window does not exist for a clan member (and
            // looping Home -> clan icon -> Home would never end), so there is no way from the clan page to it.
            // The Rallies list (0.6.13) is the Missions tab: the clan page opens on it when the last visit (the rally task) left it there.
            if (target == ScreenId.ClanMembers && (cur == ScreenId.ClanOtherTab || cur == ScreenId.ClanWar || cur == ScreenId.ClanRallies)) { tap = Catalog.ClanOtherTab.MembersTab; return true; }
            // The War page is reached by the War tab of whichever clan page opened (an idle tab; a War tab that is already selected over a page that is not a
            // war, such as "no war running", refuses the tap, so the walk stops there instead of guessing).
            if (target == ScreenId.ClanWar && (cur == ScreenId.ClanMembers || cur == ScreenId.ClanOtherTab || cur == ScreenId.ClanRallies)) { tap = Catalog.ClanOtherTab.WarTab; return true; }
            if (target == ScreenId.ClanJoin && (cur == ScreenId.ClanMembers || cur == ScreenId.ClanOtherTab || cur == ScreenId.ClanWar || cur == ScreenId.ClanRallies)) return false;

            ScreenId[] chain = Chain(target);
            int index = Array.IndexOf(chain, cur);
            if (index >= 0 && index < chain.Length - 1)
            {
                ScreenId next = chain[index + 1];
                tap = Open(cur, next);
                return tap != null;
            }

            // Otherwise step back towards Home.
            tap = Back(cur);
            return tap != null;
        }

        static Target Open(ScreenId from, ScreenId to)
        {
            if (from == ScreenId.Home)
            {
                switch (to)
                {
                    case ScreenId.Skills: case ScreenId.Pets: case ScreenId.TechRoot: return Catalog.Nav.Panel;
                    case ScreenId.Dungeons: return Catalog.Nav.Dungeons;
                    case ScreenId.PvpLeague: return Catalog.Nav.Pvp;
                    case ScreenId.OwnProfile: return Catalog.Home.OwnStats;
                    case ScreenId.ClanJoin: case ScreenId.ClanMembers: case ScreenId.ClanWar: return Catalog.Nav.Clan;
                    case ScreenId.OfflineReward: return Catalog.Home.OfflineHammer;
                    case ScreenId.Mounts: return Catalog.Home.Mount;
                }
            }
            if (from == ScreenId.PvpLeague && to == ScreenId.ChooseOpponent) return Catalog.PvpLeague.Challenge;
            return null;
        }

        static Target Back(ScreenId cur)
        {
            switch (cur)
            {
                case ScreenId.Skills: case ScreenId.Pets: case ScreenId.TechRoot: case ScreenId.TechTree: return Catalog.Nav.ClosePanel;
                case ScreenId.Dungeons: return Catalog.Nav.CloseDungeons;
                case ScreenId.PvpLeague: return Catalog.Nav.ClosePvp;
                case ScreenId.Shop: return Catalog.Nav.CloseShop;
                case ScreenId.PetReveal: return Catalog.PetReveal.Dismiss;
            }
            return Catalog.CloseTargetOf(cur);
        }
    }
}
