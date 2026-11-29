using System.Collections.Generic;
using UnityEngine;

namespace Lockstep.View
{
    /// <summary>
    /// Builds faceted low-poly meshes from boxes, tapered boxes and cylinders. Every face gets its
    /// own vertices and normal (flat shading), and each part goes into a chosen submesh so it can
    /// take its own material.
    /// </summary>
    public sealed class MeshKit
    {
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Vector3> normals = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<int>[] triangles;

        /// <summary>
        /// Applied to every part added from now on. Set it to lay a cylinder on its side or to
        /// place a part; UVs are worked out after it, so textures stay in world scale.
        /// </summary>
        public Matrix4x4 Transform = Matrix4x4.identity;

        public MeshKit(int submeshes)
        {
            triangles = new List<int>[submeshes];
            for (int i = 0; i < submeshes; i++) triangles[i] = new List<int>();
        }

        /// <summary>A quad given clockwise as seen from outside (Unity's front-face winding).</summary>
        public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            a = Transform.MultiplyPoint3x4(a);
            b = Transform.MultiplyPoint3x4(b);
            c = Transform.MultiplyPoint3x4(c);
            d = Transform.MultiplyPoint3x4(d);
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            AddQuad(sub, a, b, c, d, n, Planar(a, n), Planar(b, n), Planar(c, n), Planar(d, n));
        }

        /// <summary>A quad with its own UVs, e.g. stripes running along an edge.</summary>
        public void QuadUV(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            a = Transform.MultiplyPoint3x4(a);
            b = Transform.MultiplyPoint3x4(b);
            c = Transform.MultiplyPoint3x4(c);
            d = Transform.MultiplyPoint3x4(d);
            AddQuad(sub, a, b, c, d, Vector3.Cross(b - a, c - a).normalized, ua, ub, uc, ud);
        }

        void AddQuad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            int i = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            normals.Add(n); normals.Add(n); normals.Add(n); normals.Add(n);
            uvs.Add(ua); uvs.Add(ub); uvs.Add(uc); uvs.Add(ud);
            triangles[sub].AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
        }

        void Tri(int sub, Vector3 a, Vector3 b, Vector3 c)
        {
            a = Transform.MultiplyPoint3x4(a);
            b = Transform.MultiplyPoint3x4(b);
            c = Transform.MultiplyPoint3x4(c);
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            int i = vertices.Count;
            foreach (Vector3 v in new[] { a, b, c })
            {
                vertices.Add(v);
                normals.Add(n);
                uvs.Add(Planar(v, n));
            }
            triangles[sub].AddRange(new[] { i, i + 1, i + 2 });
        }

        static Vector2 Planar(Vector3 v, Vector3 n)
        {
            Vector3 a = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
            if (a.y >= a.x && a.y >= a.z) return new Vector2(v.x, v.z);
            if (a.x >= a.z) return new Vector2(v.z, v.y);
            return new Vector2(v.x, v.y);
        }

        /// <summary>
        /// When above zero, <see cref="Box"/> bevels its edges by up to this much (less on thin
        /// parts, so a 1 cm trim strip doesn't turn into a sausage).
        /// </summary>
        public float AutoBevel;

        /// <summary>Axis-aligned box around <paramref name="center"/>.</summary>
        public void Box(int sub, Vector3 center, Vector3 size)
        {
            if (AutoBevel > 0f)
            {
                float thinnest = Mathf.Min(size.x, Mathf.Min(size.y, size.z));
                float bevel = Mathf.Min(AutoBevel, thinnest * 0.18f);
                if (bevel > 0.002f)
                {
                    Rounded(sub, center, size, bevel);
                    return;
                }
            }
            var footprint = new Vector2(size.x, size.z);
            Tapered(sub, center - new Vector3(0f, size.y / 2f, 0f), footprint, footprint, size.y);
        }

        /// <summary>
        /// A box whose top is <paramref name="top"/> wide/deep and bottom <paramref name="bottom"/>,
        /// standing on <paramref name="baseCenter"/>. <paramref name="topShift"/> slides the top along x/z.
        /// </summary>
        public void Tapered(int sub, Vector3 baseCenter, Vector2 bottom, Vector2 top, float height, Vector2 topShift = default)
        {
            Vector3 B(float sx, float sz) => baseCenter + new Vector3(sx * bottom.x / 2f, 0f, sz * bottom.y / 2f);
            Vector3 T(float sx, float sz) => baseCenter + new Vector3(sx * top.x / 2f + topShift.x, height, sz * top.y / 2f + topShift.y);
            Vector3 b0 = B(-1, -1), b1 = B(1, -1), b2 = B(1, 1), b3 = B(-1, 1);
            Vector3 t0 = T(-1, -1), t1 = T(1, -1), t2 = T(1, 1), t3 = T(-1, 1);
            Quad(sub, t0, t3, t2, t1); // top
            Quad(sub, b0, b1, b2, b3); // bottom
            Quad(sub, b2, t2, t3, b3); // +z
            Quad(sub, b0, t0, t1, b1); // -z
            Quad(sub, b1, t1, t2, b2); // +x
            Quad(sub, b3, t3, t0, b0); // -x
        }

        /// <summary>
        /// A box with every edge and corner cut at 45° by <paramref name="bevel"/>: still low-poly,
        /// but the edges catch the light instead of being knife-sharp.
        /// </summary>
        public void Rounded(int sub, Vector3 center, Vector3 size, float bevel)
        {
            Vector3 h = size / 2f;
            bevel = Mathf.Min(bevel, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * 0.9f);
            if (bevel <= 0.0005f) { Box(sub, center, size); return; }

            // Points on each face, inset by the bevel along the face's two other axes.
            Vector3 Fx(float sx, float sy, float sz) => center + new Vector3(sx * h.x, sy * (h.y - bevel), sz * (h.z - bevel));
            Vector3 Fy(float sx, float sy, float sz) => center + new Vector3(sx * (h.x - bevel), sy * h.y, sz * (h.z - bevel));
            Vector3 Fz(float sx, float sy, float sz) => center + new Vector3(sx * (h.x - bevel), sy * (h.y - bevel), sz * h.z);

            for (int s = -1; s <= 1; s += 2)
            {
                Outward(sub, center, Fx(s, -1, -1), Fx(s, -1, 1), Fx(s, 1, 1), Fx(s, 1, -1));
                Outward(sub, center, Fy(-1, s, -1), Fy(-1, s, 1), Fy(1, s, 1), Fy(1, s, -1));
                Outward(sub, center, Fz(-1, -1, s), Fz(-1, 1, s), Fz(1, 1, s), Fz(1, -1, s));
            }
            for (int a = -1; a <= 1; a += 2)
            for (int b = -1; b <= 1; b += 2)
            {
                Outward(sub, center, Fx(a, b, -1), Fx(a, b, 1), Fy(a, b, 1), Fy(a, b, -1)); // edges along z
                Outward(sub, center, Fy(-1, a, b), Fy(1, a, b), Fz(1, a, b), Fz(-1, a, b)); // edges along x
                Outward(sub, center, Fx(a, -1, b), Fx(a, 1, b), Fz(a, 1, b), Fz(a, -1, b)); // edges along y
            }
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                OutwardTri(sub, center, Fx(sx, sy, sz), Fy(sx, sy, sz), Fz(sx, sy, sz));
        }

        /// <summary>Adds a quad (any vertex order round its edge) wound so it faces away from <paramref name="inside"/>.</summary>
        public void Outward(int sub, Vector3 inside, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(n, (a + b + c + d) / 4f - inside) < 0f) Quad(sub, a, d, c, b);
            else Quad(sub, a, b, c, d);
        }

        /// <summary>A flat convex polygon, fanned from its centre, facing away from <paramref name="inside"/>.</summary>
        public void Polygon(int sub, Vector3 inside, IList<Vector3> ring)
        {
            Vector3 centre = Vector3.zero;
            foreach (Vector3 p in ring) centre += p;
            centre /= ring.Count;
            for (int i = 0; i < ring.Count; i++)
                OutwardTri(sub, inside, centre, ring[i], ring[(i + 1) % ring.Count]);
        }

        /// <summary>
        /// A band of <paramref name="width"/> along X wrapped round a closed profile in the YZ plane,
        /// like a track or a belt. U runs across the band (0..1) and V along it in model units, so a
        /// scrolling V offset moves the texture round the loop.
        /// </summary>
        public void Band(int sub, float x, float width, IList<Vector2> profile)
        {
            Vector2 mid = Vector2.zero;
            foreach (Vector2 p in profile) mid += p;
            mid /= profile.Count;
            float v = 0f, x0 = x - width / 2f, x1 = x + width / 2f;
            for (int i = 0; i < profile.Count; i++)
            {
                Vector2 p = profile[i], q = profile[(i + 1) % profile.Count];
                float v1 = v + Vector2.Distance(p, q);
                Vector3 a = new Vector3(x0, p.x, p.y), b = new Vector3(x1, p.x, p.y);
                Vector3 c = new Vector3(x1, q.x, q.y), d = new Vector3(x0, q.x, q.y);
                Vector3 outward = new Vector3(0f, (p.x + q.x) / 2f - mid.x, (p.y + q.y) / 2f - mid.y);
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) >= 0f)
                    QuadUV(sub, a, b, c, d, new Vector2(0f, v), new Vector2(1f, v), new Vector2(1f, v1), new Vector2(0f, v1));
                else
                    QuadUV(sub, a, d, c, b, new Vector2(0f, v), new Vector2(0f, v1), new Vector2(1f, v1), new Vector2(1f, v));
                v = v1;
            }
        }

        void OutwardTri(int sub, Vector3 inside, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(n, (a + b + c) / 3f - inside) < 0f) Tri(sub, a, c, b);
            else Tri(sub, a, b, c);
        }

        /// <summary>
        /// Upright cylinder standing on <paramref name="baseCenter"/>. Its sides are smooth-shaded
        /// (normals follow the curve), so a low segment count still reads as round.
        /// </summary>
        public void Cylinder(int sub, Vector3 baseCenter, float radius, float height, int segments)
        {
            Vector3 Dir(int i)
            {
                float a = i * Mathf.PI * 2f / segments;
                return new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            }
            Vector3 P(int i, float y) => baseCenter + Dir(i) * radius + Vector3.up * y;
            Vector3 top = baseCenter + Vector3.up * height;
            float circumference = Mathf.PI * 2f * radius;
            for (int i = 0; i < segments; i++)
            {
                Vector3 a = Transform.MultiplyPoint3x4(P(i, 0f)), b = Transform.MultiplyPoint3x4(P(i, height));
                Vector3 c = Transform.MultiplyPoint3x4(P(i + 1, height)), d = Transform.MultiplyPoint3x4(P(i + 1, 0f));
                Vector3 n0 = Transform.MultiplyVector(Dir(i)).normalized, n1 = Transform.MultiplyVector(Dir(i + 1)).normalized;
                float u0 = circumference * i / segments, u1 = circumference * (i + 1) / segments;
                int k = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                normals.Add(n0); normals.Add(n0); normals.Add(n1); normals.Add(n1);
                uvs.Add(new Vector2(u0, 0f)); uvs.Add(new Vector2(u0, height)); uvs.Add(new Vector2(u1, height)); uvs.Add(new Vector2(u1, 0f));
                triangles[sub].AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
                Tri(sub, top, P(i + 1, height), P(i, height));
                Tri(sub, baseCenter, P(i, 0f), P(i + 1, 0f));
            }
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = triangles.Length;
            for (int i = 0; i < triangles.Length; i++) mesh.SetTriangles(triangles[i], i);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
