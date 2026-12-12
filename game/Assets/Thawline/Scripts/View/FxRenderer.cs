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
            public Color32 c;
            public byte shape;
        }

        P[] ps = new P[12000];
        int n;
        GlowMesh glow;
        Material mat;
        Color[] tierCol, emberCol;
        Color shardCol, crystalCol, relicCol, dawnCol, zapCol;
        readonly System.Random rnd = new System.Random(7);
        public int Count => n;
        public float Quality = 1f; // scales debris counts

        const byte Orb = 0, Trail = 1, Ring = 2, Square = 3, Line = 4, Disc = 5, Star = 6;

        void Awake()
        {
            glow = new GlowMesh("Fx", ps.Length);
            var mesh = glow.Mesh;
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
                                float size = 0.22f + R() * 0.14f;
                                // Zoomed out, a debris square is narrower than a pixel and lights one only when it
                                // covers the pixel's centre, a chance equal to its area in pixels. Drawing that
                                // fraction of them as one-pixel squares looks the same for a fraction of the work.
                                float px = 2f * size / Mathf.Max(1e-4f, cellsPerPixel);
                                if (px < 1f)
                                {
                                    if (R() > px * px) continue;
                                    size = cellsPerPixel * 0.5f;
                                }
                                float a = R() * 6.2831853f, s = 2f + R() * 5f;
                                Add(new P
                                {
                                    x = e.x + RS() * 0.3f, y = e.y + RS() * 0.3f, vx = Mathf.Cos(a) * s, vy = Mathf.Sin(a) * s,
                                    life = 0.32f + R() * 0.3f, max = 0.6f, size = size, inten = 1.25f, drag = 4f, shape = Square, c = c,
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
            float lastDrag = 0f, lastD = 1f;
            for (int i = n - 1; i >= 0; i--)
            {
                ref var p = ref ps[i];
                p.life -= dt;
                if (p.life <= 0) { ps[i] = ps[--n]; continue; }
                if (p.drag > 0)
                {
                    // nearly every live particle is debris with the same drag, so one exp serves most of them
                    if (p.drag != lastDrag) { lastDrag = p.drag; lastD = Mathf.Exp(-p.drag * dt); }
                    p.vx *= lastD; p.vy *= lastD;
                }
                p.x += p.vx * dt; p.y += p.vy * dt;
            }
        }

        public void Draw(Rect view)
        {
            int q = 0;
            float x0 = view.xMin, x1 = view.xMax, y0 = view.yMin, y1 = view.yMax;
            var vs = glow.Verts;
            for (int i = 0; i < n; i++)
            {
                ref var p = ref ps[i];
                float fade = p.life / p.max; // 1 -> 0 over lifetime
                float inten = p.inten * fade;
                if (p.shape == Line)
                {
                    float w = p.size;
                    if (Mathf.Max(p.x, p.x2) + w < x0 || Mathf.Min(p.x, p.x2) - w > x1 || Mathf.Max(p.y, p.y2) + w < y0 || Mathf.Min(p.y, p.y2) - w > y1) continue;
                    float dx = p.x2 - p.x, dy = p.y2 - p.y;
                    float len = Mathf.Sqrt(dx * dx + dy * dy) + 1e-4f;
                    GlowMesh.Band(vs, q, p.x, p.y, p.x2, p.y2, -dy / len * w, dx / len * w, 4f, inten, p.c);
                }
                else
                {
                    float s = p.size * (1f + p.grow * (1f - fade));
                    if (p.x + s < x0 || p.x - s > x1 || p.y + s < y0 || p.y - s > y1) continue;
                    if (p.shape == Ring) inten *= fade;
                    GlowMesh.Square(vs, q, p.x, p.y, s, p.shape, inten, p.c);
                }
                q++;
            }
            Drawn = q;
            glow.Upload(q);
        }

        /// <summary>Particles drawn last frame (the rest were off screen).</summary>
        public int Drawn { get; private set; }

        void OnDestroy()
        {
            if (glow != null) Destroy(glow.Mesh);
            if (mat) Destroy(mat);
        }
    }
}
