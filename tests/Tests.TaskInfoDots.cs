using System;
using System.Linq;
using AnvilAide.Tasks;

// The owner, 2026-11-11: every Dashboard task gets a little "i" button with one sentence about what the task does (TaskInfo).
public static partial class Tests
{
    [TestGroup("TaskInfoDots")]
    static void TaskInfoDotsTests()
    {
        foreach (string id in TaskIds.Priority)
        {
            string s = TaskInfo.For(id);
            string name = TaskIds.DisplayName(id);
            Check(!string.IsNullOrWhiteSpace(s), name + " has an info sentence");
            string body = s.Substring(0, Math.Max(0, s.Length - 1));
            Check(s.EndsWith(".") && !body.Contains(".") && !body.Contains("!") && !body.Contains("?") && !s.Contains("\n"), name + " info is exactly one sentence: " + s);
            int words = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
            Check(words >= 5 && words <= TaskInfo.MaxWords, name + " info is short (" + words + " words)");
            Check(!s.Contains("the owner"), name + " info speaks to \"you\"");
        }
        Check(TaskInfo.Ids.All(i => TaskIds.Priority.Contains(i)) && TaskInfo.Ids.Count() == TaskIds.Priority.Length, "The map covers exactly the task ids");
        Check(TaskInfo.For("nope") == "" && TaskInfo.For(null) == "", "Unknown ids give an empty sentence");
        Check(TaskInfo.For(TaskIds.ForgeUpgrade).Contains("Skip") && TaskInfo.For(TaskIds.ForgeUpgrade).Contains("gems"), "Forge upgrade says it never presses Skip or spends gems");
        Check(TaskInfo.For(TaskIds.ForgeUpgrade).Contains("crowns") && TaskInfo.For(TaskIds.ForgeUpgrade).Contains("Tier Up"), "Forge upgrade says it spends crowns on Tier Up");
        Check(TaskInfo.For(TaskIds.Dungeons).Contains("Sweep last") && TaskInfo.For(TaskIds.Dungeons).Contains("Progress"), "Dungeons uses the mode names Settings shows");
        Check(TaskInfo.For(TaskIds.Forge).Contains("leaves") && !TaskInfo.For(TaskIds.Forge).Contains("sells the rest"), "Auto forge gear does not claim to sell everything it does not equip");
        Check(!TaskInfo.For(TaskIds.Clan).Contains("anything else") || TaskInfo.For(TaskIds.Clan).Contains("closes"), "Clan activity admits it opens and closes the page");
        Check(TaskInfo.For(TaskIds.Pvp).Contains("Auto fight"), "PvP scan says it only fights with Auto fight on");
    }
}
