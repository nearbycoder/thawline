using System;
using System.Collections.Generic;
using System.Text;

namespace Thawline
{
    /// <summary>
    /// A simple autopilot that plays through the same API a player uses. Used headless to check pacing and
    /// balance, and in the attract mode behind the title screen.
    /// </summary>
    public sealed class Bot
    {
        readonly Simulation sim;
        readonly Progress P;
        readonly World w;
        readonly Rng rng;
        readonly int[] recent = new int[512];
        int recentCount, recentHead;
        double lastMeltSeen;
        double income;                    // smoothed drops per second
        float actT, recallT, streamT;
        public float Aggression = 1f;     // throws per action
        public bool UseUpgrades = true;
        public bool UseHeatwave = true;
        /// <summary>Headless runs clear the event buffer; in the live game the renderer owns it.</summary>
        public bool ClearEvents = true;
        int evRead;
        public readonly StringBuilder Report = new StringBuilder();
        readonly HashSet<string> milestones = new HashSet<string>();
        double lastProgressLog, lastDetail;
        /// <summary>Log a detailed line every minute of the opening (balance work).</summary>
        public bool DetailLog;

        public Bot(Simulation sim, ulong seed)
        {
            this.sim = sim;
            P = sim.P;
            w = sim.World;
            rng = new Rng(seed);
            sim.OnRelic += r => Mark($"relic {P.RelicsFound} ({GameConfig.RelicNames[w.RelicAt(r)]}, {w.RelicNames[r]})");
            sim.OnDawn += () => Mark("DAWNSTONE");
            sim.OnComplete += () => Mark("COMPLETE");
            sim.OnFinale += () => Mark($"finale ({sim.IceLeft} cells left)");
        }

        void Mark(string what)
        {
            Report.AppendLine($"{Fmt(P.PlayTime)}  {what}  | {w.Progress * 100:0.00}% melted, {sim.OwnedInWorld} embers, drops {P.Drops:0}, +{sim.DropRate:0}/s, pts {P.Points}/{P.PointsEarned}");
        }

        /// <summary>The owner cleared the event buffer.</summary>
        public void EventsCleared() => evRead = 0;

        public static string Fmt(double s)
        {
            int t = (int)s;
            return $"{t / 3600}:{t / 60 % 60:00}:{t % 60:00}";
        }

        /// <summary>Called every sim step after Step(); reads events then acts a few times per second.</summary>
        public void AfterStep(float dt)
        {
            var ev = sim.Events;
            for (int i = ClearEvents ? 0 : evRead; i < ev.Count; i++)
            {
                var e = ev.Buf[i];
                if (e.type != FxType.Melt) continue;
                if ((rng.NextU() & 3) != 0) continue;
                recent[recentHead] = (int)e.y * w.W + (int)e.x;
                recentHead = (recentHead + 1) % recent.Length;
                if (recentCount < recent.Length) recentCount++;
                lastMeltSeen = P.PlayTime;
            }
            if (ClearEvents) ev.Clear(); else evRead = ev.Count;

            actT += dt; recallT += dt; streamT += dt;
            MeasureTypes(dt);
            if (actT < 0.25f) return;
            actT = 0;

            Milestones();
            income = income * 0.96 + sim.DropRate * 0.04;
            if (UseUpgrades) BuyUpgrades();
            ThrowEmbers();
            if (recallT > 3f) { recallT = 0; RecallIdle(); }
            UseSpecials();
            if (UseHeatwave && P.Has("heatwave")) sim.TriggerHeatwave();
        }

        void Milestones()
        {
            double pct = w.Progress * 100;
            double[] marks = { 0.1, 0.5, 1, 2, 5, 10, 20, 30, 40, 50, 60, 70, 80, 90, 95, 99, 99.9 };
            foreach (double m in marks)
            {
                string key = "pct" + m;
                if (pct >= m && milestones.Add(key)) Mark($"{m}%");
            }
            for (int t = 1; t < GameConfig.EmberTypes; t++)
                if (P.IsUnlocked(t) && milestones.Add("type" + t)) Mark("unlocked " + GameConfig.Embers[t].name);
            if (P.PointsEarned >= 1 && milestones.Add("pt1")) Mark("first shard");
            if (DetailLog && P.PlayTime < 1500 && P.PlayTime - lastDetail >= 60)
            {
                lastDetail = P.PlayTime;
                int idle = 0, live = 0;
                for (int i = 0; i < sim.Count; i++) if (sim.Embers[i].kind < GameConfig.EmberTypes) { live++; if ((sim.Embers[i].flags & 1) != 0) idle++; }
                var lv = new StringBuilder();
                foreach (var n in GameConfig.Nodes) if (n.tree == TreeKind.Constellation && P.Levels[n.index] > 0) lv.Append(n.id).Append('=').Append(P.Levels[n.index]).Append(' ');
                Report.AppendLine($"   {Fmt(P.PlayTime)} owned [{string.Join(",", P.Owned)}] live {live} idle {idle} rate {sim.DropRate:0}/s {w.Progress * 100:0.00}% | {lv}");
            }
            if (P.PlayTime - lastProgressLog >= 600)
            {
                lastProgressLog = P.PlayTime;
                Mark("tick");
            }
        }

        // Throw where the action is: next to something that melted recently. When the melting has gone quiet
        // (late game, scattered leftovers), look for open water beside remaining ice like a player scanning the map.
        int PickOpen()
        {
            bool stale = recentCount == 0 || P.PlayTime - lastMeltSeen > 4.0;
            bool scout = w.Progress > 0.85 && rng.NextF() < 0.3f;
            if (!stale && !scout)
            {
                for (int tries = 0; tries < 16; tries++)
                {
                    int k = rng.Range(0, Math.Min(recentCount, 96));
                    int idx = recent[(recentHead - 1 - k + recent.Length * 4) % recent.Length];
                    if (w.K[idx] == 0) return idx;
                }
            }
            sim.FieldWanted = true;
            int f = sim.FindIceFrontier(rng);
            if (f >= 0) return f;
            if (recentCount > 0)
            {
                int idx = recent[(recentHead - 1 + recent.Length) % recent.Length];
                if (w.K[idx] == 0) return idx;
            }
            return w.Idx(w.Cx, w.Cy);
        }

        // Like a player reading the stats panel: track how much damage each type actually deals
        // per ember per second, and buy whichever type gives the most damage per drop.
        readonly double[] lastDamage = new double[GameConfig.EmberTypes];
        readonly double[] dpsPerEmber = new double[GameConfig.EmberTypes];
        double measureT;

        void MeasureTypes(float dt)
        {
            measureT += dt;
            if (measureT < 15) return;
            for (int t = 0; t < GameConfig.EmberTypes; t++)
            {
                double d = P.Stats[t].damage - lastDamage[t];
                lastDamage[t] = P.Stats[t].damage;
                if (P.Owned[t] < 2) continue;
                double v = d / measureT / P.Owned[t];
                dpsPerEmber[t] = dpsPerEmber[t] <= 0 ? v : dpsPerEmber[t] * 0.6 + v * 0.4;
            }
            measureT = 0;
        }

        int BestType()
        {
            double bestMeasured = 0;
            for (int t = 0; t < GameConfig.EmberTypes; t++) bestMeasured = Math.Max(bestMeasured, dpsPerEmber[t]);
            int best = -1; double bestScore = 0;
            for (int t = 0; t < GameConfig.EmberTypes; t++)
            {
                if (!P.IsUnlocked(t)) continue;
                // untested types get an optimistic estimate so they get tried
                double v = P.Owned[t] >= 2 && dpsPerEmber[t] > 0 ? dpsPerEmber[t] : Math.Max(1.0, bestMeasured * 3.0);
                double score = v / P.Price(t);
                if (P.InHand[t] > 0) score *= 1e9;
                if (score > bestScore) { bestScore = score; best = t; }
            }
            return best;
        }

        void ThrowEmbers()
        {
            int budget = (int)Math.Max(1, 4 * Aggression);
            if (P.Has("autothrow")) budget += (int)(P.AutoThrowRate * 0.25f * Aggression);
            for (int n = 0; n < budget; n++)
            {
                int t = BestType();
                if (t < 0) return;
                if (P.InHand[t] == 0 && P.Drops < P.Price(t)) return;
                int c = PickOpen();
                double x = c % w.W + 0.5, y = c / w.W + 0.5;
                double a = rng.NextD() * Math.PI * 2;
                if (sim.Throw(t, x, y, Math.Cos(a), Math.Sin(a)) != null) return;
            }
            // late game: pour surplus into the forge
            if (P.Drops > P.ForgePrice * 4 && UpgradeWanted()) P.BuyForge();
        }

        bool UpgradeWanted()
        {
            foreach (var n in GameConfig.Nodes)
                if (n.tree == TreeKind.Constellation && P.NodeAvailable(n)) return true;
            return false;
        }

        void RecallIdle()
        {
            if (!P.Has("recall") || sim.RecallCd > 0 || P.Has("autorecall")) return;
            // find an idle ember cluster
            for (int tries = 0; tries < 12 && sim.Count > 0; tries++)
            {
                int i = rng.Range(0, sim.Count);
                var e = sim.Embers[i];
                if (e.kind >= GameConfig.EmberTypes || (e.flags & 1) == 0) continue;
                sim.Recall(e.x, e.y);
                return;
            }
        }

        void UseSpecials()
        {
            if (P.Dowsers > 0)
            {
                int r = -1; double bd = double.MaxValue; int bestCell = -1;
                for (int k = 0; k < 24; k++)
                {
                    int c = PickOpen();
                    int rr = sim.NearestHiddenRelic(c % w.W, c / w.W);
                    if (rr < 0) break;
                    int rc = w.Relics[rr];
                    double dx = rc % w.W - c % w.W, dy = rc / w.W - c / w.W, d = dx * dx + dy * dy;
                    if (d < bd) { bd = d; r = rr; bestCell = c; }
                }
                if (r >= 0 && bestCell >= 0) sim.Throw((int)EK.Dowser, bestCell % w.W + 0.5, bestCell / w.W + 0.5, 1, 0);
                else if (r < 0) P.Dowsers = 0; // nothing left to find
            }
            if (P.Seekers > 0 && (!P.DawnFound || P.Has("shepherd")))
            {
                int c = PickOpen();
                int dc = w.DawnCell;
                double dx = dc % w.W - c % w.W, dy = dc / w.W - c / w.W;
                sim.Throw((int)EK.Seeker, c % w.W + 0.5, c / w.W + 0.5, dx, dy);
            }
            if (P.DawnFound && P.Has("shepherd"))
            {
                int c = PickOpen();
                sim.HasAim = true; sim.AimX = c % w.W; sim.AimY = c / w.W;
            }
        }

        // ------------------------------------------------------------------
        readonly string[] relicOrder = { "autothrow", "autorecall", "fusion1", "heatwave", "sight", "fusion2", "torrent", "fusion3" };

        void BuyUpgrades()
        {
            // relic tree
            foreach (var id in relicOrder)
            {
                var n = GameConfig.NodeById[id];
                if (P.CanBuy(n)) P.Buy(n);
            }
            // fusions
            for (int s = 0; s < P.FusionSlots; s++)
            {
                if (P.Fusion[s * 2] >= 0) continue;
                int[][] plan = { new[] { 0, 5 }, new[] { 3, 5 }, new[] { 1, 2 }, new[] { 0, 2 }, new[] { 2, 5 }, new[] { 5, 0 } };
                foreach (var pr in plan)
                    if (P.CanFuse(s, pr[0], pr[1])) { P.Fuse(s, pr[0], pr[1]); break; }
            }
            // dawn tree: cheapest first, keep half the drops for embers
            if (P.DawnFound)
            {
                NodeDef cheapest = null;
                foreach (var n in GameConfig.Nodes)
                    if (n.tree == TreeKind.Dawn && P.NodeAvailable(n) && (cheapest == null || P.NodeCost(n) < P.NodeCost(cheapest))) cheapest = n;
                if (cheapest != null && P.Drops > P.NodeCost(cheapest) * 1.5) P.Buy(cheapest);
            }
            // constellation
            for (int guard = 0; guard < 8 && P.Points > 0; guard++)
            {
                NodeDef best = null; double bestP = -1;
                int totalOwned = 0;
                for (int t = 0; t < GameConfig.EmberTypes; t++) totalOwned += P.Owned[t];
                foreach (var n in GameConfig.Nodes)
                {
                    if (n.tree != TreeKind.Constellation || !P.NodeAvailable(n)) continue;
                    double pr = Priority(n, totalOwned);
                    if (pr > bestP) { bestP = pr; best = n; }
                }
                if (best == null) break;
                if (!P.CanBuy(best)) break; // save up for it
                P.Buy(best);
            }
        }

        double Priority(NodeDef n, int totalOwned)
        {
            double cost = P.NodeCost(n);
            if (n.id.EndsWith("_unlock"))
            {
                // like a player: a new type is exciting, but only worth it once a few can be bought soon
                double price = GameConfig.Embers[n.branch].basePrice;
                return price <= Math.Max(30, income) * 45 ? 100 - cost * 4 : 8 - cost;
            }
            if (n.branch == 7)
            {
                switch (n.id)
                {
                    case "recall": return 70;
                    case "wayfind": return P.Level(n) == 0 ? 62 : 36 - cost;
                    case "meltwater": return 40 - cost * 2;
                    case "dowse": return 30 - cost * 2;
                    default: return 15 - cost;
                }
            }
            // weigh each branch by the share of melting its type actually does (like reading the stats panel)
            int t = n.branch;
            double totalDmg = 0;
            for (int k = 0; k < GameConfig.EmberTypes; k++) totalDmg += P.Stats[k].damage;
            double share = totalDmg > 0 ? (P.Stats[t].damage + 1.0) / (totalDmg + 1.0)
                : totalOwned == 0 ? 0.3 : (P.Owned[t] + 1.0) / (totalOwned + 1.0);
            double baseP = n.id.EndsWith("_heat") ? 80 - 5 * P.Level(n) : n.id.EndsWith("_thrift") ? 22 : n.id.EndsWith("_speed") ? 45 : 50;
            return baseP * (0.25 + share) - cost * 3;
        }
    }
}
