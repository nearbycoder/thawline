using System;
using System.Collections.Generic;

namespace Thawline
{
    public struct RelicAnchor
    {
        public int x, y;
        public string name;
    }

    /// <summary>Deterministic world generation. Runs as a stepped enumerator so a loading screen can animate.</summary>
    public static class WorldGen
    {
        public const int Coarse = 8;

        public static World Generate(int size, float radius, uint seed, byte[] mural, int muralSize, IList<RelicAnchor> anchors)
        {
            World w = null;
            foreach (var _ in Steps(size, radius, seed, mural, muralSize, anchors, r => w = r)) { }
            return w;
        }

        /// <param name="finish">rebuild the reveal flags and block counts at the end; a caller that applies a save
        /// next can skip it, because applying the save rebuilds them anyway</param>
        public static IEnumerable<float> Steps(int size, float radius, uint seed, byte[] mural, int muralSize,
            IList<RelicAnchor> anchors, Action<World> done, bool finish = true)
        {
            var w = new World(size, radius);
            var K = w.K;
            int W = size, H = size;
            float cx = w.Cx + 0.5f, cy = w.Cy + 0.5f;

            // ---- coarse noise grids ----
            int gw = W / Coarse + 2;
            var tierNoise = new float[gw * gw];
            var ridge = new float[gw * gw];
            for (int gy = 0; gy < gw; gy++)
                for (int gx = 0; gx < gw; gx++)
                {
                    float px = gx * Coarse, py = gy * Coarse;
                    tierNoise[gy * gw + gx] = Hash.Fbm(px, py, 340f, 4, seed + 11u) - 0.5f;
                    float r = Hash.Fbm(px + 913f, py - 377f, 260f, 3, seed + 29u);
                    ridge[gy * gw + gx] = 1f - Math.Abs(r - 0.5f) * 2f; // 1 on ridge lines
                }
            yield return 0.05f;

            // ---- base fill ----
            // Rows are independent, so they fill on worker threads where the platform has them (the web build has
            // none). Every cell is computed exactly as before, so a seed still makes the same world.
            float r2max = radius * radius;
            float invR = 1f / radius;
            float pocket = GameConfig.StartPocket;
            void FillRow(int y)
            {
                int row = y * W;
                float dy = y + 0.5f - cy;
                int gy = y / Coarse; float fy = (y % Coarse) / (float)Coarse;
                for (int x = 0; x < W; x++)
                {
                    float dx = x + 0.5f - cx;
                    float d2 = dx * dx + dy * dy;
                    if (d2 > r2max || x == 0 || y == 0 || x == W - 1 || y == H - 1) { K[row + x] = Cell.Void; continue; }
                    float d = (float)Math.Sqrt(d2);
                    if (d <= pocket) { K[row + x] = Cell.Empty; continue; }
                    float r = d * invR;

                    int gx = x / Coarse; float fx = (x % Coarse) / (float)Coarse;
                    int g = gy * gw + gx;
                    float n0 = tierNoise[g] + (tierNoise[g + 1] - tierNoise[g]) * fx;
                    float n1 = tierNoise[g + gw] + (tierNoise[g + gw + 1] - tierNoise[g + gw]) * fx;
                    float n = n0 + (n1 - n0) * fy;
                    float r0 = ridge[g] + (ridge[g + 1] - ridge[g]) * fx;
                    float r1 = ridge[g + gw] + (ridge[g + gw + 1] - ridge[g + gw]) * fx;
                    float rg = r0 + (r1 - r0) * fy;

                    float t = 1f + 9.7f * (float)Math.Pow(r, 1.3);
                    float amp = Math.Min(1f, r * 6f);
                    t += n * 3.0f * amp;
                    if (rg > 0.93f) t -= (rg - 0.93f) * 40f * amp;           // soft crevasses
                    t += (Hash.F(x, y, seed) - 0.5f) * 1.6f * Math.Min(1f, r * 10f + 0.25f); // confetti jitter
                    int tier = (int)Math.Round(t);
                    if (d < pocket + 90) tier = Math.Min(tier, d < pocket + 34 ? 1 : 2);
                    if (tier < Cell.TierMin) tier = Cell.TierMin;
                    if (tier > Cell.TierMax) tier = Cell.TierMax;
                    K[row + x] = (byte)tier;
                }
            }
            for (int y0 = 0; y0 < H; y0 += 256)
            {
                int y1 = Math.Min(H, y0 + 256);
#if UNITY_WEBGL && !UNITY_EDITOR
                for (int y = y0; y < y1; y++) FillRow(y);
#else
                System.Threading.Tasks.Parallel.For(y0, y1, FillRow);
#endif
                yield return 0.05f + 0.35f * y1 / H;
            }

            // ---- mural rimestone ----
            if (mural != null && muralSize > 0)
            {
                float s = (float)muralSize / W;
                for (int y = 1; y < H - 1; y++)
                {
                    int my = Math.Min(muralSize - 1, (int)(y * s));
                    int row = y * W;
                    for (int x = 1; x < W - 1; x++)
                    {
                        int mx = Math.Min(muralSize - 1, (int)(x * s));
                        if (mural[my * muralSize + mx] == 0) continue;
                        int k = K[row + x];
                        if (k == Cell.Void || k == Cell.Empty) continue;
                        K[row + x] = Cell.Rime;
                    }
                    if ((y & 511) == 0) yield return 0.4f + 0.1f * y / H;
                }
            }
            yield return 0.5f;

            // ---- connectivity: every destructible cell must be reachable from the Hearth ----
            foreach (var p in Connect(w)) yield return 0.5f + 0.25f * p;

            // ---- specials ----
            var rng = new Rng(seed * 2654435761u + 7u);
            PlaceSpecials(w, rng, anchors);
            yield return 0.8f;

            // ---- hp + counts ----
            var Hp = w.Hp;
            long total = 0, rime = 0;
            for (int i = 0; i < K.Length; i++)
            {
                int k = K[i];
                int max = World.MaxHpOf(k);
                Hp[i] = (byte)max;
                if (Cell.IsDestructible(k)) total++;
                else if (k == Cell.Rime) rime++;
            }
            w.TotalDestructible = total;
            w.RimeCells = rime;
            yield return 0.9f;

            if (finish)
            {
                w.RebuildReveal();
                w.RebuildBlocks();
            }
            yield return 1f;
            done?.Invoke(w);
        }

        // ------------------------------------------------------------------
        static IEnumerable<float> Connect(World w)
        {
            var K = w.K;
            int W = w.W;
            var mark = w.Hp; // reuse as scratch: 1 = reachable
            Array.Clear(mark, 0, mark.Length);
            var q = new Queue<int>(1 << 16);
            int start = w.Idx(w.Cx, w.Cy);
            Flood(w, start, mark, q, null);
            yield return 0.3f;

            var comp = new List<int>(4096);
            int carved = 0, filled = 0;
            for (int i = W; i < K.Length - W; i++)
            {
                if (mark[i] != 0) continue;
                int k = K[i];
                if (k == Cell.Rime || k == Cell.Void) continue;
                comp.Clear();
                Flood(w, i, mark, q, comp, 2); // mark component as 2 (enclosed)
                if (comp.Count < 70)
                {
                    foreach (int c in comp) { K[c] = Cell.Rime; mark[c] = 0; }
                    filled++;
                    continue;
                }
                if (CarveDoor(w, comp, mark))
                {
                    // the component is now connected: mark it reachable
                    foreach (int c in comp) mark[c] = 1;
                    carved++;
                }
                else
                {
                    foreach (int c in comp) { K[c] = Cell.Rime; mark[c] = 0; }
                    filled++;
                }
                if ((carved + filled) % 64 == 0) yield return 0.3f + 0.7f * i / K.Length;
            }
            Array.Clear(mark, 0, mark.Length);
            UnityEngine.Debug.Log($"[WorldGen] doors carved: {carved}, pockets filled: {filled}");
        }

        static void Flood(World w, int start, byte[] mark, Queue<int> q, List<int> collect, byte value = 1)
        {
            var K = w.K;
            int W = w.W;
            q.Clear();
            mark[start] = value;
            q.Enqueue(start);
            while (q.Count > 0)
            {
                int i = q.Dequeue();
                collect?.Add(i);
                int a = i - 1, b = i + 1, c = i - W, d = i + W;
                if (mark[a] == 0) { int k = K[a]; if (k != Cell.Rime && k != Cell.Void) { mark[a] = value; q.Enqueue(a); } }
                if (mark[b] == 0) { int k = K[b]; if (k != Cell.Rime && k != Cell.Void) { mark[b] = value; q.Enqueue(b); } }
                if (mark[c] == 0) { int k = K[c]; if (k != Cell.Rime && k != Cell.Void) { mark[c] = value; q.Enqueue(c); } }
                if (mark[d] == 0) { int k = K[d]; if (k != Cell.Rime && k != Cell.Void) { mark[d] = value; q.Enqueue(d); } }
            }
        }

        /// <summary>BFS outward from an enclosed component through rimestone until reaching the open network; carve a 3-wide door.</summary>
        static bool CarveDoor(World w, List<int> comp, byte[] mark)
        {
            var K = w.K;
            int W = w.W;
            var parent = new Dictionary<int, int>(1024);
            var q = new Queue<int>();
            // seed with rime cells touching the component (sample at most 4000 component cells for speed)
            int step = Math.Max(1, comp.Count / 4000);
            for (int ci = 0; ci < comp.Count; ci += step)
            {
                int c = comp[ci];
                int[] nb = { c - 1, c + 1, c - W, c + W };
                foreach (int n in nb)
                {
                    if (K[n] == Cell.Rime && !parent.ContainsKey(n)) { parent[n] = -1; q.Enqueue(n); }
                }
            }
            int hit = -1;
            int guard = 0;
            while (q.Count > 0 && guard++ < 200000)
            {
                int i = q.Dequeue();
                int[] nb = { i - 1, i + 1, i - W, i + W };
                foreach (int n in nb)
                {
                    int k = K[n];
                    if (k == Cell.Void) continue;
                    if (k != Cell.Rime)
                    {
                        if (mark[n] == 1) { hit = i; break; }
                        continue;
                    }
                    if (parent.ContainsKey(n)) continue;
                    parent[n] = i;
                    q.Enqueue(n);
                }
                if (hit >= 0) break;
            }
            if (hit < 0) return false;
            // carve the path, widened by one cell on each side
            int cur = hit;
            while (cur >= 0)
            {
                int x = cur % W, y = cur / W;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int j = (y + dy) * W + (x + dx);
                        if (K[j] == Cell.Rime) { K[j] = 2; mark[j] = 1; }
                    }
                cur = parent.TryGetValue(cur, out int p) ? p : -1;
            }
            return true;
        }

        // ------------------------------------------------------------------
        static bool FreeTier(World w, int x, int y, int clearance)
        {
            for (int dy = -clearance; dy <= clearance; dy++)
                for (int dx = -clearance; dx <= clearance; dx++)
                {
                    if (!w.InBounds(x + dx, y + dy)) return false;
                    int k = w.K[w.Idx(x + dx, y + dy)];
                    if (!Cell.IsTier(k)) return false;
                }
            return true;
        }

        static void PlaceSpecials(World w, Rng rng, IList<RelicAnchor> anchors)
        {
            var K = w.K;
            float R = w.Radius;
            var placed = new List<(int x, int y)>();

            bool FarFromOthers(int x, int y, float minD)
            {
                foreach (var p in placed)
                {
                    float dx = p.x - x, dy = p.y - y;
                    if (dx * dx + dy * dy < minD * minD) return false;
                }
                return true;
            }

            bool TryPlace(float rMin, float rMax, float exponent, float minD, int clearance, out int px, out int py)
            {
                for (int attempt = 0; attempt < 400; attempt++)
                {
                    float u = rng.NextF();
                    float rr = rMin + (rMax - rMin) * (float)Math.Pow(u, exponent);
                    float a = rng.NextF() * 6.2831853f;
                    int x = w.Cx + (int)Math.Round(Math.Cos(a) * rr);
                    int y = w.Cy + (int)Math.Round(Math.Sin(a) * rr);
                    if (!FreeTier(w, x, y, clearance)) continue;
                    if (!FarFromOthers(x, y, minD)) continue;
                    px = x; py = y;
                    return true;
                }
                px = py = 0;
                return false;
            }

            // Guaranteed early shards: a ladder of rewards just beyond the Hearth.
            float[] early = { 14, 20, 27, 35, 44, 54, 65, 78, 92, 108, 125, 145, 168, 195, 225, 260 };
            foreach (float d in early)
            {
                if (TryPlace(d, d + 4, 1f, 9, 0, out int x, out int y))
                {
                    K[w.Idx(x, y)] = Cell.Shard; placed.Add((x, y)); w.ShardCells.Add(w.Idx(x, y));
                }
            }
            int shards = GameConfig.ShardCount - w.ShardCells.Count;
            for (int i = 0; i < shards; i++)
            {
                // cumulative density ~ r^1.1: per area, far more generous toward the middle of the disc
                if (TryPlace(140f, R * 0.985f, 1f / 1.1f, 26f, 0, out int x, out int y))
                {
                    K[w.Idx(x, y)] = Cell.Shard; placed.Add((x, y)); w.ShardCells.Add(w.Idx(x, y));
                }
            }
            w.TotalShards = w.ShardCells.Count;

            // Dowsing crystals
            if (TryPlace(70f, 95f, 1f, 12f, 0, out int fx, out int fy))
            {
                K[w.Idx(fx, fy)] = Cell.Crystal; placed.Add((fx, fy)); w.CrystalCells.Add(w.Idx(fx, fy));
            }
            for (int i = 1; i < GameConfig.CrystalCount; i++)
            {
                if (TryPlace(170f, R * 0.97f, 1f / 1.6f, 60f, 0, out int x, out int y))
                {
                    K[w.Idx(x, y)] = Cell.Crystal; placed.Add((x, y)); w.CrystalCells.Add(w.Idx(x, y));
                }
            }
            w.TotalCrystals = w.CrystalCells.Count;

            // Relics: near the mural's vignettes when we have a layout, otherwise spread on a spiral.
            var relicSpots = new List<RelicAnchor>();
            if (anchors != null) relicSpots.AddRange(anchors);
            for (int i = relicSpots.Count; i < GameConfig.RelicCount; i++)
            {
                float a = i * 2.39996f + rng.NextF() * 0.4f;
                float rr = R * (0.12f + 0.72f * (float)Math.Pow((i + 0.5f) / GameConfig.RelicCount, 1.15));
                relicSpots.Add(new RelicAnchor { x = w.Cx + (int)(Math.Cos(a) * rr), y = w.Cy + (int)(Math.Sin(a) * rr), name = rr > R * 0.6f ? GameConfig.EdgeOfTheWorld : "The Deep Ice" });
            }
            for (int i = 0; i < GameConfig.RelicCount && i < relicSpots.Count; i++)
            {
                var s = relicSpots[i];
                int bx = s.x, by = s.y;
                bool ok = false;
                for (int ring = 0; ring < 120 && !ok; ring += 3)
                {
                    for (int t = 0; t < 24 && !ok; t++)
                    {
                        float a = t * 0.2617994f;
                        int x = s.x + (int)(Math.Cos(a) * ring), y = s.y + (int)(Math.Sin(a) * ring);
                        if (FreeTier(w, x, y, 3) && FarFromOthers(x, y, 6)) { bx = x; by = y; ok = true; }
                    }
                }
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        K[w.Idx(bx + dx, by + dy)] = Cell.Relic;
                placed.Add((bx, by));
                w.Relics.Add(w.Idx(bx, by));
                w.RelicNames.Add(s.name);
            }
            // give each spot the relic whose story belongs to that picture; any left over fill the rest in order
            var used = new bool[GameConfig.RelicNames.Length];
            for (int i = 0; i < w.RelicNames.Count; i++)
            {
                int item = Array.IndexOf(GameConfig.RelicHomes, w.RelicNames[i]);
                if (item < 0 || used[item]) item = -1;
                w.RelicItem.Add(item);
                if (item >= 0) used[item] = true;
            }
            for (int i = 0; i < w.RelicItem.Count; i++)
            {
                if (w.RelicItem[i] >= 0) continue;
                int item = Array.IndexOf(used, false);
                w.RelicItem[i] = item >= 0 ? item : i;
                if (item >= 0) used[item] = true;
            }

            // The Dawnstone: a 5x5 block somewhere in the outer-middle ring.
            for (int attempt = 0; attempt < 4000; attempt++)
            {
                float a = rng.NextF() * 6.2831853f;
                float rr = R * rng.Range(0.58f, 0.8f);
                int x = w.Cx + (int)(Math.Cos(a) * rr), y = w.Cy + (int)(Math.Sin(a) * rr);
                if (!FreeTier(w, x, y, 4) || !FarFromOthers(x, y, attempt < 2000 ? 80 : 8)) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        K[w.Idx(x + dx, y + dy)] = Cell.Dawn;
                w.DawnCell = w.Idx(x, y);
                break;
            }
        }
    }
}
