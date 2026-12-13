using System.Collections.Generic;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// The one-sentence description behind each task's little "i" button on the Dashboard (the owner, 2026-11-11: "little i info dots you can click
    /// that tells you exactly what they do. No longer than one sentence"). One sentence each, present tense, plain words. Keep them true to the code.
    /// </summary>
    public static class TaskInfo
    {
        public const int MaxWords = 30;

        static readonly Dictionary<string, string> Sentences = new Dictionary<string, string>
        {
            { TaskIds.Rewards, "Collects your free offline rewards from the game's start popup and then again every few hours." },
            { TaskIds.Research, "Keeps one tech research running by starting the next step of your chosen goal and claiming finished research." },
            { TaskIds.Eggs, "Collects hatched pets and starts the next egg in both egg slots, and never uses Skip." },
            { TaskIds.ForgeUpgrade, "Buys Tier Up blocks while your crowns stay above your reserve, forges gear for crowns when short, starts each upgrade, claims it, and never presses Skip or spends gems." },
            { TaskIds.OwnCard, "Reads your own stats and fairy so the other tasks can compare gear and opponents with you, and never changes anything." },
            { TaskIds.Pets, "Reads every pet you own and picks the best three for your stat goals and strength, and equips them only when you ask." },
            { TaskIds.Mounts, "Reads every mount you own and picks the best one for your stat goals and strength, equips it only when you ask, and never presses Summon." },
            { TaskIds.Dungeons, "Spends your daily dungeon keys on each dungeon the way you chose on its card: Off, Sweep last or Progress." },
            { TaskIds.Pvp, "Reads the five PvP opponents and shows your win odds, and never fights unless Auto fight is on." },
            { TaskIds.Forge, "Runs the game's Auto Forge above your hammer reserve, opens a kept item left on the anvil, equips clear upgrades and sells the old item, and leaves unclear ones." },
            { TaskIds.Clan, "Opens your clan's member list to track who was last active and how their power changes, then closes it, and never presses anything else." },
            { TaskIds.Taught, "Runs the routines you taught on the Teach tab, only when you press Run, only once you rehearsed and approved them, and never spends gems." },
            { TaskIds.Rallies, "When the rally icon shows on Home, opens the clan's Rallies, collects the rewards, dismisses finished rallies and joins the open one with the least time left." },
            { TaskIds.WarClutch, "In a war day's last minutes, reads the War tab and, only if quick summons and merges would win the day, does them." },
            { TaskIds.ClanWar, "Opens your clan's War tab to read today's actions, each day's results and the rewards, then closes it, and never presses anything else." },
        };

        /// <summary>The sentence for a task id, or an empty string for an unknown id.</summary>
        public static string For(string taskId)
        {
            string s;
            return taskId != null && Sentences.TryGetValue(taskId, out s) ? s : "";
        }

        public static IEnumerable<string> Ids { get { return Sentences.Keys; } }
    }
}
