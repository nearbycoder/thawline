using System;
using System.Diagnostics;
using System.IO;
using Thawline;

public static class BotMain
{
    public static int Main(string[] args)
    {
        int size = args.Length > 0 ? int.Parse(args[0]) : 1024;
        float radius = args.Length > 1 ? float.Parse(args[1]) : size / 2f - 2;
        double hours = args.Length > 2 ? double.Parse(args[2]) : 1.0;
        uint seed = args.Length > 3 ? uint.Parse(args[3]) : 1234u;
        string mural = args.Length > 4 && args[4] != "-" ? args[4] : null;
        float aggression = args.Length > 5 ? float.Parse(args[5]) : 1f;
        string layout = args.Length > 6 ? args[6] : null;

        byte[] muralBytes = null; int muralSize = 0;
        if (mural != null && File.Exists(mural))
        {
            muralBytes = File.ReadAllBytes(mural);
            muralSize = (int)Math.Round(Math.Sqrt(muralBytes.Length));
        }
        var sw = Stopwatch.StartNew();
        var anchors = layout != null && File.Exists(layout) ? LoadAnchors(layout, size) : null;
        var world = WorldGen.Generate(size, radius, seed, muralBytes, muralSize, anchors);
        Console.WriteLine($"gen {sw.ElapsedMilliseconds} ms; destructible {world.TotalDestructible:N0}; shards {world.TotalShards}; crystals {world.TotalCrystals}; relics {world.Relics.Count}; dawn {(world.DawnCell >= 0)}");
        long hpTotal = 0;
        for (int i = 0; i < world.K.Length; i++) if (Cell.IsDestructible(world.K[i] & Cell.KindMask)) hpTotal += world.Hp[i];
        var tierCount = new long[11];
        for (int i = 0; i < world.K.Length; i++) { int k = world.K[i] & Cell.KindMask; if (Cell.IsTier(k)) tierCount[k]++; }
        Console.WriteLine($"total HP {hpTotal:N0}; tiers: " + string.Join(" ", tierCount));

        var p = new Progress(); p.NewGame();
        var sim = new Simulation(world, p, seed);
        var bot = new Bot(sim, seed + 1) { Aggression = aggression, DetailLog = true };
        sw.Restart();
        long steps = (long)(hours * 3600 * 60);
        for (long s = 0; s < steps; s++)
        {
            sim.Step(GameConfig.Dt);
            bot.AfterStep(GameConfig.Dt);
            if (p.CompletedAt >= 0) break;
        }
        Console.Write(bot.Report.ToString());
        Console.WriteLine($"sim wall {sw.Elapsed.TotalSeconds:0.0}s for {Bot.Fmt(p.PlayTime)}; embers {sim.OwnedInWorld}, sparks {sim.Sparks}, salt {sim.SaltCount}");
        for (int t = 0; t < GameConfig.EmberTypes; t++)
        {
            var st = p.Stats[t];
            Console.WriteLine($"  {GameConfig.Embers[t].name,-9} owned {p.Owned[t],5} thrown {st.thrown,6} cells {st.cells,10:N0} dmg {st.damage,12:N0} price {p.Price(t),12:N0}");
        }
        Console.WriteLine($"  dowser cells {p.Stats[8].cells:N0}, seeker cells {p.Stats[9].cells:N0}, spark-credited in parents");
        Console.Write("  levels: ");
        foreach (var n in GameConfig.Nodes) if (p.Levels[n.index] > 0) Console.Write($"{n.id}={p.Levels[n.index]} ");
        Console.WriteLine();
        Console.WriteLine($"  points left {p.Points}, earned {p.PointsEarned}, forge {p.ForgeBought}, relics {p.RelicsFound}, achievements {p.AchievedCount}/{GameConfig.Achievements.Count}");
        if (p.CompletedAt < 0) Leftovers(world);
        return 0;
    }

    // Same rule as GameRoot.LoadMuralLayout: relics hide in the mural's vignettes, nearest first.
    static System.Collections.Generic.List<RelicAnchor> LoadAnchors(string path, int size)
    {
        var list = new System.Collections.Generic.List<(float d, RelicAnchor a)>();
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        float s = size / 3904f;
        foreach (var it in doc.RootElement.EnumerateArray())
        {
            string id = it.GetProperty("id").GetString();
            if (id == "hearth") continue;
            float x = it.GetProperty("cx").GetSingle() * s, y = (3903 - it.GetProperty("cy").GetSingle()) * s;
            float d = (float)Math.Sqrt((x - size / 2f) * (x - size / 2f) + (y - size / 2f) * (y - size / 2f));
            if (d < 170) continue;
            float rad = it.GetProperty("radius").GetSingle() * s, k = rad * 0.45f / Math.Max(1f, d);
            float sx = x + (size / 2f - x) * k, sy = y + (size / 2f - y) * k;
            list.Add((d, new RelicAnchor { x = (int)sx, y = (int)sy, name = it.GetProperty("name").GetString() }));
        }
        list.Sort((a, b) => a.d.CompareTo(b.d));
        var r = new System.Collections.Generic.List<RelicAnchor>();
        foreach (var c in list) if (r.Count < GameConfig.RelicCount) r.Add(c.a);
        return r;
    }

    // Where is the ice that's left, and can embers reach it at all?
    static void Leftovers(World w)
    {
        var K = w.K;
        int W = w.W, H = w.H;
        var seen = new bool[K.Length];
        var q = new System.Collections.Generic.Queue<int>();
        int start = w.Idx(w.Cx, w.Cy);
        seen[start] = true; q.Enqueue(start);
        while (q.Count > 0)
        {
            int i = q.Dequeue();
            int x = i % W, y = i / W;
            void Try(int nx, int ny)
            {
                if (nx < 0 || ny < 0 || nx >= W || ny >= H) return;
                int j = ny * W + nx;
                if (seen[j]) return;
                int k = K[j] & Cell.KindMask;
                if (k != 0 && !Cell.IsDestructible(k)) return;
                seen[j] = true; q.Enqueue(j);
            }
            Try(x + 1, y); Try(x - 1, y); Try(x, y + 1); Try(x, y - 1);
        }
        long left = 0, sealedOff = 0, frontier = 0;
        var byRing = new long[10];
        for (int i = 0; i < K.Length; i++)
        {
            int k = K[i] & Cell.KindMask;
            if (!Cell.IsDestructible(k)) continue;
            left++;
            if (!seen[i]) { sealedOff++; continue; }
            int x = i % W, y = i / W;
            bool open = (x > 0 && K[i - 1] == 0) || (x < W - 1 && K[i + 1] == 0) || (y > 0 && K[i - W] == 0) || (y < H - 1 && K[i + W] == 0);
            if (open) frontier++;
            double r = Math.Sqrt((x - w.Cx) * (double)(x - w.Cx) + (y - w.Cy) * (double)(y - w.Cy)) / w.Radius;
            byRing[Math.Min(9, (int)(r * 10))]++;
        }
        Console.WriteLine($"  LEFTOVER ice: {left:N0} cells; sealed off (unreachable) {sealedOff:N0}; touching open water {frontier:N0}");
        Console.WriteLine("  by radius decile: " + string.Join(" ", byRing));
    }
}
