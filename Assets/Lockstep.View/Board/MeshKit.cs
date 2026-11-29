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

        /// <summary>Axis-aligned box around <paramref name="center"/>.</summary>
        public void Box(int sub, Vector3 center, Vector3 size)
        {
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

        /// <summary>Upright cylinder standing on <paramref name="baseCenter"/>.</summary>
        public void Cylinder(int sub, Vector3 baseCenter, float radius, float height, int segments)
        {
            Vector3 P(int i, float y)
            {
                float a = i * Mathf.PI * 2f / segments;
                return baseCenter + new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius);
            }
            Vector3 top = baseCenter + Vector3.up * height;
            for (int i = 0; i < segments; i++)
            {
                Quad(sub, P(i, 0f), P(i, height), P(i + 1, height), P(i + 1, 0f));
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
