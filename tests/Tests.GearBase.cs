using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnvilAide.Combat;
using AnvilAide.Core;
using AnvilAide.Engine;
using AnvilAide.Tasks;

// 0.6.20: the base damage / health measured on Anvil Aide's own Equips (GearBase). Live 2026-12-11 20:23 the Abyssal Forte was "may be stronger, the estimate
// cannot tell: -28.9% to +212.8%" because the worn item's share of the base was only assumed (10% to 45% for a plain Damage item).
public static partial class Tests
{
    static ItemCard GbItem(string name, string primary, double value, params (string stat, double v)[] stats)
    {
        var i = new ItemCard { Name = name, Age = "Space", Level = 100, PrimaryStat = primary, PrimaryValue = value };
        foreach (var s in stats) i.Stats[s.stat] = s.v;
        return i;
    }

    [TestGroup("GearBase")]
    static void GearBaseTests()
    {
        DateTime now = new DateTime(2026, 12, 11, 20, 0, 0, DateTimeKind.Utc);
        StatCard before = BattOwnerCard(now);
        ItemCard worn = GbItem("Old Gloves", "Damage", 1.0e6, ("Attack Speed", 20), ("Critical Damage", 40));
        ItemCard better = GbItem("New Gloves", "Damage", 1.6e6, ("Double Chance", 12), ("Health Regen", 2));

        // ---- the card after the Equip, made by the model with a known share of 0.2: the learned base must give that share back
        foreach (double truth in new[] { 0.12, 0.2, 0.4 })
        {
            ItemDeltaResult made = ItemDelta.Compute(before, worn, better, new ItemDeltaOptions { EquippedShareOfBase = truth, OddsSeeds = 50 });
            StatCard after = made.Hypothetical.Clone();
            after.Complete = true; after.Source = "own";
            string why;
            double? b = ItemDelta.LearnBase(before, after, worn, better, out why);
            double expected = worn.PrimaryValue / truth - worn.PrimaryValue + better.PrimaryValue;
            Check(b.HasValue && Math.Abs(b.Value - expected) / expected < 0.03, "A swap with a true share of " + truth + " measures the base " + (b.HasValue ? b.Value.ToString("N0") : "none (" + why + ")") + " (expected " + expected.ToString("N0") + ")");

            // the next item is judged with the worn item's measured share and a narrow band
            var gb = new GearBase { Damage = b, DamageUtc = now };
            var opt = new ItemDeltaOptions { OddsSeeds = 50 };
            GearBase.Apply(gb, better, now, opt);
            double share = better.PrimaryValue / expected;
            Check(opt.EquippedShareOfBase.HasValue && Math.Abs(opt.EquippedShareOfBase.Value - share) < 0.02 && opt.ShareBand == GearBase.Band && opt.ShareMeasured,
                "...and the worn item's share is its primary over that base (" + opt.EquippedShareOfBase + " vs " + share.ToString("0.###") + ")");
        }

        // ---- the Abyssal Forte case: assumed share gives a band from a loss to a big gain; with a measured share it is decided
        {
            ItemCard forteWorn = GbItem("Worn piece", "Damage", 37.6e6, ("Attack Speed", 23.8), ("Critical Damage", 63.6));
            ItemCard forte = GbItem("Abyssal Forte", "Damage", 60.1e6, ("Double Chance", 12.5), ("Health Regen", 2.14));
            StatCard big = before.Clone(); big.TotalDamage = 329e6;
            ItemDeltaResult assumed = ItemDelta.Compute(big, forteWorn, forte, new ItemDeltaOptions { OddsSeeds = 50 });
            var opt = new ItemDeltaOptions { OddsSeeds = 50 };
            GearBase.Apply(new GearBase { Damage = 37.6e6 / 0.3, DamageUtc = now }, forteWorn, now, opt);
            ItemDeltaResult measured = ItemDelta.Compute(big, forteWorn, forte, opt);
            double wideA = assumed.DpsChangeHigh - assumed.DpsChangeLow, wideM = measured.DpsChangeHigh - measured.DpsChangeLow;
            Check(measured.ShareMeasured && !assumed.ShareMeasured && wideM < wideA / 2,
                "A measured share narrows the damage band (" + wideM.ToString("0.#") + " points against " + wideA.ToString("0.#") + " assumed)");
            Check(measured.EstimateNote != null && measured.EstimateNote.Contains("measured"), "...and the estimate says it was measured (" + measured.EstimateNote + ")");
        }

        // ---- swaps that cannot tell the base
        {
            string why;
            ItemCard same = GbItem("Same", "Damage", 1.01e6);
            Check(!ItemDelta.LearnBase(before, before, worn, same, out why).HasValue && why.Contains("too little"), "A primary that barely changed measures nothing (" + why + ")");
            StatCard odd = before.Clone(); odd.TotalDamage *= 3; odd.TotalHealth *= 1.5;
            Check(!ItemDelta.LearnBase(before, odd, worn, better, out why).HasValue, "Totals that moved far more than the swap explains measure nothing (" + why + ")");
            ItemDeltaResult made = ItemDelta.Compute(before, worn, better, new ItemDeltaOptions { EquippedShareOfBase = 0.2, OddsSeeds = 50 });
            StatCard healthMoved = made.Hypothetical.Clone(); healthMoved.TotalHealth *= 1.2;
            Check(!ItemDelta.LearnBase(before, healthMoved, worn, better, out why).HasValue && why.Contains("something else"), "Health that moved 20% on a damage swap means something else changed (" + why + ")");
        }

        // ---- age, bounds
        {
            var gb = new GearBase { Damage = 10e6, DamageUtc = now.AddDays(-30) };
            Check(gb.For("Damage", now) == null && gb.For("Health", now) == null, "A base older than " + GearBase.MaxAge.TotalDays + " days, or one never measured, is not used");
            var opt = new ItemDeltaOptions();
            GearBase.Apply(new GearBase { Damage = 1e6, DamageUtc = now }, worn, now, opt);
            Check(!opt.EquippedShareOfBase.HasValue, "A worn item that would supply all of the base is not judged on it");
        }

        // ---- the flow: an Equip on a real card waits; My stats' read measures it; the knowledge file keeps it
        {
            BattEnv env = BattNewEnv(new BattSim(BHome), null, new string[0], null);
            TaskContext ctx = env.Ctx;
            StatCard real = before.Clone(); real.CapturedUtc = ctx.Clock.UtcNow;
            GearBase.NoteEquip(ctx, real, worn, better);
            Check(ctx.Knowledge.GearBase != null && ctx.Knowledge.GearBase.Pending != null, "An Equip on a card My stats read waits to be measured");
            ItemDeltaResult made = ItemDelta.Compute(real, worn, better, new ItemDeltaOptions { EquippedShareOfBase = 0.25, OddsSeeds = 50 });
            StatCard after = made.Hypothetical.Clone(); after.Complete = true; after.Source = "own"; after.CapturedUtc = ctx.Clock.UtcNow.AddMinutes(3);
            string line = GearBase.Learn(ctx, after);
            GearBase gb = ctx.Knowledge.GearBase;
            Check(gb.Pending == null && gb.Damage.HasValue && line != null && line.StartsWith("Measured your base damage"), "My stats' next read measures it (" + line + ")");

            StatCard hypo = after.Clone(); hypo.Source = "hypothetical"; hypo.Complete = false;
            GearBase.NoteEquip(ctx, hypo, better, GbItem("Newer", "Damage", 2.0e6));
            Check(ctx.Knowledge.GearBase.Pending == null && Math.Abs(ctx.Knowledge.GearBase.Damage.Value - (gb.Damage.Value + 0.4e6)) < 1,
                "A second Equip on the estimate is not measured, but the base moves by the primary it changed");

            string json = KnowledgeStore.ToJson(ctx.Knowledge);
            string path = Path.Combine(Path.GetTempPath(), "aa-gearbase-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, json);
                var k2 = new Knowledge();
                Check(new KnowledgeStore(path).Load(k2) && k2.GearBase != null && k2.GearBase.Damage.HasValue && Math.Abs(k2.GearBase.Damage.Value - ctx.Knowledge.GearBase.Damage.Value) < 1,
                    "The measured base is saved with the knowledge and read back");
            }
            finally { try { File.Delete(path); } catch { } }
        }
    }
}
