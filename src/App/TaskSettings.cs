using System;
using AnvilAide.Core;
using AnvilAide.Tasks;

namespace AnvilAide.App
{
    /// <summary>
    /// Each task's own settings, shown when its card on the Dashboard is opened (0.5.1; the owner, 2026-11-25: "make the tasks collapsible and move a lot of the
    /// settings to the respective category ... That would allow someone to configure each category without having to bounce back and forth between tasks
    /// and settings"). The task's on/off switch is the card's own switch, so it is not repeated here. Settings keeps what belongs to no single task.
    /// </summary>
    public static class TaskSettings
    {
        /// <summary>Adds the controls of one task to the form's current panel. Returns false when the task has no settings of its own.</summary>
        public static bool Build(SettingsForm f, string taskId)
        {
            switch (taskId)
            {
                case TaskIds.Rewards:
                    f.Note("The switch collects the free offline reward popup, which shows every time the game starts.");
                    f.Check("Only collect the offline reward when it is full", "For the achievements that count full offline rewards. Anvil Aide waits until the collection time has reached its maximum (at least 4 hours, more with research) and stopped counting, then collects it. Until then the popup is closed with its X.",
                        s => s.Automation.Rewards.OnlyWhenFull, (s, v) => s.Automation.Rewards.OnlyWhenFull = v);
                    return true;

                case TaskIds.OwnCard:
                    f.Note("Opens your profile and the fairy popup (read only) so PvP odds, gear advice, pets and mounts use your real numbers.");
                    f.Number("Refresh my stats every", null, "hours", 1, 72, true, s => s.Automation.OwnCard.RefreshHours, (s, v) => s.Automation.OwnCard.RefreshHours = (int)v);
                    return true;

                case TaskIds.Eggs:
                    // 0.4.1 (the owner, 2026-11-19): hatching eggs and reading the pets are separate switches; 0.5.1 puts the pet scan under the eggs.
                    f.Note("The switch collects ready eggs and starts a new egg in every empty slot. The extra slot that costs gems is never touched.");
                    // 0.6.1 (the owner, 2026-11-28): lowest or rarest first, and the rarest egg lined up for a war day that has eggs as an objective.
                    f.Heading("WHICH EGG");
                    f.Choice("An empty slot gets", "The game's own offer, or an egg picked from the Pets list: the game lists eggs rarest first, so the lowest is the last one. Lowest first suits war days when hatching eggs is an objective.",
                        new[] { EggOrders.Game, EggOrders.Lowest, EggOrders.Rarest }, new[] { "The egg the game offers", "The lowest egg first", "The rarest egg first" },
                        s => s.Automation.Eggs.Order, (s, v) => s.Automation.Eggs.Order = v);
                    f.Check("Only on the war egg days", "Use that order only while one of the war days below is running; on other days the slot gets the game's offer. Needs the clan war reading for the war's calendar.",
                        s => s.Automation.Eggs.OrderOnWarDaysOnly, (s, v) => s.Automation.Eggs.OrderOnWarDaysOnly = v);
                    f.Check("Line up the rarest egg for the war's egg day", "Starts your rarest egg early enough that it is ready when the war day starts, keeps it unhatched until then, and hatches it as the day begins. Needs the clan war reading for the war's calendar.",
                        s => s.Automation.Eggs.LineUpForWar, (s, v) => s.Automation.Eggs.LineUpForWar = v);
                    f.Text("War days with eggs as an objective", "Day numbers 1 to 6, for example 3 or 3, 5. Today the egg days are 3 and 5; change them if the game does.", 120,
                        s => s.Automation.Eggs.WarDaysText(), (s, v) => s.Automation.Eggs.WarDays = EggOptions.ParseWarDays(v));
                    // 0.6.5 (the owner, 2026-12-01): "make sure there are always 24hrs worth of eggs for each day of the war".
                    f.Check("Keep a stock of eggs for the war's egg days", "A war egg day scores an egg when it is collected that day. Anvil Aide counts the eggs in your Pets list (it only scrolls it) and starts a new egg only from the stock above the hours below for every egg day still to come this week, so slots can stay empty until the stock is built up. The egg day running now is not kept for: its share is hatched. The Dashboard shows the hours of hatching in stock and what is kept back.",
                        s => s.Automation.Eggs.ReserveForWar, (s, v) => s.Automation.Eggs.ReserveForWar = v);
                    f.Number("Hours of hatching to keep for each egg day", "The eggs' hatch times added up. Every slot hatches at once: with two slots 24 hours of eggs keeps both busy for about 12 hours and 48 covers a whole day; with three slots 24 hours lasts about 8 hours and 72 covers a whole day.", "hours", 1, 96, false,
                        s => s.Automation.Eggs.ReserveHours, (s, v) => s.Automation.Eggs.ReserveHours = v);
                    f.Heading("PETS");
                    f.Check("Scan my pets and recommend the best three", "Read only: opens each pet's info popup and closes it again, then the Pets tab shows the best three for your stat goals and strength. It never hatches, upgrades or equips by itself. It works with or without hatching.",
                        s => s.Automation.Pets.Enabled, (s, v) => s.Automation.Pets.Enabled = v);
                    f.Number("Scan my pets again every", "A pet from a new egg is seen at the next scan. Scan pets now (below) reads them at once.", "hours", 1, 168, true, s => s.Automation.Pets.RefreshHours, (s, v) => s.Automation.Pets.RefreshHours = (int)v);
                    f.Check("Equip the best pets by itself after each scan", "Otherwise pets are only changed when you press Equip these pets on the Pets tab. Needs 'Scan my pets'. It removes and equips pets only; it never presses Upgrade or Slot +1.",
                        s => s.Automation.Pets.AutoEquip, (s, v) => s.Automation.Pets.AutoEquip = v);
                    // 0.5.5 (the owner, 2026-11-25: "lock any mount that has a stat that's in the top X% of its roll potential? Same for Pets").
                    f.Check("Lock pets with a top roll", "During each scan, presses the padlock of a pet whose substat rolled in the top share of that stat's range (below). It only ever locks: a locked pet is never unlocked. Turning it on, or raising the share, scans again at the next round.",
                        s => s.Automation.Pets.AutoLock, (s, v) => s.Automation.Pets.AutoLock = v);
                    f.Number("A roll counts when it is in the top", "Of the stat's roll range: 10 locks a Critical Damage of 72.1% or more (range 1 to 80%), or an Attack Speed of 36.1% or more (1 to 40%).", "%", 0.1, 50, false,
                        s => s.Automation.Pets.LockTopPercent, (s, v) => s.Automation.Pets.LockTopPercent = v);
                    // 0.6.8 (the owner, 2026-12-02): "Merging mounts/pets could do anything that's unlocked as long as their 'lock ... with a top roll' are checked".
                    f.Check("War clutch: merge pets when that wins the war day", "Used only when the War clutch card is on and today scores Merge Pet. Merges one free Common pet at a time into your first equipped pet (never an egg, a locked or an equipped pet), so it only ever runs with 'Lock pets with a top roll' ticked, and only after a complete pet scan with it on in the last 24 hours.",
                        s => s.Automation.Pets.WarClutchMerge, (s, v) => s.Automation.Pets.WarClutchMerge = v);
                    return true;

                case TaskIds.Research:
                    f.Note("The switch claims finished research and starts the next one from your goals on the Research tab. Skip and Cancel are never pressed.");
                    // The owner, 2026-11-30: "line research for the start of a war day where that gives points (days 2 and 5 right now)".
                    f.Heading("CLAN WAR");
                    f.Check("Line up research for the war's research days", "A war day that scores finished research counts a research when it is claimed, and a higher tier scores far more (Tech Tree V far above I). A research that finishes before such a day is kept unclaimed and claimed as the day begins, when the next research would not be done before the day anyway (or when it is the reserved one, below). Nothing is kept for more than a day. Needs the clan war reading for the war's calendar.",
                        s => s.Automation.Research.LineUpForWar, (s, v) => s.Automation.Research.LineUpForWar = v);
                    f.Check("Reserve the highest-tier research for those days", "With the line-up on: up to 3 days ahead, the highest-tier node of your goals' trees that can be ready as the day begins is reserved and started in time, and other research only runs while it ends before then. Its research time is read from its panel once (open and close only). Off: only a research that just finished is kept for the day.",
                        s => s.Automation.Research.ReserveForWar, (s, v) => s.Automation.Research.ReserveForWar = v);
                    f.Text("War days with research as an objective", "Day numbers 1 to 6, for example 2, 5. Once the clan war reading has read a day's objectives, that day counts only if they include finishing research, so a change in the game is picked up by itself.", 120,
                        s => s.Automation.Research.WarDaysText(), (s, v) => s.Automation.Research.WarDays = ResearchOptions.ParseWarDays(v));
                    return true;

                case TaskIds.Mounts:
                    // 0.5.0 (the owner, 2026-11-25: "a 'mount finder' so to speak like we have the 'Pets' option").
                    f.Note("Read only: opens the Mounts popup from the home screen, opens each mount's info popup and closes it again, then the Mounts tab shows the best one for your stat goals and strength. It never summons, upgrades or equips by itself. Run now scans at once.");
                    f.Number("Scan my mounts again every", "A newly summoned mount is seen at the next scan.", "hours", 1, 168, true, s => s.Automation.Mounts.RefreshHours, (s, v) => s.Automation.Mounts.RefreshHours = (int)v);
                    f.Check("Equip the best mount by itself after each scan", "Otherwise the mount is only changed when you press Equip this mount on the Mounts tab. It removes and equips a mount only; it never presses Summon, which spends mount keys, or Upgrade.",
                        s => s.Automation.Mounts.AutoEquip, (s, v) => s.Automation.Mounts.AutoEquip = v);
                    f.Check("Lock mounts with a top roll", "During each scan, presses the padlock of a mount whose substat rolled in the top share of that stat's range (below). It only ever locks: a locked mount is never unlocked. Turning it on, or raising the share, scans again at the next round.",
                        s => s.Automation.Mounts.AutoLock, (s, v) => s.Automation.Mounts.AutoLock = v);
                    f.Number("A roll counts when it is in the top", "Of the stat's roll range: 10 locks a Critical Damage of 72.1% or more (range 1 to 80%), or a Double Chance of 18.1% or more (1 to 20%).", "%", 0.1, 50, false,
                        s => s.Automation.Mounts.LockTopPercent, (s, v) => s.Automation.Mounts.LockTopPercent = v);
                    // 0.6.8 (the owner, 2026-12-02): the war clutch.
                    f.Heading("WAR CLUTCH");
                    f.Check("Summon mounts when that wins the war day", "Used only when the War clutch card is on and today scores Summon Mount. Spends mount keys, never gems.",
                        s => s.Automation.Mounts.WarClutchSummon, (s, v) => s.Automation.Mounts.WarClutchSummon = v);
                    f.Number("Mount keys to keep", "The war clutch never summons below this many keys.", "keys", 0, 1000000, true,
                        s => s.Automation.Mounts.KeepKeys, (s, v) => s.Automation.Mounts.KeepKeys = (int)v);
                    f.Check("Merge mounts when that wins the war day", "Used only when the War clutch card is on and today scores Merge Mount. All free mounts of one quality (never a locked one, never the equipped one) are merged into the equipped mount at once, lowest quality first. It only runs with 'Lock mounts with a top roll' ticked, and only after a complete mount scan with it on in the last 24 hours (so the top rolls are locked first).",
                        s => s.Automation.Mounts.WarClutchMerge, (s, v) => s.Automation.Mounts.WarClutchMerge = v);
                    return true;

                case TaskIds.ForgeUpgrade:
                    f.Note("Upgrades the forge itself (the level on the home screen's Forge button): presses Tier Up when you can afford it, starts the upgrade, and claims the new level when its timer ends.");
                    f.Warning("Spends crowns. It never presses Skip and never touches gems: the upgrade timer is simply waited out. Off unless you turn it on.", 0);
                    f.Number("Keep at least", "A Tier Up is pressed only when your crowns stay at or above this afterwards.", "crowns", 0, 1000000000000, true, s => s.Automation.ForgeUpgrade.KeepCrowns, (s, v) => s.Automation.ForgeUpgrade.KeepCrowns = (long)v);
                    f.Check("Forge gear for crowns when an upgrade needs them", "When a Tier Up costs more than you have, it runs the game's Auto Forge (hammers above 'Hammers to keep' below only) until you can pay, buys the block, and stops forging once the upgrade has started. Auto forge gear keeps its own schedule and its own limits.",
                        s => s.Automation.ForgeUpgrade.ForgeForCrowns, (s, v) => s.Automation.ForgeUpgrade.ForgeForCrowns = v);
                    f.Number("Hammers to keep", "Forging for crowns never spends hammers below this number. 0 (the default) lets every hammer go to the forge's progress. Auto forge gear's 'Hammers to keep' does not apply here.", null, 0, 1000000, true,
                        s => s.Automation.ForgeUpgrade.ReserveHammers, (s, v) => s.Automation.ForgeUpgrade.ReserveHammers = (int)v);
                    f.Number("Hammers per run", "The most one forge-for-crowns run spends before it looks again (about 20 minutes later). 0 means no limit: it forges until the crowns are enough or the hammers reach 'Hammers to keep'.", null, 0, 1000000, true,
                        s => s.Automation.ForgeUpgrade.HammersPerRun, (s, v) => s.Automation.ForgeUpgrade.HammersPerRun = (int)v);
                    return true;

                case TaskIds.Forge:
                    f.Note("Forges items with your spare hammers and keeps the ones that make you stronger. It compares every item with what you wear, so My stats has to be on.");
                    f.Warning("Starts the game's own Auto Forge with your spare hammers and stops it at your limits. The game sells every item that is not one of the items you chose to keep in its Auto Forge window (Anvil Aide never changes those choices); a sold item is gone for good. Of the kept items it equips one only when the estimate says you get stronger. Skill damage and skill cooldown are not counted (see the skill stat choice below). Anything it cannot read or compare is left on screen for you, and it stops after every Equip until My stats has read your new gear. Off unless you turn it on.", 0);
                    f.Number("Hammers to keep", "It never spends hammers below this number. The forge upgrade does not follow it: it has its own.", null, 0, 1000000, true, s => s.Automation.Forge.ReserveHammers, (s, v) => s.Automation.Forge.ReserveHammers = (int)v);
                    f.Number("Hammers per run", "The most it forges before it waits for the next run.", null, 1, 1000000, true, s => s.Automation.Forge.HammersPerRun, (s, v) => s.Automation.Forge.HammersPerRun = (int)v);
                    f.Number("Run every", "Time between runs while you hold more hammers than you keep.", "minutes", 5, 720, true, s => s.Automation.Forge.EveryMinutes, (s, v) => s.Automation.Forge.EveryMinutes = (int)v);
                    f.Choice("Equip for", "What a kept item has to improve before it is equipped. Both combined multiplies the two (for example +5% damage and +9% survivability is +14.5%); Either one is enough when damage or survivability reaches its own minimum. An item the Gear page marks green (better: neither gets worse) is always equipped.",
                        EquipFocusIds.All, new[] { "Both combined", "Damage per second", "Survivability", "Either one" }, s => s.Automation.Forge.EquipFocus, (s, v) => s.Automation.Forge.EquipFocus = v);
                    f.Number("Both combined: equip when stronger by at least", "Used with 'Both combined'.", "%", 0, 100, false, s => s.Automation.Forge.MinGainPercent, (s, v) => s.Automation.Forge.MinGainPercent = v);
                    f.Number("Equip when damage per second rises by at least", "Used with 'Damage per second' and 'Either one'.", "%", 0, 100, false, s => s.Automation.Forge.MinDpsGainPercent, (s, v) => s.Automation.Forge.MinDpsGainPercent = v);
                    f.Number("Equip when survivability rises by at least", "Used with 'Survivability' and 'Either one'.", "%", 0, 100, false, s => s.Automation.Forge.MinSurvivabilityGainPercent, (s, v) => s.Automation.Forge.MinSurvivabilityGainPercent = v);
                    f.Number("Never lose more damage per second than", "An item that costs you more damage per second than this is sold, however much it adds to survivability.", "%", 0, 100, false, s => s.Automation.Forge.DpsLossLimit(), (s, v) => s.Automation.Forge.MaxDpsLossPercent = v);
                    f.Number("Never lose more survivability than", "An item that costs you more survivability than this is sold, however much it adds to damage.", "%", 0, 100, false, s => s.Automation.Forge.SurvivabilityLossLimit(), (s, v) => s.Automation.Forge.MaxSurvivabilityLossPercent = v);
                    f.Choice("A weapon of the other type", "A melee weapon for a ranged build, or the other way round, is never equipped automatically.", new[] { "sell", "leave" }, new[] { "Sell it", "Leave it on screen for me" },
                        s => s.Automation.Forge.WeaponKindChange, (s, v) => s.Automation.Forge.WeaponKindChange = v);
                    f.Choice("A better item that loses a skill stat", "Skill damage and skill cooldown are not simulated. Ignore them: the item is judged on damage and survivability alone. Or leave such an item on screen for you.",
                        new[] { "ignore", "leave" }, new[] { "Ignore skill stats", "Leave it on screen for me" }, s => s.Automation.Forge.SkillStatLoss, (s, v) => s.Automation.Forge.SkillStatLoss = v);
                    f.Check("Compare forged items with my gear", "Read only: when a forged item is on screen (for example one you forged yourself), show the change in damage and survivability. It never taps. Works with the switch off too.",
                        s => s.Automation.Forge.Compare, (s, v) => s.Automation.Forge.Compare = v);
                    return true;

                case TaskIds.Pvp:
                    f.Note("The switch scans the five opponents: it opens each profile (free) and works out your chance to win. It stops early at a +5 opponent with a 90% or better chance. No ticket is used.");
                    f.Number("Scan again after", null, "hours", 1, 48, true, s => s.Automation.Pvp.RescanHours, (s, v) => s.Automation.Pvp.RescanHours = (int)v);
                    f.Check("Fight the recommended opponent automatically", null, s => s.Automation.Pvp.AutoFight, (s, v) => s.Automation.Pvp.AutoFight = v);
                    f.Warning("Uses PvP tickets for real fights. A loss can cost rank points, and the odds are estimates. Off unless you turn it on.");
                    f.Number("Only when the chance to win is at least", null, "%", 50, 100, false, s => Math.Round(s.Automation.Pvp.MinWinProbability * 100, 1), (s, v) => s.Automation.Pvp.MinWinProbability = v / 100.0);
                    f.Number("Tickets to leave unspent", null, null, 0, 5, true, s => s.Automation.Pvp.KeepTickets, (s, v) => s.Automation.Pvp.KeepTickets = (int)v);
                    return true;

                case TaskIds.Dungeons:
                    f.Note("Daily keys refill at 00:00 UTC (19:00 Eastern).");
                    f.Warning("Spends your dungeon keys. Sweep last repeats the last cleared stage. Progress tries the next stage; a loss keeps the key and falls back to sweeping.", 0);
                    foreach (string id in DungeonIds.All)
                    {
                        string dungeon = id;
                        f.Choice(DungeonIds.DisplayName(dungeon), null, DungeonModes.All, new[] { "Off", "Sweep last", "Progress" },
                            s => s.Automation.Dungeons.ModeOf(dungeon), (s, v) => s.Automation.Dungeons.Modes[dungeon] = v);
                    }
                    f.Number("Failed attempts per dungeon per day", "Progress mode only: after this many losses it sweeps instead.", null, 0, 5, true, s => s.Automation.Dungeons.MaxFailedPerDay, (s, v) => s.Automation.Dungeons.MaxFailedPerDay = (int)v);
                    return true;

                case TaskIds.Rallies:
                    // 0.6.13 (the owner, 2026-12-03): "Can we have AA auto help with rallies, too? ... When the rally is finished it should dismiss it."
                    f.Note("When the rally icon with its red dot shows on Home, opens the clan's Rallies, presses Collect All (or each Collect), dismisses finished rallies, then joins the open rally with the least time left. Only one rally can be joined at a time. It looks between tasks and, while idle, every few seconds, and comes back when the joined rally ends.");
                    f.Check("Join open rallies", "Off: only the rewards are collected and finished rallies dismissed.",
                        s => s.Automation.Rallies.Join, (s, v) => s.Automation.Rallies.Join = v);
                    return true;

                case TaskIds.Clan:
                    f.Note("Reads the member list (read only) and remembers when each member was last active.");
                    f.Number("Inactive after", null, "days", 0.5, 60, false, s => s.Automation.Clan.InactiveDays, (s, v) => s.Automation.Clan.InactiveDays = v);
                    f.Number("Scan every", null, "hours", 1, 72, true, s => s.Automation.Clan.ScanEveryHours, (s, v) => s.Automation.Clan.ScanEveryHours = (int)v);
                    f.Check("Post a daily activity report to Discord", "Once a day it scans the clan, then posts the member table (member, role, power, last active, status) to a Discord channel. Needs the switch on. 'Post to Discord' on the Clan tab sends one at once.",
                        s => s.Automation.Clan.DailyReport, (s, v) => s.Automation.Clan.DailyReport = v);
                    f.Secret("Clan report webhook", "The channel's webhook link (in Discord: channel settings > Integrations > Webhooks > Copy Webhook URL). Only this channel gets the report; the notification webhook in Settings is separate. A secret: it is stored in settings.json and in exports (which are password protected).",
                        s => s.Automation.Clan.ReportWebhook, (s, v) => s.Automation.Clan.ReportWebhook = v);
                    f.Number("Post the report at", "Your local time, 0 to 23 (9 is 09:00).", "o'clock", 0, 23, true, s => s.Automation.Clan.ReportHour, (s, v) => s.Automation.Clan.ReportHour = (int)v);
                    return true;

                case TaskIds.WarClutch:
                    // 0.6.8 (the owner, 2026-12-02): "check the war tab, see how many points we're losing by ... and determine if me summoning/merging
                    // mounts/pets/skill would get us over the hump, and if so, do it all in the last few minutes of the war".
                    f.Note("In the last minutes of a war day it reads the War tab. When we are behind (or barely ahead, see below), it adds up what today's quick actions are worth with what you have, and only when that wins the day (with the margin below) does it do them. Eggs, research and forging are never part of it. Needs Clan war on for the war's calendar.");
                    f.Warning("Spends mount keys and skill tickets, and merges pets and mounts that are not locked, but only when that wins the day. Never gems. What each category may use is all below: mounts, pets and skills. The mount and pet settings are the same ones as on the Mounts and Eggs (Pets) cards, so changing them in either place changes both.", 0);
                    f.Number("Check the war this long before the day ends", "The actions take a minute or two, so leave room.", "minutes", 3, 60, true,
                        s => s.Automation.WarClutch.MinutesBefore, (s, v) => s.Automation.WarClutch.MinutesBefore = (int)v);
                    f.Number("Points to spare", "On top of the gap, because the other clan scores in the last minutes too: 10 means a gap of 5,000 needs 5,500.", "%", 0, 200, false,
                        s => s.Automation.WarClutch.MarginPercent, (s, v) => s.Automation.WarClutch.MarginPercent = v);
                    // 0.6.14 (the owner, 2026-12-04): "some sort of 'we are barely winning, let's secure it' option".
                    f.Number("Secure a lead under", "If we're ahead by less than this, it adds points until we're this far ahead.", "%", 0, 200, false,
                        s => s.Automation.WarClutch.SecureLeadPercent, (s, v) => s.Automation.WarClutch.SecureLeadPercent = v);
                    f.Check("Only tell me, don't do it", "Sends a notification with what would win the day instead of doing it.",
                        s => s.Automation.WarClutch.ReportOnly, (s, v) => s.Automation.WarClutch.ReportOnly = v);
                    // 0.6.12 (the owner, 2026-12-03: "can mounts/pets be added here, too?"): the Mounts card's and the Eggs card's war clutch settings, shown here
                    // as well and bound to the same values. A card saves only the fields edited on it, onto a fresh copy of the settings, and the other
                    // cards then reload every field not being edited, so the two copies never overwrite each other with a stale value.
                    f.Heading("MOUNTS");
                    f.Check("Summon mounts when that wins the war day", "When today scores Summon Mount: presses Summon x1 on the Mounts popup. Spends mount keys, never gems. Also on the Mounts card.",
                        s => s.Automation.Mounts.WarClutchSummon, (s, v) => s.Automation.Mounts.WarClutchSummon = v);
                    f.Number("Mount keys to keep", "The war clutch never summons below this many keys.", "keys", 0, 1000000, true,
                        s => s.Automation.Mounts.KeepKeys, (s, v) => s.Automation.Mounts.KeepKeys = (int)v);
                    f.Check("Merge mounts when that wins the war day", "When today scores Merge Mount: all free mounts of one quality (never a locked one, never the equipped one) are merged into the equipped mount at once, lowest quality first. It only runs with 'Lock mounts with a top roll' (next) ticked, and only after a complete mount scan with it on in the last 24 hours, so the top rolls are locked first.",
                        s => s.Automation.Mounts.WarClutchMerge, (s, v) => s.Automation.Mounts.WarClutchMerge = v);
                    f.Check("Lock mounts with a top roll", "Needed for merging mounts. During each mount scan, locks a mount whose substat rolled in the top share of its range; how high a roll must be is set on the Mounts card.",
                        s => s.Automation.Mounts.AutoLock, (s, v) => s.Automation.Mounts.AutoLock = v);
                    f.Heading("PETS");
                    f.Check("Merge pets when that wins the war day", "When today scores Merge Pet: merges one free Common pet at a time into your first equipped pet (never an egg, a locked or an equipped pet). It only runs with 'Lock pets with a top roll' (next) ticked, and only after a complete pet scan with it on in the last 24 hours.",
                        s => s.Automation.Pets.WarClutchMerge, (s, v) => s.Automation.Pets.WarClutchMerge = v);
                    f.Check("Lock pets with a top roll", "Needed for merging pets. During each pet scan, locks a pet whose substat rolled in the top share of its range; how high a roll must be is set on the Eggs card.",
                        s => s.Automation.Pets.AutoLock, (s, v) => s.Automation.Pets.AutoLock = v);
                    f.Heading("SKILLS");
                    f.Check("Summon skills when that wins the war day", "When today scores Summon Skill: presses Summon x5 on the Skills tab (the toggle must already show x5). Spends skill tickets, never gems.",
                        s => s.Automation.WarClutch.SkillSummon, (s, v) => s.Automation.WarClutch.SkillSummon = v);
                    f.Number("Skill tickets to keep", "The war clutch never summons below this many tickets.", "tickets", 0, 100000000, true,
                        s => s.Automation.WarClutch.KeepSkillTickets, (s, v) => s.Automation.WarClutch.KeepSkillTickets = (int)v);
                    f.Check("Upgrade skills when that wins the war day", "When today scores Upgrade Skill: presses Upgrade All on the Skills tab, which levels every skill that has its copies. It spends those copies, not tickets, and never gems.",
                        s => s.Automation.WarClutch.SkillUpgrade, (s, v) => s.Automation.WarClutch.SkillUpgrade = v);
                    return true;

                case TaskIds.ClanWar:
                    f.Note("Opens the clan page's War tab, reads today's actions, Days & Results and the rewards, and closes it again. Shown on the War tab.");
                    f.Number("Read the war every", "It is also read after the daily reset, when the war's day changes.", "hours", 1, 24, true, s => s.Automation.ClanWar.EveryHours, (s, v) => s.Automation.ClanWar.EveryHours = (int)v);
                    f.Check("Collect the war rewards", "After a war, when the Rewards popup shows a blue Collect button with no time, price or gem on it, press it once (free). The grey 'Collect in' button is never pressed.",
                        s => s.Automation.ClanWar.CollectRewards, (s, v) => s.Automation.ClanWar.CollectRewards = v);
                    return true;

                default:
                    return false;
            }
        }
    }
}
