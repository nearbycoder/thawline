using UnityEngine;
using UnityEngine.Rendering;

namespace Thawline.View
{
    /// <summary>Pooled additive particles: melt debris, lightning, bursts, rings, recall streaks.</summary>
    public sealed class FxRenderer : MonoBehaviour
    {
        struct P
        {
            public float x, y, vx, vy, x2, y2, life, max, size, inten, grow, drag;
            public byte shape;
            public Color c;
        }

        P[] ps = new P[12000];
        int n;
        Mesh mesh;
        Material mat;
        Vector3[] verts;
        Color[] cols;
        Vector4[] uvs;
        int[] idx;
        Color[] tierCol, emberCol;
        Color shardCol, crystalCol, relicCol, dawnCol, zapCol;
        readonly System.Random rnd = new System.Random(7);
        public int Count => n;
        public float Quality = 1f; // scales debris counts

        const byte Orb = 0, Trail = 1, Ring = 2, Square = 3, Line = 4, Disc = 5, Star = 6;

        void Awake()
        {
            int cap = ps.Length;
            verts = new Vector3[cap * 4];
            cols = new Color[cap * 4];
            uvs = new Vector4[cap * 4];
            idx = new int[cap * 6];
            for (int i = 0; i < cap; i++)
            {
                idx[i * 6 + 0] = i * 4 + 0; idx[i * 6 + 1] = i * 4 + 1; idx[i * 6 + 2] = i * 4 + 2;
                idx[i * 6 + 3] = i * 4 + 0; idx[i * 6 + 4] = i * 4 + 2; idx[i * 6 + 5] = i * 4 + 3;
            }
            mesh = new Mesh { name = "Fx", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            mat = new Material(Resources.Load<Shader>("Shaders/Glow"));
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.sortingOrder = 20;

            tierCol = new Color[11];
            for (int t = 0; t <= 10; t++) tierCol[t] = ((Color)Palette.Tier[t]).linear;
            emberCol = new Color[Palette.Ember.Length];
            for (int i = 0; i < emberCol.Length; i++) emberCol[i] = ((Color)Palette.Ember[i]).linear;
            shardCol = ((Color)Palette.Shard).linear;
            crystalCol = ((Color)Palette.Crystal).linear;
            relicCol = ((Color)Palette.Relic).linear;
            dawnCol = ((Color)Palette.Dawn).linear;
            zapCol = new Color(0.55f, 0.7f, 1f);
        }

        float R() => (float)rnd.NextDouble();
        float RS() => (float)rnd.NextDouble() * 2f - 1f;

        public void Clear() => n = 0;

        void Add(in P p)
        {
            if (n >= ps.Length) return;
            ps[n++] = p;
        }

        public void Burst(float x, float y, Color c, int count, float speed, float life, float size, byte shape = Square, float inten = 1.5f, float drag = 3f)
        {
            for (int i = 0; i < count; i++)
            {
                float a = R() * 6.2831853f, s = speed * (0.35f + 0.65f * R());
                Add(new P
                {
                    x = x, y = y, vx = Mathf.Cos(a) * s, vy = Mathf.Sin(a) * s, life = life * (0.6f + 0.4f * R()), max = life,
                    size = size * (0.7f + 0.6f * R()), inten = inten, drag = drag, shape = shape, c = c,
                });
            }
        }

        public void RingAt(float x, float y, Color c, float r0, float r1, float life, float inten = 1.6f)
        {
            Add(new P { x = x, y = y, life = life, max = life, size = r0, grow = (r1 - r0) / Mathf.Max(0.001f, r0), inten = inten, shape = Ring, c = c });
        }

        public void Flash(float x, float y, Color c, float r, float life, byte shape = Disc, float inten = 1.5f, float grow = 0f)
        {
            Add(new P { x = x, y = y, life = life, max = life, size = r, inten = inten, shape = shape, c = c, grow = grow });
        }

        public void LineFx(float x, float y, float x2, float y2, Color c, float width, float life, float inten = 2f)
        {
            Add(new P { x = x, y = y, x2 = x2, y2 = y2, life = life, max = life, size = width, inten = inten, shape = Line, c = c });
        }

        public void Lightning(float x, float y, float x2, float y2, float width)
        {
            float dx = x2 - x, dy = y2 - y;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            int segs = Mathf.Clamp((int)(len / 1.6f) + 2, 2, 7);
            float nx = -dy / Mathf.Max(0.001f, len), ny = dx / Mathf.Max(0.001f, len);
            float px = x, py = y;
            for (int s = 1; s <= segs; s++)
            {
                float t = (float)s / segs;
                float j = s == segs ? 0 : RS() * Mathf.Min(1.4f, len * 0.22f);
                float qx = x + dx * t + nx * j, qy = y + dy * t + ny * j;
                LineFx(px, py, qx, qy, zapCol, width, 0.11f, 2.6f);
                px = qx; py = qy;
            }
            Flash(x2, y2, zapCol, 1.2f, 0.12f, Orb, 1.6f);
        }

        Color CellColor(int kind)
        {
            if (kind >= 1 && kind <= 10) return tierCol[kind];
            switch (kind)
            {
                case Cell.Shard: return shardCol;
                case Cell.Crystal: return crystalCol;
                case Cell.Relic: return relicCol;
                case Cell.Dawn: return dawnCol;
            }
            return tierCol[1];
        }

        /// <summary>Turn simulation events into particles. viewRect culls off-screen events cheaply.</summary>
        public void Consume(SimEvents ev, Rect view, float cellsPerPixel)
        {
            var b = ev.Buf;
            int melts = 0;
            for (int i = 0; i < ev.Count; i++) if (b[i].type == FxType.Melt) melts++;
            float meltKeep = Quality * Mathf.Clamp01(900f / Mathf.Max(1, melts));
            bool zoomedOut = cellsPerPixel > 0.6f;
            Rect pv = new Rect(view.xMin - 6, view.yMin - 6, view.width + 12, view.height + 12);

            for (int i = 0; i < ev.Count; i++)
            {
                var e = b[i];
                bool on = pv.Contains(new Vector2(e.x, e.y));
                switch (e.type)
                {
                    case FxType.Melt:
                        if (!on || R() > meltKeep) break;
                        {
                            var c = CellColor(e.kind);
                            int cnt = zoomedOut ? 1 : 2;
                            for (int k = 0; k < cnt; k++)
                            {
                                float a = R() * 6.2831853f, s = 2f + R() * 5f;
                                Add(new P
                                {
                                    x = e.x + RS() * 0.3f, y = e.y + RS() * 0.3f, vx = Mathf.Cos(a) * s, vy = Mathf.Sin(a) * s,
                                    life = 0.32f + R() * 0.3f, max = 0.6f, size = 0.22f + R() * 0.14f, inten = 1.25f, drag = 4f, shape = Square, c = c,
                                });
                            }
                        }
                        break;
                    case FxType.Hit:
                        if (!on || zoomedOut) break;
                        Flash(e.x, e.y, emberCol[e.kind], 0.7f, 0.1f, Orb, 1.2f);
                        break;
                    case FxType.Zap:
                        if (!on) break;
                        Lightning(e.x, e.y, e.x2, e.y2, zoomedOut ? cellsPerPixel * 1.5f : 0.22f);
                        break;
                    case FxType.Blast:
                        if (!on) break;
                        RingAt(e.x, e.y, emberCol[(int)EK.Nova], e.x2 * 0.4f, e.x2 * 1.15f, 0.32f, 1.8f);
                        Flash(e.x, e.y, new Color(1f, 0.55f, 0.25f), e.x2 * 0.9f, 0.16f, Disc, 1.2f);
                        break;
                    case FxType.Split:
                        if (!on) break;
                        Flash(e.x, e.y, emberCol[(int)EK.Splinter], 1.6f, 0.18f, Star, 1.6f);
                        break;
                    case FxType.Pickup:
                    {
                        var c = CellColor(e.kind);
                        Flash(e.x, e.y, c, 9f, 0.9f, Star, 2.4f, 0.6f);
                        RingAt(e.x, e.y, c, 1f, 14f, 0.7f, 2.2f);
                        Burst(e.x, e.y, c, 26, 22f, 0.9f, 0.35f, Square, 2f, 2.5f);
                        break;
                    }
                    case FxType.Throw:
                        if (!on) break;
                        RingAt(e.x, e.y, emberCol[Mathf.Min(e.kind, emberCol.Length - 1)], 0.4f, 2.2f, 0.25f, 1.2f);
                        break;
                    case FxType.Recall:
                        LineFx(e.x, e.y, e.x2, e.y2, emberCol[Mathf.Min(e.kind, emberCol.Length - 1)] * 0.8f, 0.25f, 0.3f, 1.3f);
                        Flash(e.x2, e.y2, emberCol[Mathf.Min(e.kind, emberCol.Length - 1)], 2.5f, 0.3f, Orb, 0.8f);
                        break;
                    case FxType.Dowse:
                    {
                        float dx = e.x2 - e.x, dy = e.y2 - e.y;
                        for (int k = 1; k <= 24; k++)
                        {
                            float t = k / 24f;
                            Add(new P { x = e.x + dx * t, y = e.y + dy * t, life = 3.5f - t, max = 3.5f, size = 0.5f, inten = 1.6f * (1 - t * 0.6f), shape = Orb, c = crystalCol });
                        }
                        break;
                    }
                    case FxType.Fizzle:
                        Burst(e.x, e.y, emberCol[Mathf.Min(e.kind, emberCol.Length - 1)], 10, 8f, 0.5f, 0.3f, Square, 1.5f);
                        break;
                    case FxType.Relic:
                        Flash(e.x, e.y, relicCol, 40f, 2.4f, Star, 2.8f, 0.5f);
                        RingAt(e.x, e.y, relicCol, 2f, 60f, 1.6f, 2.4f);
                        RingAt(e.x, e.y, relicCol, 1f, 30f, 1.0f, 2.0f);
                        Burst(e.x, e.y, relicCol, 80, 40f, 1.6f, 0.5f, Square, 2.2f, 1.6f);
                        break;
                    case FxType.Dawn:
                        Flash(e.x, e.y, dawnCol, 140f, 5f, Star, 3.5f, 0.4f);
                        RingAt(e.x, e.y, dawnCol, 4f, 260f, 3.5f, 2.5f);
                        RingAt(e.x, e.y, dawnCol, 2f, 120f, 2.2f, 2.5f);
                        Burst(e.x, e.y, dawnCol, 260, 90f, 3f, 0.9f, Square, 2.4f, 1.2f);
                        break;
                    case FxType.Pulse:
                        if (!on) break;
                        RingAt(e.x, e.y, dawnCol, 1f, e.x2 * 1.1f, 0.4f, 2f);
                        break;
                }
            }
        }

        public void Tick(float dt)
        {
            for (int i = n - 1; i >= 0; i--)
            {
                ref var p = ref ps[i];
                p.life -= dt;
                if (p.life <= 0) { ps[i] = ps[--n]; continue; }
                if (p.drag > 0)
                {
                    float d = Mathf.Exp(-p.drag * dt);
                    p.vx *= d; p.vy *= d;
                }
                p.x += p.vx * dt; p.y += p.vy * dt;
            }
        }

        public void Draw(Rect view)
        {
            int q = 0;
            for (int i = 0; i < n; i++)
            {
                ref var p = ref ps[i];
                float t = 1f - p.life / p.max; // 0 -> 1 over lifetime
                float fade = p.life / p.max;
                float inten = p.inten * fade;
                int b = q * 4;
                if (p.shape == Line)
                {
                    float dx = p.x2 - p.x, dy = p.y2 - p.y;
                    float len = Mathf.Sqrt(dx * dx + dy * dy) + 1e-4f;
                    float nx = -dy / len * p.size, ny = dx / len * p.size;
                    verts[b + 0] = new Vector3(p.x + nx, p.y + ny, 0); uvs[b + 0] = new Vector4(0, 1, 4, inten);
                    verts[b + 1] = new Vector3(p.x - nx, p.y - ny, 0); uvs[b + 1] = new Vector4(0, -1, 4, inten);
                    verts[b + 2] = new Vector3(p.x2 - nx, p.y2 - ny, 0); uvs[b + 2] = new Vector4(1, -1, 4, inten);
                    verts[b + 3] = new Vector3(p.x2 + nx, p.y2 + ny, 0); uvs[b + 3] = new Vector4(1, 1, 4, inten);
                }
                else
                {
                    float s = p.size * (1f + p.grow * t);
                    if (p.shape == Ring) inten = p.inten * fade * fade;
                    float sh = p.shape;
                    verts[b + 0] = new Vector3(p.x - s, p.y - s, 0); uvs[b + 0] = new Vector4(-1, -1, sh, inten);
                    verts[b + 1] = new Vector3(p.x - s, p.y + s, 0); uvs[b + 1] = new Vector4(-1, 1, sh, inten);
                    verts[b + 2] = new Vector3(p.x + s, p.y + s, 0); uvs[b + 2] = new Vector4(1, 1, sh, inten);
                    verts[b + 3] = new Vector3(p.x + s, p.y - s, 0); uvs[b + 3] = new Vector4(1, -1, sh, inten);
                }
                cols[b] = cols[b + 1] = cols[b + 2] = cols[b + 3] = p.c;
                q++;
            }
            mesh.Clear(false);
            if (q == 0) return;
            var flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            mesh.SetVertices(verts, 0, q * 4, flags);
            mesh.SetColors(cols, 0, q * 4, flags);
            mesh.SetUVs(0, uvs, 0, q * 4, flags);
            mesh.SetIndices(idx, 0, q * 6, MeshTopology.Triangles, 0, false);
            mesh.bounds = new Bounds(new Vector3(view.center.x, view.center.y, 0), new Vector3(100000, 100000, 100));
        }

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            if (mat) Destroy(mat);
        }
    }
}
