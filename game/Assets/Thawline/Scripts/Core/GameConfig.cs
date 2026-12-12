using System;
using System.Collections.Generic;
using UnityEngine;

namespace Thawline
{
    public sealed class EmberDef
    {
        public EK kind;
        public string name;
        public string tagline;
        public int trait;            // intrinsic trait bit
        public double basePrice;
        public double priceGrowth;   // price(n) = base * (1 + growth)^n
        public int baseDmg;          // damage at Heat level 0; Heat multiplies it
        public float speed;          // cells per second
        public bool axisLocked;
        public string unlockNode;    // null = unlocked from the start
        public string icon;
    }

    public enum TreeKind { Constellation = 0, Relic = 1, Dawn = 2 }

    public sealed class NodeDef
    {
        public string id;
        public string name;
        public string desc;
        public TreeKind tree;
        public int branch;               // 0..6 ember branches, 7 hearth, -1 none
        public int max = 1;
        public int[] cost;               // points (constellation / relic)
        public double[] dropCost;        // drops (dawn)
        public string parent;
        public int parentLevel = 1;
        public float along, side;        // layout in branch space
        public string icon;
        public Func<int, float> value;   // stat value at level L
        public string stat;              // label shown in the tooltip
        public Func<float, string> fmt;  // formats value
        public int index;

        public string ValueText(int level) => value == null ? "" : (fmt != null ? fmt(value(level)) : value(level).ToString("0.##"));
    }

    public sealed class AchievementDef
    {
        public string id, name, desc, icon;
        public bool hidden;
        public int index;
    }

    /// <summary>All tunable numbers and data tables.</summary>
    public static class GameConfig
    {
        // ---------- world ----------
        public const int WorldSize = 3904;          // grid is WorldSize x WorldSize
        public const float WorldRadius = 1950f;     // disc radius in cells
        public const int StartPocket = 9;           // open water radius at the Hearth
        public const int ShardCount = 230;
        public const int CrystalCount = 44;
        public const int RelicCount = 12;

        public static readonly byte[] TierHp = { 0, 1, 2, 3, 5, 8, 12, 18, 26, 36, 50 };
        public static readonly string[] TierNames =
        {
            "Water", "Powder", "Frost", "Sleet", "Glaze", "Floe", "Glacier", "Permafrost", "Aurora Ice", "Abyssal Ice", "Black Ice",
        };
        public const byte ShardHp = 1, CrystalHp = 1, RelicHp = 40, DawnHp = 120;

        // ---------- simulation ----------
        public const float Dt = 1f / 60f;
        public const float IdleSeconds = 10f;
        public const int MaxSparks = 2500;
        public const int MaxSalted = 24000;
        public const float BounceJitterDeg = 2.5f;
        public const float SaltTick = 0.5f;
        public const float SaltLife = 6f;

        public const float RecallCooldown = 12f;
        public const float RecallRadius = 14f;
        public const float HeatwaveMult = 3f;
        public const float HeatwaveDuration = 20f;
        public const float HeatwaveCooldown = 120f;
        public const float AutoThrowRate = 6f;      // embers per second

        public const float DowserSpeed = 48f;
        public const float SeekerSpeed = 30f;
        public const int SeekerFuel = 220;

        public const double ForgeBase = 40000;
        public const double ForgeGrowth = 1.42;

        // ---------- embers ----------
        public static readonly EmberDef[] Embers =
        {
            new EmberDef { kind = EK.Ember, name = "Ember", tagline = "A loyal coal. Bounces forever and breaks through soft ice.",
                trait = Traits.Pierce, basePrice = 5, priceGrowth = 0.065, baseDmg = 1, speed = 15f, icon = "ember" },
            new EmberDef { kind = EK.Lance, name = "Lance", tagline = "A white-hot needle. Flies true along the four winds.",
                trait = Traits.Bore, basePrice = 60, priceGrowth = 0.07, baseDmg = 2, speed = 26f, axisLocked = true, unlockNode = "lance_unlock", icon = "lance" },
            new EmberDef { kind = EK.Arc, name = "Arc", tagline = "A crackling spark that hurls lightning at nearby ice.",
                trait = Traits.Zap, basePrice = 400, priceGrowth = 0.075, baseDmg = 3, speed = 13f, unlockNode = "arc_unlock", icon = "arc" },
            new EmberDef { kind = EK.Comet, name = "Comet", tagline = "Blindingly fast. Scorches everything it brushes.",
                trait = Traits.Haste, basePrice = 2500, priceGrowth = 0.08, baseDmg = 4, speed = 15f, unlockNode = "comet_unlock", icon = "comet" },
            new EmberDef { kind = EK.Brine, name = "Brine", tagline = "Salts the ice it touches. Salt keeps melting, and spreads.",
                trait = Traits.Salt, basePrice = 15000, priceGrowth = 0.085, baseDmg = 6, speed = 13f, unlockNode = "brine_unlock", icon = "brine" },
            new EmberDef { kind = EK.Nova, name = "Nova", tagline = "A tiny sun. Bursts into a ball of heat on impact.",
                trait = Traits.Blast, basePrice = 90000, priceGrowth = 0.09, baseDmg = 10, speed = 13f, unlockNode = "nova_unlock", icon = "nova" },
            new EmberDef { kind = EK.Splinter, name = "Splinter", tagline = "Shatters into a spray of sparks every time it hits.",
                trait = Traits.Split, basePrice = 500000, priceGrowth = 0.095, baseDmg = 16, speed = 14f, unlockNode = "splinter_unlock", icon = "splinter" },
        };
        public const int EmberTypes = 7;

        public static readonly string[] SpecialNames = { "Spark", "Dowser", "Dawnseeker" };

        public static readonly string[] RelicNames =
        {
            "Lighthouse Lens", "Castle Bell Clapper", "Windmill Sail Pin", "Seed of the Old Tree", "The Unfinished Star Chart",
            "Whale-Song Shell", "Engine Whistle", "Balloonist's Compass", "Mammoth Bead", "Snow Queen's Comb",
            "Ferryman's Coin", "The Keeper's Letter",
        };
        /// <summary>The mural picture each relic is buried in (matched to the layout's names), so its story fits where it's found.</summary>
        public static readonly string[] RelicHomes =
        {
            "The Frozen Harbor", "Rimeholt Castle", "Hollowfrost Village", "The Lantern Tree", "The Stargazer's Dome",
            "The Whale's Rest", "The Frostline Viaduct", "The Balloon Peaks", "The Snowfolk Glade", "The Crystal Grotto",
            "The Frozen Fountain", EdgeOfTheWorld,
        };
        /// <summary>Where a relic that has no mural picture of its own is buried: far out in the dark ice.</summary>
        public const string EdgeOfTheWorld = "The Edge of the World";

        public static readonly string[] RelicLore =
        {
            "Ground from a single tear of glacier. It still remembers how to throw light across a dark sea.",
            "It rang once, the morning the sun went out. Nobody has heard it since.",
            "The village turned its mill by hand for a hundred winters, waiting for a wind that never came.",
            "Warm to the touch. Something inside it is still deciding whether to grow.",
            "Every star on it is labelled except one. That one is circled three times.",
            "Hold it close and you can hear the ocean, singing to keep itself from freezing.",
            "The last train left at dawn. It is still waiting at the far end of the viaduct.",
            "Its needle has never pointed north. It points to where the sun went to sleep.",
            "Carved by someone very patient, from something very old.",
            "Each tooth is a different winter.",
            "Payment for a crossing that was never made.",
            "\"If you are reading this, keep throwing. The Dawnstone is closer than it looks.\"",
        };

        // ---------- trees ----------
        public static readonly List<NodeDef> Nodes = new List<NodeDef>();
        public static readonly Dictionary<string, NodeDef> NodeById = new Dictionary<string, NodeDef>();
        public static readonly List<AchievementDef> Achievements = new List<AchievementDef>();
        public static readonly Dictionary<string, AchievementDef> AchById = new Dictionary<string, AchievementDef>();

        /// <summary>Angle (degrees) of each constellation branch: 7 ember types + the Hearth branch.</summary>
        public static readonly float[] BranchAngle = { 90f, 45f, 0f, -45f, -90f, -135f, 180f, 135f };
        public static readonly string[] BranchNames = { "Ember", "Lance", "Arc", "Comet", "Brine", "Nova", "Splinter", "Hearth" };

        static string Pct(float v) => Mathf.RoundToInt(v * 100f) + "%";
        static string Int(float v) => Mathf.RoundToInt(v).ToString();
        static string F1(float v) => v.ToString("0.#");
        static string Sec(float v) => v.ToString("0.#") + "s";

        static NodeDef N(string id, string name, TreeKind tree, int branch, int[] cost, string parent, float along, float side,
            string icon, string desc, Func<int, float> value = null, string stat = null, Func<float, string> fmt = null, int parentLevel = 1)
        {
            var n = new NodeDef
            {
                id = id, name = name, tree = tree, branch = branch, cost = cost, max = cost.Length, parent = parent,
                along = along, side = side, icon = icon, desc = desc, value = value, stat = stat, fmt = fmt, parentLevel = parentLevel,
            };
            n.index = Nodes.Count;
            Nodes.Add(n);
            NodeById[id] = n;
            return n;
        }

        static NodeDef D(string id, string name, double[] cost, string parent, float x, float y, string icon, string desc,
            Func<int, float> value = null, string stat = null, Func<float, string> fmt = null)
        {
            var n = N(id, name, TreeKind.Dawn, -1, new int[cost.Length], parent, x, y, icon, desc, value, stat, fmt);
            n.dropCost = cost;
            return n;
        }

        static void A(string id, string name, string desc, string icon, bool hidden = false)
        {
            var a = new AchievementDef { id = id, name = name, desc = desc, icon = icon, hidden = hidden, index = Achievements.Count };
            Achievements.Add(a);
            AchById[id] = a;
        }

        static GameConfig()
        {
            var C = TreeKind.Constellation;

            // Ember branch (0)
            N("ember_heat", "Heat", C, 0, new[] { 1, 1, 1, 2, 2, 2, 3, 3 }, null, 1f, 0f, "heat",
                "Embers hit harder.", L => 1 + L, "Damage", Int);
            N("ember_speed", "Draft", C, 0, new[] { 1, 1, 2, 2, 3 }, "ember_heat", 2f, 0.62f, "speed",
                "Embers fly faster.", L => 1f + 0.2f * L, "Speed", Pct);
            N("ember_pierce", "Pierce", C, 0, new[] { 1, 2, 2, 3 }, "ember_heat", 2f, -0.62f, "pierce",
                "Embers break through more cells before bouncing.", L => 1 + L, "Pierce", Int, 2);
            N("ember_thrift", "Kindling", C, 0, new[] { 1, 2, 3 }, "ember_speed", 3f, 0.3f, "thrift",
                "Embers cost less.", L => Mathf.Pow(0.8f, L), "Price", Pct, 2);

            // Lance branch (1)
            N("lance_unlock", "Lance", C, 1, new[] { 1 }, null, 1f, 0f, "lance",
                "Unlock the Lance: a white-hot needle that flies along the four winds.");
            N("lance_heat", "Heat", C, 1, new[] { 1, 1, 2, 2, 3, 3 }, "lance_unlock", 2f, -0.62f, "heat",
                "Lances hit harder.", L => 1 + L, "Damage", Int);
            N("lance_speed", "Draft", C, 1, new[] { 1, 1, 2, 2, 3 }, "lance_unlock", 2f, 0.62f, "speed",
                "Lances fly faster.", L => 1f + 0.2f * L, "Speed", Pct);
            N("lance_bore", "Bore", C, 1, new[] { 1, 2, 3, 3 }, "lance_heat", 3f, -0.3f, "bore",
                "Lances melt a wider tunnel.", L => 1 + 2 * L, "Width", Int, 2);
            N("lance_thrift", "Kindling", C, 1, new[] { 1, 2, 3 }, "lance_speed", 3f, 0.62f, "thrift",
                "Lances cost less.", L => Mathf.Pow(0.8f, L), "Price", Pct, 2);

            // Arc branch (2)
            N("arc_unlock", "Arc", C, 2, new[] { 2 }, null, 1f, 0f, "arc",
                "Unlock the Arc: a crackling spark that throws lightning at nearby ice.");
            N("arc_heat", "Voltage", C, 2, new[] { 1, 1, 2, 2, 3, 3 }, "arc_unlock", 2f, -0.62f, "heat",
                "Lightning and impacts hit harder.", L => 1 + L, "Damage", Int);
            N("arc_rate", "Charge", C, 2, new[] { 1, 2, 2, 3, 3 }, "arc_unlock", 2f, 0.62f, "rate",
                "Arcs discharge more often.", L => 1.2f * (1f + 0.4f * L), "Bolts/sec", F1);
            N("arc_chain", "Fork", C, 2, new[] { 2, 2, 3, 4 }, "arc_rate", 3f, 0.62f, "chain",
                "Each discharge forks into more bolts.", L => 1 + L, "Bolts", Int, 2);
            N("arc_reach", "Reach", C, 2, new[] { 1, 2, 2 }, "arc_heat", 3f, -0.62f, "reach",
                "Lightning reaches farther.", L => 5f + 2f * L, "Radius", Int);

            // Comet branch (3)
            N("comet_unlock", "Comet", C, 3, new[] { 3 }, null, 1f, 0f, "comet",
                "Unlock the Comet: blindingly fast, scorching everything it brushes.");
            N("comet_heat", "Heat", C, 3, new[] { 1, 1, 2, 2, 3, 3 }, "comet_unlock", 2f, -0.62f, "heat",
                "Comets hit harder.", L => 1 + L, "Damage", Int);
            N("comet_speed", "Draft", C, 3, new[] { 1, 1, 2, 2, 3 }, "comet_unlock", 2f, 0.62f, "speed",
                "Comets fly even faster.", L => 4f * (1f + 0.25f * L), "Speed", Pct);
            N("comet_trail", "Scorch", C, 3, new[] { 2, 3, 3 }, "comet_heat", 3f, -0.62f, "trail",
                "Comets scorch the cells they brush past.", L => L, "Scorch", Int, 2);
            N("comet_thrift", "Kindling", C, 3, new[] { 1, 2, 3 }, "comet_speed", 3f, 0.62f, "thrift",
                "Comets cost less.", L => Mathf.Pow(0.8f, L), "Price", Pct, 2);

            // Brine branch (4)
            N("brine_unlock", "Brine", C, 4, new[] { 4 }, null, 1f, 0f, "brine",
                "Unlock Brine: salts the ice it touches. Salt keeps melting, and spreads.");
            N("brine_heat", "Heat", C, 4, new[] { 1, 1, 2, 2, 3 }, "brine_unlock", 2f, -0.62f, "heat",
                "Brine hits harder.", L => 1 + L, "Damage", Int);
            N("brine_salt", "Salinity", C, 4, new[] { 1, 2, 2, 3, 3 }, "brine_unlock", 2f, 0.62f, "salt",
                "Salt melts faster.", L => 1 + L, "Salt dmg", Int);
            N("brine_spread", "Seep", C, 4, new[] { 2, 2, 3, 3 }, "brine_salt", 3f, 0.62f, "spread",
                "Salt spreads further when a salted cell melts.", L => 0.35f + 0.15f * L, "Spread", Pct, 2);
            N("brine_thrift", "Kindling", C, 4, new[] { 1, 2, 3 }, "brine_heat", 3f, -0.62f, "thrift",
                "Brine costs less.", L => Mathf.Pow(0.8f, L), "Price", Pct, 2);

            // Nova branch (5)
            N("nova_unlock", "Nova", C, 5, new[] { 5 }, null, 1f, 0f, "nova",
                "Unlock the Nova: a tiny sun that bursts into heat on impact.");
            N("nova_heat", "Heat", C, 5, new[] { 1, 1, 2, 2, 3, 3 }, "nova_unlock", 2f, -0.62f, "heat",
                "Novas burn hotter.", L => 1 + L, "Damage", Int);
            N("nova_radius", "Flare", C, 5, new[] { 1, 2, 2, 3, 4 }, "nova_unlock", 2f, 0.62f, "radius",
                "Bigger bursts.", L => 2.5f + L, "Radius", F1);
            N("nova_fuse", "Fuse", C, 5, new[] { 1, 2, 3, 3 }, "nova_radius", 3f, 0.62f, "rate",
                "Novas recharge faster.", L => 1.4f * Mathf.Pow(0.78f, L), "Recharge", Sec, 2);
            N("nova_thrift", "Kindling", C, 5, new[] { 1, 2, 3 }, "nova_heat", 3f, -0.62f, "thrift",
                "Novas cost less.", L => Mathf.Pow(0.8f, L), "Price", Pct, 2);

            // Splinter branch (6)
            N("splinter_unlock", "Splinter", C, 6, new[] { 6 }, null, 1f, 0f, "splinter",
                "Unlock the Splinter: shatters into a spray of sparks every time it hits.");
            N("splinter_heat", "Heat", C, 6, new[] { 1, 1, 2, 2, 3, 3 }, "splinter_unlock", 2f, -0.62f, "heat",
                "Splinters and their sparks hit harder.", L => 1 + L, "Damage", Int);
            N("splinter_count", "Shatter", C, 6, new[] { 1, 2, 2, 3, 3 }, "splinter_unlock", 2f, 0.62f, "chain",
                "More sparks per impact.", L => 3 + L, "Sparks", Int);
            N("splinter_life", "Linger", C, 6, new[] { 1, 2, 2, 3 }, "splinter_count", 3f, 0.62f, "life",
                "Sparks live longer.", L => 0.9f * (1f + 0.45f * L), "Spark life", Sec, 2);
            N("splinter_thrift", "Kindling", C, 6, new[] { 1, 2, 3 }, "splinter_heat", 3f, -0.62f, "thrift",
                "Splinters cost less.", L => Mathf.Pow(0.8f, L), "Price", Pct, 2);

            // Hearth branch (7): utility
            N("recall", "Recall", C, 7, new[] { 1 }, null, 1f, 0f, "recall",
                "Right-click (or R) pulls nearby embers back into your hand to throw again for free.");
            N("recall_reach", "Long Reach", C, 7, new[] { 1, 1, 2, 2 }, "recall", 2f, -0.62f, "reach",
                "Recall gathers embers from further away.", L => RecallRadius + 10f * L, "Radius", Int);
            N("recall_cool", "Quickening", C, 7, new[] { 1, 2, 2 }, "recall", 2f, 0.62f, "rate",
                "Recall recharges faster.", L => RecallCooldown * Mathf.Pow(0.7f, L), "Cooldown", Sec);
            N("meltwater", "Meltwater", C, 7, new[] { 1, 2, 2, 3, 3 }, "recall_reach", 3f, -0.62f, "drops",
                "Every melted drop is worth more.", L => 1f + 0.15f * L, "Drops", Pct);
            N("dowse", "Deep Dowsing", C, 7, new[] { 1, 1, 2, 2 }, "recall_cool", 3f, 0.62f, "dowser",
                "Dowsers burrow much further toward relics.", L => 150f + 110f * L, "Burrow", Int);
            N("wayfind", "Wayfinding", C, 7, new[] { 1, 2, 2 }, "recall", 4f, 0f, "wayfind",
                "Embers that stop melting drift toward the nearest ice.", L => L == 0 ? 0f : 7f - 2f * L, "Drift after", Sec);

            // Relic tree (relic points; one per relic)
            var R = TreeKind.Relic;
            N("autothrow", "Ember Stream", R, -1, new[] { 1 }, null, 0f, 1f, "stream",
                "Hold to throw a steady stream of embers toward your aim.");
            N("autorecall", "Homing Embers", R, -1, new[] { 1 }, null, -1.2f, 0.4f, "autorecall",
                "Embers that stop melting drift home to your hand on their own.");
            N("fusion1", "Fusion I", R, -1, new[] { 1 }, null, 1.2f, 0.4f, "fusion",
                "Graft one ember type's trait onto another.");
            N("sight", "Seeker's Sight", R, -1, new[] { 1 }, "autorecall", -1.6f, -0.8f, "sight",
                "A compass needle points toward the nearest hidden relic.");
            N("heatwave", "Heatwave", R, -1, new[] { 1 }, "autothrow", 0f, -0.3f, "heatwave",
                "Press H to triple all heat for 20 seconds.");
            N("fusion2", "Fusion II", R, -1, new[] { 2 }, "fusion1", 1.6f, -0.8f, "fusion",
                "A second fusion slot.");
            N("torrent", "Torrent", R, -1, new[] { 2 }, "heatwave", 0f, -1.5f, "stream",
                "Ember Stream throws twice as fast.", L => AutoThrowRate * (1 + L), "Embers/sec", F1);
            N("fusion3", "Fusion III", R, -1, new[] { 3 }, "fusion2", 1.2f, -2f, "fusion",
                "A third fusion slot.");

            // Dawn tree (paid in drops, unlocked by the Dawnstone)
            D("sunrise", "Sunrise", new double[] { 1e6, 6e6, 3e7 }, null, 0f, 1f, "sun",
                "Every ember burns hotter.", L => 1f + 0.5f * L, "Heat", Pct);
            D("unending", "Unending Light", new double[] { 2e6 }, "sunrise", -1.3f, 0.2f, "seeker",
                "Dawnseekers never fade.");
            D("shepherd", "Shepherd", new double[] { 4e6 }, "unending", -1.6f, -1f, "cursor",
                "Dawnseekers follow your aim.");
            D("gravity", "Gravity of Dawn", new double[] { 1.2e7 }, "shepherd", -0.6f, -1.9f, "gravity",
                "Embers are drawn toward Dawnseekers.");
            D("flare", "Solar Flare", new double[] { 2.5e6, 1e7, 4e7 }, "sunrise", 1.3f, 0.2f, "flare",
                "Dawnseekers pulse with heat.", L => L == 0 ? 0 : 3.2f * Mathf.Pow(0.7f, L - 1), "Pulse every", Sec);
            D("harvest", "Golden Harvest", new double[] { 8e6, 5e7 }, "flare", 1.6f, -1f, "drops",
                "Melted ice yields far more drops.", L => 1f + L, "Drops", Pct);
            D("noon", "High Noon", new double[] { 1.6e8 }, "gravity", 0.6f, -1.9f, "sun",
                "The sun stands high: all damage doubled.", L => 1f + L, "Heat", Pct);

            // Achievements
            A("first_throw", "First Light", "Throw your first ember.", "ember");
            A("melt_1k", "Thaw", "Melt 1,000 cells.", "drop");
            A("melt_10k", "Meltwater", "Melt 10,000 cells.", "drop");
            A("melt_100k", "Floodplain", "Melt 100,000 cells.", "drop");
            A("melt_1m", "Glacial Retreat", "Melt 1,000,000 cells.", "drop");
            A("melt_5m", "The Great Thaw", "Melt 5,000,000 cells.", "drop");
            A("melt_all", "Every Last Flake", "Melt every cell of ice.", "sun");
            A("first_upgrade", "Stargazer", "Light your first star in the Constellation.", "star");
            A("all_upgrades", "Starwright", "Light every star in the Constellation.", "star");
            A("all_types", "Full Spectrum", "Unlock all seven ember types.", "spectrum");
            A("embers_100", "Swarm", "Have 100 embers in the world at once.", "ember");
            A("embers_1000", "Inferno", "Have 1,000 embers in the world at once.", "nova");
            A("shards_10", "Shardseeker", "Collect 10 aurora shards.", "shard");
            A("shards_all", "Aurora Hoard", "Collect every aurora shard in the world.", "shard");
            A("first_dowser", "Dowsing Rod", "Throw a dowser.", "dowser");
            A("first_relic", "Relic Hunter", "Uncover a relic.", "relic");
            A("all_relics", "Keeper of Relics", "Uncover all twelve relics.", "relic");
            A("first_fusion", "Fusion", "Graft a trait onto an ember type.", "fusion");
            A("all_fusions", "Alchemist", "Fill all three fusion slots.", "fusion");
            A("dawn", "Daybreak", "Find the Dawnstone.", "sun");
            A("all_dawn", "High Noon", "Buy every Dawn upgrade.", "sun");
            A("pinned", "Pinned", "Have a Lance stuck between two rimestone walls.", "lance", true);
            A("heatwave", "Heatwave", "Unleash a heatwave.", "heatwave");
            A("chain", "Chain Reaction", "Melt 1,000 cells in a single second.", "arc");
            A("black_ice", "Into the Dark", "Melt a cell of black ice.", "drop");
            A("rich", "Hoarder", "Hold 1,000,000 drops at once.", "drop");
            A("forge5", "Forgemaster", "Buy five shards at the Forge.", "forge");
            A("recall_100", "Homecoming", "Recall 100 embers.", "recall");
        }

        public static int ConstellationNodeCount
        {
            get { int c = 0; foreach (var n in Nodes) if (n.tree == TreeKind.Constellation) c++; return c; }
        }
    }
}
