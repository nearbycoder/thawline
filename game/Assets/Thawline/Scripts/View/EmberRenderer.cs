using UnityEngine;
using UnityEngine.Rendering;

namespace Thawline.View
{
    /// <summary>Draws every ember as an additive orb with a short motion trail, interpolated between sim steps.</summary>
    public sealed class EmberRenderer : MonoBehaviour
    {
        GlowMesh glow;
        Material mat;
        Color32[] typeCol;
        public float Brightness = 1f;

        void Awake()
        {
            glow = new GlowMesh("Embers", 1024);
            var mesh = glow.Mesh;
            mat = new Material(Resources.Load<Shader>("Shaders/Glow"));
            var mf = gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.sortingOrder = 10;
            typeCol = new Color32[Palette.Ember.Length];
            for (int i = 0; i < typeCol.Length; i++) typeCol[i] = ((Color)Palette.Ember[i]).linear;
        }

        /// <param name="alpha">interpolation between last step and current</param>
        /// <param name="cellsPerPixel">world units per screen pixel (for minimum on-screen size)</param>
        public void Draw(Simulation sim, float alpha, float cellsPerPixel, Rect view, float time)
        {
            int n = sim.Count;
            glow.Ensure(n * 2 + 8);
            var vs = glow.Verts;
            int q = 0;
            float minSize = cellsPerPixel * 5f;
            float pad = 8f;
            float xmin = view.xMin - pad, xmax = view.xMax + pad, ymin = view.yMin - pad, ymax = view.yMax + pad;
            var embers = sim.Embers;
            float heat = sim.HeatwaveLeft > 0 ? 1.6f : 1f;
            for (int i = 0; i < n; i++)
            {
                ref var e = ref embers[i];
                float x = Mathf.LerpUnclamped(e.px, (float)e.x, alpha);
                float y = Mathf.LerpUnclamped(e.py, (float)e.y, alpha);
                if (x < xmin || x > xmax || y < ymin || y > ymax) continue;
                int k = e.kind;
                Color32 c = typeCol[k];
                float size, inten, trailLen;
                switch ((EK)k)
                {
                    case EK.Spark: size = 0.9f; inten = 1.4f * Mathf.Clamp01(e.life * 3f); trailLen = 1.5f; break;
                    case EK.Dowser: size = 2.6f; inten = 2.2f + 0.6f * Mathf.Sin(time * 14f); trailLen = 10f; break;
                    case EK.Seeker: size = 3.2f; inten = 2.6f + 0.5f * Mathf.Sin(time * 6f + i); trailLen = 7f; break;
                    case EK.Comet: size = 1.9f; inten = 2.0f; trailLen = 8f; break;
                    case EK.Lance: size = 1.7f; inten = 2.0f; trailLen = 4f; break;
                    case EK.Nova: size = 2.2f + (e.blastT > 0 ? 0f : 0.35f); inten = 2.0f; trailLen = 2.5f; break;
                    default: size = 1.8f; inten = 1.8f; trailLen = 2.8f; break;
                }
                if ((e.flags & 1) != 0) inten *= 0.35f;
                inten *= heat * Brightness;
                if (size < minSize) { inten *= Mathf.Lerp(1f, 0.85f, (minSize - size) / minSize); size = minSize; }

                // trail
                float vx = (float)e.vx, vy = (float)e.vy;
                float tl = Mathf.Max(trailLen, minSize * 1.2f);
                if (k == (int)EK.Spark || k == (int)EK.Dowser || tl > 0.5f)
                {
                    float w = size * 0.32f;
                    GlowMesh.Band(vs, q++, x, y, x - vx * tl, y - vy * tl, -vy * w, vx * w, 1f, inten * 0.75f, c);
                }
                GlowMesh.Square(vs, q++, x, y, size, 0f, inten, c);
            }
            glow.Upload(q);
        }

        void OnDestroy()
        {
            if (glow != null) Destroy(glow.Mesh);
            if (mat) Destroy(mat);
        }
    }
}
