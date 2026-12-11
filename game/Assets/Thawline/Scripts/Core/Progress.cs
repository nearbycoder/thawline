using System;
using System.Collections.Generic;
using UnityEngine;

namespace Thawline
{
    /// <summary>Computed, cached stats for one ember type (refreshed when upgrades change).</summary>
    public struct EmberStats
    {
        public int traits;
        public int dmg;
        public float speed;
        public int pierce;
        public int boreWidth;
        public float zapInterval;
        public int zapCount;
        public int zapDmg;
        public float zapRadius;
        public int scorch;
        public int saltDmg;
        public float saltSpread;
        public float blastRadius;
        public int blastDmg;
        public float blastCooldown;
        public int sparkCount;
        public float sparkLife;
        public int sparkDmg;
        public float priceMult;
    }

    public sealed class TypeStats
    {
        public long thrown, cells, damage, recalled;
        public double drops;
    }

    /// <summary>Economy, inventory, upgrade levels, fusions, stats and achievements. Pure data + rules.</summary>
    public sealed class Progress
    {
        public double Drops;
        public double DropsEarned;
        public int Points;             // aurora shards in hand (constellation points)
        public int PointsEarned;
        public int RelicPoints;
        public int RelicsFound;
        public int Dowsers;
        public int Seekers;
        public bool DawnFound;
        public double DawnFoundAt = -1;
        public double PlayTime;
        public int ForgeBought;
        public int ShardsCollected;
        public int CrystalsCollected;
        public long Recalled;
        public double CompletedAt = -1;
        public float BestMeltPerSec;
        public long TotalThrown;

        public readonly int[] Owned = new int[GameConfig.EmberTypes];
        public readonly int[] InHand = new int[GameConfig.EmberTypes];
        public readonly int[] Levels = new int[GameConfig.Nodes.Count];
        public readonly int[] Fusion = { -1, -1, -1, -1, -1, -1 }; // pairs: host, donor for slots 0..2
        public readonly bool[] Achieved = new bool[GameConfig.Achievements.Count];
        public readonly double[] AchievedAt = new double[GameConfig.Achievements.Count];
        public readonly TypeStats[] Stats = new TypeStats[GameConfig.EmberTypes + 3];
        public readonly bool[] RelicTaken = new bool[GameConfig.RelicCount];

        public readonly EmberStats[] ES = new EmberStats[GameConfig.EmberTypes + 3];
        public float DropMult = 1f;
        public float GlobalHeat = 1f;
        public float RecallRadius = GameConfig.RecallRadius;
        public float RecallCooldown = GameConfig.RecallCooldown;
        public int DowserFuel = 90;
        public float AutoThrowRate = GameConfig.AutoThrowRate;
        public int Version;     // bumps whenever something purchasable changes (UI refresh)

        public event Action<AchievementDef> OnAchievement;

        public Progress()
        {
            for (int i = 0; i < Stats.Length; i++) Stats[i] = new TypeStats();
            Recompute();
        }

        /// <summary>Starting kit for a fresh run: one ember in hand and a few drops.</summary>
        public void NewGame()
        {
            Owned[0] = 1;
            InHand[0] = 1;
            Drops = 6;
        }

        // ---------------- levels ----------------
        public int Level(string id) => Levels[GameConfig.NodeById[id].index];
        public int Level(NodeDef n) => Levels[n.index];
        float V(string id) { var n = GameConfig.NodeById[id]; return n.value(Levels[n.index]); }
        public bool Has(string id) => Level(id) > 0;

        public bool IsUnlocked(int type)
        {
            var def = GameConfig.Embers[type];
            return def.unlockNode == null || Has(def.unlockNode);
        }

        public int FusionSlots => (Has("fusion1") ? 1 : 0) + (Has("fusion2") ? 1 : 0) + (Has("fusion3") ? 1 : 0);

        public bool NodeVisible(NodeDef n)
        {
            if (n.tree == TreeKind.Dawn && !DawnFound) return false;
            if (n.parent == null) return true;
            return Level(n.parent) > 0;
        }

        public bool NodeAvailable(NodeDef n)
        {
            if (Levels[n.index] >= n.max) return false;
            if (n.tree == TreeKind.Dawn && !DawnFound) return false;
            if (n.parent != null && Level(n.parent) < n.parentLevel) return false;
            return true;
        }

        public double NodeCost(NodeDef n)
        {
            int L = Levels[n.index];
            if (L >= n.max) return 0;
            return n.tree == TreeKind.Dawn ? n.dropCost[L] : n.cost[L];
        }

        public bool CanBuy(NodeDef n)
        {
            if (!NodeAvailable(n)) return false;
            double c = NodeCost(n);
            switch (n.tree)
            {
                case TreeKind.Constellation: return Points >= c;
                case TreeKind.Relic: return RelicPoints >= c;
                default: return Drops >= c;
            }
        }

        public bool Buy(NodeDef n)
        {
            if (!CanBuy(n)) return false;
            double c = NodeCost(n);
            switch (n.tree)
            {
                case TreeKind.Constellation: Points -= (int)c; break;
                case TreeKind.Relic: RelicPoints -= (int)c; break;
                default: Drops -= c; break;
            }
            Levels[n.index]++;
            Recompute();
            Version++;
            return true;
        }

        // ---------------- fusion ----------------
        public bool CanFuse(int slot, int host, int donor)
        {
            if (slot >= FusionSlots || host == donor) return false;
            if (!IsUnlocked(host) || !IsUnlocked(donor)) return false;
            if (Fusion[slot * 2] >= 0) return false;
            int t = GameConfig.Embers[donor].trait;
            return (ES[host].traits & t) == 0;
        }

        public bool Fuse(int slot, int host, int donor)
        {
            if (!CanFuse(slot, host, donor)) return false;
            Fusion[slot * 2] = host;
            Fusion[slot * 2 + 1] = donor;
            Recompute();
            Version++;
            return true;
        }

        public int FusedCount { get { int c = 0; for (int s = 0; s < 3; s++) if (Fusion[s * 2] >= 0) c++; return c; } }

        // ---------------- prices ----------------
        public double Price(int type)
        {
            var d = GameConfig.Embers[type];
            double n = Owned[type];
            double fused = 1.0;
            for (int s = 0; s < 3; s++) if (Fusion[s * 2] == type) fused *= 1.35;
            return Math.Ceiling(d.basePrice * Math.Pow(1.0 + d.priceGrowth, n) * ES[type].priceMult * fused);
        }

        public double ForgePrice => Math.Round(GameConfig.ForgeBase * Math.Pow(GameConfig.ForgeGrowth, ForgeBought));

        public bool BuyForge()
        {
            double p = ForgePrice;
            if (Drops < p) return false;
            Drops -= p;
            ForgeBought++;
            Points++;
            PointsEarned++;
            Version++;
            return true;
        }

        // ---------------- stat recompute ----------------
        public void Recompute()
        {
            DropMult = V("meltwater") * (Has("harvest") ? V("harvest") : 1f);
            GlobalHeat = (Has("sunrise") ? V("sunrise") : 1f) * (Has("noon") ? 2f : 1f);
            RecallRadius = V("recall_reach");
            RecallCooldown = V("recall_cool");
            DowserFuel = Mathf.RoundToInt(V("dowse"));
            AutoThrowRate = Has("torrent") ? V("torrent") : GameConfig.AutoThrowRate;

            // per-branch values (used both by the native type and by fused traits)
            int emberDmg = (int)V("ember_heat") * GameConfig.Embers[0].baseDmg;
            int pierce = (int)V("ember_pierce");
            int boreW = (int)V("lance_bore");
            int arcDmg = (int)V("arc_heat") * GameConfig.Embers[(int)EK.Arc].baseDmg;
            float zapRate = V("arc_rate");
            int zapCount = (int)V("arc_chain");
            float zapRadius = V("arc_reach");
            int scorch = (int)V("comet_trail");
            float cometSpeed = V("comet_speed");
            int saltDmg = (int)V("brine_salt");
            float saltSpread = V("brine_spread");
            int novaDmg = (int)V("nova_heat") * GameConfig.Embers[(int)EK.Nova].baseDmg;
            float blastR = V("nova_radius");
            float blastCd = V("nova_fuse");
            int sparkCount = (int)V("splinter_count");
            float sparkLife = V("splinter_life");
            int splinterDmg = (int)V("splinter_heat") * GameConfig.Embers[(int)EK.Splinter].baseDmg;

            string[] heat = { "ember_heat", "lance_heat", "arc_heat", "comet_heat", "brine_heat", "nova_heat", "splinter_heat" };
            string[] speed = { "ember_speed", "lance_speed", null, "comet_speed", null, null, null };
            string[] thrift = { "ember_thrift", "lance_thrift", null, "comet_thrift", "brine_thrift", "nova_thrift", "splinter_thrift" };

            for (int t = 0; t < GameConfig.EmberTypes; t++)
            {
                var d = GameConfig.Embers[t];
                var s = new EmberStats();
                s.traits = d.trait;
                for (int f = 0; f < 3; f++)
                    if (Fusion[f * 2] == t) s.traits |= GameConfig.Embers[Fusion[f * 2 + 1]].trait;
                s.dmg = (int)V(heat[t]) * d.baseDmg;
                float spMul = speed[t] != null ? V(speed[t]) : 1f;
                if (t == (int)EK.Comet) spMul = cometSpeed; // comet's "speed" value already includes its 4x
                s.speed = d.speed * spMul;
                if ((s.traits & Traits.Haste) != 0 && t != (int)EK.Comet) s.speed *= 2.2f;
                s.pierce = (s.traits & Traits.Pierce) != 0 ? pierce : 0;
                s.boreWidth = (s.traits & Traits.Bore) != 0 ? boreW : 0;
                s.zapInterval = 1f / zapRate;
                s.zapCount = zapCount;
                s.zapDmg = Math.Max(arcDmg, t == (int)EK.Arc ? arcDmg : Math.Max(1, s.dmg / 2));
                s.zapRadius = zapRadius;
                s.scorch = (s.traits & Traits.Haste) != 0 ? scorch : 0;
                s.saltDmg = saltDmg;
                s.saltSpread = saltSpread;
                s.blastRadius = blastR;
                s.blastDmg = Math.Max(novaDmg, t == (int)EK.Nova ? novaDmg : Math.Max(1, s.dmg / 2));
                s.blastCooldown = blastCd;
                s.sparkCount = sparkCount;
                s.sparkLife = sparkLife;
                s.sparkDmg = Math.Max(1, Math.Max(splinterDmg / 2, t == (int)EK.Splinter ? splinterDmg / 2 : s.dmg / 2));
                s.priceMult = thrift[t] != null ? V(thrift[t]) : 1f;
                ES[t] = s;
            }
            // specials
            ES[(int)EK.Spark] = new EmberStats { dmg = Math.Max(1, splinterDmg / 2), speed = 22f };
            ES[(int)EK.Dowser] = new EmberStats { dmg = 255, speed = GameConfig.DowserSpeed };
            ES[(int)EK.Seeker] = new EmberStats { dmg = Math.Max(3, emberDmg * 2), speed = GameConfig.SeekerSpeed };
        }

        // ---------------- achievements ----------------
        public void Unlock(string id, double time)
        {
            var a = GameConfig.AchById[id];
            if (Achieved[a.index]) return;
            Achieved[a.index] = true;
            AchievedAt[a.index] = time;
            OnAchievement?.Invoke(a);
        }

        public bool Got(string id) => Achieved[GameConfig.AchById[id].index];

        public int AchievedCount { get { int c = 0; foreach (bool b in Achieved) if (b) c++; return c; } }

        public bool AllConstellationMaxed()
        {
            foreach (var n in GameConfig.Nodes)
                if (n.tree == TreeKind.Constellation && Levels[n.index] < n.max) return false;
            return true;
        }

        public bool AllDawnMaxed()
        {
            foreach (var n in GameConfig.Nodes)
                if (n.tree == TreeKind.Dawn && Levels[n.index] < n.max) return false;
            return true;
        }

        public int UnlockedTypes { get { int c = 0; for (int t = 0; t < GameConfig.EmberTypes; t++) if (IsUnlocked(t)) c++; return c; } }
    }
}
