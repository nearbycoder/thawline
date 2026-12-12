using System;
using System.Collections.Generic;

namespace Thawline
{
    /// <summary>
    /// The frozen disc: one byte of kind+flags and one byte of HP per cell.
    /// Tracks which 64x64 chunks changed so the renderer can upload only those.
    /// </summary>
    public sealed class World
    {
        public readonly int W, H;
        public readonly int Cx, Cy;
        public readonly float Radius;
        public readonly byte[] K;
        public readonly byte[] Hp;

        public long TotalDestructible;
        public long Destroyed;
        public int TotalShards, TotalCrystals;

        /// <summary>Ice left in each 16x16 block (guides drifting embers, the bot and the last-ice radar).</summary>
        public const int BlockShift = 4;
        public const int BlockSize = 1 << BlockShift;
        public readonly int BlocksX;
        public readonly int[] BlockIce;
        /// <summary>Open (melted) cells in each block.</summary>
        public readonly int[] BlockOpen;
        /// <summary>Blocks that may hold ice with less than full HP (saving only looks at these).</summary>
        public readonly bool[] BlockHurt;
        /// <summary>Full HP of each kind; 0 for kinds that can't melt.</summary>
        public static readonly byte[] MaxHpTable = BuildMaxHpTable();

        public const int ChunkShift = 6;
        public const int ChunkSize = 1 << ChunkShift;
        public readonly int ChunksX, ChunksY;
        readonly bool[] dirty;
        readonly int[] dirtyList;
        /// <summary>The changed rectangle inside each dirty chunk, chunk-local and inclusive: x0 | x1 &lt;&lt; 8 | y0 &lt;&lt; 16 | y1 &lt;&lt; 24.</summary>
        readonly int[] dirtyRect;
        const int FullRect = (ChunkSize - 1) << 8 | (ChunkSize - 1) << 24;
        int dirtyCount;

        // Specials
        public readonly List<int> Relics = new List<int>();       // cell indices of the twelve relics (in order)
        public readonly List<string> RelicNames = new List<string>();
        /// <summary>Which relic (index into GameConfig.RelicNames) lies in each relic slot.</summary>
        public readonly List<int> RelicItem = new List<int>();

        /// <summary>The relic in a slot, for its name and story.</summary>
        public int RelicAt(int slot) => slot >= 0 && slot < RelicItem.Count ? RelicItem[slot] : slot;
        public int DawnCell = -1;
        public readonly List<int> ShardCells = new List<int>();
        public readonly List<int> CrystalCells = new List<int>();
        public long RimeCells;
        public long RimeRevealed;

        public World(int size, float radius)
        {
            W = H = size;
            Cx = Cy = size / 2;
            Radius = radius;
            K = new byte[W * H];
            Hp = new byte[W * H];
            ChunksX = (W + ChunkSize - 1) >> ChunkShift;
            ChunksY = (H + ChunkSize - 1) >> ChunkShift;
            dirty = new bool[ChunksX * ChunksY];
            dirtyRect = new int[ChunksX * ChunksY];
            BlocksX = (W + BlockSize - 1) >> BlockShift;
            BlockIce = new int[BlocksX * BlocksX];
            BlockOpen = new int[BlocksX * BlocksX];
            BlockHurt = new bool[BlocksX * BlocksX];
            dirtyList = new int[ChunksX * ChunksY];
        }

        public int Idx(int x, int y) => y * W + x;
        public int KindAt(int i) => K[i] & Cell.KindMask;
        public bool InBounds(int x, int y) => (uint)x < (uint)W && (uint)y < (uint)H;

        public bool IsSolid(int x, int y)
        {
            if ((uint)x >= (uint)W || (uint)y >= (uint)H) return true;
            return (K[y * W + x] & Cell.KindMask) != 0;
        }

        public double Progress => TotalDestructible == 0 ? 0 : (double)Destroyed / TotalDestructible;

        public static int MaxHpOf(int kind)
        {
            if (kind >= Cell.TierMin && kind <= Cell.TierMax) return GameConfig.TierHp[kind];
            switch (kind)
            {
                case Cell.Shard: return GameConfig.ShardHp;
                case Cell.Crystal: return GameConfig.CrystalHp;
                case Cell.Relic: return GameConfig.RelicHp;
                case Cell.Dawn: return GameConfig.DawnHp;
            }
            return 0;
        }

        static byte[] BuildMaxHpTable()
        {
            var t = new byte[Cell.KindMask + 1];
            for (int k = 0; k < t.Length; k++) if (Cell.IsDestructible(k)) t[k] = (byte)MaxHpOf(k);
            return t;
        }

        // ---------------- dirty chunks ----------------
        public void MarkDirty(int x, int y)
        {
            int c = (y >> ChunkShift) * ChunksX + (x >> ChunkShift);
            int lx = x & (ChunkSize - 1), ly = y & (ChunkSize - 1);
            if (!dirty[c])
            {
                dirty[c] = true;
                dirtyList[dirtyCount++] = c;
                dirtyRect[c] = lx | lx << 8 | ly << 16 | ly << 24;
                return;
            }
            int r = dirtyRect[c];
            int x0 = r & 255, x1 = (r >> 8) & 255, y0 = (r >> 16) & 255, y1 = (r >> 24) & 255;
            if (lx < x0) x0 = lx; else if (lx > x1) x1 = lx;
            if (ly < y0) y0 = ly; else if (ly > y1) y1 = ly;
            dirtyRect[c] = x0 | x1 << 8 | y0 << 16 | y1 << 24;
        }

        public void MarkAllDirty()
        {
            dirtyCount = 0;
            for (int c = 0; c < dirty.Length; c++) { dirty[c] = true; dirtyList[dirtyCount++] = c; dirtyRect[c] = FullRect; }
        }

        public int DirtyCount => dirtyCount;

        /// <summary>Pops up to max dirty chunk ids into the buffer; returns how many.</summary>
        public int PopDirty(int[] buffer, int max) => PopDirty(buffer, null, max);

        /// <summary>Pops up to max dirty chunk ids, and the changed rectangle inside each (see dirtyRect) when rects is given.</summary>
        public int PopDirty(int[] buffer, int[] rects, int max)
        {
            int n = Math.Min(max, dirtyCount);
            for (int i = 0; i < n; i++)
            {
                int c = dirtyList[dirtyCount - 1 - i];
                buffer[i] = c;
                if (rects != null) rects[i] = dirtyRect[c];
                dirty[c] = false;
            }
            dirtyCount -= n;
            return n;
        }

        // ---------------- mutation ----------------
        /// <summary>Apply damage to a destructible cell. Returns damage actually dealt; destroyed reports whether it melted.</summary>
        public int Damage(int i, int dmg, out bool destroyed, out int kind)
        {
            destroyed = false;
            kind = K[i] & Cell.KindMask;
            if (!Cell.IsDestructible(kind) || dmg <= 0) return 0;
            int hp = Hp[i];
            int x = i % W, y = i / W;
            if (dmg < hp)
            {
                Hp[i] = (byte)(hp - dmg);
                BlockHurt[(y >> BlockShift) * BlocksX + (x >> BlockShift)] = true;
                MarkDirty(x, y);
                return dmg;
            }
            Destroy(i, x, y);
            destroyed = true;
            return hp;
        }

        void Destroy(int i, int x, int y)
        {
            K[i] = Cell.Empty;
            Hp[i] = 0;
            Destroyed++;
            int b = (y >> BlockShift) * BlocksX + (x >> BlockShift);
            if (--BlockIce[b] == 0) BlockHurt[b] = false;
            BlockOpen[b]++;
            MarkDirty(x, y);
            RevealAround(x, y);
        }

        /// <summary>Reveal the eight neighbours of an opened cell (and rimestone runs one step further so 2px lines show whole).</summary>
        public void RevealAround(int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                int ny = y + dy;
                if ((uint)ny >= (uint)H) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    if ((uint)nx >= (uint)W) continue;
                    int j = ny * W + nx;
                    byte k = K[j];
                    if (k == 0 || (k & Cell.Revealed) != 0) continue;
                    K[j] = (byte)(k | Cell.Revealed);
                    MarkDirty(nx, ny);
                    if ((k & Cell.KindMask) == Cell.Rime)
                    {
                        RimeRevealed++;
                        RevealRimeNeighbours(nx, ny);
                    }
                }
            }
        }

        void RevealRimeNeighbours(int x, int y)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                int ny = y + dy;
                if ((uint)ny >= (uint)H) continue;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    if ((uint)nx >= (uint)W) continue;
                    int j = ny * W + nx;
                    byte k = K[j];
                    if ((k & Cell.KindMask) != Cell.Rime || (k & Cell.Revealed) != 0) continue;
                    K[j] = (byte)(k | Cell.Revealed);
                    RimeRevealed++;
                    MarkDirty(nx, ny);
                }
            }
        }

        /// <summary>After loading or generating, rebuild the revealed flags from scratch.</summary>
        public void RebuildReveal()
        {
            RimeRevealed = 0;
            for (int i = 0; i < K.Length; i++) K[i] = (byte)(K[i] & ~Cell.Revealed);
            for (int y = 1; y < H - 1; y++)
            {
                int row = y * W;
                for (int x = 1; x < W - 1; x++)
                {
                    if (K[row + x] != 0) continue;
                    // only open cells next to something solid matter
                    if (K[row + x - 1] == 0 && K[row + x + 1] == 0 && K[row - W + x] == 0 && K[row + W + x] == 0
                        && K[row - W + x - 1] == 0 && K[row - W + x + 1] == 0 && K[row + W + x - 1] == 0 && K[row + W + x + 1] == 0) continue;
                    RevealAround(x, y);
                }
            }
        }

        /// <summary>After loading or generating, recount the ice and open water in every block, and find damaged ice.</summary>
        public void RebuildBlocks()
        {
            Array.Clear(BlockIce, 0, BlockIce.Length);
            Array.Clear(BlockOpen, 0, BlockOpen.Length);
            Array.Clear(BlockHurt, 0, BlockHurt.Length);
            var maxHp = MaxHpTable;
            for (int y = 0; y < H; y++)
            {
                int row = y * W, brow = (y >> BlockShift) * BlocksX;
                for (int x = 0; x < W; x++)
                {
                    int k = K[row + x] & Cell.KindMask;
                    if (k == 0) BlockOpen[brow + (x >> BlockShift)]++;
                    else if (maxHp[k] != 0)
                    {
                        BlockIce[brow + (x >> BlockShift)]++;
                        if (Hp[row + x] < maxHp[k]) BlockHurt[brow + (x >> BlockShift)] = true;
                    }
                }
            }
        }

        public bool IsRevealed(int i) => (K[i] & Cell.Revealed) != 0;

        /// <summary>Display code for the GPU texture (red) and HP fraction (green).</summary>
        public void Encode(int i, out byte code, out byte hpFrac) => EncodeCell(K[i], Hp[i], out code, out hpFrac);

        /// <summary>
        /// Lookup tables for the renderer: code = CodeLut[k], hpFrac = HpLut[(k &amp; KindMask) &lt;&lt; 8 | hp].
        /// Built from EncodeCell, so they give exactly the same bytes.
        /// </summary>
        public static readonly byte[] CodeLut = BuildCodeLut();
        public static readonly byte[] HpLut = BuildHpLut();

        static byte[] BuildCodeLut()
        {
            var t = new byte[256];
            for (int k = 0; k < 256; k++) { EncodeCell((byte)k, 0, out t[k], out _); }
            return t;
        }

        static byte[] BuildHpLut()
        {
            var t = new byte[(Cell.KindMask + 1) << 8];
            for (int kind = 0; kind <= Cell.KindMask; kind++)
                for (int hp = 0; hp < 256; hp++) EncodeCell((byte)kind, (byte)hp, out _, out t[(kind << 8) | hp]);
            return t;
        }

        public static void EncodeCell(byte k, byte hp, out byte code, out byte hpFrac)
        {
            int kind = k & Cell.KindMask;
            hpFrac = 255;
            if (kind == 0) { code = Disp.Water; return; }
            bool rev = (k & Cell.Revealed) != 0;
            switch (kind)
            {
                case Cell.Void: code = Disp.Void; return;
                case Cell.Rime: code = rev ? Disp.Rime : Disp.HiddenRime; return;
                case Cell.Shard: code = Disp.Shard; break;
                case Cell.Crystal: code = Disp.Crystal; break;
                case Cell.Relic: code = rev ? Disp.Relic : Disp.Hidden; break;
                case Cell.Dawn: code = rev ? Disp.Dawn : Disp.Hidden; break;
                default:
                    code = rev ? (byte)(Disp.TierBase + kind) : (byte)(Disp.HiddenTierBase + kind);
                    break;
            }
            int max = MaxHpOf(kind);
            if (max > 0) hpFrac = (byte)(hp * 255 / max);
            if ((k & Cell.Salted) != 0 && rev) code |= Disp.SaltBit;
        }
    }
}
