using System;
using System.Collections.Generic;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// What a log line is about, for the Log page's filter (0.5.7, the owner 2026-11-27: "The log is kinda messy to look for anything. Can that have task-based
    /// filters?"). A topic is a task id (<see cref="TaskIds"/>) or one of the constants below. It is worked out from the line itself, so it needs no change to
    /// the many places that write lines, and from the task that was running when the line was written (a refused tap or a slow capture during the forge
    /// upgrade belongs to it).
    /// </summary>
    public static class LogTopics
    {
        public const string Rounds = "rounds", Watch = "watch", App = "app", Other = "other";

        /// <summary>The filter's choices after the tasks, in order.</summary>
        public static readonly string[] Extra = { Rounds, Watch, App, Other };

        public static string DisplayName(string topic)
        {
            switch (topic)
            {
                case Rounds: return "Rounds";
                case Watch: return "Passive watch";
                case App: return "App and device";
                case Other: return "Other";
                default: return TaskIds.DisplayName(topic);
            }
        }

        static readonly string[] AppStarts = { "adb ", "Raw screencap", "PNG capture", "Phone access", "Command ", "BlueStacks", "Settings ", "Restart", "Device " };

        /// <summary>The topic of <paramref name="message"/>, written while <paramref name="runningTask"/> (a task id, or null) was running.</summary>
        public static string Of(string message, string runningTask)
        {
            string m = message ?? "";
            if (m.StartsWith("Round done:", StringComparison.Ordinal) || m.StartsWith("The round ", StringComparison.Ordinal) || m.StartsWith("Round ", StringComparison.Ordinal)) return Rounds;
            if (m.StartsWith("Passive watch", StringComparison.Ordinal)) return Watch;
            // "Task forgeUpgrade: Done - ..." and "Task forge (forged item on screen): ..."
            if (m.StartsWith("Task ", StringComparison.Ordinal))
            {
                int end = 5;
                while (end < m.Length && m[end] != ':' && m[end] != ' ') end++;
                string id = m.Substring(5, end - 5);
                if (IsTask(id)) return id;
            }
            // "Forge upgrade: ..." (a task's own lines carry its name)
            foreach (string id in TaskIds.Priority)
            {
                string name = TaskIds.DisplayName(id);
                if (m.Length > name.Length && m.StartsWith(name, StringComparison.Ordinal) && m[name.Length] == ':') return id;
            }
            if (m.StartsWith("Anvil Aide ", StringComparison.Ordinal)) return App;
            foreach (string s in AppStarts) if (m.StartsWith(s, StringComparison.Ordinal)) return App;   // device and app lines stay out of the task views, even during a task
            if (IsTask(runningTask)) return runningTask;
            return Other;
        }

        public static bool IsTask(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            return Array.IndexOf(TaskIds.Priority, id) >= 0;
        }

        /// <summary>Every topic, tasks first (in the round's order), for the filter.</summary>
        public static IEnumerable<string> All()
        {
            foreach (string id in TaskIds.Priority) yield return id;
            foreach (string t in Extra) yield return t;
        }
    }
}
