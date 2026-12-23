using System;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using static Unity.Mathematics.math;

namespace Forest.Ropes
{
    public readonly struct RopeStrand
    {
        public readonly int count, samplesPerTurn;
        public readonly float radius, inverseMass;
        public readonly bool closed;
        public readonly float2 friction;

        // A strand can override the world's (static, dynamic) coefficients.
        public RopeStrand(int count, float radius, bool closed = false, float inverseMass = 1,
            int samplesPerTurn = 0, float2? friction = null)
        {
            this.count = count;
            this.radius = radius;
            this.closed = closed;
            this.inverseMass = inverseMass;
            if (friction.HasValue && (!all(isfinite(friction.Value)) || any(friction.Value < 0) ||
                any(friction.Value > 1) || friction.Value.y > friction.Value.x))
                throw new ArgumentOutOfRangeException(nameof(friction));
            this.friction = friction ?? float2(-1);
            this.samplesPerTurn = samplesPerTurn;
        }
    }

    [Serializable]
    public struct RopeDynamics
    {
        [UnityEngine.Range(2,12)] public int iterations;
        [UnityEngine.Range(0,1)] public float staticFriction, dynamicFriction, bending, twist, memory;
        [UnityEngine.Range(0,5)] public float minBendRadii;
        [UnityEngine.Range(.01f,.15f)] public float strainLimit;
        public static RopeDynamics Default => new RopeDynamics {
            iterations = 5, staticFriction = .52f, dynamicFriction = .3f, bending = .45f,
            twist = .55f, minBendRadii = 1.6f, memory = .68f, strainLimit = .05f
        };
    }

    public enum RopeCrossingMode { Free, Sliding, Locked, Releasable }

    internal struct RopeCrossing
    {
        public int2 edges;
        public float3 axis;
        public float2 uv, metres;
        public RopeCrossingMode mode;
    }

    public struct RopeContactStats
    {
        public int ticks, pairs, longEdges, self, between, sticking, sliding, retained;
        public int sweeps, impacts, retries, rollbacks, invalid, rebuilds, droppedTicks;
        public int reused, tested;
        public float peakOverlap, peakStrain, peakTwist, peakSpeed, peakMotion, beforeSlip, shortage;
        public int2 failedPair;
    }

    internal struct ContactNode
    {
        public float3 guide, velocity;
        public float material, command, natural, twist, spin;
    }

    internal struct ContactMemory
    {
        public float3 normal, tangent;
        public bool sliding;
    }

    internal struct ContactPair
    {
        public int2 edges;
        public float2 uv;
        public float3 normal;
        public float depth;
        public bool swept;
        public ContactMemory memory;
    }

    internal struct NearbyEdges
    {
        public int2 edges, ends;
        public float slack;
        public bool local;
    }

    // Caller supplies targets in world metres. Simulation and contact history
    // live in the moving reference frame. One clock owns all interacting strands.
    public sealed class RopeContactWorld : IDisposable
    {
        public const float Tick = 1f/120;
        static readonly ProfilerMarker Marker = new ProfilerMarker("Rope.ContinuousContacts");
        readonly int[] offsets;
        RopeContactStep solver;
        float remainder;
        bool seeded;
        public RopeContactStats Stats => solver.report[0];
        public double ElapsedMilliseconds { get; private set; }
        public int Count => solver.links.Length;
        public int Offset(int strand) => offsets[strand];
        public int2 Candidate(int index) => solver.grid.pairs[index];
        public float3 Position(int id) => solver.output[id];
        public float3 LocalPosition(int id) => solver.start[id];
        public float Twist(int id) => solver.nodes[id].twist;
        public float Material(int id) => solver.nodes[id].material;
        public int Next(int id) => solver.links[id].next;

        public RopeContactWorld(params RopeStrand[] paths)
        {
            if (paths == null || paths.Length == 0) throw new ArgumentException(nameof(paths));
            offsets = new int[paths.Length+1];
            float smallest = float.MaxValue, largest = 0;
            for (int i = 0; i < paths.Length; i++)
            {
                var p = paths[i];
                if (p.count < (p.closed ? 3 : 2) || !isfinite(p.radius) || p.radius <= 0 ||
                    !isfinite(p.inverseMass) || p.inverseMass < 0) throw new ArgumentOutOfRangeException(nameof(paths));
                if (p.samplesPerTurn < 0 || p.samplesPerTurn > 0 && (p.closed || (p.count-1)%p.samplesPerTurn != 0))
                    throw new ArgumentException("Material intervals must partition an open strand.");
                offsets[i+1] = checked(offsets[i]+p.count);
                smallest = min(smallest,p.radius);
                largest = max(largest,p.radius);
            }
            int n = offsets[paths.Length];
            solver = new RopeContactStep {
                minRadius = smallest, cell = 4*largest,
                links = Allocate<RopeLink>(n), nodes = Allocate<ContactNode>(n),
                guide = Allocate<float3>(n), material = Allocate<float>(n), output = Allocate<float3>(n),
                x = Allocate<float3>(n), start = Allocate<float3>(n), reference = Allocate<float3>(n),
                staged = Allocate<ContactNode>(n), rest = Allocate<float>(n), lambda = Allocate<float>(n),
                bend = Allocate<float3>(n), torque = Allocate<float>(n), report = Allocate<RopeContactStats>(1),
                grid = new RopeSegmentPairs(n), contacts = new NativeList<ContactPair>(8*n,Allocator.Persistent),
                nearby = new NativeList<NearbyEdges>(12*n,Allocator.Persistent), travel = Allocate<float>(n),
                cache = new NativeHashMap<int2,ContactMemory>(8*n,Allocator.Persistent),
                intervals = new NativeList<int2>(16,Allocator.Persistent),
                crossings = new NativeList<RopeCrossing>(16,Allocator.Persistent)
            };
            for (int s = 0; s < paths.Length; s++)
            {
                int a = offsets[s], b = offsets[s+1];
                var p = paths[s];
                if (p.samplesPerTurn > 0)
                    for (int i = a; i < b-1; i += p.samplesPerTurn)
                        solver.intervals.Add(int2(i,i+p.samplesPerTurn));
                for (int i = a; i < b; i++)
                {
                    solver.links[i] = new RopeLink {
                        strand = s, prior = i > a ? i-1 : p.closed ? b-1 : -1,
                        next = i+1 < b ? i+1 : p.closed ? a : -1,
                        radius = p.radius, weight = p.inverseMass, friction = p.friction
                    };
                    solver.material[i] = -1;
                }
            }
        }

        static NativeArray<T> Allocate<T>(int count) where T : struct => new NativeArray<T>(count,Allocator.Persistent);

        public void Stage(int strand, NativeArray<float3> positions, float[] coordinates = null)
        {
            int offset = offsets[strand], n = offsets[strand+1]-offset;
            if (positions.Length != n || coordinates != null && coordinates.Length != n)
                throw new ArgumentException("Rebuild the world after a topology change.");
            NativeArray<float3>.Copy(positions,0,solver.guide,offset,n);
            if (coordinates != null) NativeArray<float>.Copy(coordinates,0,solver.material,offset,n);
            else for (int i = offset; i < offset+n; i++) solver.material[i] = -1;
        }

        public void CopyPath(int strand, NativeArray<float3> output, float[] angles, float[] coordinates)
        {
            int offset = offsets[strand], n = offsets[strand+1]-offset;
            if (output.Length != n || angles.Length != n || coordinates.Length != n)
                throw new ArgumentException("Invalid output size.");
            NativeArray<float3>.Copy(solver.output,offset,output,0,n);
            for (int i = 0; i < n; i++)
            {
                var node = solver.nodes[offset+i];
                angles[i] = node.twist;
                coordinates[i] = node.material;
            }
        }

        // Axis points from the lower strand to the upper strand in the moving frame.
        public int AddCrossing(int upper, int lower, float3 axis, RopeCrossingMode mode, float2 anchor)
        {
            if ((uint)upper >= Count || (uint)lower >= Count || upper == lower || Next(upper) < 0 ||
                Next(lower) < 0 || Next(upper) == lower || Next(lower) == upper ||
                !all(isfinite(axis)) || lengthsq(axis) < 1e-10f || !all(isfinite(anchor)) ||
                any(anchor < 0) || any(anchor > 1)) throw new ArgumentException("Invalid crossing.");
            var crossing = new RopeCrossing {
                edges = int2(upper,lower), axis = normalize(axis), mode = mode, uv = anchor
            };
            if (seeded) solver.BindMaterial(ref crossing,solver.nodes);
            solver.crossings.Add(crossing);
            return solver.crossings.Length-1;
        }

        public bool ReleaseCrossing(int id)
        {
            var value = solver.crossings[id];
            if (value.mode != RopeCrossingMode.Releasable) return false;
            value.mode = RopeCrossingMode.Free;
            solver.crossings[id] = value;
            return true;
        }

        public void Advance(float dt, RopeDynamics settings) => Advance(dt,settings,0,Unity.Mathematics.quaternion.identity);

        public void Advance(float dt, RopeDynamics settings, float3 origin, quaternion frame, int maxTicks = 8)
        {
            if (!(dt >= 0 && isfinite(dt)) || !all(isfinite(origin)) || !all(isfinite(frame.value)) ||
                lengthsq(frame.value) < 1e-8f) throw new ArgumentOutOfRangeException();
            using var scope = Marker.Auto();
            remainder += dt;
            int count = (int)floor(min(remainder,1000f)/Tick);
            remainder = remainder < 1000 ? max(0,remainder-count*Tick) : 0;
            // Consume the whole backlog, retaining only the fractional tick. The
            // last prediction interpolates all the way to the latest staged pose.
            int budget = clamp(maxTicks,1,8);
            solver.ticks = min(seeded ? count : max(1,count),budget);
            solver.dropped = max(0,count-budget);
            solver.seed = !seeded;
            solver.origin = origin;
            solver.frame = normalize(frame);
            solver.settings = settings;
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            solver.Run();
            ElapsedMilliseconds = (System.Diagnostics.Stopwatch.GetTimestamp()-begin)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            if (Stats.invalid == 0 && Stats.rollbacks == 0) seeded = true;
        }

        public void Dispose()
        {
            if (!solver.links.IsCreated) return;
            solver.links.Dispose();
            solver.nodes.Dispose();
            solver.guide.Dispose();
            solver.material.Dispose();
            solver.output.Dispose();
            solver.x.Dispose();
            solver.start.Dispose();
            solver.reference.Dispose();
            solver.staged.Dispose();
            solver.rest.Dispose();
            solver.lambda.Dispose();
            solver.bend.Dispose();
            solver.torque.Dispose();
            solver.report.Dispose();
            solver.grid.Dispose();
            solver.contacts.Dispose();
            solver.nearby.Dispose();
            solver.travel.Dispose();
            solver.cache.Dispose();
            solver.crossings.Dispose();
            solver.intervals.Dispose();
        }
    }
}
