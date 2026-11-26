using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Tree;
using AnvilAide.Vision;

// The first finished research AA met in the real game (live 2026-11-11 09:21, research\live-w11\research-complete): the claim button reads "Complete" and
// the bar above it is full blue and reads "Complete". AA 0.3.7 refused it ("does not read Claim or Collect") and asked for a hand claim.
// TechPanel.Claim now accepts exactly that panel; the researching panel (Skip / Cancel), every other panel and edited copies are refused.
// Nothing here touches an emulator.
public static partial class Tests
{
    static Frame RcLive(string name) { return Frame.FromPng(Path.Combine(project, "research", "live-w11", "research-complete", name + ".png")); }

    const string RcPanel = "w11-research-complete-panel", RcAfter = "w11-research-after-complete-next-level-grey", RcTreeNode = "w11-research-tree-node-complete", RcTreeAfter = "w11-research-tree-after-claim";

    /// <summary>The refusal reason (or "ACCEPTED") of a tap on TechPanel.Claim over this frame.</summary>
    static string RcClaim(Frame frame, out bool ok)
    {
        SafeInput input = NewSafeInput(new FakeDevice(frame));
        input.SaveDiagnostics = false;
        InputResult r = input.Tap(Catalog.TechPanel.Claim, ScreenId.TechPanel, "research");
        ok = r.Ok;
        return r.Ok ? "ACCEPTED" : r.ToString();
    }

    static Frame RcDraw(Frame source, Action<Graphics> draw)
    {
        using (Bitmap bmp = source.ToBitmap())
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            draw(g);
            return Frame.FromBitmap(bmp);
        }
    }

    static void RcRefused(string what, Frame f)
    {
        bool ok;
        string why = RcClaim(f, out ok);
        Check(!ok, "ResearchComplete: " + what + " is refused (" + why + ")");
    }

    [TestGroup("ResearchComplete")]
    static void ResearchCompleteTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: ResearchComplete checks skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        Readers.TechPanelLevelReader = null;
        try
        {
            Frame live = RcLive(RcPanel);
            bool ok;
            string why;

            // ---- the live finished panel passes (and AA's own frame of the same moment)
            why = RcClaim(live, out ok);
            Check(ok, "ResearchComplete: the live finished panel (Complete bar, one blue Complete button) passes the verifier (" + why + ")");
            why = RcClaim(RcLive("w11-research-complete-panel-aa-refused"), out ok);
            Check(ok, "ResearchComplete: AA's own frame of the same panel passes too (" + why + ")");
            Check(new ScreenClassifier(ocr).Classify(live).Id == ScreenId.TechPanel, "ResearchComplete: the live panel is classified as a tech panel");
            Check(Catalog.TechPanel.Claim.Rect.Contains(540, 1110) && Catalog.TechPanel.Claim.Rect.Y >= 1040 && Catalog.TechPanel.Claim.Rect.Bottom <= 1182, "ResearchComplete: the claim target sits inside the one centred button (" + Catalog.TechPanel.Claim.Rect + ")");
            TechPanelInfo info = Readers.TechPanel(live, ocr);
            Check(!info.GemIcon && !info.Duration.HasValue && info.Button == ResearchButton.Startable, "ResearchComplete: the reader sees a blue button without a time or a gem (" + info.Button + ", gem " + info.GemIcon + ")");

            // ---- every other tech panel refuses it
            foreach (string name in new[] { "w3-tech-panel-researching.png", "33-tech-node-panel-locked.png", "OLD:tech-belt-level.png", "OLD:tech-research-timer.png", "RC:" + RcAfter })
            {
                Frame f = name.StartsWith("RC:", StringComparison.Ordinal) ? RcLive(name.Substring(3)) : GameFrame(name);
                RcRefused("the panel " + name, f);
            }
            // the researching panel: the Skip / Cancel pair, a time in the bar, gem price (also by every other target of the screen)
            {
                Frame researching = GameFrame("w3-tech-panel-researching.png");
                SafeInput input = NewSafeInput(new FakeDevice(researching));
                input.SaveDiagnostics = false;
                Check(!input.Tap(Catalog.TechPanel.Claim, ScreenId.TechPanel, "research").Ok && !input.Tap(Catalog.TechPanel.Research, ScreenId.TechPanel, "research").Ok, "ResearchComplete: the researching panel (Skip / Cancel) refuses Claim and Research");
            }

            // ---- synthetic edits of the live panel are refused
            Color blue = Color.FromArgb(0, 93, 255);
            RcRefused("a gem icon on the button", RcDraw(live, g => { using (var b = new SolidBrush(Color.FromArgb(255, 60, 120))) g.FillPolygon(b, new[] { new Point(450, 1150), new Point(470, 1130), new Point(490, 1150), new Point(470, 1170) }); }));
            RcRefused("a gem icon in the bar", RcDraw(live, g => { using (var b = new SolidBrush(Color.FromArgb(255, 60, 120))) g.FillPolygon(b, new[] { new Point(250, 955), new Point(270, 935), new Point(290, 955), new Point(270, 975) }); }));
            RcRefused("a time in the bar (the bar stays full blue)", PaintText(live, new Rect(430, 932, 220, 46), "1d 15h", blue, Color.White, 32f));
            RcRefused("a time on the button", PaintText(live, new Rect(396, 1048, 288, 126), "2d 8h", blue, Color.White, 54f));
            RcRefused("a red Cancel next to the button", RcDraw(live, g => { using (var b = new SolidBrush(Color.FromArgb(242, 25, 29))) g.FillRectangle(b, 700, 1048, 230, 126); }));
            RcRefused("a grey Skip next to the button", RcDraw(live, g => { using (var b = new SolidBrush(Color.FromArgb(163, 163, 163))) g.FillRectangle(b, 230, 1048, 150, 126); }));
            RcRefused("the Skip label on the button", PaintText(live, new Rect(396, 1048, 288, 126), "Skip", blue, Color.White, 54f));
            RcRefused("the Cancel label on the button", PaintText(live, new Rect(396, 1048, 288, 126), "Cancel", blue, Color.White, 54f));
            RcRefused("a button reading Okay", PaintText(live, new Rect(396, 1048, 288, 126), "Okay", blue, Color.White, 54f));
            RcRefused("a bar that is not full", RcDraw(live, g => { using (var b = new SolidBrush(Color.FromArgb(13, 17, 27))) g.FillRectangle(b, 700, 932, 185, 46); }));
            RcRefused("a bar that is half full", RcDraw(live, g => { using (var b = new SolidBrush(Color.FromArgb(13, 17, 27))) g.FillRectangle(b, 540, 932, 345, 46); }));
            RcRefused("a full bar that reads another word", PaintText(live, new Rect(430, 932, 220, 46), "Done", blue, Color.White, 32f));
            RcRefused("a grey button", GreyButton(live));
            RcRefused("no button (white panel)", RcDraw(live, g => { using (var b = new SolidBrush(Color.White)) g.FillRectangle(b, 380, 1030, 320, 170); }));

            // ---- review sweep: the verifier alone, over EVERY recorded frame (all captures, old fixtures, live-w11): only the two live finished panels pass
            {
                var accepted = new List<string>();
                int swept = 0;
                var roots = new[] { captures, oldFixtures, Path.Combine(project, "research", "live-w11") };
                foreach (string dir in roots.Where(Directory.Exists))
                    foreach (string png in Directory.GetFiles(dir, "*.png", SearchOption.AllDirectories))
                    {
                        Frame fr;
                        try { fr = Frame.FromPng(png); } catch { continue; }
                        if (fr.Width != 1080 || fr.Height != 1920) continue;
                        swept++;
                        string r;
                        try { r = Catalog.TechPanel.Claim.Verifier(new FrameFacts(fr, ocr)); } catch { r = "threw"; }
                        if (r == null) accepted.Add(Path.GetFileName(png));
                    }
                Check(swept > 100, "ResearchComplete: the sweep covered the recorded frames (" + swept + ")");
                Check(accepted.All(a => a.StartsWith("w11-research-complete-panel", StringComparison.Ordinal)) && accepted.Count >= 2, "ResearchComplete: only the live finished panel frames pass the claim verifier over all recorded frames (accepted: " + string.Join(", ", accepted) + ")");
            }

            // the legacy labels still work on the real layout
            why = RcClaim(ClaimPanel("Claim"), out ok);
            Check(ok, "ResearchComplete: a blue button reading Claim on the Complete bar is still accepted (" + why + ")");
            why = RcClaim(ClaimPanel("Collect"), out ok);
            Check(ok, "ResearchComplete: a blue button reading Collect on the Complete bar is still accepted (" + why + ")");

            // ---- the finished node in the tree: the green Complete label and the red dot are found
            {
                var nodes = NodeDetector.Detect(RcLive(RcTreeNode));
                DetectedNode n = nodes.FirstOrDefault(d => Math.Abs(d.X - 375) <= 4 && Math.Abs(d.Y - 900) <= 4);
                Check(n != null && n.Pill == PillKind.Complete && n.Badge, "ResearchComplete: the Forge tree finds Forge Timer V (375,900) with the red dot and the Complete label (" + (n == null ? "not found" : n.ToString()) + ")");
                Check(nodes.Count(d => d.Pill == PillKind.Complete || d.Badge) == 1, "ResearchComplete: it is the only finished node of the tree (" + nodes.Count(d => d.Pill == PillKind.Complete || d.Badge) + ")");
                var after = NodeDetector.Detect(RcLive(RcTreeAfter));
                Check(after.Count > 0 && after.All(d => d.Pill != PillKind.Complete && !d.Badge), "ResearchComplete: after the claim no node shows Complete or the red dot (" + after.Count + " nodes)");
            }

            // ---- the level label: 1/5 before, 2/5 after (the evidence of a worked claim)
            {
                Readers.TechPanelLevelReader = null;
                ResearchTask.PlugLabelReader();
                TechPanelInfo before = Readers.TechPanel(live, ocr), next = Readers.TechPanel(RcLive(RcAfter), ocr);
                Readers.TechPanelLevelReader = null;
                Check(before.Level == 1 && before.MaxLevel == 5 && next.Level == 2 && next.MaxLevel == 5, "ResearchComplete: the panel reads 1/5 before the claim and 2/5 after (" + before.Level + "/" + before.MaxLevel + ", " + next.Level + "/" + next.MaxLevel + ")");
                Check(next.Button == ResearchButton.Blocked, "ResearchComplete: the after-claim panel shows the next level's grey Research button (" + next.Button + ")");
            }
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }

    // ================================================================================================ the scripted run

    /// <summary>A finished research in the Forge tree, claimed on the live panel frames, then the next research started in the same run.</summary>
    static ResearchWorld RcWorld(Frame afterPanel, Func<bool> claimWorks, out Func<bool> closedAfterClaim, out Func<int> claimTaps)
    {
        Frame fixture = RcLive(RcTreeNode);
        Frame livePanel = RcLive(RcPanel);
        ResearchWorld w = NewResearchWorld(RootComplete(), RootForgeTimer(), null);
        bool closed = false; int taps = 0;
        closedAfterClaim = () => closed; claimTaps = () => taps;
        Frame idleAfter = RootCompleteClaimed();
        // the claimed node: the panel keeps showing (the next level) until it is closed; later panels open on a startable node
        w.Panel = n => w.Claimed ? (closed ? StartablePanel() : afterPanel) : livePanel;
        w.TreeOverlay = g =>
        {
            if (w.Claimed) return;
            int sy = 2881 - w.View.TrueOffset;   // power:12:0
            if (sy > 330 && sy < 1480) CopyRegion(g, fixture, new Rect(300, 830, 175, 215), 0, sy - 900);   // the live node: red dot and the green Complete label
        };
        w.Sim.Frame("root", () => w.Started ? RootForgeTimer() : w.Claimed ? idleAfter : RootComplete());
        w.Sim.Link("panel", Catalog.TechPanel.Research, () =>
        {
            if (!w.Claimed) { taps++; if (claimWorks()) w.Claimed = true; return "panel"; }
            w.Started = true; return "tree";
        });
        w.Sim.Link("panel", Catalog.TechPanel.Close, () => { if (w.Claimed) closed = true; return "tree"; });
        return w;
    }

    [TestGroup("ResearchCompleteRun")]
    static void ResearchCompleteRunTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: ResearchCompleteRun checks skipped"); return; }
        Func<Frame, Rect, Tuple<int, int>> plugBefore = Readers.TechPanelLevelReader;
        Readers.TechPanelLevelReader = null;
        try
        {
            // the whole life cycle on the live frames: Complete badge -> node -> the finished panel -> Complete -> the next level's panel -> X -> tree -> the next research
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(RcLive(RcAfter), () => true, out closed, out claimTaps);
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(w.Claimed && w.Started && o.Status == TaskStatus.Done, "ResearchCompleteRun: the finished research is claimed and the next one started in the same run (" + o.Status + ": " + o.Summary + ")");
                string compact = Compact(NonSwipe(env));
                Check(env.Taps.Count(t => t == "TechPanel.Claim") == 1 && env.Taps.Count(t => t == "TechPanel.Research") == 1, "ResearchCompleteRun: Claim once, Research once (" + compact + ")");
                Check(compact.Contains("Node > TechPanel.Claim > TechPanel.Close") && compact.IndexOf("TechPanel.Claim", StringComparison.Ordinal) < compact.IndexOf("TechPanel.Research", StringComparison.Ordinal), "ResearchCompleteRun: node, Complete, X on the next level's panel, then the next research (" + compact + ")");
                Check(!env.Taps.Any(t => t.Contains("Skip") || t.Contains("Cancel")), "ResearchCompleteRun: nothing forbidden was tapped");
                TasksSafe("Research complete on the live frames", env);
            }

            // live 2026-11-17: the game opens a tree holding a finished research scrolled to that node. It is claimed right there: no anchoring
            // at the top, no survey, not a single drag before the claim (AA 0.3.16 anchored first, fought the jump and surveyed 103 nodes).
            const int AtFinished = 2881 - 900;   // power:12:0 at screen y 900
            Func<CoreEnv, int> dragsBeforeClaim = env =>
            {
                List<IntendedInput> all = env.Input.Intended.ToList();
                int claim = all.FindIndex(i => i.Name == "TechPanel.Claim");
                return claim < 0 ? -1 : all.Take(claim).Count(i => i.Kind == "swipe");
            };
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(RcLive(RcAfter), () => true, out closed, out claimTaps);
                w.OpenAt = t => t == "forge" && !w.Claimed ? AtFinished : 0;
                CoreEnv env = NewResearchEnv(w, seedForge: false);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(w.Claimed && claimTaps() == 1 && w.Tapped != null, "ResearchCompleteRun: without a stored map, the finished node the tree opened on is claimed once (" + o.Status + ": " + o.Summary + ")");
                Check(dragsBeforeClaim(env) == 0, "ResearchCompleteRun: no drag before the claim when the tree opens on the finished node (" + dragsBeforeClaim(env) + ")");
                Check(Compact(NonSwipe(env)).Contains("TechRoot.Forge > Node > TechPanel.Claim > TechPanel.Close"), "ResearchCompleteRun: card, node, Complete, X (" + Compact(NonSwipe(env)) + ")");
                TasksSafe("Research complete, opened on the node, no map", env);
            }
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(RcLive(RcAfter), () => true, out closed, out claimTaps);
                w.OpenAt = t => t == "forge" && !w.Claimed ? AtFinished : 0;
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(w.Claimed && w.Started && o.Status == TaskStatus.Done && dragsBeforeClaim(env) == 0, "ResearchCompleteRun: with a stored map, the node the tree opened on is claimed without a drag and the next research started (" + o.Status + ": " + o.Summary + ", drags before the claim " + dragsBeforeClaim(env) + ")");
                Check(env.Taps.Count(t => t == "TechPanel.Claim") == 1 && env.Taps.Count(t => t == "TechPanel.Research") == 1, "ResearchCompleteRun: opened on the node, Claim once and Research once (" + Compact(NonSwipe(env)) + ")");
                TasksSafe("Research complete, opened on the node, stored map", env);
            }

            // the jump may still be moving when the tree page shows: the node is tapped only once it stands still, where it stands
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(RcLive(RcAfter), () => true, out closed, out claimTaps);
                w.OpenAt = t => t == "forge" && !w.Claimed ? AtFinished : 0;
                Frame fixture = RcLive(RcTreeNode);
                int treeCaptures = 0;
                w.TreeOverlay = g =>
                {
                    if (w.Claimed) return;
                    int glide = Math.Max(0, 3 - treeCaptures++) * 70;   // the node rises 70 px per look, then stops at y 900
                    int sy = 2881 - w.View.TrueOffset + glide;
                    if (sy > 330 && sy < 1480) CopyRegion(g, fixture, new Rect(300, 830, 175, 215), 0, sy - 900);
                };
                CoreEnv env = NewResearchEnv(w, seedForge: false);
                new ResearchTask().Run(env.Ctx);
                IntendedInput tap = env.Input.Intended.FirstOrDefault(i => i.Name.StartsWith("TechTree.Node@", StringComparison.Ordinal));
                Check(w.Claimed && claimTaps() == 1 && tap != null && Math.Abs(tap.Y1 - 900) <= 6 && dragsBeforeClaim(env) == 0, "ResearchCompleteRun: a node still moving into place is tapped where it stops (" + (tap == null ? "no node tap" : tap.Name) + ", captures " + treeCaptures + ")");
                TasksSafe("Research complete, opened on a moving node", env);
            }

            // two finished-looking nodes on the opening screen: neither is tapped from the screen alone, the stored map decides (the long way)
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(RcLive(RcAfter), () => true, out closed, out claimTaps);
                w.OpenAt = t => t == "forge" && !w.Claimed ? AtFinished : 0;
                Frame fixture = RcLive(RcTreeNode);
                Action<Frame> one = w.TreeOverlay;
                w.TreeOverlay = g =>
                {
                    one(g);
                    if (!w.Claimed && w.View.TrueOffset == AtFinished) CopyRegion(g, fixture, new Rect(300, 830, 175, 215), 0, -412);   // a second one two rows up
                };
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                new ResearchTask().Run(env.Ctx);
                IntendedInput firstNode = env.Input.Intended.FirstOrDefault(i => i.Name.StartsWith("TechTree.Node@", StringComparison.Ordinal));
                int nodeAt = firstNode == null ? -1 : env.Input.Intended.ToList().IndexOf(firstNode);
                Check(nodeAt < 0 || env.Input.Intended.Take(nodeAt).Any(i => i.Kind == "swipe"), "ResearchCompleteRun: two finished-looking nodes on the opening screen are not tapped from the screen alone (" + Compact(NonSwipe(env)) + ")");
                TasksSafe("Research complete, two finished-looking nodes", env);
            }

            // a claim that changes nothing (the Complete panel stays): pressed once, then Attention, no Research
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(RcLive(RcAfter), () => false, out closed, out claimTaps);
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && claimTaps() == 1 && !w.Started && env.Taps.Count(t => t == "TechPanel.Claim") == 1, "ResearchCompleteRun: a Complete that changes nothing is pressed once and reported (" + o.Status + ": " + o.Summary + ", claims " + claimTaps() + ")");
                TasksSafe("Research complete, claim without effect", env);
            }

            // a claim whose panel afterwards shows Skip / Cancel is not confirmed: Attention, nothing more tapped
            {
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(GameFrame("w3-tech-panel-researching.png"), () => true, out closed, out claimTaps);
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && !w.Started && env.Taps.Count(t => t == "TechPanel.Claim") == 1 && env.Taps.All(t => t != "TechPanel.Research"), "ResearchCompleteRun: a panel that shows Skip / Cancel after the claim does not confirm it (" + o.Status + ": " + o.Summary + ")");
                TasksSafe("Research complete, unconfirmed claim", env);
            }

            // review: the claim "works" only by evidence. A panel after the tap that still has the blue Complete button but whose words were not read
            // (no time, no Complete word) is a Startable look-alike: it must NOT confirm the claim.
            {
                Frame blank = PaintText(PaintText(RcLive(RcPanel), new Rect(430, 932, 220, 46), "Done", Color.FromArgb(0, 93, 255), Color.White, 32f), new Rect(396, 1048, 288, 126), "Done", Color.FromArgb(0, 93, 255), Color.White, 54f);
                Func<bool> closed; Func<int> claimTaps;
                ResearchWorld w = RcWorld(blank, () => true, out closed, out claimTaps);
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && !w.Started && env.Taps.Count(t => t == "TechPanel.Claim") == 1, "ResearchCompleteRun: a blue button without a read time or Complete word does not confirm a claim (" + o.Status + ": " + o.Summary + ")");
                TasksSafe("Research complete, look-alike after panel", env);
            }

            // the researching panel behind a Complete card: nothing is claimed
            {
                ResearchWorld w = NewResearchWorld(RootComplete(), null, n => GameFrame("w3-tech-panel-researching.png"));
                Frame fixture = RcLive(RcTreeNode);
                w.TreeOverlay = g => { int sy = 2881 - w.View.TrueOffset; if (sy > 330 && sy < 1480) CopyRegion(g, fixture, new Rect(300, 830, 175, 215), 0, sy - 900); };
                CoreEnv env = NewResearchEnv(w);
                TreeMap seeded = SeedMap("forge");
                seeded.Find("power:12:0").Researching = true;
                env.Ctx.Knowledge.SetTreeMap("forge", seeded);
                TaskOutcome o = new ResearchTask().Run(env.Ctx);
                Check(o.Status == TaskStatus.Attention && !w.Claimed && !w.Started && !env.Taps.Contains("TechPanel.Claim") && !env.Taps.Contains("TechPanel.Research"), "ResearchCompleteRun: the researching panel (Skip / Cancel) behind a Complete card is not claimed (" + o.Status + ")");
                TasksSafe("Research complete card, researching panel", env);
            }
        }
        finally { Readers.TechPanelLevelReader = plugBefore; }
    }
}
