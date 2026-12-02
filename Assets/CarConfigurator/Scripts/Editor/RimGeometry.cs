using System;
using System.Collections.Generic;
using UnityEngine;

namespace CarConfig.EditorTools
{
    /// <summary>
    /// Procedural rim designs sized for the HMI template's UnityCar tire (bead radius ~0.29 m, width 0.26 m).
    /// Space: wheel slot, origin at the wheel centre, +Z out of the car (face), XY = wheel plane, +X = car forward.
    /// Sub-meshes match <see cref="Sub"/>.
    /// </summary>
    public static class RimGeometry
    {
        public static class Sub
        {
            public const int Finish = 0;   // face, spokes, lip, hub  (RimFinish role)
            public const int Barrel = 1;   // inner barrel            (fixed)
            public const int Lugs = 2;     // lug nuts                (fixed)
            public const int Accent = 3;   // centre cap, inserts     (fixed)
            public const int Disc = 4;     // brake disc + hat        (fixed)
            public const int Caliper = 5;  // brake caliper           (Caliper role)
            public const int Count = 6;
        }

        public enum Design { Aero, FiveSpoke, TwinSpoke, YSpoke, Turbine }

        // ---------------------------------------------------------------- key dimensions (metres)
        const float LipR = 0.293f;       // outer lip radius
        const float FaceInnerR = 0.252f; // where the face meets the lip/barrel
        const float SpokeEndR = 0.262f;  // spokes end hidden inside the lip
        const float HubR = 0.085f;
        const float SpokeStartR = 0.062f;
        const float FaceZHub = 0.088f;   // spoke top surface at the hub
        const float FaceZRim = 0.121f;   // spoke top surface at the lip (concave dish)
        const float LugCircleR = 0.058f;

        static readonly Matrix4x4 YtoZ = Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));

        /// <summary>Spoke top-surface height for a radius: concave dish rising toward the lip.</summary>
        static float FaceZ(float r)
        {
            float t = Mathf.InverseLerp(SpokeStartR, SpokeEndR, r);
            return Mathf.Lerp(FaceZHub, FaceZRim, 1f - (1f - t) * (1f - t));
        }

        static Vector2 Dir(float deg) => new Vector2(Mathf.Cos(deg * Mathf.Deg2Rad), Mathf.Sin(deg * Mathf.Deg2Rad));

        public static Mesh Build(Design design, string name)
        {
            var mb = new MeshBuilder();
            mb.EnsureSubmeshes(Sub.Count);

            BuildBarrelAndLip(mb);
            BuildHub(mb, design);
            BuildBrake(mb);

            switch (design)
            {
                case Design.Aero: BuildAero(mb); break;
                case Design.FiveSpoke:
                    for (int i = 0; i < 5; i++) Spoke(mb, Sub.Finish, 90f + i * 72f, 0f, 0.050f, 0.074f, 0.030f);
                    break;
                case Design.TwinSpoke:
                    for (int i = 0; i < 5; i++)
                    {
                        float a = 90f + i * 72f;
                        Spoke(mb, Sub.Finish, a - 6.5f, -2.5f, 0.020f, 0.030f, 0.026f, startR: 0.066f);
                        Spoke(mb, Sub.Finish, a + 6.5f, 2.5f, 0.020f, 0.030f, 0.026f, startR: 0.066f);
                    }
                    break;
                case Design.YSpoke:
                    for (int i = 0; i < 5; i++)
                    {
                        float a = 90f + i * 72f;
                        Spoke(mb, Sub.Finish, a, 0f, 0.042f, 0.034f, 0.030f, endR: 0.175f);
                        Spoke(mb, Sub.Finish, a, -13f, 0.026f, 0.030f, 0.027f, startR: 0.150f, branchFrom: a);
                        Spoke(mb, Sub.Finish, a, 13f, 0.026f, 0.030f, 0.027f, startR: 0.150f, branchFrom: a);
                    }
                    break;
                case Design.Turbine:
                    for (int i = 0; i < 12; i++) Spoke(mb, Sub.Finish, 90f + i * 30f, 30f, 0.019f, 0.030f, 0.024f, curvePower: 1.4f);
                    break;
            }

            return mb.ToMesh(name, 40f, Occlusion);
        }

        /// <summary>Baked vertex AO: deeper (lower z) and inward-facing surfaces are darker.</summary>
        static float Occlusion(Vector3 p, Vector3 n)
        {
            float depth = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.06f, 0.115f, p.z));
            float ao = Mathf.Lerp(0.35f, 1f, depth);
            float facingOut = Mathf.Clamp01(n.z * 0.5f + 0.5f);
            ao *= Mathf.Lerp(0.75f, 1f, facingOut);
            return ao;
        }

        // ---------------------------------------------------------------- shared parts

        static void LatheZ(MeshBuilder mb, int sub, IList<Vector2> profile, int segs, bool closed, Vector3 offset = default)
        {
            var tmp = new MeshBuilder();
            MeshBuilder.Lathe(tmp, sub, profile, segs, closed);
            mb.Append(tmp, Matrix4x4.Translate(offset) * YtoZ);
        }

        static void BuildBarrelAndLip(MeshBuilder mb)
        {
            // Inner barrel (seen through the spokes), dark.
            var barrel = new List<Vector2>
            {
                new(0.252f, -0.128f), new(0.266f, -0.128f), new(0.266f, 0.100f), new(0.252f, 0.100f)
            };
            LatheZ(mb, Sub.Barrel, barrel, 96, true);

            // Outer lip, in the rim finish: a rounded flange that sits on the tire bead.
            var lip = new List<Vector2>
            {
                new(0.249f, 0.094f), new(0.268f, 0.094f), new(0.282f, 0.103f), new(0.291f, 0.113f),
                new(LipR, 0.121f), new(0.290f, 0.1275f), new(0.282f, 0.1295f), new(0.270f, 0.1285f),
                new(0.260f, 0.124f), new(0.252f, 0.115f)
            };
            LatheZ(mb, Sub.Finish, lip, 96, true);
        }

        static void BuildHub(MeshBuilder mb, Design design)
        {
            // Hub boss.
            var hub = new List<Vector2>
            {
                new(0.000f, 0.030f), new(HubR, 0.030f), new(HubR, 0.078f), new(0.081f, 0.087f),
                new(0.072f, 0.0915f), new(0.000f, 0.0915f)
            };
            LatheZ(mb, Sub.Finish, hub, 64, true);

            // Centre cap (dark accent with a thin bright ring).
            var cap = new List<Vector2>
            {
                new(0.000f, 0.088f), new(0.034f, 0.088f), new(0.034f, 0.097f), new(0.031f, 0.101f),
                new(0.020f, 0.1045f), new(0.000f, 0.1055f)
            };
            LatheZ(mb, Sub.Accent, cap, 48, true);
            var ring = new List<Vector2>
            {
                new(0.034f, 0.090f), new(0.038f, 0.090f), new(0.038f, 0.0985f), new(0.034f, 0.0985f)
            };
            LatheZ(mb, Sub.Lugs, ring, 48, true);

            // Lug nuts (hex) on a 5-stud circle.
            var nut = new List<Vector2>
            {
                new(0.000f, 0.086f), new(0.0105f, 0.086f), new(0.0105f, 0.099f), new(0.0085f, 0.1025f),
                new(0.000f, 0.1035f)
            };
            for (int i = 0; i < 5; i++)
            {
                var d = Dir(90f + 36f + i * 72f) * LugCircleR;
                var tmp = new MeshBuilder();
                MeshBuilder.Lathe(tmp, Sub.Lugs, nut, 6, true);
                mb.Append(tmp, Matrix4x4.Translate(new Vector3(d.x, d.y, 0f)) * YtoZ);
            }
        }

        static void BuildBrake(MeshBuilder mb)
        {
            // Disc with a hat that connects it to the hub.
            var disc = new List<Vector2>
            {
                new(0.078f, -0.046f), new(0.206f, -0.046f), new(0.206f, -0.017f), new(0.078f, -0.017f)
            };
            LatheZ(mb, Sub.Disc, disc, 72, true);
            var hat = new List<Vector2>
            {
                new(0.060f, -0.030f), new(0.086f, -0.030f), new(0.086f, 0.032f), new(0.060f, 0.032f)
            };
            LatheZ(mb, Sub.Disc, hat, 48, true);

            // Caliper: an annular sector straddling the disc edge, at the upper rear of the wheel.
            const float centre = 152f, half = 24f, r0 = 0.168f, r1 = 0.234f, round = 0.005f;
            var outline = new List<Vector2>();
            int arc = 16;
            for (int i = 0; i <= arc; i++) outline.Add(Dir(centre - half + 2f * half * i / arc) * r1);
            for (int i = 0; i <= arc; i++) outline.Add(Dir(centre + half - 2f * half * i / arc) * r0);
            outline = RoundCorners(outline, round, 4);
            MeshBuilder.Extrude(mb, Sub.Caliper, outline, (p, d) => new Vector3(p.x, p.y, d), -0.070f, 0.022f);
        }

        static void BuildAero(MeshBuilder mb)
        {
            // Closed, gently concave disc face.
            var face = new List<Vector2>();
            int n = 14;
            for (int i = 0; i <= n; i++)
            {
                float r = Mathf.Lerp(0.080f, 0.258f, i / (float)n);
                face.Add(new Vector2(r, FaceZ(r) - 0.026f));
            }
            for (int i = n; i >= 0; i--)
            {
                float r = Mathf.Lerp(0.080f, 0.258f, i / (float)n);
                face.Add(new Vector2(r, FaceZ(r)));
            }
            // Profile above is bottom (inner→outer) then top (outer→inner): CCW in (r,z).
            LatheZ(mb, Sub.Finish, face, 96, true);

            // Ten swept accent vanes sitting proud of the face.
            for (int i = 0; i < 10; i++)
                Spoke(mb, Sub.Accent, 90f + i * 36f, 22f, 0.010f, 0.046f, 0.006f,
                    startR: 0.105f, endR: 0.236f, lift: 0.0035f, curvePower: 1.2f, chamfer: 0.002f);

            // Five cooling slots (dark inserts) near the lip.
            for (int i = 0; i < 5; i++)
                Spoke(mb, Sub.Accent, 90f + 18f + i * 72f, 6f, 0.050f, 0.060f, 0.005f,
                    startR: 0.226f, endR: 0.246f, lift: 0.0025f, chamfer: 0.0015f);
        }

        // ---------------------------------------------------------------- spoke sweep

        /// <summary>
        /// Sweeps a chamfered trapezoid spoke from startR to endR following the concave face.
        /// angle: direction at the start (deg, 0 = +X). sweep: extra angle reached at the end (curved spokes).
        /// branchFrom: when set, the spoke starts at this angle and fans out by sweep (for Y spokes).
        /// </summary>
        static void Spoke(MeshBuilder mb, int sub, float angle, float sweep, float widthStart, float widthEnd, float height,
            float startR = SpokeStartR, float endR = SpokeEndR, float lift = 0f, float curvePower = 1f,
            float? branchFrom = null, float chamfer = 0.004f)
        {
            const int steps = 14;
            var frames = new List<MeshBuilder.Frame>();
            var points = new List<Vector3>();
            for (int k = 0; k <= steps; k++)
            {
                float t = k / (float)steps;
                float r = Mathf.Lerp(startR, endR, t);
                float a = branchFrom.HasValue
                    ? branchFrom.Value + sweep * Mathf.SmoothStep(0f, 1f, t)
                    : angle + sweep * Mathf.Pow(t, curvePower);
                var d = Dir(a) * r;
                points.Add(new Vector3(d.x, d.y, FaceZ(r) + lift));
            }

            float dist = 0f;
            for (int k = 0; k <= steps; k++)
            {
                var prev = points[Mathf.Max(0, k - 1)];
                var next = points[Mathf.Min(steps, k + 1)];
                var tan = (next - prev).normalized;
                var up = (Vector3.forward - Vector3.Dot(Vector3.forward, tan) * tan).normalized;
                var side = Vector3.Cross(up, tan).normalized;
                if (k > 0) dist += Vector3.Distance(points[k - 1], points[k]);
                frames.Add(new MeshBuilder.Frame { pos = points[k], side = side, up = up, dist = dist });
            }

            MeshBuilder.Sweep(mb, sub, frames, k =>
            {
                float t = k / (float)steps;
                float w = Mathf.Lerp(widthStart, widthEnd, t);
                float wt = w * 0.5f, wb = w * 0.5f * 0.82f;
                float c = Mathf.Min(chamfer, wt * 0.45f, height * 0.45f);
                return new List<Vector2>
                {
                    new(-wb, -height), new(wb, -height), new(wt, -c), new(wt - c, 0f), new(-wt + c, 0f), new(-wt, -c)
                };
            });
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Replaces every polygon corner sharper than ~10° with a small arc.</summary>
        static List<Vector2> RoundCorners(List<Vector2> poly, float radius, int segs)
        {
            var res = new List<Vector2>();
            int n = poly.Count;
            for (int i = 0; i < n; i++)
            {
                var p = poly[i];
                var a = poly[(i - 1 + n) % n];
                var b = poly[(i + 1) % n];
                var da = (a - p).normalized;
                var db = (b - p).normalized;
                float ang = Vector2.Angle(da, db);
                if (ang > 170f || Vector2.Distance(a, p) < radius * 2f || Vector2.Distance(b, p) < radius * 2f)
                {
                    res.Add(p);
                    continue;
                }
                var s = p + da * radius;
                var e = p + db * radius;
                for (int k = 0; k <= segs; k++)
                {
                    float t = k / (float)segs;
                    // quadratic Bezier through the corner
                    res.Add((1 - t) * (1 - t) * s + 2 * (1 - t) * t * p + t * t * e);
                }
            }
            return res;
        }
    }
}
