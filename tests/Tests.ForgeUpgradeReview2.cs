using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Second review of the forge upgrade (0.3.0): amounts voted across OCR attempts, the price judged at its high end, the price against the
// button's own words, the amount regex, an unknown screen after a press, the Home timer vote and cap. The panel frames are the same
// composed frames as Tests.ForgeUpgrade.cs; the OCR of the price box, the balance box, the button's words and Home's timer strip is
// SCRIPTED (everything else is read by the real engine), so a dropped digit can be put exactly where the review found it.
public static partial class Tests
{
    /// <summary>The real OCR with some regions' answers replaced: the rule whose region matches answers with its next text (a null text reads nothing).</summary>
    sealed class ScriptedOcr : IOcr
    {
        public sealed class Rule
        {
            public Rect Region;
            public string[] Texts = new string[0];
            public int Index;
            public int Reads;
            public void Set(params string[] texts) { Texts = texts; Index = 0; }
        }

        readonly IOcr real;
        public readonly List<Rule> Rules = new List<Rule>();
        public ScriptedOcr(IOcr real) { this.real = real; }

        public Rule On(Rect region, params string[] texts) { var r = new Rule { Region = region }; r.Set(texts); Rules.Add(r); return r; }

        static bool Same(Rect a, Rect b) { return a.X == b.X && a.Y == b.Y && a.Width == b.Width && a.Height == b.Height; }

        public OcrLine[] Read(Frame f, Rect r, int upscale = 2) { return Read(f, r, upscale, OcrPreprocess.None); }

        public OcrLine[] Read(Frame f, Rect r, int upscale, OcrPreprocess preprocess)
        {
            Rect clipped = r.Intersect(f.Bounds);
            // an ink attempt reads a prepared crop of its region (the region plus Ink.Margin on every side) at the crop's origin: it is scripted
            // like a read of that region when exactly one rule's region has that size (0.5.7's extra attempts include ink reads)
            Rule inkRule = null;
            if (Same(r, f.Bounds))
            {
                var bySize = Rules.Where(x => x.Region.Width + 2 * Ink.Margin == f.Width && x.Region.Height + 2 * Ink.Margin == f.Height).ToList();
                if (bySize.Count == 1) inkRule = bySize[0];
            }
            foreach (Rule rule in Rules)
            {
                if (rule != inkRule && !Same(rule.Region, r) && !Same(rule.Region, clipped)) continue;
                rule.Reads++;
                if (rule.Texts.Length == 0) return new OcrLine[0];
                string t = rule.Texts[rule.Index < rule.Texts.Length ? rule.Index : rule.Texts.Length - 1];
                rule.Index++;
                return string.IsNullOrEmpty(t) ? new OcrLine[0] : new[] { new OcrLine(t, clipped, new OcrWord[0]) };
            }
            return real.Read(f, r, upscale, preprocess);
        }
    }

    /// <summary>Where the forge panel reader looks for the balance, the price and the button's words on a Tier Up frame.</summary>
    static void ForgeBoxes(Frame f, IOcr ocr, out Rect balance, out Rect price, out Rect label)
    {
        var facts = new FrameFacts(f, ocr);
        ForgeGeometry g = ForgeGeometry.Find(f, facts.CloseButtonY);
        Rect crown = ForgeGeometry.FindCrown(f, g.Action);
        balance = new Rect(g.CenterX - (int)(0.21 * g.Width), g.TableTop - (int)(0.23 * g.Width), (int)(0.165 * g.Width), (int)(0.14 * g.Width)).Intersect(f.Bounds);
        price = Readers.ForgePriceBox(crown, g.Action).Intersect(f.Bounds);
        label = g.Action.Inflate(4).Intersect(f.Bounds);
    }

    /// <summary>
    /// A task whose panel reader sees the balance, price and button words scripted per call: <paramref name="priceByCall"/> gives the five
    /// price readings of the n-th panel read, the balance and the label are fixed.
    /// </summary>
    static ForgeUpgradeTask ScriptedForgeTask(IOcr real, Func<int, string[]> priceByCall, string[] balance = null, string label = "Tier Up")
    {
        Rect balBox = new Rect(0, 0, 0, 0), priceBox = new Rect(0, 0, 0, 0), labelBox = new Rect(0, 0, 0, 0);
        ForgeBoxes(FgTier(0), real, out balBox, out priceBox, out labelBox);
        var scripted = new ScriptedOcr(real);
        if (balance != null) scripted.On(balBox, balance);
        ScriptedOcr.Rule priceRule = scripted.On(priceBox);
        if (label != null) scripted.On(labelBox, label);
        int calls = 0;
        return new ForgeUpgradeTask { PanelReader = (f, o) => { priceRule.Set(priceByCall(calls++)); return Readers.ForgePanel(f, scripted); } };
    }

    static string[] Five(string text) { return new[] { text, text, text, text, text }; }

    static ForgePanelInfo ScriptedPanel(IOcr real, Frame f, string[] price, string[] balance, string label)
    {
        Rect balBox, priceBox, labelBox;
        ForgeBoxes(f, real, out balBox, out priceBox, out labelBox);
        var scripted = new ScriptedOcr(real);
        if (balance != null) scripted.On(balBox, balance);
        scripted.On(priceBox, price);
        if (label != null) scripted.On(labelBox, label);
        return Readers.ForgePanel(f, scripted);
    }

    [TestGroup("ForgeUpgradeReview2Amounts")]
    static void ForgeUpgradeReview2AmountsTests()
    {
        // ---- the amount pattern never settles for a shorter number when a letter follows (no OCR needed)
        foreach (string bad in new[] { "144kl", "144kx", "30kk", "1.44mm", "Tier Up 144kl", "30kk" })
        {
            double v, s; bool u;
            Check(!Readers.TryShownAmount(bad, out v, out s, out u), "'" + bad + "' is not an amount (stray letters follow it), got " + v);
        }
        {
            double v, s; bool u;
            Check(Readers.TryShownAmount("30k", out v, out s, out u) && v == 30000 && s == 1000 && u, "'30k' is 30000, known to 1000, with its unit");
            Check(Readers.TryShownAmount("1.44m", out v, out s, out u) && Math.Abs(v - 1440000) < 1e-6 && Math.Abs(s - 10000) < 1e-6 && u, "'1.44m' is 1.44 million, known to 10000");
            Check(Readers.TryShownAmount("144k.", out v, out s, out u) && v == 144000, "'144k.' (a full stop after it) is still 144000");
            Check(Readers.TryShownAmount("Tier Up 144k", out v, out s, out u) && v == 144000, "'Tier Up 144k' holds 144000");
            Check(Readers.TryShownAmount("30000", out v, out s, out u) && v == 30000 && s == 1 && !u, "'30000' is 30000 with no unit letter");
            Check(Readers.TryShownAmount("1,234", out v, out s, out u) && v == 1234 && !u, "'1,234' is 1234");
            Check(Readers.TryShownAmount("30 k", out v, out s, out u) && v == 30000 && u, "'30 k' (a space before the unit) is 30000");
            Check(!Readers.TryShownAmount("", out v, out s, out u) && !Readers.TryShownAmount(null, out v, out s, out u) && !Readers.TryShownAmount("abc", out v, out s, out u), "Nothing numeric is not an amount");
        }

        // ---- voting: two agreeing readings and strictly more votes than any other value
        {
            Readers.ShownAmountReading r = Readers.VoteShownAmount(Five("30k"));
            Check(r.Read && r.Value == 30000 && r.Votes == 5 && r.UnitRead && r.Step == 1000, "5 x '30k' is read: 30000");
            r = Readers.VoteShownAmount(new[] { "", "", "3k", "", "" });
            Check(!r.Read, "A lone '3k' is not a price (" + r.WhyNot + ")");
            r = Readers.VoteShownAmount(new[] { "3k", "30k", "", "", "" });
            Check(!r.Read, "One '3k' and one '30k' is no price");
            r = Readers.VoteShownAmount(new[] { "3k", "3k", "30k", "30k", "" });
            Check(!r.Read && r.WhyNot.Contains("tie"), "2 x '3k' against 2 x '30k' is a tie: unread (" + r.WhyNot + ")");
            r = Readers.VoteShownAmount(new[] { "30k", "3k", "30k", "300k", "3k" });
            Check(!r.Read, "2 x '30k', 2 x '3k', 1 x '300k': a tie at the top is unread");
            r = Readers.VoteShownAmount(new[] { "144k", "14k", "144k", "14k", "" });
            Check(!r.Read, "144k against 14k, two each: unread");
            r = Readers.VoteShownAmount(new[] { "30k", "", "30k", "3k", "" });
            Check(r.Read && r.Value == 30000 && r.Votes == 2, "2 x '30k' against 1 x '3k' is read (two agree and more than any other)");
            r = Readers.VoteShownAmount(new[] { "3k", "3k", "3k", "30k", "30k" });
            Check(!r.Read && r.WhyNot.Contains("contested"), "3 x '3k' against 2 x '30k' (a repeated dropped digit) is contested, not a price (" + r.WhyNot + ")");
            r = Readers.VoteShownAmount(new[] { "30k", "30k", "30k", "30k", "3k" });
            Check(r.Read && r.Value == 30000, "4 x '30k' against one stray '3k' is still read");
            r = Readers.VoteShownAmount(new[] { "30000", "30k", "", "", "" });
            Check(r.Read && r.Value == 30000 && !r.UnitRead, "The same value with and without a unit letter agrees, but the unit counts as read only when every agreeing reading had one");
            r = Readers.VoteShownAmount(new[] { "144kl", "144kx", "30kk", "1.44mm", "144kl" });
            Check(!r.Read && r.Readings == 0, "Readings with stray letters count as nothing at all (" + r.Readings + " readings)");
        }

        // ---- the button's own words must agree with the price in the box
        {
            string d;
            Check(Readers.LabelAgrees("Tier Up 30k", 30000, out d), "Label 'Tier Up 30k' agrees with 30000");
            Check(Readers.LabelAgrees("Tier Up Tier Up", 30000, out d), "A label without an amount agrees");
            Check(Readers.LabelAgrees("Tier Up 8 30k", 30000, out d), "A bare digit (the crown's smudge) in the label is not an amount");
            Check(!Readers.LabelAgrees("Tier Up 144k", 44000, out d) && d.Length > 0, "Label '144k' contradicts a box that read 44k (" + d + ")");
            Check(!Readers.LabelAgrees("Tier Up 1.44m", 144000, out d), "Label '1.44m' contradicts a box that read 144k");
            Check(!Readers.LabelAgrees("Tier Up 30k Tier Up 3k", 30000, out d), "One contradicting amount among agreeing ones is a contradiction");
        }

        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: scripted forge panel tests skipped"); return; }

        // ---- the panel reader, with scripted OCR on the real composed Tier Up frame (price 30k, balance 396k)
        {
            ForgePanelInfo p = ScriptedPanel(ocr, FgTier(0), Five("30k"), Five("396k"), "Tier Up 30k");
            Check(p.State == ForgePanelState.TierUp && p.Price == 30000 && p.PriceStep == 1000 && p.PriceUnitRead && p.CrownsUnitRead && p.Crowns == 396000 && p.CrownsLow == 395000, "A clean read (5 x 30k, label 30k) is a price: 30000, +1000, with units (" + p.Price + ", " + p.PriceStep + ")");

            p = ScriptedPanel(ocr, FgTier(0), new[] { "", "", "3k", "", "" }, Five("396k"), "Tier Up");
            Check(p.State == ForgePanelState.TierUp && !p.Price.HasValue, "A lone '3k' leaves the price unread");
            p = ScriptedPanel(ocr, FgTier(0), new[] { "3k", "3k", "30k", "30k", "" }, Five("396k"), "Tier Up");
            Check(!p.Price.HasValue, "A 3k / 30k split leaves the price unread");
            p = ScriptedPanel(ocr, FgTier(0), new[] { "14k", "144k", "14k", "144k", "" }, Five("396k"), "Tier Up");
            Check(!p.Price.HasValue, "144k read as 14k by half of the attempts leaves the price unread");
            p = ScriptedPanel(ocr, FgTier(0), new[] { "14k", "14k", "14k", "144k", "144k" }, Five("396k"), "Tier Up 144k");
            Check(!p.Price.HasValue, "144k read as 14k by most attempts is caught by the button's own '144k'");
            p = ScriptedPanel(ocr, FgTier(0), Five("144k"), Five("2m"), "Tier Up 1.44m");
            Check(!p.Price.HasValue, "1.44m read as 144k in every attempt is caught by the button's own '1.44m'");
            p = ScriptedPanel(ocr, FgTier(0), Five("44k"), Five("396k"), "Tier Up 144k Tier Up 144k");
            Check(!p.Price.HasValue && p.Notes.Any(n => n.Contains("contradicted")), "A clip that repeats on every attempt ('44k' five times) is caught by the label's '144k'");
            p = ScriptedPanel(ocr, FgTier(0), Five("144kl"), Five("396k"), "Tier Up");
            Check(!p.Price.HasValue, "'144kl' five times is not 14 or 144");
            p = ScriptedPanel(ocr, FgTier(0), Five("30k"), new[] { "", "", "39k", "", "" }, "Tier Up 30k");
            Check(p.State == ForgePanelState.TierUp && !p.CrownsLow.HasValue, "A lone balance reading is not a balance either");
            p = ScriptedPanel(ocr, FgTier(0), Five("30000"), Five("396k"), "Tier Up");
            Check(p.Price == 30000 && !p.PriceUnitRead && p.CrownsUnitRead, "A price printed without a unit is flagged as such next to a balance that has one");
        }

        // ---- and the same through the task: nothing is pressed on a doubtful price
        var cases = new (string name, string[] price, string[] balance, string label)[]
        {
            ("a lone '3k'", new[] { "", "", "3k", "", "" }, Five("396k"), "Tier Up"),
            ("a 3k / 30k split", new[] { "3k", "3k", "30k", "30k", "" }, Five("396k"), "Tier Up"),
            ("3 x '3k' against 2 x '30k', no price on the button", new[] { "3k", "3k", "3k", "30k", "30k" }, Five("396k"), "Tier Up"),
            ("144k read as 14k (3 of 5), the button says 144k", new[] { "14k", "14k", "14k", "144k", "144k" }, Five("396k"), "Tier Up 144k"),
            ("1.44m read as 144k, the button says 1.44m", Five("144k"), Five("396k"), "Tier Up 1.44m"),
            ("a repeated clip '44k', the button says 144k", Five("44k"), Five("396k"), "Tier Up 144k Tier Up 144k"),
            ("a price of 900 next to a balance of 5k", Five("900"), Five("5k"), "Tier Up"),
            ("a price of 500 next to a small balance", Five("500"), Five("20k"), "Tier Up"),
            ("a price without a unit next to a balance with one", Five("30000"), Five("396k"), "Tier Up"),
        };
        foreach (var c in cases)
        {
            ForgeWorld w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1")), tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            ForgeUpgradeTask task = ScriptedForgeTask(ocr, n => c.price, c.balance, c.label);
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Attention && Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && w.Sim.State == "home", c.name + ": Attention, no Tier Up pressed, the panel closed (" + o.Status + ": " + o.Summary + "; " + Join(ForgeTaps(w)) + ")");
            ForgeNeverSkips(c.name, w);
        }

        // ---- a clean real read still buys, at the price's high end
        {
            ForgeWorld w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1")), tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            ForgeUpgradeTask task = ScriptedForgeTask(ocr, n => Five("30k"), Five("396k"), "Tier Up 30k");
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)).StartsWith("Home.ForgeLevel > ForgeUpgrade.TierUp", StringComparison.Ordinal), "5 x '30k' with the label '30k' buys the block (" + Join(ForgeTaps(w)) + ": " + o.Summary + ")");
        }
        {
            // the price is judged at its high end: 395k certain, 30k + 1k = 31k, so keeping 364001 is refused and keeping 364000 is allowed
            ForgeWorld w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1")), tweak: s => s.ForgeUpgrade.KeepCrowns = 364001);
            ScriptedForgeTask(ocr, n => Five("30k"), Five("396k"), "Tier Up 30k").Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close", "Keeping 364001: 395k - (30k + 1k) = 364k is below it, nothing is bought (" + Join(ForgeTaps(w)) + ")");
            w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1")), tweak: s => s.ForgeUpgrade.KeepCrowns = 364000);
            ScriptedForgeTask(ocr, n => Five("30k"), Five("396k"), "Tier Up 30k").Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)).StartsWith("Home.ForgeLevel > ForgeUpgrade.TierUp", StringComparison.Ordinal), "Keeping 364000: exactly what the high end leaves, the block is bought (" + Join(ForgeTaps(w)) + ")");
        }

        // ---- within one run the price at a level never falls
        {
            ForgeWorld w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1"), L("tier1", "tier2")), tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            // panel reads: 0 = before block 1 (30k), 1 = the confirmation after the press, 2 = before block 2 (a dropped digit: 3k... here 20k, lower than the 30k just paid)
            ForgeUpgradeTask task = ScriptedForgeTask(ocr, n => n < 2 ? Five("30k") : Five("20k"), Five("396k"), "Tier Up");
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > ForgeUpgrade.TierUp > Close", "A second block priced lower than the block just paid at the same level is not bought (" + Join(ForgeTaps(w)) + ")");
            Check(o.Status == TaskStatus.Attention && o.Summary.Contains("lower") && o.Summary.Contains("Done so far"), "...and it is reported, with what was done so far (" + o.Status + ": " + o.Summary + ")");
            // an equal or higher price carries on
            w = ForgeRun("home", "tier0", s => ForgeActions(s, L("tier0", "tier1"), L("tier1", "tier2")), tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            task = ScriptedForgeTask(ocr, n => n < 2 ? Five("30k") : Five("31k"), Five("396k"), "Tier Up");
            task.Run(w.Env.Ctx);
            Check(ForgeTaps(w).Count(t => t == "ForgeUpgrade.TierUp") >= 2, "A second block at a higher price is bought (" + Join(ForgeTaps(w)) + ")");
        }
    }

    [TestGroup("ForgeUpgradeReview2Task")]
    static void ForgeUpgradeReview2TaskTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: forge upgrade review 2 task tests skipped"); return; }

        Frame alien = ForgeCached("alien", () => Edited(FgHome(), f => f.Fill(f.Bounds, 25, 25, 25)));

        // ---- a screen nobody has captured after a press: the press was sent, the game showed something unknown, a picture is kept
        {
            ForgeWorld w = ForgeRun("home", "complete", s => { s.Frame("alien", alien); s.Link("complete", FgButton(FgComplete()), "alien"); });
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Attention != null && o.Attention.Contains("was pressed") && o.Attention.Contains("does not know") && !o.Attention.Contains("did not change"),
                "Claim followed by an unknown screen: Attention says the press was sent and the game then showed a screen Anvil Aide does not know (" + o.Status + ": " + o.Attention + ")");
            Check(o.DiagnosticFile != null && File.Exists(o.DiagnosticFile) && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.UnknownRecheck).TotalMinutes) < 3,
                "...the picture is saved and the recheck is the attention interval even though the walk home failed (" + o.DiagnosticFile + ", " + o.NextDueUtc + ")");
            Check(ForgeTaps(w).Count(n => n == "ForgeUpgrade.Claim") == 1 && !ForgeTaps(w).Contains("ForgeUpgrade.TierUp") && !ForgeTaps(w).Contains("ForgeUpgrade.StartUpgrade"), "...nothing else was pressed (" + Join(ForgeTaps(w)) + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "claimed?", "...the knowledge says 'claimed?', not 'unknown' (" + (k == null ? "null" : k.State) + ")");
            Check(o.Summary.Contains("home screen"), "...and the failed walk to Home is added to the note (" + o.Summary + ")");
            ForgeNeverSkips("claim then alien", w);
        }
        {
            ForgeWorld w = ForgeRun("home", "tier0", s => { s.Frame("alien", alien); s.Link("tier0", FgButton(FgTier(0)), "alien"); });
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Attention.Contains("does not know") && o.Attention.Contains("Tier Up") && o.DiagnosticFile != null && File.Exists(o.DiagnosticFile), "Tier Up followed by an unknown screen: the same note and a saved picture (" + o.Status + ": " + o.Attention + ")");
            Check(ForgeTaps(w).Count(n => n == "ForgeUpgrade.TierUp") == 1, "...pressed once (" + Join(ForgeTaps(w)) + ")");
        }
        {
            ForgeWorld w = ForgeRun("home", "start", s => { s.Frame("alien", alien); s.Link("start", FgButton(FgStart()), "alien"); });
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.Attention.Contains("does not know") && o.Attention.Contains("Start Upgrade"), "Start Upgrade followed by an unknown screen: the same note (" + o.Status + ": " + o.Attention + ")");
        }
        // ---- a press that changed nothing keeps its Attention when the walk home fails too
        {
            ForgeWorld w = ForgeRun("home", "complete", s => s.Link("complete", FgClose, "complete"));   // the button changes nothing and the close X leads nowhere
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Attention && o.DiagnosticFile != null && File.Exists(o.DiagnosticFile) && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.UnknownRecheck).TotalMinutes) < 3,
                "An unconfirmed claim whose walk to Home fails stays Attention with its picture and its 2 h recheck (" + o.Status + ": " + o.Summary + ")");
            ForgeUpgradeStatus k = w.Env.Ctx.Knowledge.ForgeUpgrade;
            Check(k != null && k.State == "claimed?", "...and the state is 'claimed?' (" + (k == null ? "null" : k.State) + ")");
        }
        // ---- an Upgrade that closes the panel by itself: look again in about 5 minutes (the next level's Tier Up may be there)
        {
            ForgeWorld w = ForgeRun("home", "complete", s => s.Link("complete", FgButton(FgComplete()), "home"));
            TaskOutcome o = new ForgeUpgradeTask().Run(w.Env.Ctx);
            Check(o.Status == TaskStatus.Done && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.AfterClaimRecheck).TotalMinutes) < 2.5, "A claim that returns to Home: recheck in about 5 minutes (" + o.Status + ", due " + o.NextDueUtc + ", now " + w.Sim.Clock.Now + ")");
            Check(ForgeUpgradeTask.AfterClaimRecheck == TimeSpan.FromMinutes(5), "The after-claim recheck is 5 minutes");
        }

        // ---- the timer under Home's Forge Level button: voted, the shortest on disagreement, never trusted past 6 hours
        {
            Rect timerBox = Readers.HomeForgeTimer.Intersect(FgHomeTimer().Bounds);
            Func<string[], HomeForgeInfo> read = texts =>
            {
                var scripted = new ScriptedOcr(ocr);
                scripted.On(timerBox, texts);
                return Readers.HomeForge(FgHomeTimer(), scripted);
            };
            TimeSpan h22 = new TimeSpan(22, 16, 0), d22 = new TimeSpan(22, 0, 16, 0);
            HomeForgeInfo h = read(new[] { "22h 16m", "22h 16m", "22h 16m" });
            Check(h.Level == 19 && h.Timer == h22 && !h.TimerUnreadable, "Three agreeing readings: 22h 16m (" + h.Timer + ")");
            h = read(new[] { "22d 16m", "22h 16m", "22h 16m" });
            Check(h.Timer == h22, "A slip in one attempt ('22d 16m') is outvoted (" + h.Timer + ")");
            h = read(new[] { "22d 16m", "22h 16m", "" });
            Check(h.Timer == h22, "Two attempts that disagree: the shortest wins (" + h.Timer + ")");
            h = read(new[] { "22d 16m", "22h 16m", "22d 17m" });
            Check(h.Timer == h22, "Three different readings: the shortest wins (" + h.Timer + ")");
            h = read(new[] { "22d 16m", "", "" });
            Check(h.Timer == d22 && !h.TimerUnreadable, "A lone reading is the reading (the task caps its wake) (" + h.Timer + ")");
            h = read(new[] { "ld 15h", "1d 15h", "" });
            Check(h.Timer == new TimeSpan(1, 15, 0, 0), "A repaired reading ('ld 15h') agrees with a plain one (" + h.Timer + ")");
            h = read(new[] { "garbage", "xx", "" });
            Check(!h.Timer.HasValue && h.TimerUnreadable, "Nothing readable is reported as unreadable");

            // the task: a wake that comes from the Home timer is never later than 6 hours from now
            foreach (var t in new[] { ("a slip to 22 days (agreeing)", new[] { "22d 16m", "22d 16m", "22d 16m" }, true, TimeSpan.Zero),
                                      ("22h 16m", new[] { "22h 16m", "22h 16m", "22h 16m" }, true, TimeSpan.Zero),
                                      ("3h 5m", new[] { "3h 5m", "3h 5m", "3h 5m" }, false, new TimeSpan(3, 5, 0)) })
            {
                ForgeWorld w = ForgeRun("homeTimer", "progress", null);
                var scripted = new ScriptedOcr(ocr);
                scripted.On(timerBox, t.Item2);
                var task = new ForgeUpgradeTask { HomeReader = (f, o) => Readers.HomeForge(f, scripted) };
                TaskOutcome o = task.Run(w.Env.Ctx);
                DateTime now = w.Sim.Clock.Now;
                DateTime expect = t.Item3 ? now + ForgeUpgradeTask.HomeTimerCap : now + t.Item4 + ForgeUpgradeTask.TimerGrace;
                Check(o.Status == TaskStatus.NothingToDo && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - expect).TotalMinutes) < 2, t.Item1 + ": the next look is " + (t.Item3 ? "now + 6 h" : "the timer's end + 1 min") + " (" + o.NextDueUtc + ", expected " + expect + ")");
                Check(ForgeTaps(w).Length == 0, t.Item1 + ": not a tap (" + Join(ForgeTaps(w)) + ")");
            }
            Check(ForgeUpgradeTask.HomeTimerCap == TimeSpan.FromHours(6), "The Home timer cap is 6 hours");
        }
    }
}
