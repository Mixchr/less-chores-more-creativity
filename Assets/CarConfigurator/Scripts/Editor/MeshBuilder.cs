using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CarConfig.EditorTools
{
    /// <summary>
    /// Small procedural mesh toolkit: lathe, polygon extrude, profile sweep, faceted shapes.
    /// Faces are oriented from an explicit outward direction, and normals are generated with an
    /// angle threshold, so builders never have to reason about winding or hard edges.
    /// </summary>
    public class MeshBuilder
    {
        public readonly List<Vector3> V = new();
        public readonly List<Vector2> UV = new();
        public readonly List<List<int>> Subs = new();

        List<int> S(int s)
        {
            while (Subs.Count <= s) Subs.Add(new List<int>());
            return Subs[s];
        }

        public int Add(Vector3 p, Vector2 uv) { V.Add(p); UV.Add(uv); return V.Count - 1; }

        public void Tri(int s, int a, int b, int c) { var l = S(s); l.Add(a); l.Add(b); l.Add(c); }

        public void TriOriented(int s, int a, int b, int c, Vector3 outward)
        {
            var n = Vector3.Cross(V[b] - V[a], V[c] - V[a]);
            if (Vector3.Dot(n, outward) < 0f) Tri(s, a, c, b); else Tri(s, a, b, c);
        }

        public void QuadOriented(int s, int a, int b, int c, int d, Vector3 outward)
        {
            TriOriented(s, a, b, c, outward);
            TriOriented(s, a, c, d, outward);
        }

        public void Append(MeshBuilder o, Matrix4x4 m, int subOffset = 0)
        {
            int baseIdx = V.Count;
            for (int i = 0; i < o.V.Count; i++) { V.Add(m.MultiplyPoint3x4(o.V[i])); UV.Add(o.UV[i]); }
            bool flip = m.determinant < 0f;
            for (int s = 0; s < o.Subs.Count; s++)
            {
                var src = o.Subs[s];
                var dst = S(s + subOffset);
                for (int t = 0; t < src.Count; t += 3)
                {
                    dst.Add(baseIdx + src[t]);
                    if (flip) { dst.Add(baseIdx + src[t + 2]); dst.Add(baseIdx + src[t + 1]); }
                    else { dst.Add(baseIdx + src[t + 1]); dst.Add(baseIdx + src[t + 2]); }
                }
            }
        }

        public void EnsureSubmeshes(int count) { if (count > 0) S(count - 1); }

        // ------------------------------------------------------------------ finalize

        static Vector3Int Q(Vector3 p, float scale = 1e4f) =>
            new Vector3Int(Mathf.RoundToInt(p.x * scale), Mathf.RoundToInt(p.y * scale), Mathf.RoundToInt(p.z * scale));

        /// <summary>
        /// Builds a Unity mesh; vertices at the same position share normals when their faces differ by less than smoothAngle.
        /// Vertex colours are always written (the project's car shaders read vertex colour as ambient occlusion):
        /// white unless <paramref name="occlusion"/> returns a value in [0,1] from (position, normal).
        /// </summary>
        public Mesh ToMesh(string name, float smoothAngle = 35f, Func<Vector3, Vector3, float> occlusion = null)
        {
            var faces = new List<(int s, int a, int b, int c)>();
            for (int s = 0; s < Subs.Count; s++)
                for (int t = 0; t < Subs[s].Count; t += 3)
                    faces.Add((s, Subs[s][t], Subs[s][t + 1], Subs[s][t + 2]));

            var fn = new Vector3[faces.Count];
            var valid = new bool[faces.Count];
            for (int f = 0; f < faces.Count; f++)
            {
                var (_, a, b, c) = faces[f];
                var n = Vector3.Cross(V[b] - V[a], V[c] - V[a]);
                valid[f] = n.sqrMagnitude > 1e-14f;
                fn[f] = valid[f] ? n.normalized : Vector3.zero;
            }

            var map = new Dictionary<Vector3Int, List<(int f, int corner)>>();
            for (int f = 0; f < faces.Count; f++)
            {
                if (!valid[f]) continue;
                var (_, a, b, c) = faces[f];
                AddCorner(map, a, f, 0);
                AddCorner(map, b, f, 1);
                AddCorner(map, c, f, 2);
            }

            float cosT = Mathf.Cos(smoothAngle * Mathf.Deg2Rad);
            var outPos = new List<Vector3>();
            var outUV = new List<Vector2>();
            var outN = new List<Vector3>();
            var outSubs = new List<List<int>>();
            for (int s = 0; s < Subs.Count; s++) outSubs.Add(new List<int>());
            var dedupe = new Dictionary<(int, Vector3Int), int>();

            for (int f = 0; f < faces.Count; f++)
            {
                if (!valid[f]) continue;
                var face = faces[f];
                int[] corners = { face.a, face.b, face.c };
                foreach (int vi in corners)
                {
                    var sum = Vector3.zero;
                    foreach (var (g, corner) in map[Q(V[vi])])
                    {
                        if (Vector3.Dot(fn[f], fn[g]) < cosT) continue;
                        sum += fn[g] * CornerAngle(faces[g], corner);
                    }
                    var n = sum.sqrMagnitude > 1e-12f ? sum.normalized : fn[f];
                    var key = (vi, Q(n, 1000f));
                    if (!dedupe.TryGetValue(key, out int idx))
                    {
                        idx = outPos.Count;
                        outPos.Add(V[vi]); outUV.Add(UV[vi]); outN.Add(n);
                        dedupe[key] = idx;
                    }
                    outSubs[face.s].Add(idx);
                }
            }

            var mesh = new Mesh { name = name };
            if (outPos.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(outPos);
            mesh.SetNormals(outN);
            mesh.SetUVs(0, outUV);
            var colors = new List<Color>(outPos.Count);
            for (int i = 0; i < outPos.Count; i++)
            {
                float ao = occlusion != null ? Mathf.Clamp01(occlusion(outPos[i], outN[i])) : 1f;
                colors.Add(new Color(ao, ao, ao, 1f));
            }
            mesh.SetColors(colors);
            mesh.subMeshCount = Math.Max(1, outSubs.Count);
            for (int s = 0; s < outSubs.Count; s++) mesh.SetTriangles(outSubs[s], s, false);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.Optimize();
            return mesh;
        }

        void AddCorner(Dictionary<Vector3Int, List<(int, int)>> map, int vi, int f, int corner)
        {
            var key = Q(V[vi]);
            if (!map.TryGetValue(key, out var list)) map[key] = list = new List<(int, int)>();
            list.Add((f, corner));
        }

        float CornerAngle((int s, int a, int b, int c) face, int corner)
        {
            Vector3 p0 = V[face.a], p1 = V[face.b], p2 = V[face.c];
            Vector3 o, u, w;
            switch (corner)
            {
                case 0: o = p0; u = p1; w = p2; break;
                case 1: o = p1; u = p2; w = p0; break;
                default: o = p2; u = p0; w = p1; break;
            }
            return Vector3.Angle(u - o, w - o) * Mathf.Deg2Rad + 1e-4f;
        }

        // ================================================================== primitives

        /// <summary>
        /// Revolve a (radius, height) profile around +Y. The profile must be ordered so that the outside
        /// of the surface is to the RIGHT of the direction of travel (i.e. counter-clockwise for a closed
        /// cross-section drawn with r to the right and y up). Angle 0 = +Z, increasing toward +X.
        /// </summary>
        public static void Lathe(MeshBuilder mb, int sub, IList<Vector2> prof, int segs, bool closed = false,
            Func<float, int, float> radial = null, float planarUV = 0f, float vScale = 1f)
        {
            int n = prof.Count;
            int pc = closed ? n + 1 : n;
            var len = new float[pc];
            for (int i = 1; i < pc; i++) len[i] = len[i - 1] + Vector2.Distance(prof[(i - 1) % n], prof[i % n]);

            var idx = new int[segs + 1, pc];
            for (int j = 0; j <= segs; j++)
            {
                float phi = j / (float)segs * Mathf.PI * 2f;
                float sn = Mathf.Sin(phi), cs = Mathf.Cos(phi);
                for (int i = 0; i < pc; i++)
                {
                    var p = prof[i % n];
                    float r = p.x + (radial != null ? radial(phi, i % n) : 0f);
                    var pos = new Vector3(r * sn, p.y, r * cs);
                    var uv = planarUV > 0f
                        ? new Vector2(pos.x * planarUV + 0.5f, pos.z * planarUV + 0.5f)
                        : new Vector2(j / (float)segs, len[i] * vScale);
                    idx[j, i] = mb.Add(pos, uv);
                }
            }

            for (int j = 0; j < segs; j++)
            {
                float phi = (j + 0.5f) / segs * Mathf.PI * 2f;
                float sn = Mathf.Sin(phi), cs = Mathf.Cos(phi);
                for (int i = 0; i < pc - 1; i++)
                {
                    var d = prof[(i + 1) % n] - prof[i % n];
                    var n2 = new Vector2(d.y, -d.x);
                    var outward = new Vector3(n2.x * sn, n2.y, n2.x * cs);
                    mb.QuadOriented(sub, idx[j, i], idx[j, i + 1], idx[j + 1, i + 1], idx[j + 1, i], outward);
                }
            }
        }

        public static float SignedArea(IList<Vector2> poly)
        {
            float a = 0f;
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                a += p.x * q.y - q.x * p.y;
            }
            return a * 0.5f;
        }

        static float Cross2(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        static bool PointInTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross2(b - a, p - a), d2 = Cross2(c - b, p - b), d3 = Cross2(a - c, p - c);
            bool neg = d1 < -1e-9f || d2 < -1e-9f || d3 < -1e-9f;
            bool pos = d1 > 1e-9f || d2 > 1e-9f || d3 > 1e-9f;
            return !(neg && pos);
        }

        /// <summary>Ear-clipping triangulation of a simple polygon. Returns index triples (orientation arbitrary).</summary>
        public static List<int> Triangulate(IList<Vector2> poly)
        {
            var res = new List<int>();
            var idx = new List<int>();
            for (int i = 0; i < poly.Count; i++) idx.Add(i);
            bool ccw = SignedArea(poly) > 0f;
            int guard = 0;
            while (idx.Count > 3 && guard++ < 100000)
            {
                int m = idx.Count;
                bool found = false;
                for (int k = 0; k < m; k++)
                {
                    int i0 = idx[(k - 1 + m) % m], i1 = idx[k], i2 = idx[(k + 1) % m];
                    Vector2 a = poly[i0], b = poly[i1], c = poly[i2];
                    float cr = Cross2(b - a, c - b);
                    if (ccw ? cr <= 1e-10f : cr >= -1e-10f) continue;
                    bool inside = false;
                    foreach (int j in idx)
                    {
                        if (j == i0 || j == i1 || j == i2) continue;
                        if (PointInTri(poly[j], a, b, c)) { inside = true; break; }
                    }
                    if (inside) continue;
                    res.Add(i0); res.Add(i1); res.Add(i2);
                    idx.RemoveAt(k);
                    found = true;
                    break;
                }
                if (found) continue;
                // drop a collinear vertex, otherwise give up
                bool dropped = false;
                for (int k = 0; k < m; k++)
                {
                    Vector2 a = poly[idx[(k - 1 + m) % m]], b = poly[idx[k]], c = poly[idx[(k + 1) % m]];
                    if (Mathf.Abs(Cross2(b - a, c - b)) <= 1e-10f) { idx.RemoveAt(k); dropped = true; break; }
                }
                if (!dropped) break;
            }
            if (idx.Count == 3) { res.Add(idx[0]); res.Add(idx[1]); res.Add(idx[2]); }
            return res;
        }

        /// <summary>
        /// Extrude a 2D polygon along a depth axis. map(p, depth) turns a 2D point + depth into 3D (must be affine).
        /// </summary>
        public static void Extrude(MeshBuilder mb, int sub, IList<Vector2> poly, Func<Vector2, float, Vector3> map,
            float d0, float d1, float uvScale = 1f, bool capStart = true, bool capEnd = true)
        {
            int n = poly.Count;
            float sign = SignedArea(poly) > 0f ? 1f : -1f;
            var tris = Triangulate(poly);
            var centroid = Vector2.zero;
            foreach (var p in poly) centroid += p;
            centroid /= n;
            var depthDir = map(centroid, d1) - map(centroid, d0);

            void Cap(float d, Vector3 outward)
            {
                int start = mb.V.Count;
                foreach (var p in poly) mb.Add(map(p, d), p * uvScale);
                for (int t = 0; t < tris.Count; t += 3)
                    mb.TriOriented(sub, start + tris[t], start + tris[t + 1], start + tris[t + 2], outward);
            }
            if (capEnd) Cap(d1, depthDir);
            if (capStart) Cap(d0, -depthDir);

            float per = 0f;
            for (int i = 0; i < n; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % n];
                float el = Vector2.Distance(a, b);
                var e = b - a;
                var n2 = new Vector2(e.y, -e.x) * sign;
                var mid = (a + b) * 0.5f;
                float dm = (d0 + d1) * 0.5f;
                var outward = map(mid + n2, dm) - map(mid, dm);
                int i0 = mb.Add(map(a, d0), new Vector2(per, d0) * uvScale);
                int i1 = mb.Add(map(b, d0), new Vector2(per + el, d0) * uvScale);
                int i2 = mb.Add(map(b, d1), new Vector2(per + el, d1) * uvScale);
                int i3 = mb.Add(map(a, d1), new Vector2(per, d1) * uvScale);
                mb.QuadOriented(sub, i0, i1, i2, i3, outward);
                per += el;
            }
        }

        /// <summary>Extrude a polygon drawn in the XZ plane between heights y0 and y1.</summary>
        public static void ExtrudeXZ(MeshBuilder mb, int sub, IList<Vector2> poly, float y0, float y1, float uvScale = 1f)
            => Extrude(mb, sub, poly, (p, d) => new Vector3(p.x, d, p.y), y0, y1, uvScale, capStart: true, capEnd: true);

        public struct Frame
        {
            public Vector3 pos, side, up;
            public float dist;
        }

        /// <summary>
        /// Sweep a closed 2D cross-section (s along frame.side, t along frame.up) along a list of frames.
        /// sectionAt(frameIndex) must always return the same number of points.
        /// </summary>
        public static void Sweep(MeshBuilder mb, int sub, IList<Frame> frames, Func<int, IList<Vector2>> sectionAt,
            bool capStart = true, bool capEnd = true, float uScale = 1f, float vScale = 1f, bool inward = false)
        {
            int fc = frames.Count;
            var first = sectionAt(0);
            int n = first.Count;
            float sign = SignedArea(first) > 0f ? 1f : -1f;
            if (inward) sign = -sign;
            var rings = new int[fc, n + 1];
            var sections = new IList<Vector2>[fc];

            for (int k = 0; k < fc; k++)
            {
                var f = frames[k];
                var sec = sections[k] = sectionAt(k);
                float per = 0f;
                for (int i = 0; i <= n; i++)
                {
                    var p = sec[i % n];
                    if (i > 0) per += Vector2.Distance(sec[i - 1], p);
                    rings[k, i] = mb.Add(f.pos + f.side * p.x + f.up * p.y, new Vector2(per * uScale, f.dist * vScale));
                }
            }

            for (int k = 0; k < fc - 1; k++)
            {
                var f = frames[k];
                for (int i = 0; i < n; i++)
                {
                    var d = sections[k][(i + 1) % n] - sections[k][i];
                    var n2 = new Vector2(d.y, -d.x) * sign;
                    var outward = f.side * n2.x + f.up * n2.y;
                    mb.QuadOriented(sub, rings[k, i], rings[k, i + 1], rings[k + 1, i + 1], rings[k + 1, i], outward);
                }
            }

            void Cap(int k, Vector3 outward)
            {
                var sec = sections[k];
                var tris = Triangulate(sec);
                int start = mb.V.Count;
                var f = frames[k];
                foreach (var p in sec) mb.Add(f.pos + f.side * p.x + f.up * p.y, p * uScale);
                for (int t = 0; t < tris.Count; t += 3)
                    mb.TriOriented(sub, start + tris[t], start + tris[t + 1], start + tris[t + 2], outward);
            }
            if (fc >= 2)
            {
                if (capStart) Cap(0, frames[0].pos - frames[1].pos);
                if (capEnd) Cap(fc - 1, frames[fc - 1].pos - frames[fc - 2].pos);
            }
        }

        /// <summary>Tube of given radius along a 3D polyline (optionally closed).</summary>
        public static void Tube(MeshBuilder mb, int sub, IList<Vector3> path, float radius, int sides, Vector3 refUp, bool closed)
        {
            var frames = new List<Frame>();
            int n = path.Count;
            int count = closed ? n + 1 : n;
            float dist = 0f;
            for (int k = 0; k < count; k++)
            {
                var p = path[k % n];
                Vector3 prev = closed ? path[(k - 1 + n) % n] : path[Mathf.Max(0, k - 1)];
                Vector3 next = closed ? path[(k + 1) % n] : path[Mathf.Min(n - 1, k + 1)];
                var t = (next - prev).normalized;
                var up = (refUp - Vector3.Dot(refUp, t) * t).normalized;
                var side = Vector3.Cross(up, t).normalized;
                if (k > 0) dist += Vector3.Distance(path[(k - 1) % n], p);
                frames.Add(new Frame { pos = p, side = side, up = up, dist = dist });
            }
            var sec = Circle(radius, sides);
            Sweep(mb, sub, frames, _ => sec, !closed, !closed);
        }

        // ================================================================== 2D shape helpers

        public static List<Vector2> Circle(float r, int segs, Vector2 c = default)
        {
            var l = new List<Vector2>(segs);
            for (int i = 0; i < segs; i++)
            {
                float a = i / (float)segs * Mathf.PI * 2f;
                l.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
            }
            return l;
        }

        /// <summary>CCW rounded rectangle centred at c.</summary>
        public static List<Vector2> RoundedRect(float hw, float hh, float r, int cornerSegs, Vector2 c = default)
        {
            r = Mathf.Min(r, Mathf.Min(hw, hh) * 0.999f);
            var l = new List<Vector2>();
            Vector2[] centers =
            {
                new(hw - r, -hh + r), new(hw - r, hh - r), new(-hw + r, hh - r), new(-hw + r, -hh + r)
            };
            float[] startAngles = { -90f, 0f, 90f, 180f };
            for (int k = 0; k < 4; k++)
                for (int i = 0; i <= cornerSegs; i++)
                {
                    float a = (startAngles[k] + 90f * i / cornerSegs) * Mathf.Deg2Rad;
                    l.Add(c + centers[k] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r);
                }
            return l;
        }

        /// <summary>
        /// Faceted (ridged) piece in the XZ plane, symmetric about x = 0, lying on y = 0.
        /// rightSide runs from the base (low z) to the tip (high z), with x &gt;= 0.
        /// Edge height is edgeH; the centre ridge rises to edgeH + ridgeH.
        /// </summary>
        public static void Faceted(MeshBuilder mb, int sub, IList<Vector2> rightSide, float edgeH, float ridgeH)
        {
            int n = rightSide.Count;
            var outline = new List<Vector2>();
            for (int i = 0; i < n; i++) outline.Add(rightSide[i]);
            for (int i = n - 1; i >= 0; i--)
                if (rightSide[i].x > 1e-5f) outline.Add(new Vector2(-rightSide[i].x, rightSide[i].y));

            // walls + bottom
            Extrude(mb, sub, outline, (p, d) => new Vector3(p.x, d, p.y), 0f, edgeH, 1f, capStart: true, capEnd: false);

            float RidgeAt(int i) => rightSide[i].x > 1e-5f ? edgeH + ridgeH : edgeH;
            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < n - 1; i++)
                {
                    var a = rightSide[i]; var b = rightSide[i + 1];
                    var pa = new Vector3(a.x * side, edgeH, a.y);
                    var pb = new Vector3(b.x * side, edgeH, b.y);
                    var ra = new Vector3(0f, RidgeAt(i), a.y);
                    var rb = new Vector3(0f, RidgeAt(i + 1), b.y);
                    int i0 = mb.Add(pa, new Vector2(pa.x, pa.z));
                    int i1 = mb.Add(pb, new Vector2(pb.x, pb.z));
                    int i2 = mb.Add(rb, new Vector2(rb.x, rb.z));
                    int i3 = mb.Add(ra, new Vector2(ra.x, ra.z));
                    var outward = Vector3.up + new Vector3(side * 0.5f, 0f, 0f);
                    mb.QuadOriented(sub, i0, i1, i2, i3, outward);
                }
            }
            // back face (base)
            var b0 = rightSide[0];
            if (b0.x > 1e-5f)
            {
                int a0 = mb.Add(new Vector3(b0.x, edgeH, b0.y), Vector2.zero);
                int a1 = mb.Add(new Vector3(-b0.x, edgeH, b0.y), Vector2.right);
                int a2 = mb.Add(new Vector3(0f, edgeH + ridgeH, b0.y), Vector2.up);
                mb.TriOriented(sub, a0, a1, a2, Vector3.back);
            }
            // front face (tip) if blunt
            var bt = rightSide[n - 1];
            if (bt.x > 1e-5f)
            {
                int a0 = mb.Add(new Vector3(bt.x, edgeH, bt.y), Vector2.zero);
                int a1 = mb.Add(new Vector3(-bt.x, edgeH, bt.y), Vector2.right);
                int a2 = mb.Add(new Vector3(0f, edgeH + ridgeH, bt.y), Vector2.up);
                mb.TriOriented(sub, a0, a1, a2, Vector3.forward);
            }
        }
    }
}

