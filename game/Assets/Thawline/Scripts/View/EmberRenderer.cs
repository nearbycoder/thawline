using UnityEngine;
using UnityEngine.Rendering;

namespace Thawline.View
{
    /// <summary>Draws every ember as an additive orb with a short motion trail, interpolated between sim steps.</summary>
    public sealed class EmberRenderer : MonoBehaviour
    {
        Mesh mesh;
        Vector3[] verts = new Vector3[0];
        Color[] cols = new Color[0];
        Vector4[] uvs = new Vector4[0];
        int[] idx = new int[0];
        int capacity;
        Material mat;
        Color[] typeCol;
        public float Brightness = 1f;

        void Awake()
        {
            mesh = new Mesh { name = "Embers", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            mat = new Material(Resources.Load<Shader>("Shaders/Glow"));
            var mf = gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            var mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.sortingOrder = 10;
            typeCol = new Color[Palette.Ember.Length];
            for (int i = 0; i < typeCol.Length; i++) typeCol[i] = ((Color)Palette.Ember[i]).linear;
        }

        void Ensure(int quads)
        {
            if (quads <= capacity) return;
            capacity = Mathf.NextPowerOfTwo(quads + 64);
            verts = new Vector3[capacity * 4];
            cols = new Color[capacity * 4];
            uvs = new Vector4[capacity * 4];
            idx = new int[capacity * 6];
            for (int i = 0; i < capacity; i++)
            {
                idx[i * 6 + 0] = i * 4 + 0; idx[i * 6 + 1] = i * 4 + 1; idx[i * 6 + 2] = i * 4 + 2;
                idx[i * 6 + 3] = i * 4 + 0; idx[i * 6 + 4] = i * 4 + 2; idx[i * 6 + 5] = i * 4 + 3;
            }
        }

        /// <param name="alpha">interpolation between last step and current</param>
        /// <param name="cellsPerPixel">world units per screen pixel (for minimum on-screen size)</param>
        public void Draw(Simulation sim, float alpha, float cellsPerPixel, Rect view, float time)
        {
            int n = sim.Count;
            Ensure(n * 2 + 8);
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
                Color c = typeCol[k];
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
                    float px = -vy * w, py = vx * w;
                    float tx = x - vx * tl, ty = y - vy * tl;
                    int b = q * 4;
                    verts[b + 0] = new Vector3(x + px, y + py, 0); uvs[b + 0] = new Vector4(0, 1, 1, inten * 0.75f);
                    verts[b + 1] = new Vector3(x - px, y - py, 0); uvs[b + 1] = new Vector4(0, -1, 1, inten * 0.75f);
                    verts[b + 2] = new Vector3(tx - px, ty - py, 0); uvs[b + 2] = new Vector4(1, -1, 1, inten * 0.75f);
                    verts[b + 3] = new Vector3(tx + px, ty + py, 0); uvs[b + 3] = new Vector4(1, 1, 1, inten * 0.75f);
                    cols[b] = cols[b + 1] = cols[b + 2] = cols[b + 3] = c;
                    q++;
                }
                {
                    float h = size;
                    int b = q * 4;
                    verts[b + 0] = new Vector3(x - h, y - h, 0); uvs[b + 0] = new Vector4(-1, -1, 0, inten);
                    verts[b + 1] = new Vector3(x - h, y + h, 0); uvs[b + 1] = new Vector4(-1, 1, 0, inten);
                    verts[b + 2] = new Vector3(x + h, y + h, 0); uvs[b + 2] = new Vector4(1, 1, 0, inten);
                    verts[b + 3] = new Vector3(x + h, y - h, 0); uvs[b + 3] = new Vector4(1, -1, 0, inten);
                    cols[b] = cols[b + 1] = cols[b + 2] = cols[b + 3] = c;
                    q++;
                }
            }
            mesh.Clear(false);
            if (q == 0) return;
            var flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            mesh.SetVertices(verts, 0, q * 4, flags);
            mesh.SetColors(cols, 0, q * 4, flags);
            mesh.SetUVs(0, uvs, 0, q * 4, flags);
            mesh.SetIndices(idx, 0, q * 6, MeshTopology.Triangles, 0, false);
            mesh.bounds = new Bounds(view.center, new Vector3(view.width + 40, view.height + 40, 100));
        }

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            if (mat) Destroy(mat);
        }
    }
}
