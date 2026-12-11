using System;
using System.Collections.Generic;
using System.IO;

namespace Thawline
{
    /// <summary>Parsed save: everything needed to restore a run on top of a freshly generated world.</summary>
    public sealed class SaveData
    {
        public uint Seed;
        public int WorldSize;
        public Progress Progress;
        public double Time;
        public float HeatwaveLeft, HeatwaveCd, RecallCd;
        public List<Ember> Embers = new List<Ember>();
        public List<int> EmptyRuns = new List<int>();
        public List<int> DamagedIdx = new List<int>();
        public List<byte> DamagedHp = new List<byte>();
    }

    /// <summary>Compact binary save. The world is regenerated from its seed; only melted cells (RLE) and damaged HP are stored.</summary>
    public static class SaveSystem
    {
        const uint Magic = 0x57414854; // "THAW"
        const int Version = 3;

        static void WriteVar(BinaryWriter w, uint v)
        {
            while (v >= 0x80) { w.Write((byte)(v | 0x80)); v >>= 7; }
            w.Write((byte)v);
        }

        static uint ReadVar(BinaryReader r)
        {
            uint v = 0; int shift = 0;
            while (true)
            {
                byte b = r.ReadByte();
                v |= (uint)(b & 0x7F) << shift;
                if ((b & 0x80) == 0) return v;
                shift += 7;
            }
        }

        public static byte[] Serialize(uint seed, Simulation sim)
        {
            var world = sim.World;
            var p = sim.P;
            using var ms = new MemoryStream(1 << 20);
            using var w = new BinaryWriter(ms);
            w.Write(Magic);
            w.Write(Version);
            w.Write(seed);
            w.Write(world.W);

            // progress
            w.Write(p.Drops); w.Write(p.DropsEarned); w.Write(p.Points); w.Write(p.PointsEarned);
            w.Write(p.RelicPoints); w.Write(p.RelicsFound); w.Write(p.Dowsers); w.Write(p.Seekers);
            w.Write(p.DawnFound); w.Write(p.DawnFoundAt); w.Write(p.PlayTime); w.Write(p.ForgeBought);
            w.Write(p.ShardsCollected); w.Write(p.CrystalsCollected); w.Write(p.Recalled); w.Write(p.CompletedAt);
            w.Write(p.BestMeltPerSec); w.Write(p.TotalThrown);
            w.Write(GameConfig.EmberTypes);
            for (int i = 0; i < GameConfig.EmberTypes; i++) { w.Write(p.Owned[i]); w.Write(p.InHand[i]); }
            w.Write(GameConfig.Nodes.Count);
            foreach (var n in GameConfig.Nodes) { w.Write(n.id); w.Write(p.Levels[n.index]); }
            for (int i = 0; i < 6; i++) w.Write(p.Fusion[i]);
            w.Write(GameConfig.Achievements.Count);
            foreach (var a in GameConfig.Achievements) { w.Write(a.id); w.Write(p.Achieved[a.index]); w.Write(p.AchievedAt[a.index]); }
            w.Write(p.Stats.Length);
            foreach (var s in p.Stats) { w.Write(s.thrown); w.Write(s.cells); w.Write(s.damage); w.Write(s.recalled); w.Write(s.drops); }
            w.Write(p.RelicTaken.Length);
            foreach (bool b in p.RelicTaken) w.Write(b);

            // sim
            w.Write(sim.Time); w.Write(sim.HeatwaveLeft); w.Write(sim.HeatwaveCd); w.Write(sim.RecallCd);
            int keep = 0;
            for (int i = 0; i < sim.Count; i++) if (sim.Embers[i].kind != (byte)EK.Spark && sim.Embers[i].kind != (byte)EK.Dowser) keep++;
            w.Write(keep);
            for (int i = 0; i < sim.Count; i++)
            {
                ref var e = ref sim.Embers[i];
                if (e.kind == (byte)EK.Spark || e.kind == (byte)EK.Dowser) continue;
                w.Write((float)e.x); w.Write((float)e.y); w.Write((float)e.vx); w.Write((float)e.vy);
                w.Write(e.kind); w.Write(e.owner); w.Write(e.fuel); w.Write(e.idleT);
            }

            // world: runs of non-empty/empty
            var K = world.K;
            bool cur = false; // runs start with "not empty"
            uint run = 0;
            var runs = new List<uint>(1 << 16);
            for (int i = 0; i < K.Length; i++)
            {
                bool empty = (K[i] & Cell.KindMask) == 0;
                if (empty == cur) { run++; continue; }
                runs.Add(run); cur = empty; run = 1;
            }
            runs.Add(run);
            w.Write(runs.Count);
            foreach (uint r in runs) WriteVar(w, r);

            // damaged cells
            var Hp = world.Hp;
            int count = 0;
            long countPos = ms.Position;
            w.Write(0);
            int last = 0;
            for (int i = 0; i < K.Length; i++)
            {
                int k = K[i] & Cell.KindMask;
                if (k == 0 || !Cell.IsDestructible(k)) continue;
                int max = World.MaxHpOf(k);
                if (Hp[i] >= max) continue;
                WriteVar(w, (uint)(i - last));
                w.Write(Hp[i]);
                last = i;
                count++;
            }
            long end = ms.Position;
            ms.Position = countPos;
            w.Write(count);
            ms.Position = end;
            w.Flush();
            return ms.ToArray();
        }

        public static SaveData Parse(byte[] data)
        {
            using var ms = new MemoryStream(data);
            using var r = new BinaryReader(ms);
            if (r.ReadUInt32() != Magic) throw new InvalidDataException("not a Thawline save");
            int version = r.ReadInt32();
            if (version != Version) throw new InvalidDataException("unsupported save version " + version);
            var sd = new SaveData { Seed = r.ReadUInt32(), WorldSize = r.ReadInt32() };
            var p = sd.Progress = new Progress();
            p.Drops = r.ReadDouble(); p.DropsEarned = r.ReadDouble(); p.Points = r.ReadInt32(); p.PointsEarned = r.ReadInt32();
            p.RelicPoints = r.ReadInt32(); p.RelicsFound = r.ReadInt32(); p.Dowsers = r.ReadInt32(); p.Seekers = r.ReadInt32();
            p.DawnFound = r.ReadBoolean(); p.DawnFoundAt = r.ReadDouble(); p.PlayTime = r.ReadDouble(); p.ForgeBought = r.ReadInt32();
            p.ShardsCollected = r.ReadInt32(); p.CrystalsCollected = r.ReadInt32(); p.Recalled = r.ReadInt64(); p.CompletedAt = r.ReadDouble();
            p.BestMeltPerSec = r.ReadSingle(); p.TotalThrown = r.ReadInt64();
            int types = r.ReadInt32();
            for (int i = 0; i < types; i++)
            {
                int o = r.ReadInt32(), h = r.ReadInt32();
                if (i < GameConfig.EmberTypes) { p.Owned[i] = o; p.InHand[i] = h; }
            }
            int nodes = r.ReadInt32();
            for (int i = 0; i < nodes; i++)
            {
                string id = r.ReadString(); int lvl = r.ReadInt32();
                if (GameConfig.NodeById.TryGetValue(id, out var n)) p.Levels[n.index] = Math.Min(lvl, n.max);
            }
            for (int i = 0; i < 6; i++) p.Fusion[i] = r.ReadInt32();
            int achs = r.ReadInt32();
            for (int i = 0; i < achs; i++)
            {
                string id = r.ReadString(); bool got = r.ReadBoolean(); double at = r.ReadDouble();
                if (GameConfig.AchById.TryGetValue(id, out var a)) { p.Achieved[a.index] = got; p.AchievedAt[a.index] = at; }
            }
            int stats = r.ReadInt32();
            for (int i = 0; i < stats; i++)
            {
                var s = i < p.Stats.Length ? p.Stats[i] : new TypeStats();
                s.thrown = r.ReadInt64(); s.cells = r.ReadInt64(); s.damage = r.ReadInt64(); s.recalled = r.ReadInt64(); s.drops = r.ReadDouble();
            }
            int relics = r.ReadInt32();
            for (int i = 0; i < relics; i++) { bool b = r.ReadBoolean(); if (i < p.RelicTaken.Length) p.RelicTaken[i] = b; }
            p.Recompute();

            sd.Time = r.ReadDouble(); sd.HeatwaveLeft = r.ReadSingle(); sd.HeatwaveCd = r.ReadSingle(); sd.RecallCd = r.ReadSingle();
            int ne = r.ReadInt32();
            for (int i = 0; i < ne; i++)
            {
                var e = new Ember
                {
                    x = r.ReadSingle(), y = r.ReadSingle(), vx = r.ReadSingle(), vy = r.ReadSingle(),
                    kind = r.ReadByte(), owner = r.ReadByte(), fuel = r.ReadInt32(), idleT = r.ReadSingle(), target = -1,
                };
                e.px = (float)e.x; e.py = (float)e.y;
                sd.Embers.Add(e);
            }
            int nr = r.ReadInt32();
            for (int i = 0; i < nr; i++) sd.EmptyRuns.Add((int)ReadVar(r));
            int nd = r.ReadInt32();
            int last = 0;
            for (int i = 0; i < nd; i++)
            {
                last += (int)ReadVar(r);
                sd.DamagedIdx.Add(last);
                sd.DamagedHp.Add(r.ReadByte());
            }
            return sd;
        }

        /// <summary>Apply saved melt state to a freshly generated world.</summary>
        public static void ApplyWorld(SaveData sd, World w)
        {
            var K = w.K; var Hp = w.Hp;
            int i = 0;
            bool empty = false;
            long destroyed = 0;
            foreach (int run in sd.EmptyRuns)
            {
                int end = Math.Min(K.Length, i + run);
                if (empty)
                {
                    for (int j = i; j < end; j++)
                    {
                        int k = K[j] & Cell.KindMask;
                        if (k == 0) continue;
                        if (Cell.IsDestructible(k)) destroyed++;
                        K[j] = 0; Hp[j] = 0;
                    }
                }
                i = end;
                empty = !empty;
            }
            for (int d = 0; d < sd.DamagedIdx.Count; d++)
            {
                int j = sd.DamagedIdx[d];
                if ((uint)j >= (uint)K.Length) continue;
                int k = K[j] & Cell.KindMask;
                if (k == 0) continue;
                Hp[j] = (byte)Math.Max(1, Math.Min(sd.DamagedHp[d], World.MaxHpOf(k)));
            }
            w.Destroyed = destroyed;
            w.RebuildReveal();
            w.RebuildBlocks();
            w.MarkAllDirty();
        }

        public static void ApplySim(SaveData sd, Simulation sim)
        {
            sim.Time = sd.Time;
            sim.HeatwaveLeft = sd.HeatwaveLeft;
            sim.HeatwaveCd = sd.HeatwaveCd;
            sim.RecallCd = sd.RecallCd;
            foreach (var e0 in sd.Embers)
            {
                var e = e0;
                int cx = (int)Math.Floor(e.x), cy = (int)Math.Floor(e.y);
                if (!sim.World.InBounds(cx, cy)) continue;
                if (sim.World.K[cy * sim.World.W + cx] != 0)
                {
                    int c = sim.FindOpenCell(e.x, e.y, 6);
                    if (c < 0) { if (e.kind < GameConfig.EmberTypes) sim.P.InHand[e.kind]++; continue; }
                    e.x = c % sim.World.W + 0.5; e.y = c / sim.World.W + 0.5;
                }
                if (e.kind < GameConfig.EmberTypes) e.pierceLeft = (byte)Math.Min(255, sim.P.ES[e.kind].pierce);
                double l = Math.Sqrt(e.vx * e.vx + e.vy * e.vy);
                if (l < 1e-6) { e.vx = 0.6; e.vy = 0.8; } else { e.vx /= l; e.vy /= l; }
                e.px = (float)e.x; e.py = (float)e.y;
                sim.Restore(e);
            }
        }
    }
}
