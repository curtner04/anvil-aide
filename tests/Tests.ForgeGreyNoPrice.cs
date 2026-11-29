using System;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Game;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// Live 2026-11-14 15:28 at forge level 22: the Tier Up button was grey (too few crowns) and AA 0.3.8 wrote "the upgrade button is grey (not enough
// crowns?)" and only waited, two hours at a time. It forged for crowns only when it had read the grey button's red price, and that price (red on
// grey) is not always read: the live grey frame of 2026-11-05 reads it only sometimes. The owner forged by hand until he could pay. Now a grey Tier Up
// (or Start Upgrade) with the gold crown icon beside it forges gear for crowns even without a price: in bursts, the panel read again after each,
// until the button turns blue, the hammers reach the reserve or the run's forging limit is used. A grey button without a crown icon is still
// never a reason to forge. Nothing here touches an emulator.
public static partial class Tests
{
    /// <summary>The real panel reader, with the grey button's price taken away (and its crown icon too when <paramref name="noIcon"/>).</summary>
    static Func<Frame, IOcr, ForgePanelInfo> GreyUnread(bool noIcon = false)
    {
        return (f, o) =>
        {
            ForgePanelInfo i = Readers.ForgePanel(f, o);
            if (i.State == ForgePanelState.Disabled) { i.Price = null; i.PriceStep = null; if (noIcon) i.CrownIcon = false; }
            return i;
        };
    }

    [TestGroup("ForgeGreyNoPrice")]
    static void ForgeGreyNoPriceTests()
    {
        IOcr ocr = GameOcr();
        if (ocr == null) { Check(true, "No OCR engine: the grey-without-price tests are skipped"); return; }
        string[] full = { "Home.ForgeLevel", "Close", "Home.AutoForge", "AutoForge.Start", "Home.AutoForgeStop", "Home.ForgeLevel", "ForgeUpgrade.TierUp", "ForgeUpgrade.StartUpgrade", "Close" };

        // ---- the grey Tier Up's price is not read: one burst, the panel again, the button is blue now: the block and the upgrade
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => g.Crowns >= 31000 ? "tier2rich" : "greyPoor", crowns: 2000, tweak: s => s.ForgeUpgrade.KeepCrowns = 0);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.PanelReader = GreyUnread();
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(ForgeTaps(w).SequenceEqual(full), "GreyNoPrice: a grey Tier Up without a read price is forged for, then bought and started [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("orged gear for crowns") && o.Summary.Contains("started the upgrade") && game.Starts == 1 && w.Sim.State == "home",
                "GreyNoPrice: ...one run, the upgrade started, the game on Home (" + o.Summary + ")");
            double used = 15254 - game.Hammers;
            Check(used > 0 && used <= 12 * ForgeUpgradeTask.BurstTime.TotalSeconds + 100, "GreyNoPrice: ...the run lasted one burst of " + TaskHelpers.Duration(ForgeUpgradeTask.BurstTime) + " (" + used + " hammers)");
            Check(w.Env.History.Records.Any(r => r.Key == "autoforge" && ((AutoForgeRecord)r.Value).Purpose == "Forge upgrade (crowns, price not read)"), "GreyNoPrice: ...the history says the price was not read");
            ForgeNeverSkips("grey without price", w);
        }

        // ---- the button stays grey: bursts until the run's forging limit, then a look again in 20 minutes
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "greyPoor", crowns: 2000);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.PanelReader = GreyUnread();
            TaskOutcome o = task.Run(w.Env.Ctx);
            string[] taps = ForgeTaps(w);
            Check(game.Starts == 6 && game.Stops == 6 && !game.Running && taps.Count(t => t == "AutoForge.Start") == 6 && taps.Last() == "Close" && w.Sim.State == "home",
                "GreyNoPrice: a button that stays grey gets six bursts, each stopped, then the panel is closed [" + Join(taps) + "]");
            Check(o.Status == TaskStatus.Done && o.Summary.Contains("6 times") && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.ForgeAgainRecheck).TotalMinutes) < 2,
                "GreyNoPrice: ...it says so and looks again in " + TaskHelpers.Duration(ForgeUpgradeTask.ForgeAgainRecheck) + " (" + o.Summary + ")");
            Check(!taps.Contains("ForgeUpgrade.TierUp") && !taps.Contains("ForgeUpgrade.StartUpgrade"), "GreyNoPrice: ...the grey button itself is never tapped");
            ForgeNeverSkips("grey stays grey", w);
        }

        // ---- the hammer reserve ends the bursts
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "greyPoor", crowns: 2000, tweak: s => s.ForgeUpgrade.ReserveHammers = 11000);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.PanelReader = GreyUnread();
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(game.Hammers >= 11000 && game.Starts >= 1 && game.Starts <= 3 && !game.Running && o.Summary.Contains("reserve") && o.NextDueUtc.HasValue
                    && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.BlockedRecheck).TotalMinutes) < 2,
                "GreyNoPrice: the hammer reserve (11,000) ends the bursts, and it looks again in 2 hours (" + game.Starts + " runs, " + game.Hammers + " left; " + o.Summary + ")");
        }

        // ---- no gold crown icon beside the grey button: crowns are not known to be the reason, so nothing is forged
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "greyPoor", crowns: 2000);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.PanelReader = GreyUnread(noIcon: true);
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && game.Starts == 0 && o.Status == TaskStatus.NothingToDo && o.Summary.Contains("no gold crown icon")
                    && o.NextDueUtc.HasValue && Math.Abs((o.NextDueUtc.Value - w.Sim.Clock.Now - ForgeUpgradeTask.BlockedRecheck).TotalMinutes) < 2,
                "GreyNoPrice: a grey button without a crown icon is not forged for, and the note says why (" + o.Summary + ")");
        }

        // ---- a grey Start Upgrade without a crown price (the FM frame painted grey): nothing is forged
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "greyStart", crowns: 2000, script: (s, g) =>
            {
                s.Frame("greyStart", () => ForgeCached("greyStart", () => FgGrey(FgStart())));
                s.Link("greyStart", FgClose, "home");
            });
            TaskOutcome o = UpgradeAutoTask(game).Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && game.Starts == 0 && o.Status == TaskStatus.NothingToDo,
                "GreyNoPrice: a grey Start Upgrade with no crown price is not forged for [" + Join(ForgeTaps(w)) + "] (" + o.Summary + ")");
        }

        // ---- the forging guards off: no forging, the note says so
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "greyPoor", crowns: 2000);
            w.Env.Input.DisableGuard("auto-forge");
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.PanelReader = GreyUnread();
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && game.Starts == 0 && o.Summary.Contains("safety guards are off"), "GreyNoPrice: without the 'auto-forge' guard nothing is forged (" + o.Summary + ")");
        }

        // ---- the setting off: no forging, the note says so
        {
            AutoGame game;
            ForgeWorld w = UpgradeAutoWorld(out game, g => "greyPoor", crowns: 2000, tweak: s => s.ForgeUpgrade.ForgeForCrowns = false);
            ForgeUpgradeTask task = UpgradeAutoTask(game);
            task.PanelReader = GreyUnread();
            TaskOutcome o = task.Run(w.Env.Ctx);
            Check(Join(ForgeTaps(w)) == "Home.ForgeLevel > Close" && game.Starts == 0 && o.Summary.Contains("off in the settings"), "GreyNoPrice: with 'forge gear for crowns' off nothing is forged (" + o.Summary + ")");
        }
    }
}
