using System;
using System.Globalization;
using AnvilAide.Combat;
using AnvilAide.Core;

namespace AnvilAide.Tasks
{
    /// <summary>
    /// Your base damage and health (before every percent bonus), measured on Anvil Aide's own Equips (0.6.20). The profile shows totals only, so a forged item's
    /// comparison used to assume how much of the base the worn item supplies (a weapon 25% to 75%), and an item far from the worn one came out as "may be stronger,
    /// the estimate cannot tell: -28.9% to +212.8%" (live 2026-12-11 20:23, the owner: "seems like that should've been an option"). Each Equip is a measurement:
    /// My stats is read before and after it, and <see cref="ItemDelta.LearnBase"/> finds the base that explains the change. The worn item's share is then its
    /// primary over that base, known to a few percent. Published whole (never changed after it is set), persisted with the knowledge.
    /// </summary>
    public sealed class GearBase
    {
        public double? Damage, Health;
        public DateTime? DamageUtc, HealthUtc;
        /// <summary>The last Equip, waiting for My stats to read the card after it.</summary>
        public GearBasePending Pending;

        /// <summary>A measured base older than this is not used (the gear, the tech tree and the pets change it).</summary>
        public static readonly TimeSpan MaxAge = TimeSpan.FromDays(21);
        /// <summary>An Equip measured only when My stats reads the card within this long after it (later reads include too much else).</summary>
        public static readonly TimeSpan PendingWindow = TimeSpan.FromHours(8);
        /// <summary>The band of a measured share: x 0.85 to x 1.15.</summary>
        public const double Band = 0.15;

        public GearBase Copy()
        {
            return new GearBase { Damage = Damage, Health = Health, DamageUtc = DamageUtc, HealthUtc = HealthUtc, Pending = Pending };
        }

        /// <summary>The measured base for a primary stat ("Damage" or "Health"), when it is recent enough; otherwise null.</summary>
        public double? For(string primary, DateTime now)
        {
            bool dmg = string.Equals(primary, "Damage", StringComparison.OrdinalIgnoreCase), hp = string.Equals(primary, "Health", StringComparison.OrdinalIgnoreCase);
            double? b = dmg ? Damage : hp ? Health : null;
            DateTime? at = dmg ? DamageUtc : hp ? HealthUtc : null;
            if (!b.HasValue || !(b.Value > 0) || !at.HasValue || now - at.Value > MaxAge) return null;
            return b;
        }

        /// <summary>
        /// The comparison options for a worn item from the measured base: its share is its primary over the base, with the narrow <see cref="Band"/>. Nothing is set
        /// when no base is known or the share would not make sense (the worn item supplies more than about all of it).
        /// </summary>
        public static void Apply(GearBase gb, ItemCard worn, DateTime now, ItemDeltaOptions options)
        {
            if (gb == null || worn == null || options == null) return;
            double? b = gb.For(worn.PrimaryStat, now);
            if (!b.HasValue || !(worn.PrimaryValue > 0)) return;
            double share = worn.PrimaryValue / b.Value;
            if (!(share > 0.005) || share > 0.95) return;
            options.EquippedShareOfBase = share;
            options.ShareBand = Band;
            options.ShareMeasured = true;
        }

        /// <summary>
        /// An Equip was tapped (<see cref="BattleGear.AfterEquip"/>). With a complete card read by My stats (not an earlier Equip's estimate) it becomes a measurement waiting for the
        /// next read; a known base moves by the primary that changed, so it stays right until it is measured again.
        /// </summary>
        public static void NoteEquip(TaskContext ctx, StatCard before, ItemCard worn, ItemCard equipped)
        {
            try
            {
                if (ctx == null || ctx.Knowledge == null || worn == null || equipped == null) return;
                GearBase gb = (ctx.Knowledge.GearBase ?? new GearBase()).Copy();
                bool real = before != null && before.Complete && !string.Equals(before.Source, "hypothetical", StringComparison.OrdinalIgnoreCase);
                gb.Pending = real ? new GearBasePending { Before = before.Clone(), Worn = worn, Equipped = equipped, Utc = ctx.Clock.UtcNow } : null;
                if (string.Equals(worn.PrimaryStat, equipped.PrimaryStat, StringComparison.OrdinalIgnoreCase) && worn.PrimaryValue > 0 && equipped.PrimaryValue > 0)
                {
                    double change = equipped.PrimaryValue - worn.PrimaryValue;
                    if (string.Equals(worn.PrimaryStat, "Damage", StringComparison.OrdinalIgnoreCase) && gb.Damage.HasValue) gb.Damage = Math.Max(equipped.PrimaryValue, gb.Damage.Value + change);
                    if (string.Equals(worn.PrimaryStat, "Health", StringComparison.OrdinalIgnoreCase) && gb.Health.HasValue) gb.Health = Math.Max(equipped.PrimaryValue, gb.Health.Value + change);
                }
                ctx.Knowledge.GearBase = gb;
            }
            catch (Exception ex) { ctx.Warn("Could not note the Equip for measuring your base: " + ex.Message); }
        }

        /// <summary>My stats read a complete card: the waiting Equip (if any, and recent) is measured. Returns a line for the log, or null.</summary>
        public static string Learn(TaskContext ctx, StatCard after)
        {
            try
            {
                if (ctx == null || ctx.Knowledge == null || after == null || !after.Complete) return null;
                GearBase current = ctx.Knowledge.GearBase;
                if (current == null || current.Pending == null) return null;
                GearBasePending p = current.Pending;
                GearBase gb = current.Copy();
                gb.Pending = null;
                string line;
                if (after.CapturedUtc < p.Utc || after.CapturedUtc - p.Utc > PendingWindow) line = "The Equip of " + (p.Equipped.Name ?? "an item") + " was not measured: My stats was read too long after it.";
                else
                {
                    string why;
                    double? b = ItemDelta.LearnBase(p.Before, after, p.Worn, p.Equipped, out why);
                    bool dmg = string.Equals(p.Worn.PrimaryStat, "Damage", StringComparison.OrdinalIgnoreCase);
                    string what = dmg ? "damage" : "health";
                    if (!b.HasValue) line = "The Equip of " + (p.Equipped.Name ?? "an item") + " could not measure your base " + what + ": " + why + ".";
                    else
                    {
                        if (dmg) { gb.Damage = b; gb.DamageUtc = after.CapturedUtc; } else { gb.Health = b; gb.HealthUtc = after.CapturedUtc; }
                        line = "Measured your base " + what + " on the Equip of " + (p.Equipped.Name ?? "an item") + ": " + b.Value.ToString("N0", CultureInfo.InvariantCulture)
                            + " (the item you wear supplies " + (p.Equipped.PrimaryValue / b.Value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "% of it). Forged items are now judged on it.";
                    }
                }
                ctx.Knowledge.GearBase = gb;
                ctx.Info(line);
                return line;
            }
            catch (Exception ex) { ctx.Warn("Could not measure your base from the last Equip: " + ex.Message); return null; }
        }
    }

    /// <summary>An Equip waiting for the next My stats read to be measured.</summary>
    public sealed class GearBasePending
    {
        public StatCard Before;
        public ItemCard Worn, Equipped;
        public DateTime Utc;
    }

    public sealed partial class Knowledge
    {
        GearBase gearBase;
        /// <summary>Your base damage and health measured on Anvil Aide's own Equips (0.6.20); null until the first one.</summary>
        public GearBase GearBase { get { return Get(ref gearBase); } set { Set(ref gearBase, value, "gearBase"); } }
    }
}
