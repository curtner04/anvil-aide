using System.Collections.Generic;

namespace AnvilAide.Tasks
{
    /// <summary>Creates the real task instances, in <see cref="TaskIds.Priority"/> order (the engine also sorts by it).</summary>
    public static class TaskRegistry
    {
        public static List<ITask> CreateAll()
        {
            return new List<ITask>
            {
                new WarClutchTask(),
                new RallyTask(),
                new OwnCardTask(),
                new ForgeUpgradeTask(),
                new RewardsTask(),
                new ResearchTask(),
                new EggTask(),
                new PetTask(),
                new MountTask(),
                new DungeonTask(),
                new PvpTask(),
                new ForgeTask(),
                new ClanTask(),
                new ClanWarTask(),
                new TaughtTask(),
            };
        }
    }
}
