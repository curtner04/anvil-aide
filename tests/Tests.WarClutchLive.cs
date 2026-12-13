using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// The war clutch's screens (0.6.8), against the live captures of 2026-12-02 (research\live-w49\clutch): three Summon x1 presses on the Mounts popup with
// their reveal screens, the summon toggle's x1 / x15 / x50, the merge pickers (looked at, never confirmed), the Skills tab, and Home with an empty mount slot.
// Also Home's mount tile as it was refused every hour that morning (42, 43: the stage's purple glow over the tile's outline).
static partial class Tests
{
    static readonly string[] W49Popups = { "W49:00-start.png", "W49:02-mounts-popup.png", "W49:05-after-dismiss1-01.png", "W49:05-after-dismiss1-05.png", "W49:08-after-dismiss2.png",
        "W49:11-after-dismiss3.png", "W49:12-toggle-1.png", "W49:13-toggle-2.png", "W49:14-toggle-3.png", "W49:26-mount-popup-closed.png" };
    static readonly string[] W49Reveals = { "W49:04-summon1-settled.png", "W49:07-summon2-settled.png", "W49:10-summon3-settled.png", "W49:03-summon1-05.png", "W49:06-summon2-04.png" };
    static readonly string[] W49Homes = { "W49:01-home.png", "W49:27-home-after-mounts.png", "W49:41-home-final.png", "W49:42-home-mount-glow-refused.png", "W49:43-home-mount-refused-0856.png" };

    [TestGroup("WarClutchScreens")]
    static void WarClutchScreenTests()
    {
        var cls = new ScreenClassifier();
        foreach (string p in W49Popups) Check(cls.Classify(GameFrame(p)).Id == ScreenId.Mounts, p + " is the Mounts popup (" + cls.Classify(GameFrame(p)) + ")");
        // the summon result is the egg reveal's very screen: dark (16,18,28) with the mount tile(s) in the middle
        foreach (string p in W49Reveals) Check(cls.Classify(GameFrame(p)).Id == ScreenId.PetReveal, p + " is the reveal screen (" + cls.Classify(GameFrame(p)) + ")");
        foreach (string p in W49Homes) Check(cls.Classify(GameFrame(p)).Id == ScreenId.Home, p + " is Home (" + cls.Classify(GameFrame(p)) + ")");
        Check(cls.Classify(GameFrame("W49:15-mount-tile-popup.png")).Id == ScreenId.MountInfo, "15 is a mount's popup (" + cls.Classify(GameFrame("W49:15-mount-tile-popup.png")) + ")");
        // the mount merge picker is ScreenId.MountMerge since 0.6.9 (the pet one is ScreenId.PetMerge, 0.6.8)
        foreach (string p in new[] { "W49:16-mount-upgrade.png", "W49:17-merge-select-one.png", "W49:23-merge-grey-horseshoe.png" })
        {
            ScreenId id = cls.Classify(GameFrame(p)).Id;
            Check(id == ScreenId.MountMerge, p + ": the mount merge picker (" + id + ")");
        }
        Check(cls.Classify(GameFrame("W49:37-skills-tab.png")).Id == ScreenId.Skills, "37 is the Skills tab (" + cls.Classify(GameFrame("W49:37-skills-tab.png")) + ")");

        // ---- Home's mount slot: the tile with its outline (also under the purple glow) and the empty dashed slot; never on another screen
        foreach (string p in W49Homes.Concat(new[] { W25Home }))
            Check(ScreenClassifier.MountSlotProblem(new FrameFacts(GameFrame(p), null)) == null, p + ": the mount slot is seen (" + ScreenClassifier.MountSlotProblem(new FrameFacts(GameFrame(p), null)) + ")");
        foreach (string p in new[] { "W49:02-mounts-popup.png", "W49:04-summon1-settled.png", "W49:37-skills-tab.png", "W19:p06.png" })
            Check(ScreenClassifier.MountSlotProblem(new FrameFacts(GameFrame(p), null)) != null, p + ": no mount slot is seen where there is none");
        foreach (string p in new[] { "W49:01-home.png", "W49:42-home-mount-glow-refused.png", "W49:43-home-mount-refused-0856.png" })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(p)));
            InputResult r = input.Tap(Catalog.Home.Mount, ScreenId.Home, "mounts");
            Check(r.Ok, p + ": Home.Mount is accepted (" + r + ")");
        }

        // ---- the reveal's dismiss on its empty top
        foreach (string p in W49Reveals.Take(3))
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(p)));
            InputResult r = input.Tap(Catalog.PetReveal.DismissTop, ScreenId.PetReveal, TaskIds.WarClutch);
            Check(r.Ok && input.Intended.Count == 1 && input.Intended[0].X1 == 540 && input.Intended[0].Y1 == 300, p + ": the reveal is dismissed with a tap at (540,300) (" + r + ")");
        }

        // ---- the Summon row's zones: the toggle, the "i" and the button's edges stay forbidden; only the button's middle is carved out
        IReadOnlyList<Zone> zones = Catalog.Forbidden(ScreenId.Mounts);
        Func<int, int, bool> forbidden = (x, y) => zones.Any(z => z.Rect.Contains(x, y));
        Check(forbidden(293, 1398) && forbidden(804, 1305) && forbidden(804, 1376) && forbidden(400, 1410) && forbidden(680, 1280) && forbidden(540, 496),
            "Mounts: the x1 toggle, the odds i, the summon level, the button's edges and the key balance stay forbidden");
        Check(!forbidden(540, 1330), "Mounts: the middle of Summon x1 is open for the verified Mounts.Summon only");
        Check(Catalog.Mounts.Summon.Guard == MountSummonActor.Guard, "Mounts.Summon needs the 'mount-summon' guard");

        // ---- the guard follows the War clutch switch and the Mounts card's choice
        var a = new AutomationSettings(); a.Normalize();
        Check(!EngineHost.DeriveGuards(a).Contains(MountSummonActor.Guard), "mount-summon is off by default");
        a.WarClutch.Enabled = true;
        Check(EngineHost.DeriveGuards(a).Contains(MountSummonActor.Guard), "...on with the War clutch (the Mounts card's summon choice is on by default)");
        a.Mounts.WarClutchSummon = false;
        Check(!EngineHost.DeriveGuards(a).Contains(MountSummonActor.Guard), "...and off again when the Mounts card says no summons");

        // ---- without text recognition nothing below can be checked
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the Summon row readings are skipped"); return; }

        var expect = new[]
        {
            new { File = "W49:02-mounts-popup.png", Keys = 146, Toggle = "1", Blue = true },
            new { File = "W49:05-after-dismiss1-01.png", Keys = 99, Toggle = "1", Blue = true },
            new { File = "W49:08-after-dismiss2.png", Keys = 52, Toggle = "1", Blue = true },
            new { File = "W49:11-after-dismiss3.png", Keys = 5, Toggle = "1", Blue = false },
            new { File = "W49:12-toggle-1.png", Keys = 5, Toggle = "15", Blue = false },
            new { File = "W49:13-toggle-2.png", Keys = 5, Toggle = "50", Blue = false },
            new { File = "W49:14-toggle-3.png", Keys = 5, Toggle = "1", Blue = false },
        };
        foreach (var e in expect)
        {
            MountSummonInfo s = Readers.MountSummon(GameFrame(e.File), ocr);
            Check(s.Keys == e.Keys && s.Toggle == e.Toggle && s.Blue == e.Blue && !s.Gem, e.File + ": keys " + e.Keys + ", x" + e.Toggle + (e.Blue ? ", blue" : ", grey") + " (" + s + ")");
            if (e.Toggle == "1" && e.Blue) Check(s.Cost == 47 && s.Problem(0) == null, e.File + ": Summon x1 costs 47 and may be pressed (" + s + ")");
        }
        MountSummonInfo top = Readers.MountSummon(GameFrame("W49:02-mounts-popup.png"), ocr);
        Check(top.Presses(0) == 3 && top.Presses(47) == 2 && top.Presses(100) == 0, "146 keys at 47: 3 summons, 2 keeping 47, none keeping 100 (" + top.Presses(0) + "," + top.Presses(47) + "," + top.Presses(100) + ")");
        Check(top.Problem(100) != null, "...and a summon that would go below the keys to keep is refused (" + top.Problem(100) + ")");
        MountSummonInfo grey = Readers.MountSummon(GameFrame("W49:11-after-dismiss3.png"), ocr);
        Check(grey.Presses(0) == 0 && grey.Problem(0) != null, "5 keys: no summon (" + grey + "; " + grey.Problem(0) + ")");
        Check(Readers.MountSummon(GameFrame("W49:12-toggle-1.png"), ocr).Problem(0).Contains("x15"), "x15: refused, the toggle is never changed");

        // the catalog target on the live frames
        foreach (var c in new[] { new { File = "W49:02-mounts-popup.png", Ok = true }, new { File = "W49:08-after-dismiss2.png", Ok = true }, new { File = "W49:11-after-dismiss3.png", Ok = false },
            new { File = "W49:12-toggle-1.png", Ok = false }, new { File = "W49:13-toggle-2.png", Ok = false } })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(c.File)));
            input.EnableGuard(MountSummonActor.Guard);
            InputResult r = input.Tap(Catalog.Mounts.Summon, ScreenId.Mounts, TaskIds.WarClutch);
            Check(r.Ok == c.Ok, c.File + ": Mounts.Summon is " + (c.Ok ? "accepted" : "refused") + " (" + r + ")");
        }
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49:02-mounts-popup.png")));
            Check(input.Tap(Catalog.Mounts.Summon, ScreenId.Mounts, TaskIds.WarClutch).Refusal == Refusal.GuardOff, "Mounts.Summon is refused while the 'mount-summon' guard is off");
        }
    }

    // ================================================================ the mount summon actor on the live sequence

    /// <summary>The three live summons: popup (146 keys), reveal, popup (99), reveal, popup (52), reveal, popup (5, grey). Each Summon and each dismiss moves on.</summary>
    /// <summary>A clutch actor without a screen: <see cref="Left"/> in stock, at most <see cref="PerCall"/> done a call.</summary>
    sealed class FakeClutchActor : IClutchActor
    {
        public string KindName;
        public int Left, PerCall = int.MaxValue, Calls, Done;
        public Action<int> OnDo;
        public string Kind { get { return KindName; } }
        public int Stock(TaskContext ctx, out string note) { note = null; return Left; }
        public int Do(TaskContext ctx, int count, out string note)
        {
            Calls++;
            int n = Math.Min(Math.Min(count, Left), PerCall);
            Left -= n; Done += n;
            if (OnDo != null) OnDo(n);
            note = n < count ? "fake" : null;
            return n;
        }
    }

    static CoreEnv NewSummonWorld(Action<AutomationSettings> tweak = null, string afterSummon = null)
    {
        string[] popups = { "W49:02-mounts-popup.png", "W49:05-after-dismiss1-01.png", "W49:08-after-dismiss2.png", "W49:11-after-dismiss3.png" };
        string[] reveals = { "W49:04-summon1-settled.png", "W49:07-summon2-settled.png", "W49:10-summon3-settled.png" };
        var sim = new CoreSim(popups[0]);
        for (int i = 0; i < reveals.Length; i++)
        {
            sim.Link(popups[i], Catalog.Mounts.Summon, afterSummon ?? reveals[i]);
            sim.Link(reveals[i], Catalog.PetReveal.DismissTop, popups[i + 1]);
        }
        foreach (string p in popups) sim.Link(p, Catalog.Mounts.Close, "W49:01-home.png");
        sim.Link("W49:01-home.png", Catalog.Home.Mount, popups[0]);
        CoreEnv env = NewCore(sim, false, s => { s.WarClutch.Enabled = true; if (tweak != null) tweak(s); });
        env.Input.EnableGuard(MountSummonActor.Guard);
        return env;
    }

    [TestGroup("WarClutchActors")]
    static void WarClutchActorTests()
    {
        // the actors the clutch has: mount summons for real, the others named but never counted
        var actors = ClutchActors.All().ToList();
        Check(actors.Select(x => x.Kind).Distinct().Count() == 5 && actors.Any(x => x is MountSummonActor), "the clutch has an actor for each of the five kinds, mount summons among them");
        foreach (IClutchActor n in actors.Where(x => x is NotYetActor))
        {
            string note;
            Check(n.Stock(new TaskContext(), out note) == -1 && n.Do(new TaskContext(), 3, out note) == 0, n.Kind + ": stock not known (-1) and nothing done (" + note + ")");
        }

        if (GameOcr() == null) { Check(true, "No OCR engine: the mount summon runs are skipped"); return; }

        // stock: 146 keys, x1 at 47
        {
            CoreEnv env = NewSummonWorld();
            string note;
            int n = new MountSummonActor().Stock(env.Ctx, out note);
            Check(n == 3 && env.Input.Intended.Count == 0, "stock: 146 keys allow 3 summons, read without a tap (" + n + ": " + note + ")");
            env = NewSummonWorld(s => s.Mounts.KeepKeys = 60);
            Check(new MountSummonActor().Stock(env.Ctx, out note) == 1, "...1 when 60 keys are kept (" + note + ")");
            env = NewSummonWorld();
            env.Sim.State = "W49:12-toggle-1.png";
            Check(new MountSummonActor().Stock(env.Ctx, out note) == -1 && note.Contains("x15"), "...not known (-1) when the toggle shows x15 (" + note + ")");
        }

        // two summons asked: two presses, two reveals dismissed, the keys checked after each
        {
            CoreEnv env = NewSummonWorld();
            string note;
            int done = new MountSummonActor().Do(env.Ctx, 2, out note);
            Check(done == 2 && env.Taps.Count(t => t == "Mounts.Summon") == 2 && env.Taps.Count(t => t == "PetReveal.DismissTop") == 2 && env.Sim.State == "W49:08-after-dismiss2.png",
                "do 2: two Summon x1 presses and two dismisses, back on the popup with 52 keys (" + done + ", " + note + "; " + string.Join(",", env.Taps) + "; " + env.Sim.State + ")");
            TasksSafe("War clutch: 2 mount summons", env);
        }

        // five asked, three affordable: it stops at the grey button with 5 keys
        {
            CoreEnv env = NewSummonWorld();
            string note;
            int done = new MountSummonActor().Do(env.Ctx, 5, out note);
            Check(done == 3 && env.Taps.Count(t => t == "Mounts.Summon") == 3 && !string.IsNullOrEmpty(note), "do 5 with keys for 3: three summons, then it stops (" + done + ": " + note + ")");
        }

        // the keys to keep stop it early
        {
            CoreEnv env = NewSummonWorld(s => s.Mounts.KeepKeys = 50);
            string note;
            int done = new MountSummonActor().Do(env.Ctx, 3, out note);
            Check(done == 2 && note != null && note.Contains("keep"), "keeping 50 keys: two summons (146 -> 99 -> 52), not the third (" + done + ": " + note + ")");
        }

        // an unknown screen after Summon: the press counts, nothing more is tapped
        {
            CoreEnv env = NewSummonWorld(null, "W49:16-mount-upgrade.png");
            string note;
            int done = new MountSummonActor().Do(env.Ctx, 3, out note);
            Check(done == 1 && env.Taps.Count(t => t == "Mounts.Summon") == 1 && env.Taps.Length == 1 && note.Contains("not recognised"),
                "an unknown screen after Summon: one press counted, nothing else tapped (" + done + ": " + note + "; " + string.Join(",", env.Taps) + ")");
        }

        // the guard off: nothing happens
        {
            CoreEnv env = NewSummonWorld();
            env.Input.DisableGuard(MountSummonActor.Guard);
            string note;
            int done = new MountSummonActor().Do(env.Ctx, 2, out note);
            Check(done == 0 && env.Sim.Inputs.Count == 0 && note.Contains("refused"), "without the 'mount-summon' guard nothing is pressed (" + note + ")");
        }

        // a stop request: no press
        {
            CoreEnv env = NewSummonWorld();
            env.Ctx.ShouldContinue = () => false;
            string note;
            Check(new MountSummonActor().Do(env.Ctx, 2, out note) == 0 && env.Sim.Inputs.Count == 0, "a stop request: no summon (" + note + ")");
        }

        // the whole task: day 2 (Summon Mount +600, Merge Mount +600), behind by 1,000 with 8 minutes left: 1,101 needed, so two summons; merges are off
        // (Auto lock is off) and never counted anyway
        {
            // the cushion off (0.6.14): 200 ahead afterwards is the end of it here; the cushion's passes are tested in WarClutchPlan
            CoreEnv env = NewSummonWorld(s => s.WarClutch.SecureLeadPercent = 0);
            var actions = new List<ClanWarAction> { new ClanWarAction { Name = "Summon Mount", Points = 600 }, new ClanWarAction { Name = "Merge Mount", Points = 600 },
                new ClanWarAction { Name = "Spend 1 Gem on Forge", Points = 50, Gem = true } };
            int reads = 0;
            var task = new WarClutchTask();
            task.ReadWar = ctx =>
            {
                reads++;
                var w = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = TaskHelpers.Now(ctx), DayEndsUtc = TaskHelpers.Now(ctx).AddMinutes(reads == 1 ? 8 : 6), TodayActions = actions };
                w.Ours.Score = reads == 1 ? 1000000 : 1001200; w.Theirs.Score = 1001000;
                ctx.Knowledge.ClanWar = w;
                return TaskOutcome.Done("read");
            };
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = env.Sim.Clock.Now.AddHours(-3), DayEndsUtc = env.Sim.Clock.Now.AddMinutes(8), TodayActions = actions };
            TaskOutcome o = task.Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && env.Taps.Count(t => t == "Mounts.Summon") == 2 && o.Summary.Contains("2 mount summons") && o.Summary.Contains("1,001,200"),
                "War clutch: behind by 1,000 on day 2, two mount summons win it, and the War tab is read again (" + o.Status + ": " + o.Summary + "; " + string.Join(",", env.Taps) + ")");
            Check(env.Logs.Any(l => l.Contains("mount keys 146")), "...the decision's log line names the mount keys read (" + string.Join(" | ", env.Logs) + ")");
            TasksSafe("War clutch task", env);
        }

        // ...and when the stock cannot win the day nothing is pressed: behind by 5,000 needs 5,501, three summons make 1,800
        {
            CoreEnv env = NewSummonWorld();
            var actions = new List<ClanWarAction> { new ClanWarAction { Name = "Summon Mount", Points = 600 } };
            var task = new WarClutchTask();
            task.ReadWar = ctx =>
            {
                var w = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = TaskHelpers.Now(ctx), DayEndsUtc = TaskHelpers.Now(ctx).AddMinutes(8), TodayActions = actions };
                w.Ours.Score = 1000000; w.Theirs.Score = 1005000;
                ctx.Knowledge.ClanWar = w;
                return TaskOutcome.Done("read");
            };
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = env.Sim.Clock.Now, DayEndsUtc = env.Sim.Clock.Now.AddMinutes(8), TodayActions = actions };
            TaskOutcome o = task.Run(env.Ctx);
            Check(!env.Taps.Contains("Mounts.Summon") && o.Summary.Contains("nothing is spent"), "War clutch: a gap the keys cannot close spends nothing (" + o.Status + ": " + o.Summary + ")");
        }

        // 0.6.14: barely ahead, the clutch secures the lead, and passes again (at most three) while the rival keeps scoring. A fake merge actor that
        // gets through 5 merges a call, so each pass leaves stock for the next.
        {
            CoreEnv env = NewSummonWorld(s => { s.WarClutch.SecureLeadPercent = 5; s.Mounts.AutoLock = true; s.Mounts.WarClutchSummon = false; });
            var actions = new List<ClanWarAction> { new ClanWarAction { Name = "Merge Mount", Points = 600 } };
            var merges = new FakeClutchActor { KindName = ClutchKinds.MountMerge, Left = 30, PerCall = 5 };
            long ours = 1000500, theirs = 1000000;
            int reads = 0;
            var task = new WarClutchTask();
            task.Actors = new Dictionary<string, IClutchActor> { { ClutchKinds.MountMerge, merges } };
            merges.OnDo = n => ours += 600L * n;
            task.ReadWar = ctx =>
            {
                reads++;
                theirs += reads > 1 ? 3000 : 0;
                var w = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = TaskHelpers.Now(ctx), DayEndsUtc = TaskHelpers.Now(ctx).AddMinutes(8), TodayActions = actions };
                w.Ours.Score = ours; w.Theirs.Score = theirs;
                ctx.Knowledge.ClanWar = w;
                return TaskOutcome.Done("read");
            };
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = env.Sim.Clock.Now, DayEndsUtc = env.Sim.Clock.Now.AddMinutes(8), TodayActions = actions };
            TaskOutcome o = task.Run(env.Ctx);
            Check(o.Status == TaskStatus.Done && merges.Calls == WarClutchTask.MaxPasses && merges.Done == 15 && reads == 1 + WarClutchTask.MaxPasses
                && o.Summary.Contains("ahead by 500") && o.Summary.Contains("5 mount merges of 30"),
                "War clutch: 500 ahead, under a 5% cushion: merges, reads again, and passes three times at most (" + o.Summary + "; calls " + merges.Calls + ", reads " + reads + ")");
            Check(env.Logs.Any(l => l.Contains("pass 3") && l.Contains("cushion")), "...each pass is logged with its reason");
            TasksSafe("War clutch secure", env);
        }

        // ...and a lead over the cushion does nothing at all
        {
            CoreEnv env = NewSummonWorld(s => { s.WarClutch.SecureLeadPercent = 5; s.Mounts.AutoLock = true; });
            var actions = new List<ClanWarAction> { new ClanWarAction { Name = "Merge Mount", Points = 600 } };
            var merges = new FakeClutchActor { KindName = ClutchKinds.MountMerge, Left = 30, PerCall = 5 };
            var task = new WarClutchTask();
            task.Actors = new Dictionary<string, IClutchActor> { { ClutchKinds.MountMerge, merges } };
            task.ReadWar = ctx =>
            {
                var w = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = TaskHelpers.Now(ctx), DayEndsUtc = TaskHelpers.Now(ctx).AddMinutes(8), TodayActions = actions };
                w.Ours.Score = 1100000; w.Theirs.Score = 1000000;
                ctx.Knowledge.ClanWar = w;
                return TaskOutcome.Done("read");
            };
            env.Ctx.Knowledge.ClanWar = new ClanWarSnapshot { InWar = true, Day = 2, ReadUtc = env.Sim.Clock.Now, DayEndsUtc = env.Sim.Clock.Now.AddMinutes(8), TodayActions = actions };
            TaskOutcome o = task.Run(env.Ctx);
            Check(merges.Calls == 0 && env.Taps.Length == 0 && o.Summary.Contains("we lead"), "War clutch: 10% ahead with a 5% cushion does nothing (" + o.Summary + ")");
        }

        // TaskHelpers.Finishing: ignores the stop request, but only for its time limit
        {
            CoreEnv env = NewSummonWorld();
            var cts = new System.Threading.CancellationTokenSource();
            cts.Cancel();
            env.Ctx.Cancel = cts.Token;
            TaskContext fin = TaskHelpers.Finishing(env.Ctx, TimeSpan.FromSeconds(30));
            Check(!env.Ctx.Continue && fin.Continue && !TaskHelpers.IsCancelled(fin) && fin.Input == env.Ctx.Input && fin.Knowledge == env.Ctx.Knowledge, "Finishing: carries on after a stop request, with the same input and knowledge");
            env.Sim.Clock.Now = env.Sim.Clock.Now.AddSeconds(31);
            Check(!fin.Continue, "...until its time is up");
        }
    }

    // ================================================================ skill summons and pet merges (live 2026-12-02, research\live-w49\clutch2)

    static readonly string[] W49BPickers = { "W49B:06-pet-merge-screen.png", "W49B:07-pet-merge-scrolled2.png", "W49B:07-pet-merge-scrolled6.png", "W49B:08-pet-merge-select-common.png",
        "W49B:09-pet-merge-upgrade-01.png", "W49B:09-pet-merge-upgrade-10.png", "W49B:15-picker.png", "W49B:16-margin-drag.png", "W49B:17-margin-drag8.png", "W49:30-pet-upgrade.png", "W49:31-pet-merge-select-one.png" };

    [TestGroup("WarClutchSkillsPets")]
    static void WarClutchSkillsPetsScreenTests()
    {
        var cls = new ScreenClassifier();
        Func<string, ScreenId> id = p => cls.Classify(GameFrame(p)).Id;
        foreach (string p in new[] { "W49B:01-pets-tab.png", "W49B:03-skill-after-dismiss-01.png", "W49B:03-skill-after-dismiss-04.png" }) Check(id(p) == ScreenId.Skills, p + " is the Skills tab (" + id(p) + ")");
        foreach (string p in new[] { "W49B:02-skill-summon-03.png", "W49B:02-skill-summon-12.png" }) Check(id(p) == ScreenId.PetReveal, p + ": the skill summon result is the reveal screen (" + id(p) + ")");
        foreach (string p in new[] { "W49B:04-pets-tab.png", "W49B:11-pets-tab-back.png", "W49B:13-panel.png" }) Check(id(p) == ScreenId.Pets, p + " is the Pets tab (" + id(p) + ")");
        foreach (string p in new[] { "W49B:05-equipped-pet-popup.png", "W49B:10-merge-closed.png", "W49B:14-popup.png" }) Check(id(p) == ScreenId.PetInfo, p + " is a pet's popup (" + id(p) + ")");
        foreach (string p in W49BPickers) Check(id(p) == ScreenId.PetMerge, p + " is the pet merge picker (" + id(p) + ")");
        foreach (string p in new[] { "W49:16-mount-upgrade.png", "W49:23-merge-grey-horseshoe.png", "W49:02-mounts-popup.png", "W49B:12-home.png", "W49:29-pet-tile-popup.png" })
            Check(!ScreenClassifier.PetMergeShown(new FrameFacts(GameFrame(p), null)), p + " is not the pet merge picker");
        Check(Catalog.CloseTargetOf(ScreenId.PetMerge) == Catalog.PetMerge.Close, "the pet merge picker is left by its red X");

        // ---- the skill summon's dismiss, as the mount summon's
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49B:02-skill-summon-12.png")));
            InputResult r = input.Tap(Catalog.PetReveal.DismissTop, ScreenId.PetReveal, TaskIds.WarClutch);
            Check(r.Ok && input.Intended.Count == 1 && input.Intended[0].Y1 == 300, "the skill summon result is dismissed at (540,300) (" + r + ")");
        }

        // ---- zones: the Skills Summon row and the merge picker
        IReadOnlyList<Zone> sz = Catalog.Forbidden(ScreenId.Skills);
        Func<int, int, bool> skillForbidden = (x, y) => sz.Any(z => z.Rect.Contains(x, y));
        Check(skillForbidden(325, 1531) && skillForbidden(810, 1460) && skillForbidden(810, 1520) && skillForbidden(405, 1430) && skillForbidden(680, 1425) && skillForbidden(100, 70),
            "Skills: the x5 toggle, the odds i, the summon level, the button's edges and the ticket balance stay forbidden");
        Check(!skillForbidden(540, 1482) && !skillForbidden(404, 1282) && !skillForbidden(218, 1668), "Skills: the middle of Summon x5, Upgrade All and the tabs stay open");
        Check(Catalog.Skills.Summon.Guard == SkillSummonActor.Guard, "Skills.Summon needs the 'skill-summon' guard");

        IReadOnlyList<Zone> mz = Catalog.Forbidden(ScreenId.PetMerge);
        Func<int, int, bool> mergeForbidden = (x, y) => mz.Any(z => z.Rect.Contains(x, y));
        Check(mergeForbidden(410, 712) && mergeForbidden(496, 712) && mergeForbidden(582, 712) && mergeForbidden(668, 712), "PetMerge: the four rarity paws are forbidden");
        Check(mergeForbidden(240, 300) && mergeForbidden(540, 470) && mergeForbidden(700, 560) && mergeForbidden(920, 575), "PetMerge: the header card, the xp bar and Upgrade's edges are forbidden");
        Check(!mergeForbidden(801, 575) && !mergeForbidden(540, 1200) && !mergeForbidden(164, 1200) && !mergeForbidden(540, 1710), "PetMerge: Upgrade's middle, the grid, its margin and the X are open");
        IReadOnlyList<Zone> iz = Catalog.Forbidden(ScreenId.PetInfo);
        Check(!iz.Any(z => z.Rect.Contains(368, 1195)) && iz.Any(z => z.Rect.Contains(240, 1140)), "PetInfo: the middle of Upgrade is open for PetInfo.Upgrade only, its edges stay forbidden");
        Check(Catalog.PetInfo.Upgrade.Guard == PetMergeActor.Guard && Catalog.PetMerge.Upgrade.Guard == PetMergeActor.Guard && Catalog.PetMerge.Fodder(new Rect(190, 945, 106, 106)).Guard == PetMergeActor.Guard,
            "every pet merge tap needs the 'pet-merge' guard");

        // ---- the guards follow the War clutch switch, the choices and Auto lock
        var a = new AutomationSettings(); a.Normalize();
        Check(!EngineHost.DeriveGuards(a).Contains(SkillSummonActor.Guard) && !EngineHost.DeriveGuards(a).Contains(PetMergeActor.Guard), "skill-summon and pet-merge are off by default");
        a.WarClutch.Enabled = true; a.Pets.AutoLock = false;
        Check(EngineHost.DeriveGuards(a).Contains(SkillSummonActor.Guard) && !EngineHost.DeriveGuards(a).Contains(PetMergeActor.Guard), "...with the War clutch: skill summons on; pet merges still off without the pets' Auto lock");
        a.Pets.AutoLock = true;
        Check(EngineHost.DeriveGuards(a).Contains(PetMergeActor.Guard), "...and pet merges on with Auto lock");
        a.Pets.WarClutchMerge = false; a.WarClutch.SkillSummon = false;
        Check(!EngineHost.DeriveGuards(a).Contains(PetMergeActor.Guard) && !EngineHost.DeriveGuards(a).Contains(SkillSummonActor.Guard), "...and off again when their choices say no");

        // ---- the merge grid's Common pets, its Upgrade button and the end of the list
        var fodder = new[]
        {
            new { File = "W49B:06-pet-merge-screen.png", N = 0 }, new { File = "W49B:07-pet-merge-scrolled2.png", N = 0 }, new { File = "W49B:15-picker.png", N = 0 },
            new { File = "W49B:07-pet-merge-scrolled6.png", N = 10 }, new { File = "W49B:08-pet-merge-select-common.png", N = 9 }, new { File = "W49B:09-pet-merge-upgrade-10.png", N = 9 },
            new { File = "W49B:17-margin-drag8.png", N = 9 },
        };
        foreach (var e in fodder)
        {
            List<Rect> tiles = Readers.MergeFodderTiles(GameFrame(e.File));
            Check(tiles.Count == e.N, e.File + ": " + e.N + " free Common pets (" + tiles.Count + ": " + string.Join(" ", tiles) + ")");
        }
        // every tile found is a Common pet at a real tile place, never an egg or a half-shown tile
        foreach (Rect t in Readers.MergeFodderTiles(GameFrame("W49B:07-pet-merge-scrolled6.png")))
            Check(Layout.PetMergeColumnX.Contains(t.CenterX) && t.Y >= Layout.PetMergeGrid.Y && t.Bottom <= Layout.PetMergeGrid.Bottom, "a Common tile at " + t + " lies whole in the grid");
        Check(Readers.MergeUpgradeGrey(GameFrame("W49B:06-pet-merge-screen.png")) && !Readers.MergeUpgradeBlue(GameFrame("W49B:06-pet-merge-screen.png")), "06: nothing picked, Upgrade grey");
        Check(Readers.MergeUpgradeBlue(GameFrame("W49B:08-pet-merge-select-common.png")) && !Readers.MergeUpgradeGrey(GameFrame("W49B:08-pet-merge-select-common.png")), "08: one picked, Upgrade blue");
        Check(Readers.MergeUpgradeGrey(GameFrame("W49B:09-pet-merge-upgrade-01.png")), "09: right after the merge Upgrade is grey again");
        Check(Readers.MergeGridChange(GameFrame("W49B:17-margin-drag7.png"), GameFrame("W49B:17-margin-drag8.png")) < 0.03
            && Readers.MergeGridChange(GameFrame("W49B:17-margin-drag6.png"), GameFrame("W49B:17-margin-drag7.png")) > 0.2, "the end of the list: drag 7 -> 8 changes nothing, 6 -> 7 a lot");

        // ---- picking: a Common tile on a picker with nothing picked; never on a picked picker, never off a tile
        {
            Frame f6 = GameFrame("W49B:07-pet-merge-scrolled6.png");
            Rect t = Readers.MergeFodderTiles(f6).Last();
            SafeInput input = NewSafeInput(new FakeDevice(f6));
            input.EnableGuard(PetMergeActor.Guard);
            Check(input.Tap(Catalog.PetMerge.Fodder(t), ScreenId.PetMerge, TaskIds.WarClutch).Ok, "a free Common pet may be picked (" + t + ")");
            input = NewSafeInput(new FakeDevice(GameFrame("W49B:08-pet-merge-select-common.png")));
            input.EnableGuard(PetMergeActor.Guard);
            Check(!input.Tap(Catalog.PetMerge.Fodder(t), ScreenId.PetMerge, TaskIds.WarClutch).Ok, "...never a second one");
            input = NewSafeInput(new FakeDevice(GameFrame("W49B:06-pet-merge-screen.png")));
            input.EnableGuard(PetMergeActor.Guard);
            Check(!input.Tap(Catalog.PetMerge.Fodder(new Rect(190, 868, 106, 106)), ScreenId.PetMerge, TaskIds.WarClutch).Ok, "...never an Equipped or Legendary tile");
            input = NewSafeInput(new FakeDevice(GameFrame("W49B:17-margin-drag8.png")));
            input.EnableGuard(PetMergeActor.Guard);
            Check(!input.Tap(Catalog.PetMerge.Fodder(new Rect(784, 1259, 106, 106)), ScreenId.PetMerge, TaskIds.WarClutch).Ok, "...never an egg");
            input = NewSafeInput(new FakeDevice(f6));
            Check(input.Tap(Catalog.PetMerge.Fodder(t), ScreenId.PetMerge, TaskIds.WarClutch).Refusal == Refusal.GuardOff, "...and nothing without the 'pet-merge' guard");
        }

        // ---- without text recognition nothing below can be checked
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the ticket and merge readings are skipped"); return; }

        SkillSummonInfo s1 = Readers.SkillSummon(GameFrame("W49B:01-pets-tab.png"), ocr);
        Check(s1.Tickets == 12800 && s1.Cost == 182 && s1.Toggle == "5" && s1.Blue && !s1.Gem && s1.Problem(0) == null, "01: 12.8k tickets, Summon x5 for 182, blue (" + s1 + ")");
        Check(s1.Presses(0) == 70 && s1.Presses(12700) == 0 && s1.Problem(12700) != null, "...70 presses, none when 12,700 tickets are kept (" + s1.Presses(0) + "; " + s1.Problem(12700) + ")");
        SkillSummonInfo s3 = Readers.SkillSummon(GameFrame("W49B:03-skill-after-dismiss-04.png"), ocr);
        Check(s3.Tickets == 12600 && s3.Cost == 182 && s3.Toggle == "5", "03: 12.6k tickets after one summon (" + s3 + ")");
        Check(Readers.SkillSummon(GameFrame("W49:37-skills-tab.png"), ocr).Tickets == 12800, "the first capture's Skills tab: 12.8k tickets too");
        foreach (var c in new[] { new { File = "W49B:01-pets-tab.png", Ok = true }, new { File = "W49B:03-skill-after-dismiss-04.png", Ok = true }, new { File = "W49:37-skills-tab.png", Ok = true } })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(c.File)));
            input.EnableGuard(SkillSummonActor.Guard);
            InputResult r = input.Tap(Catalog.Skills.Summon, ScreenId.Skills, TaskIds.WarClutch);
            Check(r.Ok == c.Ok, c.File + ": Skills.Summon is " + (c.Ok ? "accepted" : "refused") + " (" + r + ")");
        }
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame("W49B:01-pets-tab.png")));
            Check(input.Tap(Catalog.Skills.Summon, ScreenId.Skills, TaskIds.WarClutch).Refusal == Refusal.GuardOff, "Skills.Summon is refused while the 'skill-summon' guard is off");
        }

        Check(Readers.MergeOneSelected(GameFrame("W49B:08-pet-merge-select-common.png"), ocr) && !Readers.MergeOneSelected(GameFrame("W49B:06-pet-merge-screen.png"), ocr)
            && !Readers.MergeOneSelected(GameFrame("W49:23-merge-grey-horseshoe.png"), ocr), "'1 Selected' is read on 08 only (not 'Select pets...', not '134 Selected')");
        foreach (var c in new[] { new { File = "W49B:08-pet-merge-select-common.png", Ok = true }, new { File = "W49:31-pet-merge-select-one.png", Ok = true },
            new { File = "W49B:06-pet-merge-screen.png", Ok = false }, new { File = "W49B:09-pet-merge-upgrade-10.png", Ok = false } })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(c.File)));
            input.EnableGuard(PetMergeActor.Guard);
            InputResult r = input.Tap(Catalog.PetMerge.Upgrade, ScreenId.PetMerge, TaskIds.WarClutch);
            Check(r.Ok == c.Ok, c.File + ": PetMerge.Upgrade is " + (c.Ok ? "accepted" : "refused") + " (" + r + ")");
        }
        foreach (var c in new[] { new { File = "W49B:05-equipped-pet-popup.png", Ok = true }, new { File = "W49:29-pet-tile-popup.png", Ok = false } })
        {
            SafeInput input = NewSafeInput(new FakeDevice(GameFrame(c.File)));
            input.EnableGuard(PetMergeActor.Guard);
            InputResult r = input.Tap(Catalog.PetInfo.Upgrade, ScreenId.PetInfo, TaskIds.WarClutch);
            Check(r.Ok == c.Ok, c.File + ": PetInfo.Upgrade is " + (c.Ok ? "accepted (an equipped pet)" : "refused (not equipped)") + " (" + r + ")");
        }
    }

    /// <summary>The live skill summon: Skills tab (12.8k tickets), the reveal, the Skills tab (12.6k). A further press shows the same frames again.</summary>
    static CoreEnv NewSkillSummonWorld(Action<AutomationSettings> tweak = null)
    {
        var sim = new CoreSim("W49B:01-pets-tab.png");
        sim.Link("W49B:01-pets-tab.png", Catalog.Skills.Summon, "W49B:02-skill-summon-12.png");
        sim.Link("W49B:02-skill-summon-12.png", Catalog.PetReveal.DismissTop, "W49B:03-skill-after-dismiss-04.png");
        sim.Link("W49B:03-skill-after-dismiss-04.png", Catalog.Skills.Summon, "W49B:02-skill-summon-12.png");
        CoreEnv env = NewCore(sim, false, s => { s.WarClutch.Enabled = true; if (tweak != null) tweak(s); });
        env.Input.EnableGuard(SkillSummonActor.Guard);
        return env;
    }

    /// <summary>
    /// The live pet merge: Pets tab, the equipped Cerberus' popup, Upgrade, the picker scrolled to the end (scrolled6), one Common picked (08), Upgrade
    /// (09-10, one fewer). A further pick on 09-10 shows 08 again (the stand-in for a second pick).
    /// </summary>
    static CoreEnv NewPetMergeWorld(Action<AutomationSettings> tweak = null, string afterUpgrade = null)
    {
        string[] pages = { "W49B:06-pet-merge-screen.png", "W49B:07-pet-merge-scrolled1.png", "W49B:07-pet-merge-scrolled2.png", "W49B:07-pet-merge-scrolled3.png",
            "W49B:07-pet-merge-scrolled4.png", "W49B:07-pet-merge-scrolled5.png", "W49B:07-pet-merge-scrolled6.png" };
        var sim = new CoreSim("W49B:04-pets-tab.png");
        sim.OnSwipe("W49B:04-pets-tab.png", (x1, y1, x2, y2, ms) => null);
        sim.Link("W49B:04-pets-tab.png", new Rect(160, 170, 110, 110), "W49B:05-equipped-pet-popup.png");
        sim.Link("W49B:05-equipped-pet-popup.png", Catalog.PetInfo.Upgrade, pages[0]);
        sim.Link("W49B:05-equipped-pet-popup.png", Catalog.PetInfo.Close, "W49B:11-pets-tab-back.png");
        for (int i = 0; i < pages.Length; i++)
        {
            int next = Math.Min(i + 1, pages.Length - 1);
            sim.OnSwipe(pages[i], (x1, y1, x2, y2, ms) => y1 > y2 ? pages[next] : pages[0]);
            sim.Link(pages[i], Catalog.PetMerge.Close, "W49B:10-merge-closed.png");
        }
        sim.LinkAt(pages[pages.Length - 1], Layout.PetMergeGrid, (x, y) => "W49B:08-pet-merge-select-common.png");
        sim.Link("W49B:08-pet-merge-select-common.png", Catalog.PetMerge.Upgrade, afterUpgrade ?? "W49B:09-pet-merge-upgrade-10.png");
        sim.Link("W49B:08-pet-merge-select-common.png", Catalog.PetMerge.Close, "W49B:10-merge-closed.png");
        sim.OnSwipe("W49B:09-pet-merge-upgrade-10.png", (x1, y1, x2, y2, ms) => null);
        sim.LinkAt("W49B:09-pet-merge-upgrade-10.png", Layout.PetMergeGrid, (x, y) => "W49B:08-pet-merge-select-common.png");
        sim.Link("W49B:09-pet-merge-upgrade-10.png", Catalog.PetMerge.Close, "W49B:10-merge-closed.png");
        sim.Link("W49B:10-merge-closed.png", Catalog.PetInfo.Close, "W49B:11-pets-tab-back.png");
        sim.OnSwipe("W49B:11-pets-tab-back.png", (x1, y1, x2, y2, ms) => null);
        sim.Link("W49B:11-pets-tab-back.png", new Rect(160, 170, 110, 110), "W49B:05-equipped-pet-popup.png");
        CoreEnv env = NewCore(sim, false, s => { s.WarClutch.Enabled = true; s.Pets.AutoLock = true; if (tweak != null) tweak(s); });
        env.Input.EnableGuard(PetMergeActor.Guard);
        env.Ctx.Knowledge.Pets = FreshLockScan(env, 10);   // 0.6.9: a merge needs a complete lock scan of the last 24 hours
        return env;
    }

    [TestGroup("WarClutchSkillsPetsActors")]
    static void WarClutchSkillsPetsActorTests()
    {
        var actors = ClutchActors.All().ToList();
        Check(actors.Any(x => x is SkillSummonActor) && actors.Any(x => x is PetMergeActor) && actors.Any(x => x is MountMergeActor) && actors.Any(x => x is SkillUpgradeActor)
            && !actors.Any(x => x is NotYetActor) && actors.Select(x => x.Kind).Distinct().Count() == 5, "0.6.9: every clutch kind has its actor (mount merges and skill upgrades too)");
        {
            CoreEnv env = NewPetMergeWorld();
            env.Ctx.Knowledge.Pets = null;
            string note;
            Check(new PetMergeActor().Stock(env.Ctx, out note) == -1 && env.Sim.Inputs.Count == 0 && note.Contains("needs a pet scan with Lock pets on"),
                "pets: no lock scan, no stock and no tap (" + note + ")");
            Check(new PetMergeActor().Do(env.Ctx, 1, out note) == 0 && env.Sim.Inputs.Count == 0, "...and no merge (" + note + ")");
        }

        // ---- pet merges (no text needed until the header's "1 Selected")
        {
            CoreEnv env = NewPetMergeWorld();
            string note;
            int n = new PetMergeActor().Stock(env.Ctx, out note);
            Check(n == 10 && !env.Taps.Any(t => t.StartsWith("PetMerge.Fodder") || t == "PetMerge.Upgrade") && env.Sim.State == "W49B:11-pets-tab-back.png",
                "stock: 10 free Common pets on the last page, nothing picked, back on the Pets tab (" + n + ": " + note + "; " + string.Join(",", env.Taps) + "; " + env.Sim.State + ")");
        }
        {
            CoreEnv env = NewPetMergeWorld();
            env.Input.DisableGuard(PetMergeActor.Guard);
            string note;
            Check(new PetMergeActor().Do(env.Ctx, 1, out note) == 0 && !env.Taps.Contains("PetMerge.Upgrade") && note.Contains("refused"), "without the 'pet-merge' guard nothing is merged (" + note + ")");
        }
        {
            CoreEnv env = NewPetMergeWorld();
            env.Ctx.ShouldContinue = () => false;
            string note;
            Check(new PetMergeActor().Do(env.Ctx, 2, out note) == 0 && !env.Taps.Contains("PetMerge.Upgrade"), "a stop request: no merge (" + note + ")");
        }

        if (GameOcr() == null) { Check(true, "No OCR engine: the skill summon and pet merge runs are skipped"); return; }

        {
            CoreEnv env = NewPetMergeWorld();
            string note;
            int done = new PetMergeActor().Do(env.Ctx, 2, out note);
            Check(done == 2 && env.Taps.Count(t => t == "PetMerge.Upgrade") == 2 && env.Taps.Count(t => t.StartsWith("PetMerge.Fodder")) == 2 && env.Taps.Contains("PetInfo.Upgrade")
                && env.Sim.State == "W49B:11-pets-tab-back.png",
                "do 2: two picks of one Common pet, two Upgrades, back on the Pets tab (" + done + ": " + note + "; " + string.Join(",", env.Taps) + "; " + env.Sim.State + ")");
            // TasksSafe refuses every "Upgrade": here only the two merge Upgrades may be pressed, and nothing in a forbidden zone
            var bad = env.Input.Intended.Where(i => Catalog.Forbidden(i.Screen).Any(z => z.Rect.Contains(i.X1, i.Y1) || (i.Kind == "swipe" && z.Rect.Contains(i.X2, i.Y2)))
                || (i.Name.Contains("Upgrade") && i.Name != "PetInfo.Upgrade" && i.Name != "PetMerge.Upgrade") || i.Name.Contains("Skip") || i.Name.Contains("Shop")).ToList();
            Check(bad.Count == 0, "War clutch: 2 pet merges: no input in a forbidden zone, and no Upgrade but the merge's own (" + string.Join("; ", bad) + ")");
        }
        {
            CoreEnv env = NewPetMergeWorld(null, "W49:16-mount-upgrade.png");
            string note;
            int done = new PetMergeActor().Do(env.Ctx, 3, out note);
            Check(done == 1 && env.Taps.Count(t => t == "PetMerge.Upgrade") == 1 && note.Contains("not recognised"), "an unknown screen after the merge: one counted, nothing more tapped (" + done + ": " + note + ")");
        }

        // ---- skill summons
        {
            CoreEnv env = NewSkillSummonWorld();
            string note;
            int n = new SkillSummonActor().Stock(env.Ctx, out note);
            Check(n == 70 && env.Input.Intended.Count == 0 && note.Contains("skill tickets 12,800"), "stock: 12.8k tickets at 182 allow 70 summons, read without a tap (" + n + ": " + note + ")");
            env = NewSkillSummonWorld(s => s.WarClutch.KeepSkillTickets = 12500);
            Check(new SkillSummonActor().Stock(env.Ctx, out note) == 1, "...1 when 12,500 are kept (" + note + ")");
        }
        {
            CoreEnv env = NewSkillSummonWorld();
            string note;
            int done = new SkillSummonActor().Do(env.Ctx, 1, out note);
            Check(done == 1 && env.Taps.Count(t => t == "Skills.Summon") == 1 && env.Taps.Count(t => t == "PetReveal.DismissTop") == 1 && env.Sim.State == "W49B:03-skill-after-dismiss-04.png",
                "do 1: one Summon x5, its result dismissed, back on the Skills tab with 12.6k (" + done + ": " + note + "; " + string.Join(",", env.Taps) + ")");
            TasksSafe("War clutch: a skill summon", env);
        }
        {
            // the second press of this world shows 12.6k again: the tickets did not drop, so it stops after counting it
            CoreEnv env = NewSkillSummonWorld();
            string note;
            int done = new SkillSummonActor().Do(env.Ctx, 3, out note);
            Check(done == 2 && env.Taps.Count(t => t == "Skills.Summon") == 2 && note.Contains("did not read"), "tickets that do not drop stop it (" + done + ": " + note + ")");
        }
        {
            CoreEnv env = NewSkillSummonWorld();
            env.Input.DisableGuard(SkillSummonActor.Guard);
            string note;
            Check(new SkillSummonActor().Do(env.Ctx, 1, out note) == 0 && env.Sim.Inputs.Count == 0, "without the 'skill-summon' guard nothing is pressed (" + note + ")");
        }
    }
}
