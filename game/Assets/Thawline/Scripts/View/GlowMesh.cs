using UnityEngine;
using UnityEngine.Rendering;

namespace Thawline.View
{
    /// <summary>One corner of an additive glow quad (see Glow.shader): position, colour, uv = (x, y, shape, intensity).</summary>
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct GlowVertex
    {
        public float x, y, z;
        public Color32 c;
        public float u, v, shape, inten;
    }

    /// <summary>
    /// A dynamic mesh of glow quads for the ember and effect renderers. The vertex buffer has a fixed capacity and the
    /// indices never change, so a frame uploads only the interleaved vertices it uses: no index upload, no buffer
    /// reallocation, one copy instead of three.
    /// </summary>
    public sealed class GlowMesh
    {
        public readonly Mesh Mesh;
        /// <summary>Four vertices per quad. Grows in Ensure, so read it after calling Ensure.</summary>
        public GlowVertex[] Verts = new GlowVertex[0];
        public int Capacity { get; private set; }

        static readonly Bounds Everywhere = new Bounds(Vector3.zero, new Vector3(1e6f, 1e6f, 100));
        const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices
            | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        public GlowMesh(string name, int quads)
        {
            Mesh = new Mesh { name = name };
            Mesh.MarkDynamic();
            Ensure(quads);
        }

        /// <summary>Make room for at least this many quads.</summary>
        public void Ensure(int quads)
        {
            if (quads <= Capacity) return;
            Capacity = Mathf.NextPowerOfTwo(Mathf.Max(quads, 64));
            Verts = new GlowVertex[Capacity * 4];
            Mesh.SetVertexBufferParams(Capacity * 4,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4));
            int count = Capacity * 6;
            if (Capacity * 4 <= 65536)
            {
                var idx = new ushort[count];
                for (int i = 0, v = 0; i < count; i += 6, v += 4)
                {
                    idx[i] = (ushort)v; idx[i + 1] = (ushort)(v + 1); idx[i + 2] = (ushort)(v + 2);
                    idx[i + 3] = (ushort)v; idx[i + 4] = (ushort)(v + 2); idx[i + 5] = (ushort)(v + 3);
                }
                Mesh.SetIndexBufferParams(count, IndexFormat.UInt16);
                Mesh.SetIndexBufferData(idx, 0, 0, count, Quiet);
            }
            else
            {
                var idx = new int[count];
                for (int i = 0, v = 0; i < count; i += 6, v += 4)
                {
                    idx[i] = v; idx[i + 1] = v + 1; idx[i + 2] = v + 2;
                    idx[i + 3] = v; idx[i + 4] = v + 2; idx[i + 5] = v + 3;
                }
                Mesh.SetIndexBufferParams(count, IndexFormat.UInt32);
                Mesh.SetIndexBufferData(idx, 0, 0, count, Quiet);
            }
            Mesh.subMeshCount = 1;
            Mesh.SetSubMesh(0, new SubMeshDescriptor(0, 0), Quiet);
            Mesh.bounds = Everywhere;
        }

        /// <summary>Send the first quads to the GPU and draw only those.</summary>
        public void Upload(int quads)
        {
            if (quads > 0) Mesh.SetVertexBufferData(Verts, 0, 0, quads * 4, 0, Quiet);
            Mesh.SetSubMesh(0, new SubMeshDescriptor(0, quads * 6), Quiet);
            Mesh.bounds = Everywhere;
        }

        /// <summary>An axis-aligned square of half-size s around (x, y), local coords -1..1.</summary>
        public static void Square(GlowVertex[] vs, int q, float x, float y, float s, float shape, float inten, Color32 c)
        {
            int b = q * 4;
            ref var v0 = ref vs[b];
            v0.x = x - s; v0.y = y - s; v0.z = 0; v0.c = c; v0.u = -1; v0.v = -1; v0.shape = shape; v0.inten = inten;
            ref var v1 = ref vs[b + 1];
            v1.x = x - s; v1.y = y + s; v1.z = 0; v1.c = c; v1.u = -1; v1.v = 1; v1.shape = shape; v1.inten = inten;
            ref var v2 = ref vs[b + 2];
            v2.x = x + s; v2.y = y + s; v2.z = 0; v2.c = c; v2.u = 1; v2.v = 1; v2.shape = shape; v2.inten = inten;
            ref var v3 = ref vs[b + 3];
            v3.x = x + s; v3.y = y - s; v3.z = 0; v3.c = c; v3.u = 1; v3.v = -1; v3.shape = shape; v3.inten = inten;
        }

        /// <summary>A band from (x, y) to (x2, y2), half-width along (nx, ny); local x runs 0 -> 1 along it, y -1..1 across.</summary>
        public static void Band(GlowVertex[] vs, int q, float x, float y, float x2, float y2, float nx, float ny, float shape, float inten, Color32 c)
        {
            int b = q * 4;
            ref var v0 = ref vs[b];
            v0.x = x + nx; v0.y = y + ny; v0.z = 0; v0.c = c; v0.u = 0; v0.v = 1; v0.shape = shape; v0.inten = inten;
            ref var v1 = ref vs[b + 1];
            v1.x = x - nx; v1.y = y - ny; v1.z = 0; v1.c = c; v1.u = 0; v1.v = -1; v1.shape = shape; v1.inten = inten;
            ref var v2 = ref vs[b + 2];
            v2.x = x2 - nx; v2.y = y2 - ny; v2.z = 0; v2.c = c; v2.u = 1; v2.v = -1; v2.shape = shape; v2.inten = inten;
            ref var v3 = ref vs[b + 3];
            v3.x = x2 + nx; v3.y = y2 + ny; v3.z = 0; v3.c = c; v3.u = 1; v3.v = 1; v3.shape = shape; v3.inten = inten;
        }
    }
}
