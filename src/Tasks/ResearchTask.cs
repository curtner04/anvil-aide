using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tree;
using AnvilAide.Vision;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Tech research (the owner's #1 pain point; DESIGN §6). Keeps exactly one research running:
    /// <list type="number">
    /// <item><description>Root cards: a green timer on a card means that tree is researching (nothing to do until it ends); "(Complete)" means a finished
    /// research waits to be claimed.</description></item>
    /// <item><description>Claim: open that tree, bring the finished node on screen (measured scrolling), open its panel, press the claim button only when
    /// it reads Claim/Collect, and check that the card no longer says Complete.</description></item>
    /// <item><description>Start: for each goal (focus / sweep / first, tried in order) open the tree, plan the next node from the stored tree map, open
    /// its panel, check the title and level against the plan and that the button is the blue potion Research button (no gem, a time and a cost),
    /// press it and check on the root card that the timer is running.</description></item>
    /// </list>
    /// The panel of a node that researches itself (Skip / Cancel) and the claim button have no live captures yet: they are detected by
    /// their words, and anything that is not clearly the expected state is not tapped (Attention + a saved frame).
    /// </summary>
    public sealed class ResearchTask : CoreTask
    {
        /// <summary>Not enough potions: look again after this long.</summary>
        public static readonly TimeSpan PotionRecheck = TimeSpan.FromHours(6);
        /// <summary>The game says another technology is researching although no card shows a timer: look again soon.</summary>
        public static readonly TimeSpan BusyRecheck = TimeSpan.FromMinutes(30);
        /// <summary>Nothing could be started: the owner needs to pick another goal; ask again after this long.</summary>
        public static readonly TimeSpan AttentionRecheck = TimeSpan.FromHours(6);

        const int MaxPicksPerGoal = 6;
        /// <summary>A stored tree map older than this is surveyed again before planning (locks and levels change as research completes).</summary>
        public static readonly TimeSpan MapMaxAge = TimeSpan.FromHours(48);

        static readonly string[] CardTrees = { TreeIds.Forge, TreeIds.Power, TreeIds.Spt, TreeIds.Sigma };
        static readonly Target[] CardTargets = { Catalog.TechRoot.Forge, Catalog.TechRoot.Power, Catalog.TechRoot.SkillsPetsTech, Catalog.TechRoot.Sigma };

        public override string Id { get { return TaskIds.Research; } }
        public override bool IsEnabled(AutomationSettings settings) { return settings != null && settings.Research != null && settings.Research.Enabled; }

        /// <summary>
        /// Plugs the glyph label reader into the tech panel reader (Windows OCR cannot read "0/5"). Idempotent; never replaces another reader.
        /// </summary>
        public static void PlugLabelReader()
        {
            if (Readers.TechPanelLevelReader != null) return;
            Readers.TechPanelLevelReader = (frame, rect) =>
            {
                LabelReading l = LabelReader.ReadPanel(frame);
                if (l == null || !l.Valid || l.Max <= 0) return null;   // "Max" prints no maximum: the level is unknown here
                return Tuple.Create(l.Level, l.Max);
            };
        }

        protected override TaskOutcome Execute(TaskContext ctx)
        {
            PlugLabelReader();
            var session = new Session(this, ctx);
            TaskOutcome outcome;
            try { outcome = session.Run(); }
            catch (TreeDriverStopException ex)
            {
                outcome = ex.DryRun ? TaskHelpers.DryRun("scroll the tech tree") : TaskOutcome.Refused(ex.Result, "The tech tree could not be scrolled: " + ex.Message);
            }
            session.PublishCalibration();
            // A blocker that stops the round (maintenance, connection lost, signed in elsewhere, launcher) is left exactly as it is.
            if (outcome != null && outcome.Detail != "dry-run" && !outcome.StopRound && !TaskHelpers.IsCancelled(ctx)) TaskHelpers.GoHome(ctx, Id);
            return outcome;
        }

        // =====================================================================================================================
        // One run
        // =====================================================================================================================

        enum GoalKind { Started, Stop, Skip }

        sealed class GoalResult
        {
            public GoalKind Kind;
            public TaskOutcome Outcome;
            public string Note = "";
            public static GoalResult Stop(TaskOutcome o) { return new GoalResult { Kind = GoalKind.Stop, Outcome = o }; }
            public static GoalResult Skip(string note) { return new GoalResult { Kind = GoalKind.Skip, Note = note }; }
        }

        enum PanelKind { Unreadable, Startable, Blocked, Complete, Busy }

        sealed class PanelView
        {
            public Frame Frame;
            public TechPanelInfo Info;
            public PanelKind Kind;
            public string Words = "";
        }

        enum Identity { Ok, WrongNode, MapStale, Unverifiable }

        sealed class Session
        {
            readonly ResearchTask task;
            readonly TaskContext ctx;
            readonly string id;
            DateTime now;
            TechRootInfo root;
            Frame rootFrame;
            SafeTreeDriver driver;
            TreeNavigator navigator;
            string openTree;
            string lastPlan = "";
            readonly HashSet<string> dirtyTrees = new HashSet<string>();
            /// <summary>The research reserved for the next war day that scores finished research (ResearchWarPlan.Decide); null when none is.</summary>
            ResearchLineUp lineUp;
            /// <summary>Set while shorter research runs before the reserved one: a research that would end after this is not started.</summary>
            DateTime? finishBy;
            /// <summary>How many nodes were passed over because they would end after <see cref="finishBy"/>.</summary>
            int finishBySkips;
            /// <summary>Set while the reserved research itself is being started.</summary>
            bool startingLineUp;

            public Session(ResearchTask task, TaskContext ctx) { this.task = task; this.ctx = ctx; id = task.Id; }

            // ================================================================ top level

            public TaskOutcome Run()
            {
                now = TaskHelpers.Now(ctx);
                ResearchStatus before = ctx.Knowledge.Research;
                ResearchOptions options = ctx.Settings.Research;
                lineUp = options != null && options.LineUpForWar && options.ReserveForWar && before != null && before.LineUp != null && before.LineUp.DayStartUtc + EggPlan.Day > now ? before.LineUp : null;
                TaskOutcome o = ReadRoot();
                if (o != null) return o;

                // 0. A finished research can wait for a war day that scores finished research (ResearchOptions.LineUpForWar): it is claimed as the day begins.
                TechCard finished = root.Cards.FirstOrDefault(c => c.Present && c.Complete);
                if (finished != null)
                {
                    o = HoldForWar(finished);
                    if (o != null) return o;
                }

                // 1. A finished research must be claimed before anything else (its level counts after the claim).
                for (int pass = 0; pass < 2; pass++)
                {
                    TechCard complete = root.Cards.FirstOrDefault(c => c.Present && c.Complete);
                    if (complete == null) break;
                    string claimedTree = CardTrees[complete.Index];
                    o = Claim(complete.Index);
                    if (o != null) return o;
                    if (lineUp != null && lineUp.Started && lineUp.Tree == claimedTree)
                    {
                        ctx.Info("Research: claimed " + lineUp.Name + ", the research lined up for war day " + lineUp.Day + ".");
                        lineUp = null;
                    }
                    o = ReadRoot();
                    if (o != null) return o;
                }
                TechCard stuck = root.Cards.FirstOrDefault(c => c.Present && c.Complete);
                if (stuck != null)
                    return TaskHelpers.AttentionWithFrame(ctx, id, rootFrame, "The " + TreeIds.DisplayName(CardTrees[stuck.Index]) + " research is complete but could not be claimed. Please claim it in the game.", now + BusyRecheck);

                // 2. A running research: nothing to do until it ends.
                TechCard running = root.Cards.FirstOrDefault(c => c.Present && c.Researching);
                if (running != null) return Running(running);

                // 3. Idle: start the next node.
                return Start();
            }

            TaskOutcome Running(TechCard card)
            {
                string tree = CardTrees[card.Index];
                DateTime done = TaskHelpers.Now(ctx) + card.Remaining.Value;
                string node = null;
                TreeMap map = LoadMap(tree);
                if (map != null) { TreeNode n = map.Nodes.FirstOrDefault(x => x.Researching); if (n != null) node = string.IsNullOrEmpty(n.Name) ? n.Id : n.Name; }
                string reserved = lineUp == null ? "" : " " + ResearchWarPlan.Describe(lineUp, now, ResearchWarPlan.LocalClock);
                Publish(true, tree, node, done, lastPlan, "A research is running in the " + TreeIds.DisplayName(tree) + " tree." + reserved);
                return TaskOutcome.Nothing("Researching" + (node == null ? "" : " " + node) + " in " + TreeIds.DisplayName(tree) + " (" + TaskHelpers.Duration(card.Remaining.Value) + " left)." + reserved, done);
            }

            // ================================================================ the war-day line-up

            /// <summary>
            /// Keeps a finished research unclaimed when a war day that scores finished research starts soon and the next research would not be done by then
            /// (<see cref="ResearchWarPlan.ShouldHold"/>). Returns the outcome that waits (due as the day begins), or null to claim as usual.
            /// </summary>
            TaskOutcome HoldForWar(TechCard card)
            {
                ResearchOptions options = ctx.Settings.Research;
                if (options == null || !options.LineUpForWar || card.Index >= CardTrees.Length) return null;
                if (lineUp != null && lineUp.Started && lineUp.Tree == CardTrees[card.Index] && ResearchWarPlan.ShouldHoldLinedUp(now, lineUp.DayStartUtc))
                {
                    // the heavy research reserved for the day: kept whatever the next research would take, because it is what the day should score
                    string kept = "Finished " + lineUp.Name + " waits for war day " + lineUp.Day + ", which starts in " + TaskHelpers.Duration(lineUp.DayStartUtc - now)
                        + "; it is claimed as the day begins. " + ResearchWarPlan.Describe(lineUp, now, ResearchWarPlan.LocalClock);
                    Publish(false, lineUp.Tree, lineUp.Name, null, lastPlan, kept, lineUp.DayStartUtc, lineUp.Day);
                    ctx.Info("Research: " + kept);
                    return TaskOutcome.Nothing(kept, ResearchWarPlan.ClaimAt(lineUp.DayStartUtc));
                }
                int fromReading;
                List<int> days = ResearchWarPlan.Days(ctx.Knowledge.ClanWar, options.WarDays, out fromReading);
                DateTime start; int day;
                if (!EggPlan.NextWarDay(ctx.Knowledge.ClanWar, days, now, out start, out day)) return null;
                ResearchStatus previous = ctx.Knowledge.Research;
                TimeSpan? next = previous != null && previous.LastLengthMinutes > 0 ? TimeSpan.FromMinutes(previous.LastLengthMinutes) : (TimeSpan?)null;
                if (!ResearchWarPlan.ShouldHold(now, start, next)) return null;

                string tree = CardTrees[card.Index];
                string node = null;
                TreeMap map = LoadMap(tree);
                if (map != null) { TreeNode n = map.Nodes.FirstOrDefault(x => x.Complete) ?? map.Nodes.FirstOrDefault(x => x.Researching); if (n != null) node = string.IsNullOrEmpty(n.Name) ? null : n.Name; }
                string what = node ?? ("the " + TreeIds.DisplayName(tree) + " research");
                string text = "Finished " + what + " waits for war day " + day + ", which starts in " + TaskHelpers.Duration(start - now) + "; it is claimed as the day begins.";
                Publish(false, tree, node, null, lastPlan, text, start, day);
                ctx.Info("Research: " + text);
                return TaskOutcome.Nothing(text, ResearchWarPlan.ClaimAt(start));
            }

            /// <summary>
            /// Works out the war-day line-up for an idle slot (<see cref="ResearchWarPlan.Decide"/>), reading the research time of up to
            /// <see cref="ResearchWarPlan.PeeksPerRun"/> candidate nodes from their panels on the way. Null unless a step stopped the run.
            /// </summary>
            TaskOutcome PlanLineUp(List<ResearchGoal> goals, out LineUpDecision decision)
            {
                decision = null;
                ResearchOptions options = ctx.Settings.Research;
                if (options == null || !options.LineUpForWar || !options.ReserveForWar) { lineUp = null; return null; }
                if (lineUp != null && lineUp.Started)
                {
                    // the slot is idle and nothing waits for a claim, so the lined-up research is gone (claimed by hand, say): plan again
                    ctx.Info("Research: " + lineUp.Name + ", lined up for war day " + lineUp.Day + ", is no longer in the research slot.");
                    lineUp = null;
                }
                int fromReading;
                List<int> days = ResearchWarPlan.Days(ctx.Knowledge.ClanWar, options.WarDays, out fromReading);
                DateTime start; int day;
                if (!EggPlan.NextWarDay(ctx.Knowledge.ClanWar, days, now, out start, out day)) { lineUp = null; return null; }
                int peeks = ResearchWarPlan.PeeksPerRun;
                while (true)
                {
                    var candidates = new List<LineUpCandidate>();
                    var trees = new HashSet<string>();
                    for (int g = 0; g < goals.Count; g++)
                    {
                        string tree = goals[g] == null ? "" : (goals[g].Tree ?? "").ToLowerInvariant();
                        int index = Array.IndexOf(CardTrees, tree);
                        if (index < 0 || !root.Cards[index].Present || !trees.Add(tree)) continue;
                        candidates.AddRange(ResearchWarPlan.Candidates(LoadMap(tree), g));
                    }
                    decision = ResearchWarPlan.Decide(TaskHelpers.Now(ctx), start, candidates, peeks);
                    if (decision.Action != LineUpAction.Peek) break;
                    peeks--;
                    TaskOutcome o = Peek(decision.Heavy);
                    if (o != null) return o;
                }
                ctx.Info("Research: line-up for war day " + day + ": " + decision);
                if (decision.Action == LineUpAction.None) { lineUp = null; return null; }
                LineUpCandidate h = decision.Heavy;
                lineUp = new ResearchLineUp { Day = day, DayStartUtc = start, Tree = h.Tree, NodeId = h.NodeId, Name = h.Name, Tier = h.Tier,
                    Points = ResearchWarPlan.PointsFor(ctx.Knowledge.ClanWar, day, h.Tier), LengthMinutes = Math.Round(h.Length.Value.TotalMinutes, 1), StartByUtc = decision.StartBy };
                return null;
            }

            /// <summary>Starts the reserved research. Null (with a note) when it could not be started, so the goals go on as usual.</summary>
            TaskOutcome StartLinedUp(LineUpDecision plan, List<string> notes)
            {
                LineUpCandidate h = plan.Heavy;
                int index = Array.IndexOf(CardTrees, h.Tree);
                if (index < 0 || !root.Cards[index].Present) { notes.Add("war day line-up: the " + TreeIds.DisplayName(h.Tree) + " tree is not available"); return null; }
                startingLineUp = true;
                GoalResult r;
                try { r = TryGoal(new ResearchGoal { Tree = h.Tree, Mode = ResearchModes.Focus, FocusNode = h.NodeId }, index); }
                finally { startingLineUp = false; }
                if (r.Kind != GoalKind.Skip) return r.Outcome;
                ctx.Info("Research: the research lined up for war day " + lineUp.Day + " (" + h.Name + ") could not be started: " + r.Note + ".");
                notes.Add("war day line-up " + h.Name + ": " + r.Note);
                lineUp = null;
                return null;
            }

            /// <summary>Opens a candidate's panel only to read its research time, and closes it again (nothing else is pressed). Null unless the run must stop.</summary>
            TaskOutcome Peek(LineUpCandidate c)
            {
                int index = Array.IndexOf(CardTrees, c.Tree);
                if (index < 0) return null;
                TaskOutcome o = OpenTree(index);
                if (o != null) return o;
                TreeMap map = LoadMap(c.Tree);
                if (map == null || dirtyTrees.Contains(c.Tree) || map.SurveyedUtc == default(DateTime) || TaskHelpers.Now(ctx) - map.SurveyedUtc > MapMaxAge)
                {
                    map = Survey(c.Tree, map, out o);
                    if (map == null) return o;
                    dirtyTrees.Remove(c.Tree);
                }
                TreeNode node = map.Find(c.NodeId);
                if (node == null || node.Maxed || node.Locked || node.LevelUnknown || node.KnownLength.HasValue) return null;   // the candidates are worked out again
                NodeTarget target = navigator.GoToNode(map, node.Id);
                if (!target.Success)
                {
                    ctx.Info("Research: could not bring " + TechTreeNames.Describe(node) + " on screen to read its research time: " + target.Reason);
                    return null;
                }
                o = TapNode(target, "node " + node.Id + " of the " + TreeIds.DisplayName(c.Tree) + " tree");
                if (o != null) return o;
                WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.TechPanel);
                if (!opened.Matched) return Unexpected(opened, "the node panel did not open");
                PanelView pv = ReadPanel();
                string detail = "";
                Identity who = pv.Info == null ? Identity.Unverifiable : Verify(node, pv.Info, out detail);
                if ((pv.Kind == PanelKind.Startable || pv.Kind == PanelKind.Blocked) && (who == Identity.Ok || who == Identity.MapStale))
                {
                    if (who == Identity.MapStale) { node.Level = pv.Info.Level.Value; node.Max = pv.Info.MaxLevel ?? node.Max; node.IsMax = node.Max > 0 && node.Level >= node.Max; }
                    if (string.IsNullOrEmpty(node.Name) && !string.IsNullOrEmpty(pv.Info.Title) && pv.Info.Title.Length >= 4) node.Name = pv.Info.Title;
                    RecordLength(node, pv.Info);
                    Commit(c.Tree, map);
                    ctx.Info("Research: " + TechTreeNames.Describe(node) + " takes " + (node.KnownLength.HasValue ? TaskHelpers.Duration(node.KnownLength.Value) : "an unread time") + " from level " + node.Level + ".");
                }
                else ctx.Info("Research: the panel of " + TechTreeNames.Describe(node) + " gave no research time (" + pv.Kind + ", " + who + (detail.Length > 0 ? ", " + detail : "") + ").");
                return ClosePanel();
            }

            /// <summary>Remembers the node's research time from its panel when the panel's level is the node's. True when something changed.</summary>
            static bool RecordLength(TreeNode node, TechPanelInfo info)
            {
                if (info == null || !info.Duration.HasValue || info.Duration.Value <= TimeSpan.Zero || node.Level < 0) return false;
                if (info.Level.HasValue && info.Level.Value != node.Level) return false;
                double minutes = Math.Round(info.Duration.Value.TotalMinutes, 1);
                // at the same level the longer time wins: the panel's time can lose a part to OCR, the card's timer after a start does not
                if (node.LengthLevel == node.Level && minutes <= node.LengthMinutes + 0.05) return false;
                node.LengthMinutes = minutes; node.LengthLevel = node.Level;
                return true;
            }

            // ================================================================ the root cards

            /// <summary>Walks to the Tech Tree cards and reads them (retrying). Null on success.</summary>
            TaskOutcome ReadRoot()
            {
                NavResult nav = TaskHelpers.GoTo(ctx, id, ScreenId.TechRoot);
                if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the Tech Tree cards");
                Frame frame;
                TechRootInfo info = TaskHelpers.ReadUntil(ctx, f => Readers.TechRoot(f, ctx.Ocr), r => r.Ok && r.Cards.Any(c => c.Present), out frame);
                if (info == null || !info.Ok || !info.Cards.Any(c => c.Present))
                    return TaskHelpers.FailWithFrame(ctx, id, frame, "Could not read the Tech Tree cards", info == null ? null : string.Join("; ", info.Notes));
                root = info; rootFrame = frame; openTree = null;
                return null;
            }

            /// <summary>
            /// Publishes the research status. <paramref name="heldFor"/> / <paramref name="heldDay"/>: a finished research waits for that war day;
            /// <paramref name="length"/>: the length of the research just started (otherwise the last one seen is kept).
            /// </summary>
            void Publish(bool active, string tree, string node, DateTime? done, string plan, string note, DateTime? heldFor = null, int heldDay = 0, TimeSpan? length = null)
            {
                ResearchStatus previous = ctx.Knowledge.Research;
                var status = new ResearchStatus { ObservedUtc = now, Active = active, Tree = tree, Node = node, DoneUtc = done, Plan = plan, Note = note,
                    HeldForUtc = heldFor, HeldDay = heldFor.HasValue ? heldDay : 0,
                    LastLengthMinutes = length.HasValue && length.Value > TimeSpan.Zero ? length.Value.TotalMinutes : previous == null ? 0 : previous.LastLengthMinutes,
                    LineUp = lineUp };
                if (root != null)
                    foreach (TechCard c in root.Cards)
                        if (c.Present && c.Percent.HasValue && c.Index < CardTrees.Length) status.TreePercent[CardTrees[c.Index]] = c.Percent.Value;
                ctx.Knowledge.Research = status;
            }

            // ================================================================ opening a tree

            /// <summary>Taps the tree's card and waits for the tree page. Null when the tree page is on screen.</summary>
            TaskOutcome OpenTree(int index)
            {
                NavResult nav = TaskHelpers.GoTo(ctx, id, ScreenId.TechRoot);
                if (!nav.Arrived) return TaskHelpers.NavFailure(ctx, nav, "the Tech Tree cards");
                TaskOutcome stop = TaskHelpers.TapOrStop(ctx, id, CardTargets[index], ScreenId.TechRoot, "the " + TreeIds.DisplayName(CardTrees[index]) + " tree card");
                if (stop != null) return stop;
                WaitResult w = TaskHelpers.WaitFor(ctx, 5, ScreenId.TechTree);
                if (!w.Matched) return Unexpected(w, "the tree page did not open");
                openTree = CardTrees[index];
                driver = new SafeTreeDriver(ctx.Input, id, ctx.Sleep, ctx.Cancel);
                navigator = new TreeNavigator(driver, LoadCalibration(), () => ctx.Clock.UtcNow);
                return null;
            }

            TaskOutcome Unexpected(WaitResult w, string what)
            {
                Frame frame = w == null ? null : (w.Frame ?? ctx.Input.LastFrame);
                ScreenId seen = w == null || w.Last == null ? ScreenId.Unknown : w.Last.Id;
                TaskOutcome blocker = w == null ? null : TaskHelpers.KnownBlocker(ctx, id, w.Last, frame, what);
                if (blocker != null) return blocker;
                if (seen == ScreenId.TechRoot || seen == ScreenId.TechTree || seen == ScreenId.TechPanel || seen == ScreenId.Home)
                    return TaskHelpers.FailWithFrame(ctx, id, frame, "Research stalled: " + what, "the screen is still " + seen);
                return TaskHelpers.AttentionWithFrame(ctx, id, frame, "Unexpected screen during research: " + what + " (the screen reads " + seen + "). Nothing was tapped.", now + BusyRecheck);
            }

            // ================================================================ claiming

            TaskOutcome Claim(int index)
            {
                string tree = CardTrees[index];
                string treeName = TreeIds.DisplayName(tree);
                TaskOutcome o = OpenTree(index);
                if (o != null) return o;
                TreeMap map = LoadMap(tree);

                // The game opens a tree that holds a finished research scrolled to that node (live 2026-11-17). Claim it right there: anchoring
                // at the top first fought that jump ("the tree kept moving") and a full survey of the long trees took minutes.
                bool handled;
                o = ClaimOnScreen(tree, treeName, map, out handled);
                if (handled) return o;

                NodeTarget target = null;
                TreeNode candidate = map == null ? null : (map.Nodes.FirstOrDefault(n => n.Complete) ?? map.Nodes.FirstOrDefault(n => n.Researching));
                if (candidate != null)
                {
                    NodeTarget t = navigator.GoToNode(map, candidate.Id);
                    if (t.Success && (t.Detected.Pill == PillKind.Complete || t.Detected.Badge)) target = t;
                }
                if (target == null)
                {
                    // The map does not know which node finished (the owner researched by hand, or no map yet): look at the whole tree.
                    map = Survey(tree, map, out o);
                    if (map == null) return o;
                    candidate = map.Nodes.FirstOrDefault(n => n.Complete);
                    if (candidate == null)
                        return TaskHelpers.AttentionWithFrame(ctx, id, ctx.Input.Capture(), "The " + treeName + " card says Complete but no finished node was found in the tree.", now + BusyRecheck);
                    NodeTarget t = navigator.GoToNode(map, candidate.Id);
                    if (!t.Success) return TaskHelpers.FailWithFrame(ctx, id, ctx.Input.Capture(), "Could not bring " + candidate.Id + " on screen to claim it", t.Reason);
                    target = t;
                }

                o = TapNode(target, "the finished " + treeName + " node " + candidate.Id);
                if (o != null) return o;
                WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.TechPanel);
                if (!opened.Matched) return Unexpected(opened, "the node panel did not open");
                PanelView pv = ReadPanel();
                if (pv.Kind != PanelKind.Complete)
                {
                    TaskOutcome attention = TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "The " + treeName + " card says Complete but the node panel does not show a finished research (" + pv.Kind + "). Nothing was tapped.", now + BusyRecheck);
                    ClosePanel();
                    return attention;
                }
                o = ClaimOnPanel(tree, map, candidate, pv);
                if (o != null) return o;
                ClosePanelIfOpen();
                return null;
            }

            /// <summary>
            /// Claims the finished node the tree opened on. Nothing is tapped and <paramref name="handled"/> stays false unless exactly one node
            /// shows the green Complete label inside the safe band, at the same place in two looks in a row (the game's jump may still be moving).
            /// The panel must then read as a finished research before its claim button is pressed, exactly as on the long way.
            /// </summary>
            TaskOutcome ClaimOnScreen(string tree, string treeName, TreeMap map, out bool handled)
            {
                handled = false;
                DetectedNode prev = null, found = null;
                for (int look = 0; look < 5 && found == null; look++)
                {
                    if (look > 0) TaskHelpers.Pause(ctx, 300);
                    DetectedNode cur = SingleFinished(driver.Capture());
                    if (cur != null && prev != null && Math.Abs(cur.X - prev.X) <= 4 && Math.Abs(cur.Y - prev.Y) <= 4) found = cur;
                    prev = cur;
                }
                if (found == null) return null;

                handled = true;
                string what = "the finished " + treeName + " node on screen";
                driver.TapNode(found.X, found.Y);
                InputResult r = driver.LastTap;
                if (!r.Ok) return TaskOutcome.Refused(r, "Refused to tap " + what + ": " + r.Reason);
                if (!r.Sent) return TaskHelpers.DryRun("tap " + what);
                WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.TechPanel);
                if (!opened.Matched) return Unexpected(opened, "the node panel did not open");
                PanelView pv = ReadPanel();
                if (pv.Kind != PanelKind.Complete)
                {
                    TaskOutcome attention = TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "The " + treeName + " card says Complete but the node panel does not show a finished research (" + pv.Kind + "). Nothing was tapped.", now + BusyRecheck);
                    ClosePanel();
                    return attention;
                }
                string title = pv.Info == null ? null : pv.Info.Title;
                TreeNode node = MapNodeNamed(map, title) ?? new TreeNode { Id = treeName + " node on screen", Name = title };
                TaskOutcome o = ClaimOnPanel(tree, map, node, pv);
                if (o != null) return o;
                ClosePanelIfOpen();
                return null;
            }

            /// <summary>The one node of the frame with the green Complete label (the red dot alone is not enough), inside the safe band; null when there is none or more than one finished-looking node.</summary>
            static DetectedNode SingleFinished(Frame frame)
            {
                if (frame == null) return null;
                List<DetectedNode> done = NodeDetector.Detect(frame, false).Where(n => n.Pill == PillKind.Complete || n.Badge).ToList();
                if (done.Count != 1 || done[0].Pill != PillKind.Complete) return null;
                DetectedNode d = done[0];
                return d.Y >= TreeGeometry.SafeTop && d.Y <= TreeGeometry.SafeBottom ? d : null;
            }

            /// <summary>The stored map's node whose learned name matches the panel title (only when exactly one does); null otherwise.</summary>
            static TreeNode MapNodeNamed(TreeMap map, string title)
            {
                if (map == null || string.IsNullOrEmpty(title) || title.Length < 4) return null;
                List<TreeNode> named = map.Nodes.Where(n => !string.IsNullOrEmpty(n.Name) && Fuzzy.Whole(title, n.Name) <= 2).ToList();
                if (named.Count == 1) return named[0];
                return named.FirstOrDefault(n => n.Complete || n.Researching);
            }

            /// <summary>On a panel that shows a finished research: press the verified claim button and check it worked. Null on success.</summary>
            TaskOutcome ClaimOnPanel(string tree, TreeMap map, TreeNode node, PanelView pv)
            {
                InputResult tap;
                TaskOutcome stop = TaskHelpers.TapOrStop(ctx, id, Catalog.TechPanel.Claim, ScreenId.TechPanel, "the claim button of " + node.Id, out tap);
                if (stop != null)
                {
                    if (stop.Status == TaskStatus.Refused)
                    {
                        // The button was not the verified finished-research panel (full Complete bar, one blue Complete button): do not guess.
                        stop.Status = TaskStatus.Attention;
                        stop.Attention = "A research is complete but its claim button could not be verified (" + tap.Reason + "). Please claim it in the game.";
                        stop.Summary = stop.Attention;
                        stop.NextDueUtc = now + BusyRecheck;
                        stop.DiagnosticFile = stop.DiagnosticFile ?? TaskHelpers.SaveDiagnostic(ctx, pv.Frame, id, "claim-not-verified");
                    }
                    return stop;
                }

                // Check that the claim worked. Live 2026-11-11: the panel stays open and shows the next level (the level went up, 1/5 -> 2/5, and
                // the button became that level's Research button). Evidence is one of: the level went up, a Research button (startable or grey)
                // replaced the Complete button, or the panel closed and the node lost its Complete badge. A panel that merely looks different
                // (Skip/Cancel, an unreadable button) is not proof.
                PanelView after = null;
                bool proven = false, closed = false;
                int beforeLevel = pv.Info != null && pv.Info.Level.HasValue ? pv.Info.Level.Value : -1;
                for (int i = 0; i < 6 && !proven && !closed; i++)
                {
                    TaskHelpers.Pause(ctx, 500);
                    Frame frame;
                    Classification c = ctx.Input.Look(out frame);
                    if (c.Id != ScreenId.TechPanel || c.Confidence < ScreenClassifier.Trusted)
                    {
                        if (c.Id != ScreenId.TechTree && c.Id != ScreenId.TechRoot)
                            return TaskHelpers.AttentionWithFrame(ctx, id, frame, "Unexpected screen after claiming the research (" + c.Id + "). Nothing more was tapped.", now + BusyRecheck);
                        after = null; closed = true;
                        break;
                    }
                    after = ReadPanel();
                    bool levelUp = beforeLevel >= 0 && after.Info != null && after.Info.Level.HasValue && after.Info.Level.Value > beforeLevel;
                    if (after.Kind == PanelKind.Complete) continue;
                    if ((after.Kind == PanelKind.Startable && (after.Info != null && after.Info.Duration.HasValue || levelUp)) || after.Kind == PanelKind.Blocked || (levelUp && after.Kind != PanelKind.Busy)) proven = true;
                }
                if (after != null && after.Kind == PanelKind.Complete)
                    return TaskHelpers.AttentionWithFrame(ctx, id, after.Frame, "The claim button was pressed but the panel still shows a finished research.", now + BusyRecheck);
                if (!proven && !closed)
                    return TaskHelpers.AttentionWithFrame(ctx, id, after == null ? null : after.Frame, "The claim button was pressed but the panel did not show the next level (" + (after == null ? "unread" : after.Kind.ToString()) + "), so the claim is not confirmed.", now + BusyRecheck);

                // The map: the node is no longer researching; its level is read again when the tree page is back, otherwise counted up.
                // Only one research runs at a time, so after the claim no node of the map is finished or researching (the node may be one
                // that was claimed straight from the opening screen and is not in the map).
                node.Complete = false; node.Researching = false;
                if (map != null) foreach (TreeNode n in map.Nodes) { n.Complete = false; n.Researching = false; }
                bool refreshed = false;
                if (navigator != null && navigator.Tracker.Known)
                {
                    ClosePanelIfOpen();
                    try { refreshed = navigator.UpdateVisible(map) > 0; } catch (TreeDriverStopException) { }
                }
                if (refreshed && node.Complete)
                    return TaskHelpers.AttentionWithFrame(ctx, id, ctx.Input.Capture(), "The claim button was pressed but the node " + node.Id + " still shows the Complete badge.", now + BusyRecheck);
                if (!refreshed && node.Level >= 0 && node.Max > 0 && node.Level < node.Max) { node.Level++; node.IsMax = node.Level >= node.Max; }
                // A claim can unlock other nodes: the next plan starts from a fresh survey. The stored map says so too (no survey date), so the
                // survey still happens on a later run when this run's goals are about another tree.
                if (map != null)
                {
                    map.SurveyedUtc = default(DateTime);
                    Commit(tree, map);
                }
                dirtyTrees.Add(tree);
                return null;
            }

            // ================================================================ starting

            TaskOutcome Start()
            {
                var goals = ctx.Settings.Research.Goals ?? new List<ResearchGoal>();
                if (goals.Count == 0) goals = new List<ResearchGoal> { new ResearchGoal() };
                var notes = new List<string>();

                // The war-day line-up (ResearchOptions.LineUpForWar): a heavy research reserved for the next day that scores finished research.
                LineUpDecision plan;
                TaskOutcome o = PlanLineUp(goals, out plan);
                if (o != null) return o;
                if (plan != null && plan.Action == LineUpAction.StartHeavy)
                {
                    o = StartLinedUp(plan, notes);
                    if (o != null) return o;
                }
                else if (plan != null && plan.Action == LineUpAction.FillFirst)
                {
                    // shorter research first, as long as it ends before the reserved one has to start
                    finishBy = plan.StartBy; finishBySkips = 0;
                    o = RunGoals(goals, notes);
                    finishBy = null;
                    if (o != null) return o;
                    if (plan.HeavyIfNoFill)
                    {
                        o = StartLinedUp(plan, notes);
                        if (o != null) return o;
                    }
                    if (finishBySkips == 0) return NothingStartable(notes);
                    notes.Clear();
                }
                o = RunGoals(goals, notes);
                if (o != null) return o;
                return NothingStartable(notes);
            }

            /// <summary>Tries the goals in order; the outcome of the first that starts (or stops the run), or null when every goal was passed over.</summary>
            TaskOutcome RunGoals(List<ResearchGoal> goals, List<string> notes)
            {
                foreach (ResearchGoal goal in goals)
                {
                    if (goal == null) continue;
                    if (TaskHelpers.IsCancelled(ctx)) return TaskHelpers.Cancelled();
                    int index = Array.IndexOf(CardTrees, (goal.Tree ?? "").ToLowerInvariant());
                    string label = TreeIds.DisplayName(goal.Tree) + " " + goal.Mode;
                    if (index < 0 || !root.Cards[index].Present) { notes.Add(label + ": the tree is not available"); continue; }
                    GoalResult r = TryGoal(goal, index);
                    if (r.Kind == GoalKind.Skip) { notes.Add(label + ": " + r.Note); continue; }
                    return r.Outcome;
                }
                return null;
            }

            TaskOutcome NothingStartable(List<string> notes)
            {
                string why = notes.Count == 0 ? "no goals are set" : string.Join("; ", notes);
                string attention = "Nothing could be researched: " + why + ". Pick another focus node, mode or tree.";
                Publish(false, null, null, null, lastPlan, attention);
                return TaskOutcome.NeedsOwner(attention, now + AttentionRecheck);
            }

            GoalResult TryGoal(ResearchGoal goal, int index)
            {
                string tree = CardTrees[index];
                string treeName = TreeIds.DisplayName(tree);
                ResearchMode mode = ModeOf(goal.Mode);
                TaskOutcome o = OpenTree(index);
                if (o != null) return GoalResult.Stop(o);
                TreeMap map = LoadMap(tree);
                var exclude = new HashSet<string>();
                int rescans = 0;
                bool mismatchRetried = false;
                if (map != null && (dirtyTrees.Contains(tree) || map.SurveyedUtc == default(DateTime) || TaskHelpers.Now(ctx) - map.SurveyedUtc > MapMaxAge))
                {
                    // Something changed since the map was made (a claim, or a long time): look at the whole tree again before planning.
                    map = Survey(tree, map, out o);
                    if (map == null) return GoalResult.Stop(o);
                    dirtyTrees.Remove(tree);
                    rescans++;
                }

                for (int attempt = 0; attempt < MaxPicksPerGoal; attempt++)
                {
                    if (TaskHelpers.IsCancelled(ctx)) return GoalResult.Stop(TaskHelpers.Cancelled());
                    if (map == null)
                    {
                        map = Survey(tree, null, out o);
                        if (map == null) return GoalResult.Stop(o);
                        rescans++;
                    }

                    // The root cards say nothing researches or waits for a claim, so stale flags in the stored map must not block the plan.
                    PlanResult plan = ResearchPlanner.Next(IdleView(map), mode, goal.FocusNode, exclude);
                    lastPlan = treeName + " (" + goal.Mode + "): " + plan.Reason;
                    if (plan.Status == PlanStatus.NeedsRescan)
                    {
                        if (rescans >= 1) return GoalResult.Skip("levels in the tree could not be read (" + plan.Reason + ")");
                        map = Survey(tree, map, out o);
                        if (map == null) return GoalResult.Stop(o);
                        rescans++;
                        continue;
                    }
                    if (plan.Status != PlanStatus.Pick || plan.Node == null) return GoalResult.Skip(plan.Reason);

                    TreeNode node = map.Find(plan.Node.Id);
                    if (node == null) return GoalResult.Skip("the planned node vanished from the map");
                    NodeTarget target = navigator.GoToNode(map, node.Id);
                    if (!target.Success)
                    {
                        if (rescans >= 1) return GoalResult.Stop(TaskHelpers.FailWithFrame(ctx, id, ctx.Input.Capture(), "Could not bring " + node.Id + " on screen: " + target.Reason, target.Reason));
                        map = Survey(tree, map, out o);
                        if (map == null) return GoalResult.Stop(o);
                        rescans++;
                        continue;
                    }

                    // Tap at once with the same measurement, then see what opened.
                    o = TapNode(target, "node " + node.Id + " of the " + treeName + " tree");
                    if (o != null) return GoalResult.Stop(o);
                    WaitResult opened = TaskHelpers.WaitFor(ctx, 4, ScreenId.TechPanel);
                    if (!opened.Matched) return GoalResult.Stop(Unexpected(opened, "the node panel did not open"));
                    PanelView pv = ReadPanel();

                    // --- states that must never be pressed
                    if (pv.Kind == PanelKind.Busy)
                    {
                        node.Researching = true;
                        Commit(tree, map);
                        TaskOutcome attention = TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "The panel of " + node.Id + " shows a research that is already running (Skip / Cancel buttons), but no tree card shows its timer. Nothing was tapped.", now + BusyRecheck);
                        ClosePanel();
                        return GoalResult.Stop(attention);
                    }
                    if (pv.Kind == PanelKind.Unreadable)
                    {
                        TaskOutcome attention = TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "The panel of " + node.Id + " could not be recognised (no blue Research button, no Complete state). Nothing was tapped.", now + BusyRecheck);
                        ClosePanel();
                        return GoalResult.Stop(attention);
                    }
                    if (pv.Kind == PanelKind.Complete)
                    {
                        // The root card missed it: claim now, then plan again.
                        o = ClaimOnPanel(tree, map, node, pv);
                        if (o != null) return GoalResult.Stop(o);
                        ClosePanelIfOpen();
                        continue;
                    }

                    // --- Startable or Blocked: the panel must be the planned node
                    string detail;
                    Identity who = Verify(node, pv.Info, out detail);
                    if (who == Identity.MapStale)
                    {
                        ctx.Info("Research: the tree map was out of date (" + detail + ").");
                        node.Level = pv.Info.Level.Value; node.Max = pv.Info.MaxLevel ?? node.Max; node.IsMax = node.Max > 0 && node.Level >= node.Max;
                        Commit(tree, map);
                        o = ClosePanel();
                        if (o != null) return GoalResult.Stop(o);
                        continue;
                    }
                    if (who == Identity.WrongNode)
                    {
                        o = ClosePanel();
                        if (o != null) return GoalResult.Stop(o);
                        if (mismatchRetried)
                        {
                            return GoalResult.Stop(TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "The tech tree does not match its map (" + detail + "). Research paused.", now + BusyRecheck));
                        }
                        mismatchRetried = true;
                        navigator.Tracker.Lose("the panel did not match the planned node");
                        map = Survey(tree, map, out o);
                        if (map == null) return GoalResult.Stop(o);
                        rescans++;
                        continue;
                    }
                    if (who == Identity.Unverifiable)
                    {
                        TaskOutcome attention = TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "Could not confirm that the opened panel is " + node.Id + " (" + detail + "). Nothing was tapped.", now + BusyRecheck);
                        ClosePanel();
                        return GoalResult.Stop(attention);
                    }
                    if (string.IsNullOrEmpty(node.Name) && !string.IsNullOrEmpty(pv.Info.Title) && pv.Info.Title.Length >= 4) { node.Name = pv.Info.Title; Commit(tree, map); }
                    if (RecordLength(node, pv.Info)) Commit(tree, map);

                    TechPanelInfo info = pv.Info;
                    double? potions = root.Potions;
                    if (pv.Kind == PanelKind.Blocked)
                    {
                        if (info.AnotherResearchRunning)
                        {
                            TaskOutcome attention = TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "The game says another technology is already being researched, but no tree card shows a timer.", now + BusyRecheck);
                            ClosePanel();
                            return GoalResult.Stop(attention);
                        }
                        bool affordable = potions.HasValue && info.PotionCost.HasValue && info.PotionCost.Value <= potions.Value;
                        if (affordable)
                        {
                            // Grey button although the potions would do: the node is locked. Remember why, and try the next node.
                            node.Locked = true; node.LockNote = info.Status ?? "";
                            exclude.Add(node.Id);
                            Commit(tree, map);
                            o = ClosePanel();
                            if (o != null) return GoalResult.Stop(o);
                            continue;
                        }
                        if (startingLineUp)
                        {
                            o = ClosePanel();
                            if (o != null) return GoalResult.Stop(o);
                            return GoalResult.Skip(PotionsNote(info, potions));
                        }
                        return GoalResult.Stop(PotionsShort(tree, node, info, potions));
                    }

                    // Startable: the cost must be potions we have (the verifier checks the button for a duration, SafeInput for a gem mark).
                    if (potions.HasValue && info.PotionCost.HasValue && info.PotionCost.Value > potions.Value)
                    {
                        o = ClosePanel();
                        if (o == null && startingLineUp) return GoalResult.Skip(PotionsNote(info, potions));
                        return GoalResult.Stop(o ?? PotionsShort(tree, node, info, potions));
                    }
                    if (info.GemIcon || !info.Duration.HasValue || !info.PotionCost.HasValue)
                    {
                        TaskOutcome attention = TaskHelpers.AttentionWithFrame(ctx, id, pv.Frame, "The Research button of " + node.Id + " could not be verified (time " + (info.Duration.HasValue ? "read" : "not read") + ", cost " + (info.PotionCost.HasValue ? "read" : "not read") + (info.GemIcon ? ", gem mark" : "") + "). Nothing was tapped.", now + BusyRecheck);
                        ClosePanel();
                        return GoalResult.Stop(attention);
                    }
                    TimeSpan expected = node.KnownLength.HasValue && node.KnownLength.Value > info.Duration.Value ? node.KnownLength.Value : info.Duration.Value;
                    if (finishBy.HasValue && TaskHelpers.Now(ctx) + expected > finishBy.Value)
                    {
                        // it would still run when the research reserved for the war day has to start: try a shorter node instead
                        finishBySkips++;
                        ctx.Info("Research: " + TechTreeNames.Describe(node) + " (" + TaskHelpers.Duration(expected) + ") would still run when " + lineUp.Name + " has to start for war day " + lineUp.Day + ".");
                        exclude.Add(node.Id);
                        o = ClosePanel();
                        if (o != null) return GoalResult.Stop(o);
                        if (exclude.Count >= 3) return GoalResult.Skip("nothing short enough to end before " + lineUp.Name + " has to start");
                        continue;
                    }
                    return GoalResult.Stop(StartResearch(tree, map, node, index, pv));
                }
                return GoalResult.Skip("no node could be started after " + MaxPicksPerGoal + " tries");
            }

            static string PotionsNote(TechPanelInfo info, double? potions)
            {
                return "not enough potions" + (info.PotionCost.HasValue ? " (costs " + FormatCost(info.PotionCost) + (potions.HasValue ? ", have " + FormatCost(potions) : "") + ")" : "");
            }

            TaskOutcome PotionsShort(string tree, TreeNode node, TechPanelInfo info, double? potions)
            {
                string title = string.IsNullOrEmpty(info.Title) ? node.Id : info.Title;
                string text = "Not enough potions for " + title + (info.PotionCost.HasValue ? " (costs " + info.PotionCost.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + (potions.HasValue ? ", have " + potions.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "") + ")" : "") + ".";
                Publish(false, tree, title, null, lastPlan, text);
                return TaskOutcome.Nothing(text, now + PotionRecheck);
            }

            /// <summary>Presses the verified Research button and checks on the root card that a timer is running.</summary>
            TaskOutcome StartResearch(string tree, TreeMap map, TreeNode node, int index, PanelView pv)
            {
                string title = string.IsNullOrEmpty(pv.Info.Title) ? node.Id : pv.Info.Title;
                InputResult tap;
                TaskOutcome stop = TaskHelpers.TapOrStop(ctx, id, Catalog.TechPanel.Research, ScreenId.TechPanel, "Research on " + title, out tap);
                if (stop != null) return stop;

                // Wait for the panel to react (closes, or its button changes).
                for (int i = 0; i < 12; i++)
                {
                    TaskHelpers.Pause(ctx, 500);
                    Frame frame;
                    Classification c = ctx.Input.Look(out frame);
                    if (c.Id != ScreenId.TechPanel || c.Confidence < ScreenClassifier.Trusted) break;
                    if (Readers.TechPanel(frame, ctx.Ocr).Button != ResearchButton.Startable) break;
                }

                // The authority is the root card: its timer must be running now.
                TaskOutcome o = ReadRoot();
                if (o != null) return o;
                TechCard card = root.Cards[index];
                if (!card.Researching)
                    return TaskHelpers.AttentionWithFrame(ctx, id, rootFrame, "Pressed Research for " + title + " but the " + TreeIds.DisplayName(tree) + " card shows no running timer. Please check the game.", now + BusyRecheck);

                DateTime done = TaskHelpers.Now(ctx) + card.Remaining.Value;
                // The card's fresh timer is the length: the panel's time can lose a part to OCR ("18h 40m" read as "40m", live 2026-11-30).
                TimeSpan length = card.Remaining.Value;
                if (pv.Info.Duration.HasValue && pv.Info.Duration.Value > length) length = pv.Info.Duration.Value;
                if (node.Level >= 0) { node.LengthMinutes = Math.Round(length.TotalMinutes, 1); node.LengthLevel = node.Level; }
                node.Researching = true; node.Complete = false; node.SeenUtc = now;
                Commit(tree, map);
                string note = "Started " + title + ".";
                if (startingLineUp && lineUp != null)
                {
                    lineUp.Started = true; lineUp.StartedUtc = TaskHelpers.Now(ctx); lineUp.LengthMinutes = Math.Round(length.TotalMinutes, 1);
                    note = "Started " + title + ", lined up for war day " + lineUp.Day + ".";
                }
                if (lineUp != null) note += " " + ResearchWarPlan.Describe(lineUp, now, ResearchWarPlan.LocalClock);
                // the war-day hold takes the next research to be about as long as this one
                Publish(true, tree, title, done, lastPlan, note, length: length);
                return TaskOutcome.Done("Started " + title + " (" + TaskHelpers.Duration(length) + ", " + FormatCost(pv.Info.PotionCost) + " potions) in the " + TreeIds.DisplayName(tree) + " tree."
                    + (startingLineUp && lineUp != null ? " Lined up for war day " + lineUp.Day + "." : lineUp != null ? " Reserved for war day " + lineUp.Day + ": " + lineUp.Name + ", started by " + ResearchWarPlan.LocalClock(lineUp.StartByUtc) + "." : ""), done);
            }

            static string FormatCost(double? cost)
            {
                return cost.HasValue ? cost.Value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "?";
            }

            // ================================================================ taps inside the tree

            /// <summary>Taps a measured node target (immediately after the measurement). Null when the tap was sent.</summary>
            TaskOutcome TapNode(NodeTarget target, string what)
            {
                int before = driver.Taps;
                bool tapped = navigator.Tap(target);
                if (!tapped || driver.Taps == before)
                    return TaskHelpers.FailWithFrame(ctx, id, ctx.Input.Capture(), "The tree target for " + what + " was stale or outside the safe area", target.ToString());
                InputResult r = driver.LastTap;
                if (!r.Ok) return TaskOutcome.Refused(r, "Refused to tap " + what + ": " + r.Reason);
                if (!r.Sent) return TaskHelpers.DryRun("tap " + what);
                return null;
            }

            TaskOutcome ClosePanel()
            {
                TaskOutcome stop = TaskHelpers.TapOrStop(ctx, id, Catalog.TechPanel.Close, ScreenId.TechPanel, "the node panel's close button");
                if (stop != null) return stop;
                WaitResult w = TaskHelpers.WaitFor(ctx, 4, ScreenId.TechTree);
                return w.Matched ? null : Unexpected(w, "the node panel did not close");
            }

            /// <summary>Closes the node panel when it is open (verified close X only); ignores the answer.</summary>
            void ClosePanelIfOpen()
            {
                Frame frame;
                Classification c = ctx.Input.Look(out frame);
                if (c.Id == ScreenId.TechPanel && c.Confidence >= ScreenClassifier.Trusted) ClosePanel();
            }

            // ================================================================ reading the node panel

            PanelView ReadPanel()
            {
                var view = new PanelView();
                Frame frame;
                TechPanelInfo info = TaskHelpers.ReadUntil(ctx, f => Readers.TechPanel(f, ctx.Ocr), i => i.Confidence >= 0.6, out frame, 3, 400);
                view.Frame = frame; view.Info = info;
                // The strip between the status line and the close button holds the buttons: Skip (gems) and Cancel while the node researches,
                // the claim button after it finished. Words are read there in two ways.
                var facts = new FrameFacts(frame, ctx.Ocr);
                Rect strip = new Rect(140, 880, 800, 390);
                view.Words = (facts.Text(strip, 2) + " " + facts.Text(strip, 2, OcrPreprocess.WhiteTextOnDark)).ToLowerInvariant();
                bool skip = Fuzzy.Contains(view.Words, "skip"), cancel = Fuzzy.Contains(view.Words, "cancel");
                bool complete = Fuzzy.Contains(view.Words, "complete") && !Fuzzy.Contains(view.Words, "another technology");
                if (info.GemIcon || skip || cancel) view.Kind = PanelKind.Busy;
                else if (complete && !info.Duration.HasValue) view.Kind = PanelKind.Complete;
                else if (info.Button == ResearchButton.Startable) view.Kind = PanelKind.Startable;
                else if (info.Button == ResearchButton.Blocked) view.Kind = PanelKind.Blocked;
                else view.Kind = PanelKind.Unreadable;
                return view;
            }

            /// <summary>Whether the panel that opened is the node the plan asked for (title and level; never trusts the position alone).</summary>
            static Identity Verify(TreeNode node, TechPanelInfo info, out string detail)
            {
                string title = info.Title ?? "";
                bool titleRead = title.Length >= 4;
                bool nameKnown = !string.IsNullOrEmpty(node.Name);
                bool levelRead = info.Level.HasValue && node.Level >= 0;
                bool nameOk = nameKnown && titleRead && Fuzzy.Whole(title, node.Name) <= 2;
                bool nameBad = nameKnown && titleRead && !nameOk;
                bool levelOk = levelRead && info.Level.Value == node.Level;
                bool levelBad = levelRead && !levelOk;
                detail = "panel '" + title + "' level " + (info.Level.HasValue ? info.Level.Value + "/" + info.MaxLevel : "?") + ", map " + node.Id + " '" + node.Name + "' level " + node.Level;
                if (nameBad) return Identity.WrongNode;
                if (nameOk) return levelBad ? Identity.MapStale : Identity.Ok;
                if (levelOk) return Identity.Ok;
                if (levelBad) return Identity.WrongNode;
                return Identity.Unverifiable;
            }

            // ================================================================ maps and calibration

            TreeMap Survey(string tree, TreeMap previous, out TaskOutcome failure)
            {
                failure = null;
                SurveyResult sr = navigator.Survey(tree, previous);
                if (!sr.Success)
                {
                    failure = TaskHelpers.FailWithFrame(ctx, id, ctx.Input.Capture(), "Could not survey the " + TreeIds.DisplayName(tree) + " tree: " + sr.Error, sr.ToString());
                    return null;
                }
                ctx.Info("Research: " + sr);
                Commit(tree, sr.Map);
                return sr.Map;
            }

            static TreeMap Clone(TreeMap map) { return map == null ? null : TreeMap.FromJson(map.ToJson()); }

            /// <summary>The stored map with the running/complete flags cleared (the root cards are the authority for those).</summary>
            static TreeMap IdleView(TreeMap map)
            {
                TreeMap view = Clone(map);
                foreach (TreeNode n in view.Nodes) { n.Researching = false; n.Complete = false; }
                return view;
            }

            string MapFile(string tree) { return ctx.DataFolder == null ? null : Path.Combine(ctx.DataFolder, "treemap-" + tree + ".json"); }
            string CalibrationFile() { return ctx.DataFolder == null ? null : Path.Combine(ctx.DataFolder, "scroll-calibration.json"); }

            TreeMap LoadMap(string tree)
            {
                TreeMap map = ctx.Knowledge.GetTreeMap(tree);
                if (map == null)
                {
                    try
                    {
                        string file = MapFile(tree);
                        string text = file == null ? null : AtomicFile.ReadAllTextOrNull(file);
                        if (text != null) map = TreeMap.FromJson(text);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return Clone(map);
            }

            ScrollCalibration LoadCalibration()
            {
                ScrollCalibration c = ctx.Knowledge.Calibration;
                if (c == null)
                {
                    try
                    {
                        string file = CalibrationFile();
                        string text = file == null ? null : AtomicFile.ReadAllTextOrNull(file);
                        if (text != null) c = ScrollCalibration.FromJson(text);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                // The tracker updates its calibration in place: hand it a copy so the published object is never mutated.
                return c == null ? new ScrollCalibration() : ScrollCalibration.FromJson(c.ToJson());
            }

            /// <summary>Publishes the map (and the calibration learned so far) and keeps a copy next to the engine's own files.</summary>
            void Commit(string tree, TreeMap map)
            {
                ctx.Knowledge.SetTreeMap(tree, Clone(map));
                PublishCalibration();
                try { string mf = MapFile(tree); if (mf != null) AtomicFile.WriteAllText(mf, map.ToJson()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            /// <summary>Publishes the scroll calibration learned so far (a copy: the tracker keeps updating its own) and saves it next to the engine files.</summary>
            public void PublishCalibration()
            {
                if (navigator == null) return;
                ScrollCalibration copy = ScrollCalibration.FromJson(navigator.Tracker.Calibration.ToJson());
                ctx.Knowledge.Calibration = copy;
                try { string cf = CalibrationFile(); if (cf != null) AtomicFile.WriteAllText(cf, copy.ToJson()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }

            static ResearchMode ModeOf(string mode)
            {
                switch ((mode ?? "").ToLowerInvariant())
                {
                    case ResearchModes.Focus: return ResearchMode.FocusNode;
                    case ResearchModes.Sweep: return ResearchMode.LevelSweep;
                    default: return ResearchMode.FirstAvailable;
                }
            }
        }
    }
}
