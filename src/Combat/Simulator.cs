using System;
using System.Collections.Generic;
using AnvilAide.Core;

namespace AnvilAide.Combat
{
    public enum FightOutcome { Player1Win, Player2Win, Draw }

    public sealed class FightResult
    {
        public FightOutcome Outcome { get; set; }
        /// <summary>Scene ticks run (10 per second of fight).</summary>
        public int Ticks { get; set; }
        /// <summary>The 60 s limit decided it (higher HP fraction wins).</summary>
        public bool TimedOut { get; set; }
        public double Player1HpFraction { get; set; }
        public double Player2HpFraction { get; set; }
        public double Seconds => Ticks * 0.1;
    }

    /// <summary>
    /// A fight between two cards, ready to run with many seeds. Port of the 1vcian/fm PvP engine (scene.ts, modes.ts,
    /// pvp/simulate.ts), simplified where the card gives no information (skills off, no collisions, projectile flight as a delay):
    /// <list type="bullet">
    /// <item>10 Hz ticks of 0.09999999976 s; player 1 acts first in every phase; spawns 18 apart, walking 2 units/s toward each
    /// other until in range (ranged 7.7 centre to centre, melee 1.0; a unit in range stands still, so a ranged unit never kites).</item>
    /// <item>The single-timer attack state machine (idle, winding up, cooldown) with the double-strike re-seed; double chance is
    /// rolled after every main strike.</item>
    /// <item>Hit roll order dodge, block, reflect, critical (crit strictly below the chance, the others at or below); crit damage
    /// is damage x (1.2 + CD) x (1 - incoming crit reduction); lifesteal heals the attacker up to its max HP.</item>
    /// <item>Regeneration of base (unmultiplied) HP every tick, also for a unit killed this tick; a kill is recognised one tick
    /// later, so both players can die in the same tick (a draw), and the killed unit still acts that tick.</item>
    /// <item>Ranged shots land after a flight time from range and speed (a shot already flying still lands if its owner dies).</item>
    /// <item>The match ends after 600 ticks; the higher HP / max HP fraction then wins, equal is a draw.</item>
    /// </list>
    /// <para>Skills are off in this version (a known bias: skill damage is a large share late in the game). Adding them needs, per
    /// equipped skill: the skill library row (cooldown, active duration, damage/health per level), the skill level (the card shows only
    /// icons), the damage layer (Skill Damage pool x skill multiplier), the hardcoded 4.0 s initial charge, timers that lose
    /// 0.099999 per tick (every phase costs one extra tick), the cooldown starting when the active phase ends, per-skill hit counts,
    /// areas and delays, and buff skills raising max HP (see 1vcian/fm src/engine/skills.ts).</para>
    /// </summary>
    public sealed class PreparedFight
    {
        public FighterSpec Player1 { get; }
        public FighterSpec Player2 { get; }
        /// <summary>Max HP of each player after the PvP multiplier.</summary>
        public double MaxHealth1 { get; }
        public double MaxHealth2 { get; }
        /// <summary>The multiplier that was applied to player 1 / player 2.</summary>
        public double AppliedMultiplier1 { get; }
        public double AppliedMultiplier2 { get; }
        public int TimeoutUpdates { get; }

        public PreparedFight(StatCard player1, StatCard player2, FightAssumptions assumptions = null)
        {
            var a = assumptions ?? new FightAssumptions();
            Player1 = FighterBuilder.Build(player1, a, true);
            Player2 = FighterBuilder.Build(player2, a, false);
            double m1 = Player1.HpMultiplier, m2 = Player2.HpMultiplier;
            switch (a.HpMode)
            {
                case HpMode.None: AppliedMultiplier1 = AppliedMultiplier2 = 1; break;
                case HpMode.PerPlayer: AppliedMultiplier1 = m1; AppliedMultiplier2 = m2; break;
                default: AppliedMultiplier1 = AppliedMultiplier2 = Math.Max(m1, m2); break;
            }
            MaxHealth1 = Player1.BaseHealth * AppliedMultiplier1;
            MaxHealth2 = Player2.BaseHealth * AppliedMultiplier2;
            // Steps until the battle timer reaches zero in the game's Q32.32 arithmetic: 601 for 60 s (600 frames run).
            TimeoutUpdates = (int)Math.Ceiling(GameData.PvpMatchTimerSeconds * 4294967296.0 / AttackTiming.DtRaw);
        }

        /// <summary>Runs one fight with a seed (<see cref="RandomPcg.SeedFor"/> turns 1, 2, 3... into well-spread seeds).</summary>
        public FightResult Run(ulong seed)
        {
            var sim = new Sim(this, seed);
            return sim.Run();
        }

        // ------------------------------------------------------------------------------------------------ one fight

        sealed class Unit
        {
            public FighterSpec S;
            public double X, Hp, HpMax, Vel, Look;
            public int State;             // 0 idle, 1 winding up, 2 on cooldown
            public long Timer;
            public bool Double, InRange, Killed, Destroyed, HasTarget;
            public int AttackCount;
        }

        struct Shot { public int Arrival; public int Owner; public double Damage; }

        sealed class Sim
        {
            readonly PreparedFight f;
            readonly RandomPcg rng;
            readonly Unit[] u = new Unit[2];
            Shot[] shots = new Shot[8];
            int shotCount;
            int tick;

            public Sim(PreparedFight fight, ulong seed)
            {
                f = fight;
                rng = new RandomPcg(seed);
                u[0] = new Unit { S = fight.Player1, X = GameData.SpawnPlayer1, Hp = fight.MaxHealth1, HpMax = fight.MaxHealth1, Look = 0 };
                u[1] = new Unit { S = fight.Player2, X = GameData.SpawnPlayer2, Hp = fight.MaxHealth2, HpMax = fight.MaxHealth2, Look = 0 };
            }

            public FightResult Run()
            {
                Unit a = u[0], b = u[1];
                int updates = 0;
                while (true)
                {
                    if (a.Destroyed || b.Destroyed)
                    {
                        return Result(a.Destroyed && b.Destroyed ? FightOutcome.Draw : a.Destroyed ? FightOutcome.Player2Win : FightOutcome.Player1Win, false);
                    }
                    updates++;
                    if (updates >= f.TimeoutUpdates)
                    {
                        double fa = a.Hp / a.HpMax, fb = b.Hp / b.HpMax;
                        return Result(fa > fb ? FightOutcome.Player1Win : fb > fa ? FightOutcome.Player2Win : FightOutcome.Draw, true);
                    }
                    Tick();
                }
            }

            FightResult Result(FightOutcome outcome, bool timedOut)
            {
                return new FightResult
                {
                    Outcome = outcome,
                    Ticks = tick,
                    TimedOut = timedOut,
                    Player1HpFraction = Math.Max(0, u[0].Hp) / u[0].HpMax,
                    Player2HpFraction = Math.Max(0, u[1].Hp) / u[1].HpMax
                };
            }

            void Tick()
            {
                tick++;
                Unit a = u[0], b = u[1];
                // The game removes killed units at the start of the next frame.
                if (a.Killed) a.Destroyed = true;
                if (b.Killed) b.Destroyed = true;

                // Movement decision from the previous tick's targeting, then integration (no collision pushes: bodies never overlap).
                for (int i = 0; i < 2; i++)
                {
                    Unit x = u[i];
                    if (x.Destroyed) continue;
                    x.Vel = x.InRange ? 0 : x.Look * GameData.MoveSpeed;
                }
                for (int i = 0; i < 2; i++)
                {
                    Unit x = u[i];
                    if (x.Destroyed) continue;
                    x.X += x.Vel * AttackTiming.Dt;
                }

                // Ranged shots that have arrived.
                if (shotCount > 0)
                {
                    int keep = 0;
                    for (int i = 0; i < shotCount; i++)
                    {
                        Shot s = shots[i];
                        if (s.Arrival > tick) { shots[keep++] = s; continue; }
                        Unit target = u[1 - s.Owner];
                        if (target.Destroyed) continue;
                        Unit owner = u[s.Owner];
                        ApplyDamage(target, owner.Destroyed ? null : owner, owner.S, s.Damage);
                    }
                    shotCount = keep;
                }

                Act(a, b);
                Act(b, a);
            }

            void Act(Unit me, Unit other)
            {
                if (me.Destroyed) return;
                FighterSpec s = me.S;

                // Targeting: the nearest unit of the other side, chosen again every tick.
                if (!other.Destroyed)
                {
                    double dist = Math.Abs(other.X - me.X);
                    me.HasTarget = true;
                    me.Look = other.X > me.X ? 1 : -1;
                    me.InRange = dist < GameData.UnitRadius + s.AttackRange + GameData.UnitRadius;
                }
                else
                {
                    me.HasTarget = false;
                    me.Look = me == u[0] ? 1 : -1;
                    me.InRange = false;
                }

                // Regeneration (unconditional; a unit killed earlier this tick still regenerates).
                double hp = me.Hp + s.RegenPerTick;
                me.Hp = hp < me.HpMax ? hp : me.HpMax;

                // The single-timer attack state machine.
                if (me.State == 0)
                {
                    if (me.InRange) me.State = 1;
                }
                else if (me.State == 1)
                {
                    me.Timer += s.IncRaw;
                    if (me.Timer >= s.WindupMicro && me.InRange)
                    {
                        ExecuteAttack(me, other);
                        me.State = 2;
                        // The double roll is always consumed, even when it cannot proc.
                        bool proc = rng.RollLE(s.DoubleMicro);
                        if (!me.Double && proc)
                        {
                            me.Timer = (s.WindupMicro * 3) / 4;
                            me.Double = true;
                            me.State = 1;
                        }
                    }
                    else if (!me.InRange)
                    {
                        me.State = 0;
                        me.Timer = 0;
                        me.Double = false;
                    }
                }
                else
                {
                    me.Timer += s.IncRaw;
                    if (me.Timer >= s.DurationMicro)
                    {
                        me.State = 0;
                        me.Timer = 0;
                        me.Double = false;
                    }
                }
            }

            void ExecuteAttack(Unit me, Unit other)
            {
                if (!me.HasTarget || other.Destroyed) return;
                FighterSpec s = me.S;
                me.AttackCount++;
                double dmg = s.Damage;
                if (s.NthInterval >= 1 && s.NthExtra != 0 && me.AttackCount % s.NthInterval == 0) dmg *= 1 + s.NthExtra;
                if (!s.Ranged)
                {
                    ApplyDamage(other, me, s, dmg);
                    return;
                }
                double dist = Math.Abs(other.X - me.X);
                double travel = (dist - (GameData.ProjectileRadius + GameData.UnitRadius)) / (s.ProjectileSpeed * 0.1);
                int ticks = travel <= 1 ? 1 : (int)Math.Ceiling(travel);
                if (shotCount == shots.Length) Array.Resize(ref shots, shots.Length * 2);
                shots[shotCount++] = new Shot { Arrival = tick + ticks, Owner = me == u[0] ? 0 : 1, Damage = dmg };
            }

            void ApplyDamage(Unit target, Unit attacker, FighterSpec src, double dmg)
            {
                FighterSpec t = target.S;
                // Roll order of GetDamage/ApplyDmg: dodge (a dodge stops here), block, reflect, critical.
                if (rng.RollLE(t.ZeroMicro)) return;
                bool blocked = rng.RollLE(t.BlockMicro);
                bool reflectRoll = rng.RollLE(t.ZeroMicro);
                bool reflected = !blocked && reflectRoll;
                bool crit = rng.RollLT(src.CritMicro);
                double d = dmg;
                if (crit)
                {
                    double keep = 1 - Math.Min(Math.Max(t.CritReduction, 0), 1);
                    d = dmg * src.CritMultiplier * keep;
                }
                if (!blocked)
                {
                    target.Hp -= d;
                    if (target.Hp <= 0) target.Killed = true;
                    if (attacker != null && src.LifeSteal > 0)
                    {
                        double healed = attacker.Hp + d * src.LifeSteal;
                        attacker.Hp = healed < attacker.HpMax ? healed : attacker.HpMax;
                    }
                }
                if (reflected && attacker != null)
                {
                    attacker.Hp -= d;
                    if (attacker.Hp <= 0) attacker.Killed = true;
                }
            }
        }
    }

    /// <summary>Convenience entry points for single fights.</summary>
    public static class Simulator
    {
        /// <summary>One fight, seed as given to the game's generator (use <see cref="RandomPcg.SeedFor"/> for batches).</summary>
        public static FightResult Run(StatCard player1, StatCard player2, FightAssumptions assumptions, ulong seed)
        {
            return new PreparedFight(player1, player2, assumptions).Run(seed);
        }
    }
}
