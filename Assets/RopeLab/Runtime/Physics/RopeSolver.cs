using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace Forest.Ropes
{
    [Serializable]
    public struct RopeSettings
    {
        [Range(8, 256)] public int nodes;
        [Min(.001f)] public float radius;
        [Min(.01f)] public float restLength;
        [Range(1, 8)] public int substeps;
        [Range(1, 36)] public int iterations;
        [Min(0)] public float damping, stretchCompliance, bendCompliance;
        [Range(0, 1)] public float friction;
        public static RopeSettings Default => new RopeSettings
        {
            nodes = 48, radius = .012f, restLength = 1.72f, substeps = 4, iterations = 14,
            damping = 2.5f, stretchCompliance = 1e-7f, bendCompliance = .00045f, friction = .45f
        };
    }

    public struct RopeCapsule
    {
        public float3 a, b;
        public float radius;
        public RopeCapsule(float3 a, float3 b, float radius)
        {
            this.a = a;
            this.b = b;
            this.radius = radius;
        }
    }

    public struct GrabTarget
    {
        public bool active;
        public float fraction;
        public float3 position;
    }

    public struct RopeContact
    {
        public float3 point, normal;
        public float correction;
    }

    // A single chain. The host owns pose snapshots. No scene, input or rendering API in the job.
    public sealed class RopeSolver : IDisposable
    {
        public NativeArray<float3> Positions { get; private set; }
        public NativeArray<RopeContact> Contacts { get; private set; }
        NativeArray<float3> velocities, previous;
        NativeArray<float2> lambda;
        float3 lastStart, lastEnd;
        GrabTarget lastGrab;
        public int Count => Positions.Length;

        public RopeSolver(int count, float3 start, float3 end)
        {
            if (count < 3) throw new ArgumentOutOfRangeException(nameof(count));
            Positions = new NativeArray<float3>(count, Allocator.Persistent);
            Contacts = new NativeArray<RopeContact>(count - 1, Allocator.Persistent);
            velocities = new NativeArray<float3>(count, Allocator.Persistent);
            previous = new NativeArray<float3>(count, Allocator.Persistent);
            lambda = new NativeArray<float2>(count, Allocator.Persistent);
            Reset(start, end);
        }

        public void Reset(float3 start, float3 end)
        {
            lastStart = start;
            lastEnd = end;
            lastGrab = default;
            var p = Positions;
            var contacts = Contacts;
            for (int i = 0; i < Count; i++)
            {
                p[i] = lerp(start, end, (float)i / (Count - 1));
                velocities[i] = 0;
                if (i < contacts.Length) contacts[i] = default;
            }
        }

        public void Step(RopeSettings config, float dt, float3 start, float3 end,
            NativeArray<RopeCapsule> from, NativeArray<RopeCapsule> to, GrabTarget grab = default)
        {
            if (dt <= 0) return;
            if (from.Length != to.Length) throw new ArgumentException("Proxy pose counts differ.");
            config.substeps = clamp(config.substeps, 1, 8);
            config.iterations = clamp(config.iterations, 1, 36);
            new SolveJob
            {
                settings = config, h = dt / config.substeps,
                x = Positions, v = velocities, old = previous, lambda = lambda,
                contacts = Contacts, from = from, to = to,
                start0 = lastStart, end0 = lastEnd, start1 = start, end1 = end,
                grab = grab, grab0 = lastGrab.active ? lastGrab.position : grab.position
            }.Run();
            lastStart = start;
            lastEnd = end;
            lastGrab = grab;
        }

        public void Dispose()
        {
            if (!Positions.IsCreated) return;
            Positions.Dispose();
            Contacts.Dispose();
            Positions = default;
            Contacts = default;
            velocities.Dispose();
            previous.Dispose();
            lambda.Dispose();
        }

        [BurstCompile]
        struct SolveJob : IJob
        {
            public RopeSettings settings;
            public float h;
            public float3 start0, start1, end0, end1, grab0;
            public GrabTarget grab;
            public NativeArray<float3> x, v, old;
            public NativeArray<float2> lambda;
            public NativeArray<RopeContact> contacts;
            [ReadOnly] public NativeArray<RopeCapsule> from, to;

            float W(int i) => i == 0 || i == x.Length - 1 ? 0f : 1f;

            public void Execute()
            {
                int last = x.Length - 1;
                float rest = max(1e-5f, settings.restLength / last);
                float axial = max(0, settings.stretchCompliance) / (h * h);
                float bend = max(0, settings.bendCompliance) / (h * h);
                float decay = exp(-max(0, settings.damping) * h);
                float ds = 1f / settings.substeps;
                for (int i = 0; i < last; i++) contacts[i] = default;

                for (int sub = 0; sub < settings.substeps; sub++)
                {
                    float t = (sub + 1) * ds;
                    for (int i = 0; i <= last; i++)
                    {
                        old[i] = x[i];
                        x[i] += (v[i] * decay + float3(0, -9.81f * h, 0)) * h;
                        lambda[i] = 0;
                    }
                    x[0] = lerp(start0, start1, t);
                    x[last] = lerp(end0, end1, t);
                    float3 grabLambda = 0;
                    for (int iteration = 0; iteration < settings.iterations; iteration++)
                    {
                        if (grab.active) Grab(lerp(grab0, grab.position, t), ref grabLambda);
                        for (int j = 0; j < last; j++)
                        {
                            int i = (iteration & 1) == 0 ? j : last - 1 - j;
                            float2 l = lambda[i];
                            // A compliant second-neighbour chord resists sharp bends.
                            if (i + 2 <= last) l.y = Distance(i, i + 2, 2 * rest, bend, l.y);
                            l.x = Distance(i, i + 1, rest, axial, l.x);
                            lambda[i] = l;
                        }
                        for (int k = 0; k < to.Length; k++)
                        {
                            RopeCapsule c = to[k];
                            if (c.radius <= 0) continue;
                            float3 a = lerp(from[k].a, c.a, t), b = lerp(from[k].b, c.b, t);
                            float r = settings.radius + c.radius;
                            float3 lo = min(a, b) - r, hi = max(a, b) + r;
                            for (int i = 0; i < last; i++)
                            {
                                if (any(max(x[i], x[i+1]) < lo) || any(min(x[i], x[i+1]) > hi)) continue;
                                Collide(i, a, b, r, (c.a - from[k].a) * ds, (c.b - from[k].b) * ds);
                            }
                        }
                    }
                    for (int i = 0; i <= last; i++) v[i] = (x[i] - old[i]) / h;
                }
            }

            float Distance(int i, int j, float rest, float alpha, float l)
            {
                float3 d = x[j] - x[i];
                float len = length(d);
                float w = W(i) + W(j);
                if (w == 0) return 0;
                float dl = (rest - len - alpha * l) / (w + alpha);
                float3 n = len > 1e-7f ? d / len : normalizesafe(old[j] - old[i], float3(1,0,0));
                x[i] -= n * (W(i) * dl);
                x[j] += n * (W(j) * dl);
                return l + dl;
            }

            void Grab(float3 target, ref float3 l)
            {
                float s = saturate(grab.fraction) * (x.Length - 1);
                int i = min((int)s, x.Length - 2);
                float b = s - i, a = 1 - b;
                // Soft pointer yields to an unreachable target. The two end pins stay fixed.
                float alpha = .000025f / (h * h);
                float3 dl = (target - lerp(x[i], x[i+1], b) - alpha * l) /
                            (a * a * W(i) + b * b * W(i+1) + alpha);
                l += dl;
                x[i] += W(i) * a * dl;
                x[i+1] += W(i+1) * b * dl;
            }

            void Collide(int i, float3 a, float3 b, float r, float3 da, float3 db)
            {
                int j = i + 1;
                float2 uv = Closest(x[i], x[j], a, b);
                float s = uv.x, t = uv.y;
                float3 center = lerp(a, b, t), point = lerp(x[i], x[j], s);
                float3 d = point - center;
                float len = length(d);
                if (len >= r) return;
                float3 motion = lerp(da, db, t);
                float3 relative = point - lerp(old[i], old[j], s) - motion;
                float3 n = normalizesafe(d, normalizesafe(d - relative, float3(0,1,0)));
                float inv = (1 - s) * (1 - s) * W(i) + s * s * W(j);
                if (inv < 1e-5f) return;
                float depth = r - len;
                float3 tangent = relative - n * dot(relative, n);
                float3 friction = tangent * min(1f, settings.friction * depth / max(length(tangent), 1e-6f));
                float3 delta = (depth * n - friction) / inv;
                x[i] += (1 - s) * W(i) * delta;
                x[j] += s * W(j) * delta;
                contacts[i] = new RopeContact { point = center + (r - settings.radius) * n,
                    normal = n, correction = depth };
            }
        }

        // Closest finite segment parameters. Also handles a sphere (a == b).
        public static float2 Closest(float3 p, float3 q, float3 a, float3 b)
        {
            float3 u = q - p, v = b - a, w = p - a;
            float uu = dot(u,u), vv = dot(v,v), uv = dot(u,v), uw = dot(u,w), vw = dot(v,w);
            if (uu < 1e-12f) return float2(0, saturate(vw / max(vv, 1e-12f)));
            if (vv < 1e-12f) return float2(saturate(-uw / uu), 0);
            float det = uu * vv - uv * uv;
            float s = det > 1e-6f * uu * vv ? saturate((uv * vw - uw * vv) / det) : 0;
            float t = saturate((uv * s + vw) / vv);
            return float2(saturate((uv * t - uw) / uu), t);
        }
    }
}
