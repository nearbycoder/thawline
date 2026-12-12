using System;
using System.Collections.Generic;

namespace Thawline
{
    public struct Ember
    {
        public double x, y;       // position in cells
        public double vx, vy;     // unit direction
        public float px, py;      // position at the start of the last step (for interpolation)
        public byte kind;         // EK
        public byte owner;        // type credited for stats (sparks credit their parent)
        public byte pierceLeft;
        public byte flags;        // 1 = idle
        public float zapT, blastT, splitT, idleT, life, pulseT;
        public int fuel;
        public int lastCell;
        public int target;        // dowser: relic slot
        public int stuckBounces;  // rimestone-only bounces since last melt (Pinned)
    }

    public enum FxType : byte { Melt, Hit, Zap, Blast, Split, Pickup, Throw, Recall, Dowse, Fizzle, Relic, Dawn, Heatwave, Pulse }

    public struct FxEvent
    {
        public FxType type;
        public byte kind;
        public float x, y, x2, y2;
        public int a;
    }

    /// <summary>A patch of ice left over late in the game (for the last-ice radar).</summary>
    public struct IceCluster
    {
        public float x, y;     // centre in cells
        public int cells;      // ice cells left in the patch
    }

    public sealed class SimEvents
    {
        public readonly FxEvent[] Buf = new FxEvent[6144];
        public int Count;
        public int Melts;
        public readonly int[] Hits = new int[10];
        public readonly int[] MeltsByTier = new int[26];
        public bool Enabled = true;

        public void Add(FxType t, float x, float y, byte kind = 0, float x2 = 0, float y2 = 0, int a = 0)
        {
            if (!Enabled || Count >= Buf.Length) return;
            Buf[Count++] = new FxEvent { type = t, x = x, y = y, kind = kind, x2 = x2, y2 = y2, a = a };
        }

        public void Clear()
        {
            Count = 0; Melts = 0;
            Array.Clear(Hits, 0, Hits.Length);
            Array.Clear(MeltsByTier, 0, MeltsByTier.Length);
        }
    }

    /// <summary>Fixed-step simulation of embers melting the world. No rendering dependencies.</summary>
    public sealed class Simulation
    {
        public readonly World World;
        public readonly Progress P;
        public readonly Rng Rng;
        public readonly SimEvents Events = new SimEvents();

        public Ember[] Embers = new Ember[4096];
        public int Count;
        public readonly int[] InWorld = new int[10];

        struct Salt { public int idx; public float t; public float life; public int dmg; public byte owner; }
        Salt[] salts = new Salt[1024];
        int saltCount;

        public double Time;
        public float HeatwaveLeft, HeatwaveCd;
        public float RecallCd;
        public float MeltRate, DropRate;
        int meltAcc; double dropAcc; float rateT;
        float checkT;
        public bool HasAim;
        public double AimX, AimY;
        public readonly List<string> Log = new List<string>();

        const double Eps = 1e-6;
        readonly byte[] K;
        readonly int W;

        public event Action<int> OnRelic;
        public event Action OnDawn;
        public event Action OnComplete;
        /// <summary>The last specks of ice started melting on their own.</summary>
        public event Action OnFinale;

        public Simulation(World world, Progress progress, ulong seed)
        {
            World = world;
            P = progress;
            Rng = new Rng(seed);
            K = world.K;
            W = world.W;
        }

        public float Heat => P.GlobalHeat * (HeatwaveLeft > 0 ? GameConfig.HeatwaveMult : 1f);
        public int Sparks => InWorld[(int)EK.Spark];
        public int OwnedInWorld { get { int c = 0; for (int i = 0; i < GameConfig.EmberTypes; i++) c += InWorld[i]; return c; } }

        // =====================================================================
        public void Step(float dt)
        {
            Time += dt;
            P.PlayTime += dt;
            if (HeatwaveLeft > 0) HeatwaveLeft -= dt;
            if (HeatwaveCd > 0) HeatwaveCd -= dt;
            if (RecallCd > 0) RecallCd -= dt;

            float heat = Heat;
            // sparks may be spawned while iterating: make sure the array never resizes mid-loop
            int need = Count + GameConfig.MaxSparks + 64;
            if (Embers.Length < need) Array.Resize(ref Embers, Math.Max(need, Embers.Length * 2));
            autoRecall = P.Has("autorecall");
            gravityOn = P.Has("gravity") && InWorld[(int)EK.Seeker] > 0;
            unending = P.Has("unending");
            flareOn = P.Has("flare");
            driftOn = P.Has("wayfind");
            if (driftOn) { var wn = GameConfig.NodeById["wayfind"]; driftAfter = wn.value(P.Levels[wn.index]); }
            fieldT += dt;
            if (fieldT >= 1f && (driftOn || World.Progress > 0.9 || FieldWanted))
            {
                fieldT = 0;
                RebuildIceField();
            }
            for (int i = Count - 1; i >= 0; i--)
            {
                if (!UpdateEmber(i, dt, heat)) Remove(i);
            }
            UpdateSalt(dt, heat);

            rateT += dt;
            if (rateT >= 1f)
            {
                MeltRate = meltAcc / rateT;
                DropRate = (float)(dropAcc / rateT);
                if (MeltRate > P.BestMeltPerSec) P.BestMeltPerSec = MeltRate;
                meltAcc = 0; dropAcc = 0; rateT = 0;
            }
            checkT += dt;
            if (checkT >= 0.5f) { checkT = 0; CheckAchievements(); CheckFinale(); }
            if (FinaleActive) StepFinale(dt);
        }

        // =====================================================================
        // Throwing / recall / abilities
        public bool CanAfford(int type) => P.InHand[type] > 0 || P.Drops >= P.Price(type);

        public int FindOpenCell(double x, double y, int radius)
        {
            int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
            if (World.InBounds(cx, cy) && K[cy * W + cx] == 0) return cy * W + cx;
            int best = -1; double bd = double.MaxValue;
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int nx = cx + dx, ny = cy + dy;
                    if (!World.InBounds(nx, ny) || K[ny * W + nx] != 0) continue;
                    double ex = nx + 0.5 - x, ey = ny + 0.5 - y, d = ex * ex + ey * ey;
                    if (d < bd) { bd = d; best = ny * W + nx; }
                }
            return best;
        }

        /// <summary>Throw an ember (or a dowser/seeker). Returns null on success or a reason on failure.</summary>
        public string Throw(int kind, double x, double y, double dx, double dy, bool allowBuy = true)
        {
            int cell = FindOpenCell(x, y, 4);
            if (cell < 0) return "Throw into open water";
            double sx = x, sy = y;
            int ccx = cell % W, ccy = cell / W;
            if ((int)Math.Floor(sx) != ccx || (int)Math.Floor(sy) != ccy) { sx = ccx + 0.5; sy = ccy + 0.5; }

            if (kind < GameConfig.EmberTypes)
            {
                if (!P.IsUnlocked(kind)) return "Locked";
                if (P.InHand[kind] > 0) P.InHand[kind]--;
                else
                {
                    if (!allowBuy) return "None in hand";
                    double price = P.Price(kind);
                    if (P.Drops < price) return "Not enough drops";
                    P.Drops -= price;
                    P.Owned[kind]++;
                    P.Version++;
                }
                P.Stats[kind].thrown++;
                P.TotalThrown++;
            }
            else if (kind == (int)EK.Dowser)
            {
                if (P.Dowsers <= 0) return "No dowsers";
                P.Dowsers--; P.Version++;
                P.Stats[(int)EK.Dowser].thrown++;
                P.Unlock("first_dowser", P.PlayTime);
            }
            else if (kind == (int)EK.Seeker)
            {
                if (P.Seekers <= 0) return "No Dawnseekers";
                P.Seekers--; P.Version++;
                P.Stats[(int)EK.Seeker].thrown++;
            }
            else return "Invalid";

            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6)
            {
                double a = Rng.NextD() * Math.PI * 2;
                dx = Math.Cos(a); dy = Math.Sin(a);
            }
            else { dx /= len; dy /= len; }

            var e = new Ember
            {
                x = sx, y = sy, vx = dx, vy = dy, px = (float)sx, py = (float)sy,
                kind = (byte)kind, owner = (byte)kind, lastCell = cell, target = -1,
                zapT = Rng.NextF() * 0.5f,
            };
            if (kind < GameConfig.EmberTypes)
            {
                var st = P.ES[kind];
                e.pierceLeft = (byte)Math.Min(255, st.pierce);
                if (GameConfig.Embers[kind].axisLocked) SnapAxis(ref e);
                else AvoidAxis(ref e);
            }
            else if (kind == (int)EK.Dowser)
            {
                e.fuel = P.DowserFuel;
                e.target = NearestRelic(sx, sy);
                if (e.target >= 0)
                {
                    int rc = World.Relics[e.target];
                    double tx = rc % W + 0.5 - sx, ty = rc / W + 0.5 - sy, tl = Math.Sqrt(tx * tx + ty * ty);
                    if (tl > 1e-6) { e.vx = tx / tl; e.vy = ty / tl; }
                    Events.Add(FxType.Dowse, (float)sx, (float)sy, 0, (float)(sx + e.vx * 60), (float)(sy + e.vy * 60));
                }
                e.life = 30f;
            }
            else if (kind == (int)EK.Seeker)
            {
                e.fuel = GameConfig.SeekerFuel;
            }
            Add(e);
            Events.Add(FxType.Throw, (float)sx, (float)sy, (byte)kind);
            if (!P.Got("first_throw")) P.Unlock("first_throw", P.PlayTime);
            return null;
        }

        void SnapAxis(ref Ember e)
        {
            if (Math.Abs(e.vx) >= Math.Abs(e.vy)) { e.vx = Math.Sign(e.vx == 0 ? 1 : e.vx); e.vy = 0; }
            else { e.vy = Math.Sign(e.vy); e.vx = 0; }
        }

        static void AvoidAxis(ref Ember e)
        {
            // never perfectly axis-aligned (prevents endless ping-pong)
            const double m = 0.06;
            if (Math.Abs(e.vx) < m) { e.vx = e.vx < 0 ? -m : m; Normalize(ref e); }
            if (Math.Abs(e.vy) < m) { e.vy = e.vy < 0 ? -m : m; Normalize(ref e); }
        }

        static void Normalize(ref Ember e)
        {
            double l = Math.Sqrt(e.vx * e.vx + e.vy * e.vy);
            if (l > 1e-9) { e.vx /= l; e.vy /= l; }
        }

        public int Recall(double x, double y, int onlyType = -1, bool ignoreCooldown = false)
        {
            if (!P.Has("recall")) return 0;
            if (!ignoreCooldown && RecallCd > 0) return 0;
            double r2 = P.RecallRadius * P.RecallRadius;
            int n = 0;
            for (int i = Count - 1; i >= 0; i--)
            {
                ref var e = ref Embers[i];
                if (e.kind >= GameConfig.EmberTypes) continue;
                if (onlyType >= 0 && e.kind != onlyType) continue;
                double dx = e.x - x, dy = e.y - y;
                if (dx * dx + dy * dy > r2) continue;
                Events.Add(FxType.Recall, (float)e.x, (float)e.y, e.kind, (float)x, (float)y);
                P.InHand[e.kind]++;
                P.Stats[e.kind].recalled++;
                Remove(i);
                n++;
            }
            if (n > 0)
            {
                RecallCd = P.RecallCooldown;
                P.Recalled += n;
                P.Version++;
            }
            return n;
        }

        public bool TriggerHeatwave()
        {
            if (!P.Has("heatwave") || HeatwaveCd > 0) return false;
            HeatwaveLeft = GameConfig.HeatwaveDuration;
            HeatwaveCd = GameConfig.HeatwaveCooldown;
            Events.Add(FxType.Heatwave, 0, 0);
            P.Unlock("heatwave", P.PlayTime);
            return true;
        }

        int NearestRelic(double x, double y)
        {
            int best = -1; double bd = double.MaxValue;
            for (int r = 0; r < World.Relics.Count; r++)
            {
                if (P.RelicTaken[r]) continue;
                int c = World.Relics[r];
                double dx = c % W - x, dy = c / W - y, d = dx * dx + dy * dy;
                if (d < bd) { bd = d; best = r; }
            }
            return best;
        }

        public int NearestHiddenRelic(double x, double y) => NearestRelic(x, y);

        // =====================================================================
        void Add(in Ember e)
        {
            if (Count == Embers.Length) Array.Resize(ref Embers, Embers.Length * 2);
            Embers[Count++] = e;
            InWorld[e.kind]++;
        }

        void Remove(int i)
        {
            InWorld[Embers[i].kind]--;
            Embers[i] = Embers[--Count];
        }

        /// <summary>Restore an ember from a save (bypasses the economy).</summary>
        public void Restore(in Ember e) => Add(e);

        // =====================================================================
        bool UpdateEmber(int i, float dt, float heat)
        {
            ref var e = ref Embers[i];
            e.px = (float)e.x; e.py = (float)e.y;
            int kind = e.kind;

            if (kind == (int)EK.Dowser) return UpdateDowser(ref e, dt);

            if (kind == (int)EK.Spark)
            {
                e.life -= dt;
                if (e.life <= 0) return false;
            }
            else if (kind == (int)EK.Seeker)
            {
                SteerSeeker(ref e, dt);
                if (flareOn)
                {
                    e.pulseT -= dt;
                    if (e.pulseT <= 0)
                    {
                        e.pulseT = GameConfig.NodeById["flare"].value(P.Level("flare"));
                        Blast(ref e, (int)e.x, (int)e.y, 6.5f, (int)(4 * heat), (int)EK.Seeker);
                        Events.Add(FxType.Pulse, (float)e.x, (float)e.y, 0, 6.5f);
                    }
                }
            }
            else if (kind < GameConfig.EmberTypes && gravityOn)
            {
                SteerToSeekers(ref e, dt);
            }
            else if (kind < GameConfig.EmberTypes && driftOn && e.idleT > driftAfter && iceDist != null)
            {
                // drift toward the nearest ice, with a short free wander every third stretch so walls can't trap it
                if (((int)((e.idleT - driftAfter) / 6f)) % 3 != 2) DriftToIce(ref e, dt);
            }

            var st = P.ES[kind];
            bool alive = Move(ref e, st, dt * st.speed, heat);
            if (!alive) return false;

            if ((st.traits & Traits.Zap) != 0)
            {
                e.zapT -= dt;
                if (e.zapT <= 0)
                {
                    e.zapT += st.zapInterval;
                    if (e.zapT < 0) e.zapT = st.zapInterval;
                    Zap(ref e, st, heat);
                }
            }
            if (e.blastT > 0) e.blastT -= dt;
            if (e.splitT > 0) e.splitT -= dt;

            if (kind < GameConfig.EmberTypes)
            {
                e.idleT += dt;
                bool idle = e.idleT > GameConfig.IdleSeconds;
                e.flags = (byte)(idle ? (e.flags | 1) : (e.flags & ~1));
                if (idle && autoRecall)
                {
                    P.InHand[kind]++;
                    P.Stats[kind].recalled++;
                    P.Recalled++;
                    P.Version++;
                    Events.Add(FxType.Recall, (float)e.x, (float)e.y, (byte)kind, (float)e.x, (float)e.y);
                    return false;
                }
                if (kind == (int)EK.Lance && e.stuckBounces > 40 && e.idleT > 8f) P.Unlock("pinned", P.PlayTime);
            }
            else if (kind == (int)EK.Seeker)
            {
                if (e.fuel <= 0 && !unending)
                {
                    Events.Add(FxType.Fizzle, (float)e.x, (float)e.y, (byte)kind);
                    return false;
                }
            }
            return true;
        }

        // cached per step
        bool autoRecall, gravityOn, unending, flareOn, driftOn;
        float driftAfter = 5f;

        // =====================================================================
        // Ice field: BFS distance (in 16-cell blocks) from every block that still holds ice. Rebuilt about once a
        // second; drifting embers follow it downhill, the bot and the last-ice radar read the block lists.
        ushort[] iceDist;
        int[] bfsQ;
        float fieldT = 999f;
        /// <summary>Set by the UI or the bot when they want the field even without Wayfinding.</summary>
        public bool FieldWanted;
        /// <summary>Blocks holding ice that also touch open water (rebuilt with the field).</summary>
        public readonly List<int> FrontierBlocks = new List<int>();
        /// <summary>Patches of leftover ice, largest first (only once the world is over 95% melted).</summary>
        public readonly List<IceCluster> IceClusters = new List<IceCluster>();
        public long IceLeft => World.TotalDestructible - World.Destroyed;

        void RebuildIceField()
        {
            int bx = World.BlocksX, n = bx * bx;
            if (iceDist == null) { iceDist = new ushort[n]; bfsQ = new int[n]; }
            var ice = World.BlockIce;
            var open = World.BlockOpen;
            int head = 0, tail = 0;
            FrontierBlocks.Clear();
            for (int b = 0; b < n; b++)
            {
                if (ice[b] > 0)
                {
                    iceDist[b] = 0;
                    bfsQ[tail++] = b;
                    if (open[b] > 0) FrontierBlocks.Add(b);
                }
                else iceDist[b] = ushort.MaxValue;
            }
            int iceBlocks = tail;
            while (head < tail)
            {
                int b = bfsQ[head++];
                int x = b % bx, y = b / bx;
                ushort nd = (ushort)(iceDist[b] + 1);
                if (x > 0 && iceDist[b - 1] > nd) { iceDist[b - 1] = nd; bfsQ[tail++] = b - 1; }
                if (x < bx - 1 && iceDist[b + 1] > nd) { iceDist[b + 1] = nd; bfsQ[tail++] = b + 1; }
                if (y > 0 && iceDist[b - bx] > nd) { iceDist[b - bx] = nd; bfsQ[tail++] = b - bx; }
                if (y < bx - 1 && iceDist[b + bx] > nd) { iceDist[b + bx] = nd; bfsQ[tail++] = b + bx; }
            }
            if (World.Progress > 0.95) BuildClusters(iceBlocks);
            else IceClusters.Clear();
        }

        // connected patches of ice blocks (8-neighbourhood); reuses the BFS queue's head (the ice blocks)
        byte[] clusterMark;
        void BuildClusters(int iceBlocks)
        {
            int bx = World.BlocksX, n = bx * bx;
            if (clusterMark == null) clusterMark = new byte[n];
            Array.Clear(clusterMark, 0, n);
            IceClusters.Clear();
            var ice = World.BlockIce;
            var stack = new Stack<int>();
            for (int k = 0; k < iceBlocks; k++)
            {
                int b0 = bfsQ[k];
                if (clusterMark[b0] != 0) continue;
                clusterMark[b0] = 1;
                stack.Push(b0);
                double sx = 0, sy = 0; int cells = 0;
                while (stack.Count > 0)
                {
                    int b = stack.Pop();
                    int x = b % bx, y = b / bx, c = ice[b];
                    cells += c;
                    sx += (x + 0.5) * World.BlockSize * c; sy += (y + 0.5) * World.BlockSize * c;
                    for (int oy = -1; oy <= 1; oy++)
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            int nx = x + ox, ny = y + oy;
                            if ((uint)nx >= (uint)bx || (uint)ny >= (uint)bx) continue;
                            int nb = ny * bx + nx;
                            if (clusterMark[nb] != 0 || ice[nb] <= 0) continue;
                            clusterMark[nb] = 1;
                            stack.Push(nb);
                        }
                }
                if (cells > 0) IceClusters.Add(new IceCluster { x = (float)(sx / cells), y = (float)(sy / cells), cells = cells });
            }
            IceClusters.Sort((a, b) => b.cells.CompareTo(a.cells));
        }

        void DriftToIce(ref Ember e, float dt)
        {
            int bx = World.BlocksX;
            int x = (int)e.x >> World.BlockShift, y = (int)e.y >> World.BlockShift;
            int d = iceDist[y * bx + x];
            if (d == 0 || d == ushort.MaxValue) return;
            // downhill gradient over the 8 neighbours
            double gx = 0, gy = 0;
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                {
                    if (ox == 0 && oy == 0) continue;
                    int nx = x + ox, ny = y + oy;
                    if ((uint)nx >= (uint)bx || (uint)ny >= (uint)bx) continue;
                    int nd = iceDist[ny * bx + nx];
                    if (nd == ushort.MaxValue) continue;
                    double wgt = (d - nd) * ((ox != 0 && oy != 0) ? 0.7071 : 1.0);
                    gx += wgt * ox; gy += wgt * oy;
                }
            double l = Math.Sqrt(gx * gx + gy * gy);
            if (l < 1e-6) return;
            Rotate(ref e, gx / l, gy / l, 1.8 * dt);
            if (e.kind == (int)EK.Lance) SnapAxis(ref e);
        }

        /// <summary>An open cell right beside remaining ice, or -1. Used by the bot and by hints.</summary>
        public int FindIceFrontier(Rng r)
        {
            if (FrontierBlocks.Count == 0) { FieldWanted = true; return -1; }
            int bs = World.BlockSize;
            for (int tries = 0; tries < 6; tries++)
            {
                int b = FrontierBlocks[r.Range(0, FrontierBlocks.Count)];
                int x0 = (b % World.BlocksX) * bs, y0 = (b / World.BlocksX) * bs;
                int start = r.Range(0, bs * bs);
                for (int k = 0; k < bs * bs; k++)
                {
                    int o = (start + k) % (bs * bs);
                    int x = x0 + o % bs, y = y0 + o / bs;
                    if (x < 1 || y < 1 || x >= W - 1 || y >= World.H - 1) continue;
                    int c = y * W + x;
                    if (K[c] != 0) continue;
                    if (Cell.IsDestructible(K[c - 1] & Cell.KindMask) || Cell.IsDestructible(K[c + 1] & Cell.KindMask)
                        || Cell.IsDestructible(K[c - W] & Cell.KindMask) || Cell.IsDestructible(K[c + W] & Cell.KindMask))
                        return c;
                }
            }
            return -1;
        }

        void SteerSeeker(ref Ember e, float dt)
        {
            double tx, ty;
            bool has = false;
            if (!P.DawnFound && World.DawnCell >= 0)
            {
                tx = World.DawnCell % W + 0.5; ty = World.DawnCell / W + 0.5; has = true;
            }
            else if (P.Has("shepherd") && HasAim)
            {
                tx = AimX; ty = AimY; has = true;
            }
            else { tx = ty = 0; }
            if (!has) return;
            double dx = tx - e.x, dy = ty - e.y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 1e-3) return;
            double turn = (0.35 + 70.0 / Math.Max(8.0, d)) * dt;
            if (P.DawnFound) turn = 4.0 * dt;
            Rotate(ref e, dx / d, dy / d, turn);
        }

        void SteerToSeekers(ref Ember e, float dt)
        {
            double best = 260 * 260; double bx = 0, by = 0; bool found = false;
            for (int j = 0; j < Count; j++)
            {
                if (Embers[j].kind != (int)EK.Seeker) continue;
                double dx = Embers[j].x - e.x, dy = Embers[j].y - e.y, d = dx * dx + dy * dy;
                if (d < best) { best = d; bx = dx; by = dy; found = true; }
            }
            if (!found) return;
            double l = Math.Sqrt(best);
            if (l < 4) return;
            Rotate(ref e, bx / l, by / l, 1.6 * dt);
        }

        static void Rotate(ref Ember e, double tx, double ty, double maxTurn)
        {
            double cross = e.vx * ty - e.vy * tx;
            double dot = e.vx * tx + e.vy * ty;
            double ang = Math.Atan2(cross, dot);
            if (ang > maxTurn) ang = maxTurn; else if (ang < -maxTurn) ang = -maxTurn;
            double c = Math.Cos(ang), s = Math.Sin(ang);
            double nx = e.vx * c - e.vy * s, ny = e.vx * s + e.vy * c;
            e.vx = nx; e.vy = ny;
        }

        // =====================================================================
        /// <summary>Grid-walk movement with reflection. Returns false if the ember should be removed.</summary>
        bool Move(ref Ember e, in EmberStats st, double dist, float heat)
        {
            bool locked = e.kind == (int)EK.Lance;
            int iter = 0;
            while (dist > 1e-9 && iter++ < 48)
            {
                int cx = (int)Math.Floor(e.x), cy = (int)Math.Floor(e.y);
                double tx = e.vx > 0 ? (cx + 1 - e.x) / e.vx : e.vx < 0 ? (e.x - cx) / -e.vx : double.MaxValue;
                double ty = e.vy > 0 ? (cy + 1 - e.y) / e.vy : e.vy < 0 ? (e.y - cy) / -e.vy : double.MaxValue;
                double t = tx < ty ? tx : ty;
                if (t >= dist)
                {
                    e.x += e.vx * dist; e.y += e.vy * dist;
                    break;
                }
                if (t < 0) t = 0;
                e.x += e.vx * t; e.y += e.vy * t;
                dist -= t;
                bool crossX = tx <= ty;
                int sx = e.vx > 0 ? 1 : -1, sy = e.vy > 0 ? 1 : -1;
                int nx = crossX ? cx + sx : cx;
                int ny = crossX ? cy : cy + sy;
                int ni = ny * W + nx;
                if ((K[ni] & Cell.KindMask) == 0)
                {
                    Enter(ref e, crossX, nx, ny, sx, sy, st, heat);
                    continue;
                }
                bool broke = Hit(ref e, st, ni, nx, ny, crossX, heat);
                if (broke && e.pierceLeft > 0)
                {
                    e.pierceLeft--;
                    Enter(ref e, crossX, nx, ny, sx, sy, st, heat);
                    continue;
                }
                // reflect and stay inside the current cell
                if (crossX) { e.vx = -e.vx; e.x = e.vx > 0 ? cx + Eps : cx + 1 - Eps; }
                else { e.vy = -e.vy; e.y = e.vy > 0 ? cy + Eps : cy + 1 - Eps; }
                e.pierceLeft = (byte)Math.Min(255, st.pierce);
                if (!locked)
                {
                    double j = (Rng.NextD() * 2 - 1) * (GameConfig.BounceJitterDeg * Math.PI / 180.0);
                    double c = Math.Cos(j), s = Math.Sin(j);
                    double vx = e.vx * c - e.vy * s, vy = e.vx * s + e.vy * c;
                    e.vx = vx; e.vy = vy;
                    AvoidAxis(ref e);
                }
                if (e.kind == (int)EK.Seeker)
                {
                    e.fuel--;
                    if (e.fuel <= 0 && !unending) return true; // handled by caller
                }
            }
            return true;
        }

        void Enter(ref Ember e, bool crossX, int nx, int ny, int sx, int sy, in EmberStats st, float heat)
        {
            if (crossX) e.x = sx > 0 ? nx + Eps : nx + 1 - Eps;
            else e.y = sy > 0 ? ny + Eps : ny + 1 - Eps;
            int cell = ny * W + nx;
            e.lastCell = cell;
            if (st.scorch > 0)
            {
                int d = (int)(st.scorch * heat);
                if (d < 1) d = 1;
                ScorchCell(ref e, cell - 1, d); ScorchCell(ref e, cell + 1, d);
                ScorchCell(ref e, cell - W, d); ScorchCell(ref e, cell + W, d);
            }
        }

        void ScorchCell(ref Ember e, int c, int dmg)
        {
            int k = K[c] & Cell.KindMask;
            if (k == 0 || !Cell.IsDestructible(k)) return;
            if (DamageCell(c, dmg, e.owner) > 0) e.idleT = 0;
        }

        bool Hit(ref Ember e, in EmberStats st, int ni, int nx, int ny, bool crossX, float heat)
        {
            int kind = K[ni] & Cell.KindMask;
            if (kind == Cell.Rime || kind == Cell.Void)
            {
                e.stuckBounces++;
                Events.Hits[e.kind]++;
                return false;
            }
            int dmg = (int)(st.dmg * heat);
            if (dmg < 1) dmg = 1;
            bool wasSalted = (K[ni] & Cell.Salted) != 0;
            int dealt = DamageCell(ni, dmg, e.owner, out bool destroyed);
            if (dealt > 0) { e.idleT = 0; e.stuckBounces = 0; }
            Events.Hits[e.kind]++;
            if (Events.Count < 2000 && (Rng.NextU() & 7) == 0)
                Events.Add(FxType.Hit, (float)(crossX ? nx + (e.vx > 0 ? 0 : 1) : e.x), (float)(crossX ? e.y : ny + (e.vy > 0 ? 0 : 1)), e.kind);

            int traits = st.traits;
            if ((traits & Traits.Bore) != 0 && st.boreWidth > 1)
            {
                int half = (st.boreWidth - 1) / 2;
                for (int k = 1; k <= half; k++)
                {
                    if (crossX) { BoreCell(ref e, nx, ny + k, dmg); BoreCell(ref e, nx, ny - k, dmg); }
                    else { BoreCell(ref e, nx + k, ny, dmg); BoreCell(ref e, nx - k, ny, dmg); }
                }
            }
            if ((traits & Traits.Blast) != 0 && e.blastT <= 0)
            {
                e.blastT = st.blastCooldown;
                Blast(ref e, nx, ny, st.blastRadius, (int)Math.Max(1, st.blastDmg * heat), e.owner);
            }
            if ((traits & Traits.Salt) != 0 && !destroyed && !wasSalted)
                AddSalt(ni, (int)Math.Max(1, st.saltDmg * heat), e.owner);
            if ((traits & Traits.Split) != 0 && e.splitT <= 0 && e.kind != (int)EK.Spark)
            {
                e.splitT = 0.3f;
                SpawnSparks(ref e, st);
            }
            return destroyed;
        }

        void BoreCell(ref Ember e, int x, int y, int dmg)
        {
            if (!World.InBounds(x, y)) return;
            int c = y * W + x;
            int k = K[c] & Cell.KindMask;
            if (k == 0 || !Cell.IsDestructible(k)) return;
            DamageCell(c, dmg, e.owner);
        }

        void Blast(ref Ember e, int cx, int cy, float radius, int dmg, int owner)
        {
            int r = (int)Math.Ceiling(radius);
            float r2 = radius * radius;
            int hits = 0;
            for (int dy = -r; dy <= r; dy++)
            {
                int y = cy + dy;
                if ((uint)y >= (uint)World.H) continue;
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > r2) continue;
                    int x = cx + dx;
                    if ((uint)x >= (uint)W) continue;
                    int c = y * W + x;
                    int k = K[c] & Cell.KindMask;
                    if (k == 0 || !Cell.IsDestructible(k)) continue;
                    if (DamageCell(c, dmg, owner) > 0) hits++;
                }
            }
            if (hits > 0) e.idleT = 0;
            Events.Add(FxType.Blast, cx + 0.5f, cy + 0.5f, e.kind, radius);
        }

        void Zap(ref Ember e, in EmberStats st, float heat)
        {
            int ex = (int)e.x, ey = (int)e.y;
            int r = (int)st.zapRadius;
            float r2 = st.zapRadius * st.zapRadius;
            int dmg = (int)Math.Max(1, st.zapDmg * heat);
            int bolts = 0;
            for (int attempt = 0; attempt < 28 && bolts < st.zapCount; attempt++)
            {
                int dx = Rng.Range(-r, r + 1), dy = Rng.Range(-r, r + 1);
                if (dx * dx + dy * dy > r2) continue;
                int x = ex + dx, y = ey + dy;
                if (!World.InBounds(x, y)) continue;
                int c = y * W + x;
                byte kb = K[c];
                int k = kb & Cell.KindMask;
                if (k == 0 || (kb & Cell.Revealed) == 0 || !Cell.IsDestructible(k)) continue;
                DamageCell(c, dmg, e.owner);
                bolts++;
                Events.Add(FxType.Zap, (float)e.x, (float)e.y, e.kind, x + 0.5f, y + 0.5f);
            }
            if (bolts > 0) e.idleT = 0;
        }

        void SpawnSparks(ref Ember e, in EmberStats st)
        {
            int n = st.sparkCount;
            if (InWorld[(int)EK.Spark] + n > GameConfig.MaxSparks) return;
            for (int k = 0; k < n; k++)
            {
                double a = Rng.NextD() * Math.PI * 2;
                var s = new Ember
                {
                    x = e.x, y = e.y, vx = Math.Cos(a), vy = Math.Sin(a), px = (float)e.x, py = (float)e.y,
                    kind = (byte)EK.Spark, owner = e.owner, life = st.sparkLife * (0.7f + 0.6f * Rng.NextF()), lastCell = e.lastCell,
                };
                Add(s);
            }
            Events.Add(FxType.Split, (float)e.x, (float)e.y, e.kind);
        }

        bool UpdateDowser(ref Ember e, float dt)
        {
            e.life -= dt;
            if (e.life <= 0) { Events.Add(FxType.Fizzle, (float)e.x, (float)e.y, e.kind); return false; }
            double dist = GameConfig.DowserSpeed * dt;
            double stepLen = 0.45;
            while (dist > 0)
            {
                double s = Math.Min(stepLen, dist);
                dist -= s;
                e.x += e.vx * s; e.y += e.vy * s;
                int cx = (int)Math.Floor(e.x), cy = (int)Math.Floor(e.y);
                if (!World.InBounds(cx, cy)) return false;
                int c = cy * W + cx;
                if (c == e.lastCell) continue;
                e.lastCell = c;
                int k = K[c] & Cell.KindMask;
                if (k == Cell.Void) { Events.Add(FxType.Fizzle, (float)e.x, (float)e.y, e.kind); return false; }
                if (k == 0 || k == Cell.Rime) continue;
                bool relicHit = k == Cell.Relic;
                DamageCell(c, 255, (int)EK.Dowser);
                if (relicHit) { Events.Add(FxType.Fizzle, (float)e.x, (float)e.y, e.kind); return false; }
                e.fuel--;
                if (e.fuel <= 0) { Events.Add(FxType.Fizzle, (float)e.x, (float)e.y, e.kind); return false; }
            }
            // re-aim at the target if it is still hidden (keeps it on course after drift)
            if (e.target >= 0 && !P.RelicTaken[e.target])
            {
                int rc = World.Relics[e.target];
                double tx = rc % W + 0.5 - e.x, ty = rc / W + 0.5 - e.y, tl = Math.Sqrt(tx * tx + ty * ty);
                if (tl > 1e-3) { e.vx = tx / tl; e.vy = ty / tl; }
            }
            return true;
        }

        // =====================================================================
        // Salt
        void AddSalt(int idx, int dmg, int owner)
        {
            if (saltCount >= GameConfig.MaxSalted) return;
            if ((K[idx] & Cell.Salted) != 0) return;
            if (saltCount == salts.Length) Array.Resize(ref salts, salts.Length * 2);
            K[idx] |= Cell.Salted;
            salts[saltCount++] = new Salt { idx = idx, t = GameConfig.SaltTick, life = GameConfig.SaltLife, dmg = dmg, owner = (byte)owner };
            World.MarkDirty(idx % W, idx / W);
        }

        void UpdateSalt(float dt, float heat)
        {
            float spread = P.ES[(int)EK.Brine].saltSpread;
            for (int i = saltCount - 1; i >= 0; i--)
            {
                ref var s = ref salts[i];
                int idx = s.idx;
                if ((K[idx] & Cell.KindMask) == 0) { salts[i] = salts[--saltCount]; continue; }
                s.t -= dt;
                if (s.t > 0) continue;
                s.t += GameConfig.SaltTick;
                s.life -= GameConfig.SaltTick;
                int dealt = DamageCell(idx, s.dmg, s.owner, out bool destroyed);
                if (destroyed)
                {
                    int dmg = s.dmg; byte owner = s.owner;
                    salts[i] = salts[--saltCount];
                    TrySpread(idx - 1, dmg, owner, spread); TrySpread(idx + 1, dmg, owner, spread);
                    TrySpread(idx - W, dmg, owner, spread); TrySpread(idx + W, dmg, owner, spread);
                    continue;
                }
                if (s.life <= 0)
                {
                    K[idx] = (byte)(K[idx] & ~Cell.Salted);
                    World.MarkDirty(idx % W, idx / W);
                    salts[i] = salts[--saltCount];
                }
            }
        }

        void TrySpread(int idx, int dmg, byte owner, float chance)
        {
            int k = K[idx] & Cell.KindMask;
            if (k == 0 || !Cell.IsTier(k)) return;
            if (Rng.NextF() < chance) AddSalt(idx, dmg, owner);
        }

        public int SaltCount => saltCount;

        // =====================================================================
        int DamageCell(int c, int dmg, int owner) => DamageCell(c, dmg, owner, out _);

        int DamageCell(int c, int dmg, int owner, out bool destroyed)
        {
            bool salted = (K[c] & Cell.Salted) != 0;
            int dealt = World.Damage(c, dmg, out destroyed, out int kind);
            if (dealt <= 0) return 0;
            double drops = dealt * P.DropMult;
            P.Drops += drops;
            P.DropsEarned += drops;
            dropAcc += drops;
            var ts = P.Stats[owner];
            ts.damage += dealt;
            ts.drops += drops;
            if (destroyed)
            {
                ts.cells++;
                meltAcc++;
                Events.Melts++;
                Events.MeltsByTier[kind]++;
                if (Events.Count < 4000) Events.Add(FxType.Melt, c % W + 0.5f, c / W + 0.5f, (byte)kind);
                if (kind == Cell.TierMax) P.Unlock("black_ice", P.PlayTime);
                if (Cell.IsSpecial(kind)) OnSpecial(kind, c);
                if (World.Destroyed >= World.TotalDestructible && P.CompletedAt < 0)
                {
                    P.CompletedAt = P.PlayTime;
                    P.Unlock("melt_all", P.PlayTime);
                    OnComplete?.Invoke();
                }
            }
            return dealt;
        }

        void OnSpecial(int kind, int c)
        {
            float x = c % W + 0.5f, y = c / W + 0.5f;
            switch (kind)
            {
                case Cell.Shard:
                    P.Points++; P.PointsEarned++; P.ShardsCollected++; P.Version++;
                    Events.Add(FxType.Pickup, x, y, (byte)kind);
                    break;
                case Cell.Crystal:
                    P.Dowsers++; P.CrystalsCollected++; P.Version++;
                    Events.Add(FxType.Pickup, x, y, (byte)kind);
                    break;
                case Cell.Relic:
                {
                    int r = RelicAt(c);
                    if (r < 0 || P.RelicTaken[r]) break;
                    P.RelicTaken[r] = true;
                    P.RelicsFound++;
                    P.RelicPoints++;
                    P.Seekers++;
                    P.Version++;
                    int rc = World.Relics[r];
                    // lift the whole relic block out of the ice
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int j = rc + dy * W + dx;
                            if ((K[j] & Cell.KindMask) == Cell.Relic) DamageCell(j, 255, (int)EK.Dowser);
                        }
                    Events.Add(FxType.Relic, rc % W + 0.5f, rc / W + 0.5f, (byte)r);
                    P.Unlock("first_relic", P.PlayTime);
                    if (P.RelicsFound >= World.Relics.Count) P.Unlock("all_relics", P.PlayTime);
                    OnRelic?.Invoke(r);
                    break;
                }
                case Cell.Dawn:
                {
                    if (P.DawnFound) break;
                    P.DawnFound = true;
                    P.DawnFoundAt = P.PlayTime;
                    P.Seekers += 3;
                    P.Version++;
                    int dc = World.DawnCell;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int j = dc + dy * W + dx;
                            if ((K[j] & Cell.KindMask) == Cell.Dawn) DamageCell(j, 255, (int)EK.Seeker);
                        }
                    Events.Add(FxType.Dawn, dc % W + 0.5f, dc / W + 0.5f);
                    P.Unlock("dawn", P.PlayTime);
                    P.Recompute();
                    OnDawn?.Invoke();
                    break;
                }
            }
        }

        int RelicAt(int c)
        {
            int x = c % W, y = c / W;
            for (int r = 0; r < World.Relics.Count; r++)
            {
                int rc = World.Relics[r];
                if (Math.Abs(rc % W - x) <= 1 && Math.Abs(rc / W - y) <= 1) return r;
            }
            return -1;
        }

        // =====================================================================
        // Finale: once only a few hundred specks are left (usually wedged in tiny pockets of the mural), the sun
        // wakes and melts them over a few seconds, from the rim inward, instead of making the player hunt pixels.
        public bool FinaleActive;
        List<int> finaleCells;
        int finaleNext;
        float finaleRate, finaleAcc;

        public long FinaleThreshold => Math.Max(200, World.TotalDestructible / 20000);

        void CheckFinale()
        {
            if (FinaleActive || P.CompletedAt >= 0) return;
            long left = IceLeft;
            if (left <= 0)
            {
                // Completion fires when the last cell melts. A save can still hold a melted world that never marked
                // itself complete (an autosave from before this was guarded against): finish it now.
                P.CompletedAt = P.PlayTime;
                P.Unlock("melt_all", P.PlayTime);
                OnComplete?.Invoke();
                return;
            }
            if (left > FinaleThreshold) return;
            FinaleActive = true;
            finaleCells = new List<int>((int)left);
            int bx = World.BlocksX, bs = World.BlockSize;
            for (int b = 0; b < World.BlockIce.Length; b++)
            {
                if (World.BlockIce[b] <= 0) continue;
                int x0 = (b % bx) * bs, y0 = (b / bx) * bs;
                for (int y = y0; y < Math.Min(World.H, y0 + bs); y++)
                    for (int x = x0; x < Math.Min(W, x0 + bs); x++)
                        if (Cell.IsDestructible(K[y * W + x] & Cell.KindMask)) finaleCells.Add(y * W + x);
            }
            int cx = World.Cx, cy = World.Cy;
            finaleCells.Sort((a, b) =>
            {
                long da = (long)(a % W - cx) * (a % W - cx) + (long)(a / W - cy) * (a / W - cy);
                long db = (long)(b % W - cx) * (b % W - cx) + (long)(b / W - cy) * (b / W - cy);
                return db.CompareTo(da);
            });
            finaleNext = 0;
            finaleRate = Math.Max(40f, finaleCells.Count / 4f);
            finaleAcc = 0;
            OnFinale?.Invoke();
        }

        void StepFinale(float dt)
        {
            if (finaleCells == null) return;
            finaleAcc += dt * finaleRate;
            while (finaleAcc >= 1f && finaleNext < finaleCells.Count)
            {
                finaleAcc -= 1f;
                int c = finaleCells[finaleNext++];
                if (Cell.IsDestructible(K[c] & Cell.KindMask)) DamageCell(c, 255, (int)EK.Seeker);
            }
            if (finaleNext >= finaleCells.Count) { finaleCells = null; FinaleActive = P.CompletedAt < 0 && IceLeft > 0; }
        }

        // =====================================================================
        void CheckAchievements()
        {
            double t = P.PlayTime;
            long d = World.Destroyed;
            if (d >= 1000) P.Unlock("melt_1k", t);
            if (d >= 10000) P.Unlock("melt_10k", t);
            if (d >= 100000) P.Unlock("melt_100k", t);
            if (d >= 1000000) P.Unlock("melt_1m", t);
            if (d >= 5000000) P.Unlock("melt_5m", t);
            int owned = OwnedInWorld;
            if (owned >= 100) P.Unlock("embers_100", t);
            if (owned >= 1000) P.Unlock("embers_1000", t);
            if (P.ShardsCollected >= 10) P.Unlock("shards_10", t);
            if (World.TotalShards > 0 && P.ShardsCollected >= World.TotalShards) P.Unlock("shards_all", t);
            if (P.UnlockedTypes >= GameConfig.EmberTypes) P.Unlock("all_types", t);
            if (P.FusedCount >= 1) P.Unlock("first_fusion", t);
            if (P.FusedCount >= 3) P.Unlock("all_fusions", t);
            if (MeltRate >= 1000) P.Unlock("chain", t);
            if (P.Drops >= 1e6) P.Unlock("rich", t);
            if (P.ForgeBought >= 5) P.Unlock("forge5", t);
            if (P.Recalled >= 100) P.Unlock("recall_100", t);
            bool anyUpgrade = false;
            foreach (var n in GameConfig.Nodes) if (n.tree == TreeKind.Constellation && P.Levels[n.index] > 0) { anyUpgrade = true; break; }
            if (anyUpgrade) P.Unlock("first_upgrade", t);
            if (P.AllConstellationMaxed()) P.Unlock("all_upgrades", t);
            if (P.DawnFound && P.AllDawnMaxed()) P.Unlock("all_dawn", t);
        }
    }
}
