using UnityEngine;

namespace Thawline
{
    /// <summary>Cell kinds stored in World.K (low 6 bits) plus flag bits.</summary>
    public static class Cell
    {
        public const byte Empty = 0;
        public const byte TierMin = 1;
        public const byte TierMax = 10;
        public const byte Rime = 20;     // rimestone: the hidden mural's lines, indestructible
        public const byte Void = 21;     // outside the disc, indestructible
        public const byte Shard = 22;    // aurora shard: one constellation point
        public const byte Crystal = 23;  // dowsing crystal: one dowser charge
        public const byte Relic = 24;    // one of the twelve relics
        public const byte Dawn = 25;     // the Dawnstone

        public const byte KindMask = 0x3F;
        public const byte Salted = 0x40;
        public const byte Revealed = 0x80;

        public static bool IsTier(int k) => k >= TierMin && k <= TierMax;
        public static bool IsDestructible(int k) => (k >= TierMin && k <= TierMax) || (k >= Shard && k <= Dawn);
        public static bool IsSpecial(int k) => k >= Shard && k <= Dawn;
    }

    /// <summary>Display codes written into the GPU world texture (red channel).</summary>
    public static class Disp
    {
        public const byte Water = 0;
        public const byte Void = 1;
        public const byte Hidden = 2;
        public const byte TierBase = 2;     // revealed tier t -> TierBase + t (3..12)
        public const byte Rime = 13;
        public const byte Shard = 14;
        public const byte Crystal = 15;
        public const byte Relic = 16;
        public const byte Dawn = 17;
        public const byte HiddenRime = 18;  // rimestone not yet uncovered (drawn as hidden ice)
        public const byte HiddenTierBase = 20; // hidden tier t -> 20 + t (21..30)
        public const byte SaltBit = 64;
    }

    /// <summary>Behaviour traits. Every ember type has one intrinsic trait; fusion grafts more.</summary>
    public static class Traits
    {
        public const int Pierce = 1 << 0;
        public const int Bore = 1 << 1;
        public const int Zap = 1 << 2;
        public const int Haste = 1 << 3;
        public const int Salt = 1 << 4;
        public const int Blast = 1 << 5;
        public const int Split = 1 << 6;
        public const int Count = 7;

        public static readonly string[] Names = { "Pierce", "Bore", "Arc", "Haste", "Salt", "Blast", "Split" };
        public static readonly string[] Blurbs =
        {
            "Breaks through melted cells without bouncing.",
            "Melts a wide swath on every impact.",
            "Throws lightning at nearby ice.",
            "Moves far faster and scorches the cells it brushes.",
            "Salts ice so it keeps melting and spreads.",
            "Explodes in a burst of heat on impact.",
            "Bursts into short-lived sparks on impact.",
        };

        public static int ToIndex(int bit)
        {
            for (int i = 0; i < Count; i++) if ((bit & (1 << i)) != 0) return i;
            return -1;
        }
    }

    public enum EK : byte
    {
        Ember = 0, Lance = 1, Arc = 2, Comet = 3, Brine = 4, Nova = 5, Splinter = 6,
        Spark = 7, Dowser = 8, Seeker = 9,
    }

    public static class Palette
    {
        public static readonly Color32[] Tier =
        {
            new Color32(0, 0, 0, 255),
            new Color32(236, 246, 255, 255), // 1 powder
            new Color32(176, 226, 255, 255), // 2 frost
            new Color32(110, 222, 255, 255), // 3 sleet
            new Color32(86, 245, 178, 255),  // 4 glaze (aurora green)
            new Color32(46, 214, 200, 255),  // 5 floe
            new Color32(76, 148, 255, 255),  // 6 glacier
            new Color32(122, 110, 255, 255), // 7 permafrost
            new Color32(178, 96, 255, 255),  // 8 aurora ice
            new Color32(104, 84, 214, 255),  // 9 abyssal
            new Color32(58, 52, 120, 255),   // 10 black ice
        };

        public static readonly Color32 Rime = new Color32(214, 236, 255, 255);
        public static readonly Color32 Shard = new Color32(255, 84, 232, 255);
        public static readonly Color32 Crystal = new Color32(150, 255, 240, 255);
        public static readonly Color32 Relic = new Color32(255, 236, 170, 255);
        public static readonly Color32 Dawn = new Color32(255, 196, 64, 255);

        public static readonly Color32[] Ember =
        {
            new Color32(255, 138, 61, 255),  // ember
            new Color32(255, 226, 92, 255),  // lance
            new Color32(110, 150, 255, 255), // arc
            new Color32(255, 84, 140, 255),  // comet
            new Color32(108, 255, 122, 255), // brine
            new Color32(255, 62, 48, 255),   // nova
            new Color32(127, 247, 255, 255), // splinter
            new Color32(255, 200, 150, 255), // spark (tinted at runtime)
            new Color32(170, 255, 246, 255), // dowser
            new Color32(255, 212, 96, 255),  // dawnseeker
        };

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }
    }
}
