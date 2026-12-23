using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Forest.Ropes
{
    // All coordinates are in the moving bundle frame, in units of one strand pitch.
    // X runs across the gap, Y front to back and Z along the rows. Only span ends are pinned.
    public sealed class RopeGatherSolver : IDisposable
    {
        public const int Spans = 2*RopeBundleSolver.Rows, Rings = RopeBundleSolver.Bindings;
        public const int SpanNodes = 15, RingNodes = 32;
        public const int RingStart = Spans*SpanNodes, Count = RingStart+Rings*RingNodes;
        public const float Step = 1f/120;
        const float MainRadius = RopeBundleSolver.Diameter*.5f, TieRadius = RopeBundleSolver.TieDiameter*.5f;
        const int Planes = 9;
        NativeArray<float3> guides, x, previous, velocity, bendLambda, lastGuide;
        NativeArray<float> rest, lambda, slide, turnScale;
        NativeArray<float4> wall;
        NativeList<int2> pairs;
        readonly int arcSamples;
        NativeArray<float3> lower, upper;
        NativeArray<Stats> stats;
        float remainder;
        bool seeded;

        public struct Stats
        {
            public float length, target, tension, peakStrain, bendEnergy, load;
            public int contacts, arcContacts;
        }

        public Stats Current => stats[0];
        public float Load => stats[0].load;
        public float3 Position(int i) => x[i];
        public void Guide(int span, int node, float3 p) => guides[span*SpanNodes+node] = p;
        public void ArcPoint(int arc, int node, float3 p) => guides[Count+arc*arcSamples+node] = p;

        // Consume once per fixed update, even when the display refreshes faster.
        public float TakeSlide(int node)
        {
            float delta = slide[node];
            slide[node] = 0;
            return delta;
        }

        // Inner skin patches are convex locally. Sample their supporting planes at fit time
        // in each row, then update with the animated pose.
        public void SetWall(int side, int row, int plane, float3 point, float3 outward)
        {
            float3 n = normalizesafe(outward);
            wall[(side*RopeBundleSolver.Rows+row)*Planes+plane] = float4(n,dot(n,point));
        }
        public const int WallSamples = Planes;

        public RopeGatherSolver(int arcSamples = 0)
        {
            if (arcSamples < 0 || arcSamples == 1) throw new ArgumentOutOfRangeException(nameof(arcSamples));
            this.arcSamples = arcSamples;
            int capacity = Count+Spans*arcSamples;
            x = new NativeArray<float3>(capacity,Allocator.Persistent);
            previous = new NativeArray<float3>(capacity,Allocator.Persistent);
            velocity = new NativeArray<float3>(Count,Allocator.Persistent);
            bendLambda = new NativeArray<float3>(Count,Allocator.Persistent);
            guides = new NativeArray<float3>(capacity,Allocator.Persistent);
            lastGuide = new NativeArray<float3>(capacity,Allocator.Persistent);
            slide = new NativeArray<float>(capacity,Allocator.Persistent);
            rest = new NativeArray<float>(Count,Allocator.Persistent);
            turnScale = new NativeArray<float>(RopeBundleSolver.Rows+Rings,Allocator.Persistent);
            lambda = new NativeArray<float>(Count,Allocator.Persistent);
            lower = new NativeArray<float3>(Count,Allocator.Persistent);
            upper = new NativeArray<float3>(Count,Allocator.Persistent);
            wall = new NativeArray<float4>(Spans*Planes,Allocator.Persistent);
            pairs = new NativeList<int2>(4096,Allocator.Persistent);
            stats = new NativeArray<Stats>(1,Allocator.Persistent);
        }

        public void Dispose()
        {
            if (!x.IsCreated) return;
            x.Dispose();
            previous.Dispose();
            velocity.Dispose();
            bendLambda.Dispose();
            guides.Dispose();
            lastGuide.Dispose();
            slide.Dispose();
            rest.Dispose();
            turnScale.Dispose();
            lambda.Dispose();
            lower.Dispose();
            upper.Dispose();
            wall.Dispose();
            pairs.Dispose();
            stats.Dispose();
        }

        // Fit only once. The warm start is the offset convex envelope of the actual
        // crossings, sampled by its support function and reparameterized by arc length.
        void Seed()
        {
            for (int i = 0; i < RingStart; i++)
            {
                x[i] = guides[i];
                if (i%SpanNodes != SpanNodes-1) rest[i] = distance(guides[i],guides[i+1]);
            }
            for (int i = Count; i < x.Length; i++) x[i] = guides[i];
            lastGuide.CopyFrom(guides);
            const int n = 128;
            var hull = new float2[n+1];
            var lengths = new float[n+1];
            for (int ring = 0; ring < Rings; ring++)
            {
                int start = RingStart+ring*RingNodes;
                float plane = (ring-1)*RopeBundleSolver.TiePitch;
                for (int i = 0; i < n; i++)
                {
                    float theta = (i+.5f)*(2*PI/n);
                    float2 direction = float2(cos(theta),sin(theta));
                    float support = float.MinValue;
                    for (int span = 0; span < Spans; span++)
                    {
                        int center = span*SpanNodes+SpanNodes/2;
                        float3 p = guides[center];
                        float3 q = guides[center+((span%2 == 0 ? plane : -plane) < 0 ? -1 : 1)];
                        float2 c = lerp(p.yz,q.yz,saturate(abs(plane-p.x)/max(abs(q.x-p.x),1e-5f)));
                        float s = dot(direction,c);
                        if (s <= support) continue;
                        support = s;
                        hull[i] = c + direction*(MainRadius+TieRadius+.04f);
                    }
                }
                hull[n] = hull[0];
                for (int i = 1; i <= n; i++) lengths[i] = lengths[i-1]+distance(hull[i],hull[i-1]);
                float edge = lengths[n]/RingNodes;
                int cursor = 1;
                for (int i = 0; i < RingNodes; i++)
                {
                    float d = i*edge;
                    while (cursor < n && lengths[cursor] < d) cursor++;
                    float t = (d-lengths[cursor-1])/max(1e-6f,lengths[cursor]-lengths[cursor-1]);
                    x[start+i] = float3(plane,lerp(hull[cursor-1],hull[cursor],t));
                    rest[start+i] = edge;
                }
            }
            seeded = true;
        }

        public float FittedRingLength(int ring)
        {
            if (!seeded) throw new InvalidOperationException("Fit the guides before reading the binding.");
            return rest[RingStart+ring*RingNodes]*RingNodes;
        }

        public void Advance(float dt, float pressure, float3 tieShift, float takeUp, float bending, float friction,
            RopeInstance band = null, RopeInstance ties = null, int maxTicks = 8)
        {
            if (!seeded) Seed();
            remainder += clamp(dt,0,8*Step);
            int ticks = (int)floor(remainder/Step);
            if (ticks == 0) return;
            remainder -= ticks*Step;
            ticks = min(ticks,clamp(maxTicks,1,8));
            for (int i = 0; i < RopeBundleSolver.Rows; i++)
                turnScale[i] = band?.Scale(i) ?? 1;
            for (int i = 0; i < Rings; i++)
                turnScale[RopeBundleSolver.Rows+i] = ties?.Scale(i) ?? (1-clamp(takeUp,0,.36f)*saturate(pressure));
            var job = new GatherJob
            {
                positions=x, previous=previous, velocity=velocity, rest=rest, lambda=lambda,
                bendLambda=bendLambda, guides=guides, lastGuide=lastGuide, wall=wall,
                pairs=pairs, lower=lower, upper=upper, stats=stats, ticks=ticks, arcSamples=arcSamples, slide=slide,
                pressure=saturate(pressure), turnScale=turnScale,
                bending=saturate(bending), friction=saturate(friction), tieShift=tieShift
            };
            job.Run();
        }

        // Non-adjacent segments, including the closing segment, participate in contact.
        public static int Next(int i)
        {
            if (i < RingStart) return i%SpanNodes == SpanNodes-1 ? i : i+1;
            return (i-RingStart)%RingNodes == RingNodes-1 ? i+1-RingNodes : i+1;
        }

        static float Weight(int i) => i >= Count || i < RingStart && (i%SpanNodes == 0 || i%SpanNodes == SpanNodes-1) ? 0 : 1;
        static float Radius(int i) => i >= RingStart && i < Count ? TieRadius : MainRadius;

        [BurstCompile(CompileSynchronously = true)]
        struct GatherJob : IJob
        {
            const float RingAlpha = .0000016f/(Step*Step);
            public NativeArray<float3> positions, previous, velocity, bendLambda, lastGuide, lower, upper;
            [ReadOnly] public NativeArray<float3> guides;
            [ReadOnly] public NativeArray<float4> wall;
            [ReadOnly] public NativeArray<float> rest, turnScale;
            public NativeArray<float> lambda, slide;
            public NativeList<int2> pairs;
            public NativeArray<Stats> stats;
            public int ticks, arcSamples;
            public float pressure, bending, friction;
            public float3 tieShift;

            public void Execute()
            {
                // Preserve the ordering of the preset wraps even if their material points
                // slide around the circumference at different rates. The projection acts
                // on X only. Contact and bending still determine each YZ cross-section.
                float3 axis = tieShift+float3(-1,0,1)*RopeBundleSolver.TiePitch;
                float gap = RopeBundleSolver.TieDiameter;
                float shortfall = max(0,gap-.5f*(axis.z-axis.x));
                axis.x -= shortfall;
                axis.z += shortfall;
                axis.y = clamp(axis.y,axis.x+gap,axis.z-gap);
                int arcContacts = 0;
                for (int step = ticks; step > 0; step--)
                {
                    Predict(1f/step);
                    PreserveOrder(axis);
                    int crossings = FindPairs();
                    int contacts = 0;
                    for (int pass = 0; pass < 10; pass++)
                    {
                        bool reverse = (pass&1) != 0;
                        for (int j = 0; j < Count; j++)
                        {
                            int i = reverse ? Count-j-1 : j;
                            int b = Next(i);
                            if (i == b) continue;
                            int c = Next(b);
                            if (c != b) Bend(i,b,c);
                            Stretch(i,b);
                        }
                        for (int start = RingStart; start < Count; start += RingNodes)
                            EqualizeTension(start);
                        ExcludeBody();
                        contacts = 0;
                        for (int j = 0; j < pairs.Length; j++)
                        {
                            int2 pair = pairs[reverse ? pairs.Length-1-j : j];
                            if (!Contact(pair.x,pair.y)) continue;
                            contacts++;
                            if (pair.x >= Count) arcContacts++;
                        }
                        PreserveOrder(axis);
                    }
                    // The final order projection can push a wrap back against a shoulder.
                    // Recheck those crossings without stretching the loop again.
                    for (int pass = 0; pass < 3; pass++)
                    {
                        for (int j = crossings; j < pairs.Length; j++)
                        {
                            int2 pair = pairs[j];
                            if (pair.x >= RingStart && pair.x < Count) continue;
                            if (Contact(pair.x,pair.y) && pair.x >= Count) arcContacts++;
                        }
                        PreserveOrder(axis);
                    }
                    for (int i = 0; i < Count; i++)
                    {
                        float3 v = positions[i]-previous[i];
                        velocity[i] = v*min(1,.2f*rsqrt(max(1e-9f,lengthsq(v))));
                    }
                    Measure(contacts,arcContacts);
                }
            }

            void PreserveOrder(float3 axis)
            {
                float radius = TieRadius;
                float left = .5f*(axis.x+axis.y), right = .5f*(axis.y+axis.z);
                float3 lo = float3(axis.x-.08f,left+radius,right+radius);
                float3 hi = float3(left-radius,right-radius,axis.z+.08f);
                for (int i = RingStart; i < Count; i++)
                {
                    int ring = (i-RingStart)/RingNodes;
                    float3 p = positions[i];
                    p.x = clamp(p.x,lo[ring],hi[ring]);
                    positions[i] = p;
                }
            }

            void Predict(float blend)
            {
                for (int i = Count; i < positions.Length; i++)
                {
                    previous[i] = positions[i];
                    positions[i] = lerp(positions[i],guides[i],blend);
                }
                for (int i = 0; i < Count; i++)
                {
                    lambda[i] = 0;
                    bendLambda[i] = 0;
                    float3 p = previous[i] = positions[i];
                    p += velocity[i]*.72f;
                    if (i < RingStart)
                    {
                        float3 g = lastGuide[i] = lerp(lastGuide[i],guides[i],blend);
                        // Free inside the gather, progressively attached at both transitions.
                        float t = abs(i%SpanNodes-SpanNodes/2)/(float)(SpanNodes/2);
                        float follow = lerp(.024f,.52f,t*t*t);
                        p = Weight(i) == 0 ? g : lerp(p,g,follow);
                    }
                    else
                    {
                        int ring = (i-RingStart)/RingNodes;
                        float axis = (ring-1)*RopeBundleSolver.TiePitch+tieShift[ring];
                        p.x += clamp((axis-p.x)*.48f,-.18f,.18f);
                    }
                    positions[i] = p;
                }
            }

            // XPBD distance equality on every binding edge. A slack span can take up
            // material from the fitted side as the character opens the stance.
            float Target(int i, int j)
            {
                if (i >= RingStart) return rest[i]*turnScale[RopeBundleSolver.Rows+(i-RingStart)/RingNodes];
                float guide = distance(lastGuide[i],lastGuide[j]);
                return lerp(guide,min(guide,rest[i]),pressure)*turnScale[i/(2*SpanNodes)];
            }

            void Stretch(int i, int j)
            {
                float3 delta = positions[j]-positions[i];
                float len = max(1e-6f,length(delta));
                float alpha = i < RingStart ? .000035f/(Step*Step) : RingAlpha;
                float dl = (Target(i,j)-len-alpha*lambda[i])/(Weight(i)+Weight(j)+alpha);
                lambda[i] += dl;
                float3 corr = delta*(dl/len);
                positions[i] -= corr*Weight(i);
                positions[j] += corr*Weight(j);
            }

            // Solve the sum of the same XPBD edge constraints in one direction.
            // Updating their multipliers together propagates tension around the closed
            // loop without introducing a second, competing rest length.
            void EqualizeTension(int start)
            {
                var gradient = new FixedList512Bytes<float3>();
                float residual = 0, mass = RingNodes*RingAlpha;
                float3 prev = normalizesafe(positions[start]-positions[start+RingNodes-1]);
                for (int i = start; i < start+RingNodes; i++)
                {
                    int next = Next(i);
                    float3 d = positions[next]-positions[i];
                    float len = max(1e-6f,length(d));
                    float3 direction = d/len;
                    float3 g = prev-direction;
                    gradient.Add(g);
                    mass += lengthsq(g);
                    residual += Target(i,next)-len-RingAlpha*lambda[i];
                    prev = direction;
                }
                float dl = clamp(residual/mass,-.25f,.25f);
                for (int j = 0; j < RingNodes; j++)
                {
                    positions[start+j] += gradient[j]*dl;
                    lambda[start+j] += dl;
                }
            }

            // Weight the second difference by the opposite edge length. A straight
            // span then has zero bending residual even when its samples are uneven.
            void Bend(int a, int b, int c)
            {
                float3 left = positions[a]-positions[b], right = positions[c]-positions[b];
                float wa = 1, wc = 1;
                float alpha = .00008f/(Step*Step*max(.001f,bending*bending));
                if (a < RingStart)
                {
                    float la = length(left), lc = length(right);
                    wa = 2*lc/max(la+lc,1e-6f);
                    wc = 2-wa;
                    alpha *= .45f;
                }
                float3 curve = wa*left+wc*right;
                float3 dl = (-curve-alpha*bendLambda[a])/(wa*wa*Weight(a)+4+wc*wc*Weight(c)+alpha);
                bendLambda[a] += dl;
                positions[a] += dl*(wa*Weight(a));
                positions[b] -= dl*2;
                positions[c] += dl*(wc*Weight(c));
            }

            int FindPairs()
            {
                pairs.Clear();
                int crossings = 0;
                float3 boundsMin = float.MaxValue, boundsMax = float.MinValue;
                for (int i = 0; i < Count; i++)
                {
                    int j = Next(i);
                    if (i == j) continue;
                    if (i == RingStart) crossings = pairs.Length;
                    float padding = Radius(i)+.17f;
                    lower[i] = min(positions[i],positions[j])-padding;
                    upper[i] = max(positions[i],positions[j])+padding;
                    if (i >= RingStart)
                    {
                        boundsMin = min(boundsMin,lower[i]);
                        boundsMax = max(boundsMax,upper[i]);
                    }
                    for (int k = 0; k < i; k++)
                    {
                        if (Next(k) == k || any(upper[k] < lower[i]) || any(upper[i] < lower[k])) continue;
                        if (Adjacent(k,i)) continue;
                        pairs.Add(int2(k,i));
                    }
                }
                // Include the full fitted arcs on both legs. Reject distant segments
                // against the whole binding before testing individual capsules.
                for (int first = Count; first < positions.Length; first += arcSamples)
                for (int a = first; a < first+arcSamples-1; a++)
                {
                    float3 lo = min(positions[a],positions[a+1])-(MainRadius+.17f);
                    float3 hi = max(positions[a],positions[a+1])+(MainRadius+.17f);
                    if (any(hi < boundsMin) || any(lo > boundsMax)) continue;
                    for (int c = RingStart; c < Count; c++)
                        if (!any(hi < lower[c]) && !any(lo > upper[c])) pairs.Add(int2(a,c));
                }
                return crossings;
            }

            // Short, unevenly sampled segments can be closer than the diameter even
            // on a straight rope. Their overlapping capsules form one continuous tube.
            bool Adjacent(int a, int b)
            {
                if (a >= RingStart)
                {
                    if ((a-RingStart)/RingNodes != (b-RingStart)/RingNodes) return false;
                    int gap = min(b-a,RingNodes-(b-a))-1;
                    return gap*Target(a,Next(a)) < 1.1f*RopeBundleSolver.TieDiameter;
                }
                if (b >= RingStart || a/SpanNodes != b/SpanNodes) return false;
                float arc = 0;
                for (int k = a+1; k < b; k++)
                {
                    arc += Target(k,k+1);
                    if (arc >= 1.1f*RopeBundleSolver.Diameter) return false;
                }
                return true;
            }

            bool Contact(int a, int c)
            {
                int b = a >= Count ? a+1 : Next(a), d = Next(c);
                float3 p = positions[a], q = positions[b], r = positions[c], s = positions[d];
                float radius = Radius(a)+Radius(c);
                // The rounded display curve can sit slightly inside its collision chord.
                bool crossing = (a < RingStart || a >= Count) && c >= RingStart;
                if (crossing) radius += .015f;
                float2 uv = RopeSolver.Closest(p,q,r,s);
                float3 delta = lerp(p,q,uv.x)-lerp(r,s,uv.y);
                float d2 = lengthsq(delta);
                if (d2 >= radius*radius) return false;
                float4 bary = float4(1-uv.x,uv.x,uv.y-1,-uv.y);
                float4 w = bary*float4(Weight(a),Weight(b),Weight(c),Weight(d));
                float mass = dot(w,bary);
                if (mass < 1e-6f) return false;
                float3 old = lerp(previous[a],previous[b],uv.x)-lerp(previous[c],previous[d],uv.y);
                float3 n = normalizesafe(delta,normalizesafe(old,float3(0,0,1)));
                float penetration = radius-sqrt(d2);
                float3 slip = delta-old;
                slip -= n*dot(slip,n);
                float stick = min(1,friction*penetration*rsqrt(max(1e-10f,lengthsq(slip))));
                // Limit leverage for a contact almost exactly on a fixed endpoint.
                float3 corr = (n*penetration-slip*stick)/max(mass,.08f);
                // The fitted arc is kinematic in this solve. Transfer its reaction
                // along the row axis to the sliding solver, including both joins.
                if (crossing)
                {
                    float push = corr.z*(a >= Count ? .5f : .12f)/ticks;
                    slide[a] = clamp(slide[a]+bary.x*push,-.1f,.1f);
                    slide[b] = clamp(slide[b]+bary.y*push,-.1f,.1f);
                }
                positions[a] += w.x*corr;
                positions[b] += w.y*corr;
                positions[c] += w.z*corr;
                positions[d] += w.w*corr;
                return true;
            }

            void ExcludeBody()
            {
                for (int i = 0; i < Count; i++)
                {
                    if (Weight(i) == 0) continue;
                    float3 p = positions[i];
                    int row = clamp((int)round(p.z)+RopeBundleSolver.Rows/2,0,RopeBundleSolver.Rows-1);
                    for (int side = 0; side < 2; side++)
                    {
                        int begin = (side*RopeBundleSolver.Rows+row)*Planes;
                        float pen = float.MaxValue;
                        float3 normal = 0;
                        for (int k = begin; k < begin+Planes; k++)
                        {
                            float4 plane = wall[k];
                            float depth = Radius(i)+plane.w-dot(p,plane.xyz);
                            if (depth < pen) { pen = depth; normal = plane.xyz; }
                            if (pen <= 0) break;
                        }
                        if (pen > 0) p += normal*pen;
                    }
                    positions[i] = p;
                }
            }

            void Measure(int contacts, int arcContacts)
            {
                var result = new Stats { contacts = contacts, arcContacts = arcContacts };
                for (int i = RingStart; i < Count; i++)
                {
                    int j = Next(i);
                    float len = distance(positions[i],positions[j]);
                    float desired = Target(i,j);
                    result.length += len;
                    result.target += desired;
                    result.peakStrain = max(result.peakStrain,abs(len/desired-1));
                    result.tension += max(0,-lambda[i]);
                    result.bendEnergy += lengthsq(positions[i]-2*positions[j]+positions[Next(j)]);
                }
                result.tension /= RingNodes*Rings;
                // Saturate gradually so extra force is still visible at a tight fit.
                float load = result.tension/(result.tension+.28f);
                result.load = lerp(stats[0].load,load,1-exp(-Step*14f));
                result.length /= Rings;
                result.target /= Rings;
                stats[0] = result;
            }
        }
    }
}
