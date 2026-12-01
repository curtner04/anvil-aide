using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using AnvilAide.Core;

namespace AnvilAide.Tree
{
    /// <summary>
    /// The names of the tech tree nodes, from the game's own tree layout (PlayerTechTreePositionLibrary of the game build parsed on 2026-11-16, published by
    /// the MIT-licensed 1vcian/fm project; see NOTICE.md). The owner, 2026-11-17: "I don't know what these nodes' names are" (the Focus picker listed
    /// forge:23:0 and so on, because a node's real name is only read once its panel has been opened).
    /// <para>
    /// The game lists each tree as tiers of layers; a layer is one row of the surveyed map (<c>tree:row:col</c>), top to bottom, with one node in the
    /// middle (column 1) or two at the sides (columns 0 and 2). The node type ("ForgeUpgradeCost") with its tier as a Roman numeral is the name the
    /// game shows ("Forge Upgrade Cost II" at forge:7:2, read live). The live survey of 2026-11-17 matches this layout row by row (all 39 Forge rows and all
    /// 66 Skills, Pets &amp; Tech rows). Rows a later game update adds have no name here and keep their id until their panel is read.
    /// </para>
    /// These names are for display only. Nothing taps or verifies by them: a name read from the node's own panel always wins, and the research task
    /// still checks every panel it opens.
    /// </summary>
    public static class TechTreeNames
    {
        // tree id -> "tier:TypeA,TypeB|tier:TypeC|..." (one entry per row, left to right)
        static readonly Dictionary<string, string> Layout = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { TreeIds.Forge, "0:ForgeTimerSpeed,ForgeUpgradeCost|0:EquipmentSellPrice|0:HammerThiefHammerReward,HammerThiefCoinReward|0:AutoForge|0:FreeForgeChance|"
                + "0:MaxOfflineReward|0:CoinOfflineReward,HammerOfflineReward|1:ForgeTimerSpeed,ForgeUpgradeCost|1:EquipmentSellPrice|"
                + "1:HammerThiefHammerReward,HammerThiefCoinReward|1:AutoForge|1:FreeForgeChance|1:MaxOfflineReward|1:CoinOfflineReward,HammerOfflineReward|"
                + "2:ForgeTimerSpeed,ForgeUpgradeCost|2:EquipmentSellPrice|2:HammerThiefHammerReward,HammerThiefCoinReward|2:AutoForge|2:FreeForgeChance|"
                + "2:MaxOfflineReward|2:CoinOfflineReward,HammerOfflineReward|3:ForgeTimerSpeed,ForgeUpgradeCost|3:EquipmentSellPrice|"
                + "3:HammerThiefHammerReward,HammerThiefCoinReward|3:AutoForge|3:FreeForgeChance|3:MaxOfflineReward|3:CoinOfflineReward,HammerOfflineReward|"
                + "4:ForgeTimerSpeed,ForgeUpgradeCost|4:EquipmentSellPrice|4:HammerThiefHammerReward,HammerThiefCoinReward|4:AutoForge|4:FreeForgeChance|"
                + "4:MaxOfflineReward|4:CoinOfflineReward,HammerOfflineReward|5:ForgeTimerSpeed,ForgeUpgradeCost|5:EquipmentSellPrice|"
                + "5:HammerThiefHammerReward,HammerThiefCoinReward|5:CoinOfflineReward,HammerOfflineReward" },
            { TreeIds.Power, "0:WeaponBonus,HelmetBonus|0:GloveBonus,BodyBonus|0:NecklaceBonus,ShoeBonus|0:RingBonus,BeltBonus|0:MountDamage|0:MountHealth|"
                + "0:WeaponLevelUp,HelmetLevelUp|0:GloveLevelUp,BodyLevelUp|0:NecklaceLevelUp,ShoeLevelUp|0:RingLevelUp,BeltLevelUp|0:MountSummonCost|"
                + "0:ExtraMountChance|1:WeaponBonus,HelmetBonus|1:GloveBonus,BodyBonus|1:NecklaceBonus,ShoeBonus|1:RingBonus,BeltBonus|1:MountDamage|"
                + "1:MountHealth|1:WeaponLevelUp,HelmetLevelUp|1:GloveLevelUp,BodyLevelUp|1:NecklaceLevelUp,ShoeLevelUp|1:RingLevelUp,BeltLevelUp|"
                + "1:MountSummonCost|1:ExtraMountChance|2:WeaponBonus,HelmetBonus|2:GloveBonus,BodyBonus|2:NecklaceBonus,ShoeBonus|2:RingBonus,BeltBonus|"
                + "2:MountDamage|2:MountHealth|2:WeaponLevelUp,HelmetLevelUp|2:GloveLevelUp,BodyLevelUp|2:NecklaceLevelUp,ShoeLevelUp|"
                + "2:RingLevelUp,BeltLevelUp|2:MountSummonCost|2:ExtraMountChance|3:WeaponBonus,HelmetBonus|3:GloveBonus,BodyBonus|3:NecklaceBonus,ShoeBonus|"
                + "3:RingBonus,BeltBonus|3:MountDamage|3:MountHealth|3:WeaponLevelUp,HelmetLevelUp|3:GloveLevelUp,BodyLevelUp|3:NecklaceLevelUp,ShoeLevelUp|"
                + "3:RingLevelUp,BeltLevelUp|3:MountSummonCost|3:ExtraMountChance|4:WeaponBonus,HelmetBonus|4:GloveBonus,BodyBonus|4:NecklaceBonus,ShoeBonus|"
                + "4:RingBonus,BeltBonus|4:MountDamage|4:MountHealth|4:WeaponLevelUp,HelmetLevelUp|4:GloveLevelUp,BodyLevelUp|4:NecklaceLevelUp,ShoeLevelUp|"
                + "4:RingLevelUp,BeltLevelUp|4:MountSummonCost|4:ExtraMountChance|5:WeaponBonus,HelmetBonus|5:GloveBonus,BodyBonus|5:NecklaceBonus,ShoeBonus|"
                + "5:RingBonus,BeltBonus|5:MountDamage|5:MountHealth|5:MountSummonCost" },
            { TreeIds.Spt, "0:TechResearchTimer|0:SkillDamage|0:SkillPassiveDamage,SkillPassiveHealth|0:TechNodeUpgradeCost|0:PetBonusDamage,PetBonusHealth|"
                + "0:SkillSummonCost|0:CommonEggTimer,RareEggTimer|0:EpicEggTimer,LegendaryEggTimer|0:UltimateEggTimer,MythicEggTimer|0:ExtraEggChance|"
                + "0:GhostTownSkillBonus,ZombieRushTechPotions|1:TechResearchTimer|1:SkillDamage|1:SkillPassiveDamage,SkillPassiveHealth|1:TechNodeUpgradeCost|"
                + "1:PetBonusDamage,PetBonusHealth|1:SkillSummonCost|1:CommonEggTimer,RareEggTimer|1:EpicEggTimer,LegendaryEggTimer|"
                + "1:UltimateEggTimer,MythicEggTimer|1:ExtraEggChance|1:GhostTownSkillBonus,ZombieRushTechPotions|2:TechResearchTimer|2:SkillDamage|"
                + "2:SkillPassiveDamage,SkillPassiveHealth|2:TechNodeUpgradeCost|2:PetBonusDamage,PetBonusHealth|2:SkillSummonCost|"
                + "2:CommonEggTimer,RareEggTimer|2:EpicEggTimer,LegendaryEggTimer|2:UltimateEggTimer,MythicEggTimer|2:ExtraEggChance|"
                + "2:GhostTownSkillBonus,ZombieRushTechPotions|3:TechResearchTimer|3:SkillDamage|3:SkillPassiveDamage,SkillPassiveHealth|3:TechNodeUpgradeCost|"
                + "3:PetBonusDamage,PetBonusHealth|3:SkillSummonCost|3:CommonEggTimer,RareEggTimer|3:EpicEggTimer,LegendaryEggTimer|"
                + "3:UltimateEggTimer,MythicEggTimer|3:ExtraEggChance|3:GhostTownSkillBonus,ZombieRushTechPotions|4:TechResearchTimer|4:SkillDamage|"
                + "4:SkillPassiveDamage,SkillPassiveHealth|4:TechNodeUpgradeCost|4:PetBonusDamage,PetBonusHealth|4:SkillSummonCost|"
                + "4:CommonEggTimer,RareEggTimer|4:EpicEggTimer,LegendaryEggTimer|4:UltimateEggTimer,MythicEggTimer|4:ExtraEggChance|"
                + "4:GhostTownSkillBonus,ZombieRushTechPotions|5:SkillDamage|5:SkillPassiveDamage,SkillPassiveHealth|5:TechNodeUpgradeCost|"
                + "5:PetBonusDamage,PetBonusHealth|5:SkillSummonCost|5:CommonEggTimer,RareEggTimer|5:EpicEggTimer,LegendaryEggTimer|"
                + "5:UltimateEggTimer,MythicEggTimer|5:HeroicEggTimer,InfiniteEggTimer|5:EternalEggTimer|5:GhostTownSkillBonus,ZombieRushTechPotions" },
        };

        static readonly Dictionary<string, string[][]> rows = new Dictionary<string, string[][]>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int[]> tiers = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);

        static TechTreeNames()
        {
            foreach (var kv in Layout)
            {
                string[] parts = kv.Value.Split('|');
                var r = new string[parts.Length][];
                var t = new int[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                {
                    int colon = parts[i].IndexOf(':');
                    t[i] = int.Parse(parts[i].Substring(0, colon), System.Globalization.CultureInfo.InvariantCulture);
                    r[i] = parts[i].Substring(colon + 1).Split(',');
                }
                rows[kv.Key] = r;
                tiers[kv.Key] = t;
            }
        }

        /// <summary>The game's name for the node at <paramref name="id"/> (<c>tree:row:col</c>), or null when the layout has no node there.</summary>
        public static string Of(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string[] p = id.Split(':');
            int row, col;
            if (p.Length != 3 || !int.TryParse(p[1], out row) || !int.TryParse(p[2], out col)) return null;
            return Of(p[0], row, col);
        }

        /// <summary>The game's name for the node in <paramref name="row"/> and <paramref name="col"/> (0 left, 1 middle, 2 right) of a tree, or null.</summary>
        public static string Of(string tree, int row, int col)
        {
            string[][] r;
            if (tree == null || !rows.TryGetValue(tree, out r) || row < 0 || row >= r.Length) return null;
            string[] nodes = r[row];
            int index = nodes.Length == 1 ? (col == 1 ? 0 : -1) : nodes.Length == 2 ? (col == 0 ? 0 : col == 2 ? 1 : -1) : col;
            if (index < 0 || index >= nodes.Length) return null;
            return Words(nodes[index]) + " " + Roman(tiers[tree][row] + 1);
        }

        /// <summary>
        /// The tier of the node at <paramref name="id"/> (<c>tree:row:col</c>): 0 for the "I" nodes up to 5 for the "VI" nodes, or -1 when the layout has
        /// no node there. A war day's "Finish Tech Tree V Upgrade" is a tier-4 node finished.
        /// </summary>
        public static int Tier(string id)
        {
            if (Of(id) == null) return -1;
            string[] p = id.Split(':');
            return tiers[p[0]][int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)];
        }

        /// <summary>"I" .. "VI" for tiers 0 .. 5.</summary>
        public static string TierName(int tier) { return Roman(tier + 1); }

        /// <summary>How many rows of <paramref name="tree"/> the layout names (0 for a tree it does not know).</summary>
        public static int Rows(string tree)
        {
            string[][] r;
            return tree != null && rows.TryGetValue(tree, out r) ? r.Length : 0;
        }

        /// <summary>The node's name for people: the one read from its panel, else the game layout's, else its id.</summary>
        public static string Label(TreeNode n)
        {
            if (n == null) return "";
            if (!string.IsNullOrEmpty(n.Name)) return n.Name;
            return Of(n.Id) ?? n.Id;
        }

        /// <summary>"Forge Upgrade Cost II (forge:7:2)" for logs and plans; just the id when no name is known.</summary>
        public static string Describe(TreeNode n)
        {
            if (n == null) return "";
            string name = Label(n);
            return name == n.Id ? n.Id : name + " (" + n.Id + ")";
        }

        static string Words(string type)
        {
            return Regex.Replace(type ?? "", "(?<=[a-z0-9])(?=[A-Z])", " ").Trim();
        }

        static string Roman(int n)
        {
            string[] r = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X" };
            return n >= 1 && n < r.Length ? r[n] : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
