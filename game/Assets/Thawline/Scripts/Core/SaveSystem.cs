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
        /// <summary>Where the camera was looking (zoom 0 when the save doesn't say).</summary>
        public float ViewX, ViewY, ViewZoom;
    }

    /// <summary>
    /// Writes a save a slice at a time, so the autosave never stalls a frame: the header, progress and embers are
    /// written when it starts, then Step() reads the world sixteen rows at a time. Cells that melt in rows it has
    /// already read come back as ice when loaded, which costs a player a few cells at most.
    /// </summary>
    /// <summary>Buffers that one SaveWriter at a time can reuse, so regular autosaves make no garbage.</summary>
    public sealed class SaveBuffers
    {
        internal readonly MemoryStream Ms = new MemoryStream(1 << 18);
        internal readonly List<uint> Runs = new List<uint>(1 << 14);
        internal int[] Cols = new int[0];
    }

    public sealed class SaveWriter
    {
        readonly World world;
        readonly MemoryStream ms;
        readonly BinaryWriter w;
        readonly List<uint> runs;
        readonly int[] cols;
        readonly int byN;
        readonly Progress progress;
        readonly int relics0, shards0, crystals0;
        readonly bool dawn0;
        readonly double completed0;
        int phase, by, count, last, ri;
        long countPos;
        bool cur;      // runs start with "not empty"
        uint run;

        public bool Done => phase == 3;

        /// <summary>
        /// The progress part of the save is taken when the writer starts, the world over the frames after. A relic,
        /// the Dawnstone, a shard or a crystal found in between would be saved as melted but not as found, and could
        /// never be found again; finishing the thaw in between would leave a melted world that never completes.
        /// Those are rare, so a stale save is simply thrown away and started again.
        /// </summary>
        public bool Stale => progress.RelicsFound != relics0 || progress.DawnFound != dawn0 || progress.ShardsCollected != shards0
            || progress.CrystalsCollected != crystals0 || progress.CompletedAt != completed0;

        /// <param name="reuse">buffers to write into instead of new ones; a later writer given the same buffers overwrites this save</param>
        public SaveWriter(uint seed, Simulation sim, float viewX = 0, float viewY = 0, float viewZoom = 0, SaveBuffers reuse = null)
        {
            world = sim.World;
            var p = sim.P;
            progress = p;
            relics0 = p.RelicsFound; shards0 = p.ShardsCollected; crystals0 = p.CrystalsCollected;
            dawn0 = p.DawnFound; completed0 = p.CompletedAt;
            if (reuse != null)
            {
                ms = reuse.Ms;
                ms.Position = 0;
                ms.SetLength(0);
                runs = reuse.Runs;
                runs.Clear();
                if (reuse.Cols.Length < world.BlocksX) reuse.Cols = new int[world.BlocksX];
                cols = reuse.Cols;
            }
            else
            {
                ms = new MemoryStream(1 << 18);
                runs = new List<uint>(1 << 14);
                cols = new int[world.BlocksX];
            }
            w = new BinaryWriter(ms);
            byN = (world.H + World.BlockSize - 1) >> World.BlockShift;
            w.Write(SaveSystem.Magic);
            w.Write(SaveSystem.Version);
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
            w.Write(viewX); w.Write(viewY); w.Write(viewZoom);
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
        }

        /// <summary>
        /// Do up to this many pieces of work: a 16-row band of the world, or 8,192 run lengths. Returns true when the
        /// save is complete.
        /// </summary>
        public bool Step(int pieces)
        {
            for (int n = 0; n < pieces && phase < 3; n++)
            {
                if (phase == 0)
                {
                    if (by < byN) { RunsBand(by++); continue; }
                    runs.Add(run);
                    w.Write(runs.Count);
                    ri = 0;
                    phase = 1;
                }
                else if (phase == 1)
                {
                    // a fragmented late-game world has hundreds of thousands of runs: write them a slice at a time too
                    for (int stop = Math.Min(runs.Count, ri + 8192); ri < stop; ri++) SaveSystem.WriteVar(w, runs[ri]);
                    if (ri < runs.Count) continue;
                    countPos = ms.Position;
                    w.Write(0);
                    phase = 2; by = 0;
                }
                else
                {
                    if (by < byN) { DamageBand(by++); continue; }
                    long end = ms.Position;
                    ms.Position = countPos;
                    w.Write(count);
                    ms.Position = end;
                    w.Flush();
                    phase = 3;
                }
            }
            return phase == 3;
        }

        public byte[] ToArray() => Done ? ms.ToArray() : null;

        /// <summary>The finished save without a copy (valid until its buffers are reused).</summary>
        public ArraySegment<byte> Bytes => Done ? new ArraySegment<byte>(ms.GetBuffer(), 0, (int)ms.Length) : default;

        // Runs of non-empty/empty cells in row order. A 16-cell piece of a row inside a block that is all ice or
        // all water counts whole, so only the blocks along the melt edge are read cell by cell.
        void RunsBand(int band)
        {
            var K = world.K;
            var open = world.BlockOpen;
            int W = world.W, H = world.H, bxN = world.BlocksX;
            const int Shift = World.BlockShift, Bs = World.BlockSize;
            int y0 = band << Shift, y1 = Math.Min(H, y0 + Bs), bh = y1 - y0, brow = band * bxN;
            for (int y = y0; y < y1; y++)
            {
                int row = y * W;
                for (int bx = 0; bx < bxN; bx++)
                {
                    int x0 = bx << Shift, seg = Math.Min(Bs, W - x0);
                    int o = open[brow + bx];
                    if (o == 0 || o == seg * bh)
                    {
                        bool empty = o != 0;
                        if (empty == cur) run += (uint)seg;
                        else { runs.Add(run); cur = empty; run = (uint)seg; }
                        continue;
                    }
                    for (int i = row + x0, stop = i + seg; i < stop; i++)
                    {
                        bool empty = (K[i] & Cell.KindMask) == 0;
                        if (empty == cur) { run++; continue; }
                        runs.Add(run); cur = empty; run = 1;
                    }
                }
            }
        }

        // Damaged cells, in index order, read only from blocks that have taken damage.
        void DamageBand(int band)
        {
            var K = world.K;
            var Hp = world.Hp;
            var hurt = world.BlockHurt;
            var maxHp = World.MaxHpTable;
            int W = world.W, H = world.H, bxN = world.BlocksX;
            const int Shift = World.BlockShift, Bs = World.BlockSize;
            int nc = 0, brow = band * bxN;
            for (int bx = 0; bx < bxN; bx++) if (hurt[brow + bx]) cols[nc++] = bx;
            if (nc == 0) return;
            for (int y = band << Shift, y1 = Math.Min(H, y + Bs); y < y1; y++)
            {
                int row = y * W;
                for (int c = 0; c < nc; c++)
                {
                    int x0 = cols[c] << Shift;
                    for (int i = row + x0, stop = i + Math.Min(Bs, W - x0); i < stop; i++)
                    {
                        int max = maxHp[K[i] & Cell.KindMask];
                        if (max == 0 || Hp[i] >= max) continue;
                        SaveSystem.WriteVar(w, (uint)(i - last));
                        w.Write(Hp[i]);
                        last = i;
                        count++;
                    }
                }
            }
        }
    }

    /// <summary>Compact binary save. The world is regenerated from its seed; only melted cells (RLE) and damaged HP are stored.</summary>
    public static class SaveSystem
    {
        internal const uint Magic = 0x57414854; // "THAW"
        /// <summary>4 added the camera. 3 still loads.</summary>
        internal const int Version = 4;

        internal static void WriteVar(BinaryWriter w, uint v)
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

        /// <summary>The whole save in one go (quitting, pausing, tools).</summary>
        public static byte[] Serialize(uint seed, Simulation sim, float viewX = 0, float viewY = 0, float viewZoom = 0)
        {
            var sw = new SaveWriter(seed, sim, viewX, viewY, viewZoom);
            sw.Step(int.MaxValue);
            return sw.ToArray();
        }

        public static SaveData Parse(byte[] data)
        {
            using var ms = new MemoryStream(data);
            using var r = new BinaryReader(ms);
            if (r.ReadUInt32() != Magic) throw new InvalidDataException("not a Thawline save");
            int version = r.ReadInt32();
            if (version < 3 || version > Version) throw new InvalidDataException("unsupported save version " + version);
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
            if (version >= 4) { sd.ViewX = r.ReadSingle(); sd.ViewY = r.ReadSingle(); sd.ViewZoom = r.ReadSingle(); }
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
