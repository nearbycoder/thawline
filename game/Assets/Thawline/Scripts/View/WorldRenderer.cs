using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Thawline.View
{
    /// <summary>
    /// Keeps a W x H render texture of display codes in sync with the simulation by streaming dirty
    /// 64x64 chunks through a small CPU staging atlas, then draws the disc with the World shader.
    /// </summary>
    public sealed class WorldRenderer : MonoBehaviour
    {
        World world;
        RenderTexture rt;
        // A small ring of staging atlases + meshes: up to two batches can be uploaded in one frame (loading) without
        // overwriting data the GPU has not consumed yet. More than that in one frame reuses an atlas the GPU has not
        // copied from yet, and those chunks come out wrong. Each ring slot has three atlas heights
        // (1, a quarter and all of the rows) because Apply sends the whole texture: a frame that changed a dozen
        // chunks uploads a 1-row strip, not the full atlas.
        const int Ring = 3, Sizes = 3;
        readonly Texture2D[] atlases = new Texture2D[Ring * Sizes];
        readonly Material[] copyMats = new Material[Ring * Sizes];
        readonly int[] atlasRows = new int[Sizes];
        readonly Mesh[] meshes = new Mesh[Ring];
        int ringIndex;
        int atlasSize, perRow, maxPerBatch;
        int[] chunkBuf, rectBuf;
        Vector3[] cv;
        Vector2[] cuv;
        int[] ci;
        Material worldMat;
        CommandBuffer cmd;
        GameObject quad;
        public Material Material => worldMat;
        public RenderTexture Texture => rt;
        public int PendingChunks => world == null ? 0 : world.DirtyCount;

        static readonly int IdWorldTex = Shader.PropertyToID("_WorldTex");
        static readonly int IdWorldSize = Shader.PropertyToID("_WorldSize");
        static readonly int IdPal = Shader.PropertyToID("_Pal");
        static readonly int IdParams = Shader.PropertyToID("_Params");
        static readonly int IdWater = Shader.PropertyToID("_Water");
        static readonly int IdCaustic = Shader.PropertyToID("_Caustic");
        static readonly int IdCenter = Shader.PropertyToID("_Center");
        static readonly int IdLightTex = Shader.PropertyToID("_LightTex");

        public void Init(World w, bool lowEnd)
        {
            Release();
            world = w;
            var fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RG16) ? RenderTextureFormat.RG16 : RenderTextureFormat.ARGB32;
            rt = new RenderTexture(w.W, w.H, 0, fmt, RenderTextureReadWrite.Linear)
            {
                name = "WorldRT", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false,
            };
            rt.Create();
            var clear = new CommandBuffer();
            clear.SetRenderTarget(rt);
            clear.ClearRenderTarget(false, true, new Color(Disp.Void / 255f, 1f, 0, 0));
            Graphics.ExecuteCommandBuffer(clear);
            clear.Release();

            atlasSize = lowEnd ? 512 : 1024;
            perRow = atlasSize / World.ChunkSize;
            maxPerBatch = perRow * perRow;
            var shader = Resources.Load<Shader>("Shaders/Copy");
            atlasRows[0] = 1; atlasRows[1] = Mathf.Max(2, perRow / 4); atlasRows[2] = perRow;
            for (int r = 0; r < Ring; r++)
            {
                for (int z = 0; z < Sizes; z++)
                {
                    var tex = new Texture2D(atlasSize, atlasRows[z] * World.ChunkSize, fmt == RenderTextureFormat.RG16 ? TextureFormat.RG16 : TextureFormat.RGBA32, false, true)
                    {
                        name = "WorldStaging" + r + "_" + atlasRows[z], filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                    };
                    atlases[r * Sizes + z] = tex;
                    copyMats[r * Sizes + z] = new Material(shader) { mainTexture = tex };
                }
                meshes[r] = new Mesh { name = "ChunkCopy" + r, indexFormat = IndexFormat.UInt32 };
                meshes[r].MarkDynamic();
            }
            ringIndex = 0;
            chunkBuf = new int[maxPerBatch];
            rectBuf = new int[maxPerBatch];
            cv = new Vector3[maxPerBatch * 4];
            cuv = new Vector2[maxPerBatch * 4];
            ci = new int[maxPerBatch * 6];
            for (int i = 0; i < maxPerBatch; i++)
            {
                ci[i * 6 + 0] = i * 4 + 0; ci[i * 6 + 1] = i * 4 + 1; ci[i * 6 + 2] = i * 4 + 2;
                ci[i * 6 + 3] = i * 4 + 0; ci[i * 6 + 4] = i * 4 + 2; ci[i * 6 + 5] = i * 4 + 3;
            }
            cmd = new CommandBuffer { name = "WorldUpload" };

            worldMat = new Material(Resources.Load<Shader>("Shaders/World"));
            worldMat.SetTexture(IdWorldTex, rt);
            worldMat.SetVector(IdWorldSize, new Vector4(w.W, w.H, 1f / w.W, 1f / w.H));
            worldMat.SetVector(IdCenter, new Vector4(w.Cx, w.Cy, w.Radius, 0));
            worldMat.SetVectorArray(IdPal, BuildPalette());
            worldMat.SetVector(IdWater, Lin(new Color32(9, 30, 42, 255)));
            worldMat.SetVector(IdCaustic, Lin(new Color32(70, 170, 190, 255)) * 0.22f);
            worldMat.SetTexture(IdLightTex, Texture2D.blackTexture);

            if (quad == null)
            {
                quad = new GameObject("WorldQuad");
                quad.transform.SetParent(transform, false);
                quad.AddComponent<MeshFilter>();
                var mr = quad.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.sortingOrder = -100;
            }
            var m = new Mesh { name = "WorldQuad" };
            m.vertices = new[] { new Vector3(0, 0, 0), new Vector3(0, w.H, 0), new Vector3(w.W, w.H, 0), new Vector3(w.W, 0, 0) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.bounds = new Bounds(new Vector3(w.W / 2f, w.H / 2f, 0), new Vector3(w.W, w.H, 10));
            quad.GetComponent<MeshFilter>().sharedMesh = m;
            quad.GetComponent<MeshRenderer>().sharedMaterial = worldMat;
            w.MarkAllDirty();
        }

        static Vector4 Lin(Color32 c) { Color l = ((Color)c).linear; return new Vector4(l.r, l.g, l.b, 1); }

        public static Vector4[] BuildPalette()
        {
            var pal = new Vector4[32];
            pal[0] = Lin(new Color32(9, 30, 42, 255));
            pal[1] = Lin(new Color32(3, 5, 10, 255));
            pal[2] = Lin(new Color32(14, 20, 38, 255));
            for (int t = 1; t <= 10; t++) pal[Disp.TierBase + t] = Lin(Palette.Tier[t]);
            pal[Disp.Rime] = Lin(Palette.Rime) * 1.1f;
            pal[Disp.Shard] = Lin(Palette.Shard);
            pal[Disp.Crystal] = Lin(Palette.Crystal);
            pal[Disp.Relic] = Lin(Palette.Relic);
            pal[Disp.Dawn] = Lin(Palette.Dawn);
            pal[Disp.HiddenRime] = pal[2];
            for (int i = 0; i < 32; i++) pal[i].w = 1;
            return pal;
        }

        public void SetLightTexture(Texture t) { if (worldMat) worldMat.SetTexture(IdLightTex, t ? t : Texture2D.blackTexture); }

        public void SetParams(float time, float dawn, float light, float detail)
        {
            if (worldMat) worldMat.SetVector(IdParams, new Vector4(time, dawn, light, detail));
        }

        /// <summary>Upload up to one atlas worth of dirty chunks. Returns how many were uploaded.</summary>
        public int UploadDirty(int budget)
        {
            if (world == null || world.DirtyCount == 0) return 0;
            int n = world.PopDirty(chunkBuf, rectBuf, Mathf.Min(budget, maxPerBatch));
            if (n == 0) return 0;
            int rows = (n + perRow - 1) / perRow, z = 0;
            while (atlasRows[z] < rows) z++;
            var atlas = atlases[ringIndex * Sizes + z];
            var copyMat = copyMats[ringIndex * Sizes + z];
            var copyMesh = meshes[ringIndex];
            ringIndex = (ringIndex + 1) % Ring;
            var data = atlas.GetPixelData<byte>(0);
            int bpp = atlas.format == TextureFormat.RG16 ? 2 : 4;
            FillAtlas(data, n, bpp);
            atlas.Apply(false, false);

            int cs = World.ChunkSize;
            float inv = 1f / atlasSize, invH = 1f / atlas.height;
            for (int i = 0; i < n; i++)
            {
                // copy only the changed rectangle of the chunk (FillAtlas wrote just that part of its slot)
                int c = chunkBuf[i], r = rectBuf[i];
                int rx0 = r & 255, rx1 = ((r >> 8) & 255) + 1, ry0 = (r >> 16) & 255, ry1 = ((r >> 24) & 255) + 1;
                int cx = c % world.ChunksX, cy = c / world.ChunksX;
                float x0 = cx * cs + rx0, y0 = cy * cs + ry0, x1 = cx * cs + rx1, y1 = cy * cs + ry1;
                int ax = (i % perRow) * cs, ay = (i / perRow) * cs;
                float u0 = (ax + rx0) * inv, v0 = (ay + ry0) * invH, u1 = (ax + rx1) * inv, v1 = (ay + ry1) * invH;
                int b = i * 4;
                cv[b + 0] = new Vector3(x0, y0, 0); cuv[b + 0] = new Vector2(u0, v0);
                cv[b + 1] = new Vector3(x0, y1, 0); cuv[b + 1] = new Vector2(u0, v1);
                cv[b + 2] = new Vector3(x1, y1, 0); cuv[b + 2] = new Vector2(u1, v1);
                cv[b + 3] = new Vector3(x1, y0, 0); cuv[b + 3] = new Vector2(u1, v0);
            }
            copyMesh.Clear(false);
            copyMesh.SetVertices(cv, 0, n * 4, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            copyMesh.SetUVs(0, cuv, 0, n * 4, MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            copyMesh.SetIndices(ci, 0, n * 6, MeshTopology.Triangles, 0, false);

            cmd.Clear();
            cmd.SetRenderTarget(rt);
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(0, world.W, 0, world.H, -1, 1));
            cmd.DrawMesh(copyMesh, Matrix4x4.identity, copyMat, 0, 0);
            Graphics.ExecuteCommandBuffer(cmd);
            return n;
        }

        // One chunk row at a time: encode into a managed buffer through the lookup tables, then copy the row into
        // the staging texture in one go (much cheaper than writing the NativeArray a byte at a time).
        byte[] rowBuf;

        void FillAtlas(NativeArray<byte> data, int n, int bpp)
        {
            var K = world.K;
            var Hp = world.Hp;
            var codeLut = World.CodeLut;
            var hpLut = World.HpLut;
            int W = world.W, H = world.H;
            int cs = World.ChunkSize;
            int stride = atlasSize * bpp;
            int rowBytes = cs * bpp;
            if (rowBuf == null || rowBuf.Length != rowBytes) rowBuf = new byte[rowBytes];
            var buf = rowBuf;
            for (int i = 0; i < n; i++)
            {
                int c = chunkBuf[i], r = rectBuf[i];
                int rx0 = r & 255, rx1 = ((r >> 8) & 255) + 1, ry0 = (r >> 16) & 255, ry1 = ((r >> 24) & 255) + 1;
                int cx = c % world.ChunksX, cy = c / world.ChunksX;
                int ax = (i % perRow) * cs, ay = (i / perRow) * cs;
                int x0 = cx * cs, inside = Mathf.Clamp(W - x0, rx0, rx1);
                int bytes = (rx1 - rx0) * bpp;
                for (int y = ry0; y < ry1; y++)
                {
                    int wy = cy * cs + y;
                    int o = (ay + y) * stride + (ax + rx0) * bpp;
                    if (wy >= H)
                    {
                        System.Array.Clear(buf, 0, bytes);
                        NativeArray<byte>.Copy(buf, 0, data, o, bytes);
                        continue;
                    }
                    int idx = wy * W + x0 + rx0;
                    int b = 0;
                    for (int x = rx0; x < inside; x++, idx++, b += bpp)
                    {
                        byte k = K[idx];
                        buf[b] = codeLut[k];
                        buf[b + 1] = hpLut[((k & Cell.KindMask) << 8) | Hp[idx]];
                    }
                    for (int x = inside; x < rx1; x++, b += bpp) { buf[b] = Disp.Void; buf[b + 1] = 255; }
                    NativeArray<byte>.Copy(buf, 0, data, o, bytes);
                }
            }
        }

        void Release()
        {
            if (rt) { rt.Release(); Destroy(rt); }
            for (int r = 0; r < atlases.Length; r++)
            {
                if (atlases[r]) Destroy(atlases[r]);
                if (copyMats[r]) Destroy(copyMats[r]);
                atlases[r] = null; copyMats[r] = null;
            }
            for (int r = 0; r < Ring; r++)
            {
                if (meshes[r]) Destroy(meshes[r]);
                meshes[r] = null;
            }
            if (worldMat) Destroy(worldMat);
            cmd?.Release();
            cmd = null;
        }

        void OnDestroy() => Release();
    }
}
