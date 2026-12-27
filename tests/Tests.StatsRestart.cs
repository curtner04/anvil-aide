using System;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Device;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.6.18: a forged item left only because the own stat card is not a fresh read (live 2026-12-07: a Void Necklace waited from 23:03 into the
// morning, "the own stat card is older than 7 hours", because My stats cannot run under the popup). The forge task flags such a popup
// (TaskOutcome.LeftForStats), SafeInput.RestartGame closes and starts the game only under a forged-item popup, and the engine restarts the game
// once (then not again for StatsRestartGapHours) so the item waits on the anvil while My stats reads the card. Helpers are prefixed Sr.
public static partial class Tests
{
    [TestGroup("StatsRestartForgeFlag")]
    static void StatsRestartForgeFlagTests()
    {
        if (BattNeedOcr("stats restart flag")) return;
        BattleGear.OddsSeeds = 100;

        // a popup on screen with an own card older than the refresh interval and an hour: left, and flagged for a fresh My stats read
        {
            FgGame g = FgNew(i => FgWorse(), 5000, null, null, new BattSim(BForged).Standard());
            g.Env.Ctx.Knowledge.OwnCard.CapturedUtc = g.Env.Clock.Now.AddHours(-8);
            g.Env.Ctx.PopupOnly = true;
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(g.Env.Input.Intended.Count == 0 && o.LeftForUser != null && o.LeftForUser.Contains("older than") && o.LeftForStats && o.StopRound,
                "A popup left because the own card is 8 hours old: nothing tapped, LeftForStats set ('" + o.LeftForUser + "', " + o.LeftForStats + ")");
            g.Task.ItemReader = (f, x) => { var item = FgWorse(); item.Equipped.Level = 312; return item; };
            TaskOutcome again = g.Task.Run(g.Env.Ctx);
            Check(again.Summary.StartsWith("Still waiting for you", StringComparison.Ordinal) && again.LeftForStats, "...and still flagged when the same popup is met again (" + again.Summary + ")");
        }

        foreach (bool agrees in new[] { true, false })
        {
            FgGame g = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 1);
            int reads = 0;
            g.Task.ItemReader = (f, x) => BattForgedInfo(226e3, ++reads == 1 ? -4 : reads == 2 || agrees ? 14.2 : 15);
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(reads == 3 && (agrees ? o.LeftForUser == null && g.Env.Input.Intended.Any(t => t.Name == "ForgedItem.Sell")
                : o.LeftForUser != null && !o.LeftForStats && !g.Env.Input.Intended.Any(t => t.Name.StartsWith("ForgedItem."))),
                "Impossible roll requires two matching corrections, agree=" + agrees + ": " + o.Summary);
        }

        // the estimate an earlier Equip left
        {
            FgGame g = FgNew(i => FgWorse(), 5000, null, null, new BattSim(BForged).Standard());
            g.Env.Ctx.Knowledge.OwnCard.Source = "hypothetical";
            g.Env.Ctx.PopupOnly = true;
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(o.LeftForUser != null && o.LeftForUser.Contains("estimate") && o.LeftForStats, "A popup left on the estimate an Equip left is flagged ('" + o.LeftForUser + "')");
        }

        // Aging cannot turn a genuine policy hold into a game restart on a later retry.
        {
            FgGame g = FgNew(i => BattForgedInfo(226e3, -4), 5000, null, null, new BattSim(BForged).Standard());
            g.Env.Ctx.PopupOnly = true;
            TaskOutcome first = g.Task.Run(g.Env.Ctx);
            g.Env.Clock.Now = g.Env.Clock.Now.AddHours(8);
            TaskOutcome next = g.Task.Run(g.Env.Ctx);
            Check(first.LeftForUser != null && next.LeftForUser != null && !first.LeftForStats && !next.LeftForStats &&
                g.Env.Input.Intended.Count == 0, "A persistent impossible roll remains a manual hold after the card ages");
        }

        // the name plate shows a power the card does not have
        {
            FgGame g = FgNew(i => FgWorse(), 5000, s => s.Forge.HammersPerRun = 1);
            g.Task.PowerReader = (f, x) => 300e6;
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(o.LeftForUser != null && o.LeftForUser.Contains("power changed") && o.LeftForStats, "A popup left because the power changed is flagged ('" + o.LeftForUser + "')");
        }

        // not flagged: a doubt a fresh card does not settle, a guard the user switched off, an unreadable popup
        {
            Func<ForgedItemInfo> melee = () => { ForgedItemInfo m = BattForgedInfo(3e6, 40); m.New.Weapon = WeaponKind.Melee; return m; };
            FgGame g = FgNew(i => melee(), 5000, s => s.Forge.WeaponKindChange = "leave", null, new BattSim(BForged).Standard());
            g.Env.Ctx.PopupOnly = true;
            TaskOutcome o = g.Task.Run(g.Env.Ctx);
            Check(o.LeftForUser != null && !o.LeftForStats, "A melee weapon left with a fresh card is not flagged ('" + o.LeftForUser + "')");

            g = FgNew(i => FgWorse(), 5000, null, new[] { "forge" }, new BattSim(BForged).Standard());
            g.Env.Ctx.Knowledge.OwnCard.CapturedUtc = g.Env.Clock.Now.AddHours(-8);
            o = g.Task.Run(g.Env.Ctx);
            Check(o.LeftForUser != null && o.LeftForUser.Contains("guard") && !o.LeftForStats, "A popup left because the decision guard is off is not flagged, even with an old card ('" + o.LeftForUser + "')");

            g = FgNew(i => new ForgedItemInfo { Confidence = 0 }, 5000, null, null, new BattSim(BForged).Standard());
            g.Env.Ctx.PopupOnly = true;
            g.Env.Ctx.Knowledge.OwnCard.CapturedUtc = g.Env.Clock.Now.AddHours(-8);
            o = g.Task.Run(g.Env.Ctx);
            Check(o.LeftForUser != null && o.LeftForUser.Contains("not read completely") && !o.LeftForStats, "An unreadable popup is not flagged ('" + o.LeftForUser + "')");
        }
    }

    [TestGroup("StatsRestartSafeInput")]
    static void StatsRestartSafeInputTests()
    {
        if (GameOcr() == null) { Console.WriteLine("SKIP stats restart safe input: no OCR engine"); return; }
        var clock = new ManualClock(EnStart);
        Action<int> sleep = ms => clock.Advance(TimeSpan.FromMilliseconds(ms));

        // under a forged-item popup: stop, then launch; no tap
        var device = new FakeDevice(GameFrame("81-forge-item.png"));
        var input = new SafeInput(device, GameOcr(), clock, sleep);
        InputResult r = input.RestartGame("forged item");
        Check(r.Ok && r.Sent && device.Inputs.SequenceEqual(new[] { "stop", "launch" }), "Under a forged-item popup the game is closed and started again, nothing tapped [" + string.Join(", ", device.Inputs) + "] (" + r + ")");

        // anywhere else: refused, nothing sent
        foreach (string png in new[] { "02-home.png", "83-auto-forge.png" })
        {
            device = new FakeDevice(GameFrame(png));
            input = new SafeInput(device, GameOcr(), clock, sleep);
            r = input.RestartGame("forged item");
            Check(!r.Ok && !r.Sent && device.Inputs.Count == 0, "On " + png + " the restart is refused and nothing is sent (" + r + ")");
        }

        // the game not in front (another app on the same instance): refused
        device = new FakeDevice(GameFrame("81-forge-item.png")) { GameForeground = false };
        input = new SafeInput(device, GameOcr(), clock, sleep);
        r = input.RestartGame("forged item");
        Check(!r.Ok && device.Inputs.Count == 0, "With the game not in the foreground nothing is sent (" + r + ")");

        // dry run: nothing sent, not claimed as sent
        device = new FakeDevice(GameFrame("81-forge-item.png"));
        input = new SafeInput(device, GameOcr(), clock, sleep) { DryRun = true };
        r = input.RestartGame("forged item");
        Check(r.Ok && !r.Sent && device.Inputs.Count == 0, "A dry run sends nothing (" + r + ")");
    }

    static TaskOutcome SrLeft(TaskContext c, bool forStats)
    {
        TaskOutcome o = EfrLeft(c, "Void Necklace: the own stat card is older than 7 hours");
        o.Status = TaskStatus.NothingToDo;
        o.LeftForStats = forStats;
        return o;
    }

    static int SrRestarts(EnRig rig) { return rig.Device.Inputs.Count(i => i == "stop"); }

    [TestGroup("StatsRestartEngine")]
    static void StatsRestartEngineTests()
    {
        if (GameOcr() == null) { Console.WriteLine("SKIP stats restart engine: no OCR engine"); return; }
        Frame popup = GameFrame("81-forge-item.png"), home = GameFrame("02-home.png");
        Action<Settings> tweak = s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; s.Automation.Notify.OnAttention = true; };

        // The live case: the popup waits for a fresh card. The game is restarted once, the item then waits on the anvil (Home), My stats reads
        // the card in the next round before the forge task decides the item.
        using (var rig = new EnRig(tweak, screen: popup))
        {
            bool left = true;
            rig.Device.OnInput = line => { if (line == "launch") { rig.Device.SetFrame(home); left = false; } };
            rig.Add("ownCard", c => { c.Knowledge.OwnCard = BattOwnerCard(c.Clock.UtcNow); return TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6)); });
            rig.Add("forge", c => c.PopupOnly && left ? SrLeft(c, true) : TaskOutcome.Done("decided the waiting item", c.Clock.UtcNow.AddHours(1)));
            var host = rig.Create();
            StatCard old = BattOwnerCard(rig.Clock.UtcNow); old.CapturedUtc = rig.Clock.UtcNow.AddHours(-8); host.Knowledge.OwnCard = old;
            host.Scheduler.Delay("ownCard", rig.Clock.UtcNow.AddHours(5));   // My stats is not due by its own timer
            EnExec(rig, "start");
            rig.Pump();
            Equal(1, SrRestarts(rig), "The popup left for a fresh card ends the round with one game restart [" + string.Join(", ", rig.Device.Inputs) + "]");
            Check(rig.Device.Taps().Count == 0, "...and nothing is tapped");
            Check(!(host.GetStatus().Attention ?? "").Contains("Void Necklace"), "automatic recovery does not ask for manual intervention");
            Check(host.Scheduler.Peek("ownCard").NextDue <= rig.Clock.UtcNow.AddMinutes(1), "...and My stats is due at once (next " + host.Scheduler.Peek("ownCard").NextDue + ")");
            rig.Advance(TimeSpan.FromMinutes(3));
            rig.Pump();
            var order = rig.Order.ToList();
            int own = order.LastIndexOf("ownCard"), forge = order.LastIndexOf("forge");
            Check(own >= 0 && forge > own, "The next round reads My stats, then the forge task decides the item [" + string.Join(", ", order) + "]");
            Check(host.Knowledge.OwnCard.CapturedUtc > rig.Clock.UtcNow.AddHours(-2), "...on a fresh card");
            string attention = host.GetStatus().Attention;
            Check(attention == null || !attention.Contains("forged item"), "...and the banner is gone [" + attention + "]");
        }

        // The restart did not help (the popup is back): no second restart within the gap, then one more after it.
        using (var rig = new EnRig(tweak, screen: popup))
        {
            rig.Add("ownCard", c => TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6)));
            rig.Add("forge", c => c.PopupOnly ? SrLeft(c, true) : TaskOutcome.Done("forged", c.Clock.UtcNow.AddHours(1)));
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            for (int i = 0; i < 10; i++) { rig.Advance(TimeSpan.FromMinutes(3)); rig.Pump(); }
            Equal(1, SrRestarts(rig), "A popup that is still there after the restart is not restarted again within " + EngineHost.StatsRestartGapHours + " hours");
            Check(host.GetStatus().Attention != null && host.GetStatus().Attention.Contains("Void Necklace"), "...and it stays on the banner for you");
            rig.Advance(TimeSpan.FromHours(EngineHost.StatsRestartGapHours));
            rig.Pump();
            Equal(2, SrRestarts(rig), "...one more try once the gap has passed");
        }

        // Not restarted: a popup left for a reason a fresh card does not settle, My stats switched off, a dry run.
        foreach (string why in new[] { "not for stats", "my stats off", "dry run" })
        {
            using (var rig = new EnRig(s => { tweak(s); if (why == "my stats off") s.Automation.OwnCard.Enabled = false; if (why == "dry run") s.Automation.DryRun = true; }, screen: popup))
            {
                rig.Add("ownCard", c => TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6)));
                rig.Add("forge", c => c.PopupOnly ? SrLeft(c, why != "not for stats") : TaskOutcome.Done("forged", c.Clock.UtcNow.AddHours(1)));
                rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                Check(SrRestarts(rig) == 0 && !rig.Device.Inputs.Contains("launch"), "No game restart (" + why + ") [" + string.Join(", ", rig.Device.Inputs) + "]");
            }
        }
    }
}
