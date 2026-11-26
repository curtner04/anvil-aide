using System;
using System.Collections.Generic;
using System.Linq;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Game;
using AnvilAide.Remote;
using AnvilAide.Tasks;
using AnvilAide.Vision;

// 0.3.0 review, engine side: Stop and switching Auto forge gear off end a running forge run, a forged item left for the user is shown and pushed
// once, BlueStacks stays open under a popup, the popup-only hand-over, the stale own card mark, newly enabled chores are due at once, and the demo
// host knows the forge chores. The engine is tested with fake tasks (EnRig); the real ForgeTask is not involved. Helpers are prefixed Efr.
public static partial class Tests
{
    const string EfrPopupText = "Plasma Bow: the estimate cannot tell whether it is stronger";

    static TaskOutcome EfrLeft(TaskContext c, string text = EfrPopupText, int minutes = 1)
    {
        TaskOutcome o = TaskOutcome.Done("left " + text, c.Clock.UtcNow.AddMinutes(minutes));
        o.LeftForUser = text;
        o.StopRound = true;
        return o;
    }

    static int EfrPushes(EnRig rig, string title) { return rig.Transport.Posts.Count(p => p.Headers.ContainsKey("Title") && p.Headers["Title"].StartsWith(title, StringComparison.Ordinal)); }

    // ================================================================================================ 1: Stop / switching off ends a run

    [TestGroup("EngineReviewStopEndsForgeRun")]
    static void EngineReviewStopEndsForgeRunTests()
    {
        // The option switched off in the middle of the task (the window's Save, then the phone's switch): the guards drop at once, so the next
        // anvil or Sell/Equip tap is refused with GuardOff, and ctx.Continue says stop.
        foreach (bool viaPhone in new[] { false, true })
        {
            using (var rig = new EnRig(s => { s.Automation.Forge.AutoForgeGear = true; s.Automation.Rewards.CollectOffline = false; s.Automation.PassiveWatch = false; }))
            {
                bool on = false, off = true, notContinue = false, shouldContinue = false, stillRunningBefore = false;
                rig.Add("forge", c =>
                {
                    SafeInput input = rig.Link.Input;
                    on = input.IsGuardEnabled("forge") && input.IsGuardEnabled("forge-decision");
                    stillRunningBefore = c.Continue;
                    if (viaPhone) EnExec(rig, "setTaskEnabled", "task", "forge", "enabled", false);
                    else { Settings s = rig.Host.GetSettings(); s.Automation.Forge.AutoForgeGear = false; rig.Host.SaveSettings(s); }
                    off = input.IsGuardEnabled("forge") || input.IsGuardEnabled("forge-decision");
                    notContinue = !c.Continue;
                    shouldContinue = c.ShouldContinue != null && c.ShouldContinue();
                    return TaskOutcome.Done("done", c.Clock.UtcNow.AddMinutes(30));
                });
                rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                string how = viaPhone ? " (phone switch)" : " (Settings save)";
                Check(on, "While Auto forge gear is on its guards are on" + how);
                Check(stillRunningBefore, "...and ctx.Continue is true while it runs" + how);
                Check(!off, "Switching Auto forge gear off mid-task drops the 'forge' and 'forge-decision' guards at once, not at the next pass" + how);
                Check(notContinue && !shouldContinue, "...and ctx.Continue / ShouldContinue turn false" + how);
            }
        }

        // Stop: a task that polls ctx.Continue sees false at once; the others still finish (Stop finishes the current task).
        using (var rig = new EnRig(s => { s.Automation.Forge.AutoForgeGear = true; s.Automation.Rewards.CollectOffline = false; s.Automation.PassiveWatch = false; }))
        {
            bool before = false, after = true;
            int eggsRuns = 0;
            rig.Add("forge", c =>
            {
                before = c.Continue;
                EnExec(rig, "stop");
                after = c.Continue;
                return TaskOutcome.Done("done", c.Clock.UtcNow.AddMinutes(30));
            });
            rig.Add("clan", c => { eggsRuns++; return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(1)); });
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(before && !after, "Stop makes ctx.Continue false for the task that is running (before " + before + ", after " + after + ")");
            Check(eggsRuns == 0, "...and the round starts no further task after Stop");
        }

        // A one-shot run now while the engine is stopped is not a stopped run: Continue is true until Stop is pressed.
        using (var rig = new EnRig(s => { s.Automation.Forge.AutoForgeGear = true; s.Automation.Rewards.CollectOffline = false; s.Automation.PassiveWatch = false; }))
        {
            bool first = false, second = true;
            rig.Add("forge", c =>
            {
                first = c.Continue;
                EnExec(rig, "stop");
                second = c.Continue;
                return TaskOutcome.Done("done", c.Clock.UtcNow.AddMinutes(30));
            });
            rig.Create();
            Check(EnExec(rig, "runNow", "task", "forge").Ok, "Run now is accepted while stopped");
            rig.Pump();
            Check(rig.Tasks[0].Runs.Count == 1 && first && !second, "A run-now round while stopped keeps going until Stop is pressed (" + first + ", " + second + ")");
        }
    }

    [TestGroup("EngineReviewDryRunMidTask")]
    static void EngineReviewDryRunMidTaskTests()
    {
        // A settings save while a task runs may switch the dry run ON at once, but never OFF: a run that began as a dry run stays one until the next task.
        using (var rig = new EnRig(s => { s.Automation.Forge.AutoForgeGear = true; s.Automation.Rewards.CollectOffline = false; s.Automation.PassiveWatch = false; s.Automation.DryRun = false; }))
        {
            bool startedReal = false, onNow = false, offStays = false;
            rig.Add("forge", c =>
            {
                SafeInput input = rig.Link.Input;
                startedReal = !input.DryRun;
                Settings s = rig.Host.GetSettings(); s.Automation.DryRun = true; rig.Host.SaveSettings(s);
                onNow = input.DryRun;
                s = rig.Host.GetSettings(); s.Automation.DryRun = false; rig.Host.SaveSettings(s);
                offStays = input.DryRun;
                return TaskOutcome.Done("done", c.Clock.UtcNow.AddMinutes(30));
            });
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(startedReal, "The task starts for real");
            Check(onNow, "Switching the dry run on mid-task takes effect at once");
            Check(offStays, "Switching it off mid-task does not start real taps inside the running task");
            Check(!rig.Link.Input.DryRun, "...and the next pass applies the setting (dry run off)");
        }
    }

    // ================================================================================================ 2 + 3: a popup left for the user

    [TestGroup("EngineReviewLeftForUser")]
    static void EngineReviewLeftForUserTests()
    {
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; s.Automation.Notify.OnAttention = true; }))
        {
            int mode = 0;
            rig.Add("forge", c =>
            {
                if (mode == 0) return EfrLeft(c);
                if (mode == 1) return EfrLeft(c, "Old Sword: too close to call");
                return TaskOutcome.Done("forged", c.Clock.UtcNow.AddMinutes(1));
            });
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            RemoteStatus s1 = host.GetStatus();
            Check(s1.Attention != null && s1.Attention.Contains("A forged item waits for you: " + EfrPopupText), "The banner says which item waits [" + s1.Attention + "]");
            Check(s1.State == "attention", "...and the state is 'attention', not 'idle' [" + s1.State + "]");
            Equal(1, EfrPushes(rig, "A forged item waits for you"), "The phone is told once");
            Check(rig.Transport.Posts.Any(p => p.Body.Contains("Plasma Bow")), "...and the push names the item");

            for (int i = 0; i < 3; i++) { rig.Advance(TimeSpan.FromMinutes(3)); rig.Pump(); }
            Check(rig.Tasks[0].Runs.Count >= 3, "The retries happen (" + rig.Tasks[0].Runs.Count + " runs)");
            Equal(1, EfrPushes(rig, "A forged item waits for you"), "...and the same item is not pushed again at every retry");
            Check(host.GetStatus().Attention != null && host.GetStatus().Attention.Contains("Plasma Bow"), "...the banner stays");

            mode = 1;
            rig.Advance(TimeSpan.FromMinutes(3)); rig.Pump();
            Equal(2, EfrPushes(rig, "A forged item waits for you"), "A different item is pushed again");
            Check(host.GetStatus().Attention.Contains("Old Sword"), "...and the banner shows it");

            mode = 2;
            rig.Advance(TimeSpan.FromMinutes(3)); rig.Pump();
            string attention = host.GetStatus().Attention;
            Check(attention == null || !attention.Contains("forged item"), "Once a round reaches Home again the banner goes [" + attention + "]");
            mode = 0;
            rig.Advance(TimeSpan.FromMinutes(3)); rig.Pump();
            Equal(3, EfrPushes(rig, "A forged item waits for you"), "A later popup with the same words is pushed afresh after the banner was cleared");
        }

        // BlueStacks stays open while a popup waits, and closes as usual when nothing waits.
        foreach (bool popup in new[] { true, false })
        {
            using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; s.Automation.Rounds.CloseBetweenRounds = true; }))
            {
                rig.Add("forge", c => popup ? EfrLeftLong(c) : TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2)));
                rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2)));
                rig.Create();
                EnExec(rig, "start");
                rig.Pump();
                if (popup) Check(!rig.Controller.Calls.Contains("close"), "No close between rounds in a round whose outcome left a popup (" + string.Join(",", rig.Controller.Calls) + ")");
                else Check(rig.Controller.Calls.Contains("close"), "Control: without a popup the instance is closed between rounds (" + string.Join(",", rig.Controller.Calls) + ")");
            }
        }

        // The screen shows the popup at the end of the round (a task left it there without saying so): still no close.
        if (GameOcr() == null) { Console.WriteLine("SKIP engine review popup on screen: no OCR engine"); return; }
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; s.Automation.Rounds.CloseBetweenRounds = true; }))
        {
            rig.Add("eggs", c => { rig.Device.SetFrame(GameFrame("81-forge-item.png")); return TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(2)); });
            rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(!rig.Controller.Calls.Contains("close"), "BlueStacks is not closed while the last screen is a forged-item popup (" + string.Join(",", rig.Controller.Calls) + ")");
        }
    }

    static TaskOutcome EfrLeftLong(TaskContext c) { return EfrLeft(c, EfrPopupText, 120); }

    // ================================================================================================ 5 + 6: popup-only hand-over, banner from it

    [TestGroup("EngineReviewPopupOnly")]
    static void EngineReviewPopupOnlyTests()
    {
        if (GameOcr() == null) { Console.WriteLine("SKIP engine review popup only: no OCR engine"); return; }
        Frame popup = GameFrame("81-forge-item.png"), home = GameFrame("02-home.png");
        Action<Settings> tweak = s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; s.Automation.Notify.OnAttention = true; };

        // The scheduled forge run is due: the popup is handled first (PopupOnly), then the regular run happens once Home is reached.
        using (var rig = new EnRig(tweak, screen: popup))
        {
            var calls = new List<bool>();
            rig.Add("forge", c =>
            {
                calls.Add(c.PopupOnly);
                if (c.PopupOnly) { rig.Device.SetFrame(home); return TaskOutcome.Done("sold the popup item", c.Clock.UtcNow.AddHours(1)); }
                return TaskOutcome.Done("forged", c.Clock.UtcNow.AddHours(6));
            });
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3)));
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            Check(calls.Count == 2 && calls[0] && !calls[1], "A popup at the start reaches the Forge task as PopupOnly, then the regular run follows (" + string.Join(",", calls) + ")");
            TaskSlot slot = host.Scheduler.Peek("forge");
            Check(slot.NextDue.HasValue && slot.NextDue.Value > rig.Clock.UtcNow.AddHours(5), "...and only the regular run books the schedule (next " + slot.NextDue + ")");
        }

        // The forge is not due (its own timer is hours away): the popup is still handled, but the anvil loop does not run.
        using (var rig = new EnRig(tweak, screen: popup))
        {
            var calls = new List<bool>();
            rig.Add("forge", c =>
            {
                calls.Add(c.PopupOnly);
                if (c.PopupOnly) { rig.Device.SetFrame(home); return TaskOutcome.Done("sold the popup item", c.Clock.UtcNow.AddMinutes(30)); }
                return TaskOutcome.Done("forged", c.Clock.UtcNow.AddMinutes(30));
            });
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3)));
            var host = rig.Create();
            DateTime later = rig.Clock.UtcNow.AddHours(5);
            host.Scheduler.Delay("forge", later);
            EnExec(rig, "start");
            rig.Pump();
            Check(calls.SequenceEqual(new[] { true }), "A forge that is not due only handles the popup, it does not forge (" + string.Join(",", calls) + ")");
            TaskSlot slot = host.Scheduler.Peek("forge");
            Check(slot.NextDue.HasValue && Math.Abs((slot.NextDue.Value - later).TotalMinutes) < 1, "...and its schedule is untouched (next " + slot.NextDue + ")");
            Check(EnCount(rig, "eggs") == 1, "...and the other chores run once Home is reached");
        }

        // A parked forge slot is not asked at all.
        using (var rig = new EnRig(tweak, screen: popup))
        {
            rig.Add("forge", c => TaskOutcome.Done("forged", c.Clock.UtcNow.AddHours(6)));
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3)));
            var host = rig.Create();
            host.Scheduler.Park("forge", "switched off after gem-risk refusals", null);
            EnExec(rig, "start");
            rig.Pump();
            Check(EnCount(rig, "forge") == 0, "A parked Forge slot is not run for a popup");
            Check(EnCount(rig, "eggs") == 0 && rig.Device.Taps().Count == 0, "...the round is a soft hold and nothing is tapped");
            Check(host.GetStatus().State != "error", "...and it is not an error");
        }

        // A popup the Forge task leaves: banner, one push, no close, and the banner goes once Home is reached.
        using (var rig = new EnRig(s => { tweak(s); s.Automation.Rounds.CloseBetweenRounds = true; }, screen: popup))
        {
            bool leave = true;
            rig.Add("forge", c =>
            {
                if (!c.PopupOnly) return TaskOutcome.Done("forged", c.Clock.UtcNow.AddHours(6));
                if (leave) return EfrLeft(c);
                rig.Device.SetFrame(home);
                return TaskOutcome.Done("sold", c.Clock.UtcNow.AddHours(1));
            });
            rig.Add("eggs", c => TaskOutcome.Done("ok", c.Clock.UtcNow.AddHours(3)));
            var host = rig.Create();
            EnExec(rig, "start");
            rig.Pump();
            for (int i = 0; i < 3; i++) { rig.Advance(TimeSpan.FromMinutes(3)); rig.Pump(); }
            RemoteStatus st = host.GetStatus();
            Check(st.Attention != null && st.Attention.Contains("A forged item waits for you: " + EfrPopupText), "A popup left by the Forge task is on the banner [" + st.Attention + "]");
            Equal(1, EfrPushes(rig, "A forged item waits for you"), "...pushed once over several retries");
            Check(!rig.Controller.Calls.Contains("close") && rig.Controller.IsOpenNow, "...and BlueStacks stays open");
            Check(rig.Device.Taps().Count == 0, "...and nothing is tapped");
            leave = false;
            rig.Advance(TimeSpan.FromMinutes(3)); rig.Pump();
            st = host.GetStatus();
            Check(st.Attention == null || !st.Attention.Contains("forged item"), "Once Home is reached the banner goes [" + st.Attention + "]");
        }
    }

    // ================================================================================================ 4: expedite My stats only for a new hypothetical card

    [TestGroup("EngineReviewStatsAfterEquip")]
    static void EngineReviewStatsAfterEquipTests()
    {
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; }))
        {
            int ownRuns = 0, forgeRuns = 0;
            rig.Add("ownCard", c => { ownRuns++; return TaskOutcome.Fail("cannot read the stats"); });
            rig.Add("forge", c =>
            {
                forgeRuns++;
                if (forgeRuns == 1)
                {
                    StatCard h = (c.Knowledge.OwnCard ?? BattOwnerCard(c.Clock.UtcNow)).Clone();
                    h.Source = "hypothetical"; h.Complete = false; h.Power = 339e6;
                    c.Knowledge.OwnCard = h;
                }
                return TaskOutcome.Done("forged", c.Clock.UtcNow.AddHours(1));
            });
            var host = rig.Create();
            StatCard seed = BattOwnerCard(rig.Clock.UtcNow); seed.Power = 339e6; host.Knowledge.OwnCard = seed;
            EnExec(rig, "start");
            rig.Pump();
            Check(ownRuns >= 2, "The run that made the card hypothetical asks My stats to read at once (own ran " + ownRuns + "x)");
            // My stats keeps failing and backs off; the card stays hypothetical; another forging run must not pull My stats forward again.
            DateTime backoff = rig.Clock.UtcNow.AddHours(3);
            host.Scheduler.Delay("ownCard", backoff);
            TaskSlot before = host.Scheduler.Peek("ownCard");
            Check(EnExec(rig, "runNow", "task", "forge").Ok, "Run now forge is accepted");
            rig.Pump();
            Check(forgeRuns >= 2, "The forge ran again (" + forgeRuns + ")");
            TaskSlot after = host.Scheduler.Peek("ownCard");
            Check(host.Knowledge.OwnCard.Source == "hypothetical", "The card is still hypothetical");
            Check(after.NextDue.HasValue && before.NextDue.HasValue && after.NextDue.Value >= before.NextDue.Value && after.NextDue.Value > rig.Clock.UtcNow.AddHours(2),
                "A later forge run with the same hypothetical card leaves My stats' back-off alone (next " + after.NextDue + ")");
        }
    }

    // ================================================================================================ 5b: the stale own card mark

    [TestGroup("EngineReviewOwnCardStale")]
    static void EngineReviewOwnCardStaleTests()
    {
        if (GameOcr() == null) { Console.WriteLine("SKIP engine review own card stale: no OCR engine"); return; }
        // Home shows 339m, the card says 320m: the engine marks the card stale; My stats reading it again clears the mark.
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; }, screen: GameFrame("02-home.png")))
        {
            bool read = false, forgeSawStale = false;
            DateTime? staleAfterFail = null;
            rig.Add("ownCard", c =>
            {
                if (!read) return TaskOutcome.Fail("cannot read yet");
                StatCard card = BattOwnerCard(c.Clock.UtcNow); card.Power = 339e6; c.Knowledge.OwnCard = card;
                return TaskOutcome.Done("read", c.Clock.UtcNow.AddHours(6));
            });
            rig.Add("forge", c => { forgeSawStale = c.Knowledge.OwnCardStaleSinceUtc.HasValue; return TaskOutcome.Done("looked", c.Clock.UtcNow.AddMinutes(30)); });
            var host = rig.Create();
            StatCard old = BattOwnerCard(rig.Clock.UtcNow); old.Power = 320e6; host.Knowledge.OwnCard = old;
            EnExec(rig, "start");
            rig.Host.Iterate();
            staleAfterFail = host.Knowledge.OwnCardStaleSinceUtc;
            Check(staleAfterFail.HasValue, "A power on Home that differs from the card marks the card stale (My stats could not read it yet)");
            Check(forgeSawStale, "...and a task that runs in the same round sees the mark");
            read = true;
            rig.Advance(TimeSpan.FromMinutes(10));
            rig.Pump();
            Check(rig.Tasks.First(t => t.Id == "ownCard").Runs.Count >= 2 && !host.Knowledge.OwnCardStaleSinceUtc.HasValue, "My stats reading the card again clears the mark");
        }

        // The mark persists to the next round, and so a popup handed to the Forge task meets it.
        Frame popup = GameFrame("81-forge-item.png");
        using (var rig = new EnRig(s => { s.Automation.PassiveWatch = false; s.Automation.Rewards.CollectOffline = false; s.Automation.Forge.AutoForgeGear = true; }, screen: GameFrame("02-home.png")))
        {
            bool sawStale = false, popupRun = false;
            rig.Add("ownCard", c => TaskOutcome.Fail("cannot read"));
            rig.Add("forge", c =>
            {
                if (c.PopupOnly) { popupRun = true; sawStale = c.Knowledge.OwnCardStaleSinceUtc.HasValue; return EfrLeft(c); }
                return TaskOutcome.Done("looked", c.Clock.UtcNow.AddHours(1));
            });
            var host = rig.Create();
            StatCard old = BattOwnerCard(rig.Clock.UtcNow); old.Power = 320e6; host.Knowledge.OwnCard = old;
            EnExec(rig, "start");
            rig.Pump();
            Check(host.Knowledge.OwnCardStaleSinceUtc.HasValue, "The card is stale after the first round");
            rig.Device.SetFrame(popup);
            rig.Advance(TimeSpan.FromMinutes(6));
            rig.Pump();
            Check(popupRun && sawStale, "A popup handed over in a later round meets the stale mark (popup run " + popupRun + ", stale " + sawStale + ")");
        }
    }

    // ================================================================================================ 6 (ui-1): enabling a chore makes it due

    [TestGroup("EngineReviewEnableMakesDue")]
    static void EngineReviewEnableMakesDueTests()
    {
        using (var rig = new EnRig(s => { s.Automation.Forge.AutoForgeGear = false; s.Automation.OwnCard.Enabled = false; s.Automation.ForgeUpgrade.Enabled = false; }))
        {
            rig.Add("forge"); rig.Add("ownCard"); rig.Add("pvp"); rig.Add("forgeUpgrade"); rig.Add("eggs");
            var host = rig.Create();
            DateTime far = rig.Clock.UtcNow.AddHours(24);
            foreach (string id in new[] { "forge", "ownCard", "pvp", "forgeUpgrade", "eggs" }) host.Scheduler.Delay(id, far);
            Settings s = host.GetSettings();
            s.Automation.Forge.AutoForgeGear = true; s.Automation.OwnCard.Enabled = true; s.Automation.ForgeUpgrade.Enabled = true;
            Check(host.SaveSettings(s).Ok, "Settings save");
            host.Iterate();
            DateTime now = rig.Clock.UtcNow;
            Check(host.Scheduler.Peek("forge").NextDue <= now, "Switching Auto forge gear on in Settings makes it due now (next " + host.Scheduler.Peek("forge").NextDue + ")");
            Check(host.Scheduler.Peek("forgeUpgrade").NextDue <= now, "...and so does Forge upgrade");
            Check(host.Scheduler.Peek("ownCard").NextDue <= now && host.Scheduler.Peek("pvp").NextDue <= now, "...My stats, and PvP with it (its odds were waiting for the card)");
            Check(host.Scheduler.Peek("eggs").NextDue > now.AddHours(20), "...but a chore that was on all along keeps its deadline");
        }
    }

    // ================================================================================================ 9: phone gear note, demo host

    [TestGroup("EngineReviewPhoneAndDemo")]
    static void EngineReviewPhoneAndDemoTests()
    {
        var k = new Knowledge();
        k.Gear = new GearCompare
        {
            CapturedUtc = EnStart, New = new ItemCard { Name = "Plasma Bow", Age = "Multiverse", Level = 61, PrimaryStat = "Damage", PrimaryValue = 1e6 },
            Verdict = "mixed", Decision = "left for the owner"
        };
        GearReport report = EngineReports.Gear(k);
        Check(report.Note != null && report.Note.Contains("left for you") && !report.Note.Contains("the owner"), "The phone's gear note says 'left for you' [" + report.Note + "]");

        var demo = new FakeRemoteHost();
        List<RemoteTask> tasks = demo.GetStatus().Tasks;
        foreach (string id in new[] { "forge", "forgeUpgrade", "ownCard" })
        {
            Check(tasks.Any(t => t.Id == id), "The demo host lists '" + id + "'");
            CommandResult run = demo.Execute(RemoteCommands.RunNow, new Dictionary<string, object> { { "task", id } });
            Check(run.Ok, "...Run now answers for '" + id + "' [" + run.Message + "]");
            CommandResult sw = demo.Execute(RemoteCommands.SetTaskEnabled, new Dictionary<string, object> { { "task", id }, { "enabled", true } });
            Check(sw.Ok, "...and so does its switch [" + sw.Message + "]");
        }
    }
}
