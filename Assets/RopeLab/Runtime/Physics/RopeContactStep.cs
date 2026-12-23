using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Forest.Ropes
{
    [BurstCompile(CompileSynchronously = true)]
    internal struct RopeContactStep : IJob
    {
        [ReadOnly] public NativeArray<float3> guide;
        [ReadOnly] public NativeArray<float> material;
        public NativeList<RopeCrossing> crossings;
        [ReadOnly] public NativeList<int2> intervals;
        public NativeArray<float3> x, start, reference, output, bend;
        public NativeArray<float> rest, lambda, torque;
        public NativeArray<RopeLink> links;
        public NativeArray<ContactNode> nodes, staged;
        public NativeArray<RopeContactStats> report;
        public NativeHashMap<int2,ContactMemory> cache;
        public NativeList<ContactPair> contacts;
        public NativeList<NearbyEdges> nearby;
        public NativeArray<float> travel;
        public RopeSegmentPairs grid;
        public RopeDynamics settings;
        public int ticks, dropped;
        public float minRadius, cell;
        public bool seed;
        public float3 origin;
        public quaternion frame;
        RopeContactStats stats;

        public void Execute()
        {
            stats = new RopeContactStats { droppedTicks = dropped, failedPair = -1 };
            if (ticks > 0)
            {
                for (int i = 0; i < x.Length; i++)
                {
                    if (all(isfinite(guide[i])) && isfinite(material[i])) continue;
                    stats.invalid++;
                    stats.rollbacks++;
                    stats.failedPair = int2(i,-1);
                    report[0] = stats;
                    return;
                }
                for (int left = ticks; left > 0; left--)
                {
                    if (!Attempt(1f/left))
                    {
                        // Retry from committed positions, not the failed prediction.
                        // Only a successful substep can publish friction and spin.
                        stats.retries++;
                        if (seed || !Attempt(.5f/left) || !Attempt(1f/(2*left-1)))
                        {
                            stats.rollbacks++;
                            break;
                        }
                    }
                    stats.ticks++;
                    seed = false;
                }
                report[0] = stats;
                if (seed && stats.rollbacks != 0) return;
            }
            else
            {
                // Keep the last physical sample visible while paused, but never
                // count a render-only refresh as another fixed simulation tick.
                var paused = report[0];
                paused.ticks = paused.droppedTicks = 0;
                report[0] = paused;
            }
            for (int i = 0; i < x.Length; i++) output[i] = origin+mul(frame,start[i]);
        }

        bool Attempt(float fraction)
        {
            Predict(fraction);
            if (seed || report[0].rollbacks != 0 || Escaped() || FastMotion()) BuildPairs();
            else
            {
                stats.reused++;
                stats.longEdges = grid.LongCount;
                stats.pairs = grid.pairs.Length;
                for (int k = 0; k < contacts.Length; k++)
                {
                    ref var pair = ref contacts.ElementAt(k);
                    pair.swept = false;
                    pair.depth = 0;
                    pair.memory = default;
                    ref var candidate = ref nearby.ElementAt(k);
                    candidate.local = Intrinsic(candidate.edges);
                }
            }
            int passes = clamp(settings.iterations,2,12);
            for (int pass = 0; pass < passes+2; pass++)
            {
                bool reverse = (pass&1) != 0;
                if (pass < passes) Elasticity(reverse);
                for (int i = 0; i < x.Length; i++) travel[i] = distance(reference[i],x[i]);
                for (int j = 0; j < contacts.Length; j++)
                    Separate(reverse ? contacts.Length-1-j : j);
                for (int j = 0; j < crossings.Length; j++)
                {
                    var crossing = crossings[j];
                    if (!Locate(ref crossing)) return false;
                    Order(crossing);
                }
                if (pass == 0) Distribute(false);
                if (pass == passes-1) Friction();
                if (Escaped())
                {
                    stats.rebuilds++;
                    BuildPairs();
                    if (pass == passes+1)
                        for (int j = 0; j < contacts.Length; j++) Separate(j);
                }
            }
            Distribute(true);
            if (!Validate()) return false;
            Commit();
            return true;
        }

        void Predict(float fraction)
        {
            quaternion inv = conjugate(frame);
            for (int i = 0; i < x.Length; i++)
            {
                var old = nodes[i];
                float3 target = mul(inv,guide[i]-origin);
                var next = old;
                next.guide = seed ? target : lerp(old.guide,target,fraction);
                next.command = next.material = seed ? material[i] : lerp(old.command,material[i],fraction);
                if (seed) start[i] = target;
                float3 residual = start[i]-old.guide+.43f*old.velocity;
                float retain = seed || links[i].weight == 0 ? 0 : .5f*saturate(settings.memory);
                x[i] = next.guide+retain*residual;
                next.twist = old.twist+.72f*old.spin;
                staged[i] = next;
                torque[i] = 0;
                lambda[i] = 0;
                bend[i] = 0;
            }
            // Carry the last distribution with the reel. Rebind gradually to
            // the moving guide without introducing any length at the cuts.
            if (!seed)
            for (int s = 0; s < intervals.Length; s++)
            {
                int2 span = intervals[s];
                float total = staged[span.y].material-staged[span.x].material;
                float old = nodes[span.y].material-nodes[span.x].material;
                if (total <= 0 || old <= 0) continue;
                for (int i = span.x+1; i < span.y; i++)
                {
                    var node = staged[i];
                    float prior = (nodes[i].material-nodes[span.x].material)/old;
                    node.material = lerp(node.material,staged[span.x].material+prior*total,.75f);
                    staged[i] = node;
                }
            }
            float arc = 0;
            int first = 0;
            for (int i = 0; i < x.Length; i++)
            {
                var link = links[i];
                int j = link.next;
                link.arc = arc;
                if (j >= 0)
                {
                    var node = staged[i];
                    if (seed) node.natural = max(1e-6f,distance(node.guide,staged[j].guide));
                    staged[i] = node;
                    float delta = staged[j].material-node.material;
                    rest[i] = node.material >= 0 && delta > 1e-7f ? delta : node.natural;
                    // Skip the intrinsic tube neighbourhood as material reels in.
                    // A transiently collapsed spatial chord must not shrink it.
                    link.length = rest[i];
                    arc += link.length;
                }
                links[i] = link;
                if (j > i) continue;
                if (j == first)
                    for (int k = first; k <= i; k++)
                    {
                        var closed = links[k];
                        closed.perimeter = arc;
                        links[k] = closed;
                    }
                first = i+1;
                arc = 0;
            }
            if (seed)
                for (int i = 0; i < crossings.Length; i++)
                    BindMaterial(ref crossings.ElementAt(i),staged);
        }

        // Material can pass through interior samples, never across the two
        // prescribed cuts. Borrow from available slack before straining a short
        // chord. Report an infeasible turn rather than granting extra metres.
        void Distribute(bool final)
        {
            float factor = 1/(1+clamp(settings.strainLimit,.01f,.15f)*.975f);
            float shortage = 0;
            for (int s = 0; s < intervals.Length; s++)
            {
                int2 span = intervals[s];
                double at = staged[span.x].material;
                double available = staged[span.y].material-at;
                if (available <= 0) continue;
                double required = 0, slack = 0;
                for (int i = span.x; i < span.y; i++)
                {
                    float len = distance(x[i],x[i+1]);
                    float minimum = max(1e-6f,len*factor);
                    stats.beforeSlip = max(stats.beforeSlip,len/max(1e-7f,rest[i])-1);
                    required += minimum;
                    slack += max(0,rest[i]-minimum);
                }
                if (final) shortage += (float)max(0.0,required-available);
                double ratio = min(1.0,available/required);
                double surplus = max(0.0,available-required)/max(1e-12,slack);
                for (int i = span.x; i < span.y; i++)
                {
                    float minimum = max(1e-6f,distance(x[i],x[i+1])*factor);
                    float grant = (float)(minimum*ratio+max(0,rest[i]-minimum)*surplus);
                    if (abs(grant-rest[i]) > 1e-7f) lambda[i] = 0;
                    rest[i] = grant;
                    at += grant;
                    if (i+1 == span.y) break;
                    var node = staged[i+1];
                    node.material = (float)at;
                    staged[i+1] = node;
                }
            }
            stats.shortage = max(stats.shortage,shortage);
        }

        void Elasticity(bool reverse)
        {
            for (int n = 0; n < x.Length; n++)
            {
                int i = reverse ? x.Length-1-n : n;
                var e = links[i];
                int j = e.next;
                if (j < 0) continue;
                float w = e.weight;
                if (w == 0) continue;
                float3 edge = x[j]-x[i];
                float length = max(1e-7f,math.length(edge));
                // Compliance is divided by the squared fixed step. Compression
                // gets a softer response to avoid buckling a slack section.
                float alpha = length < rest[i] ? 1.6f : .28f;
                float dl = (rest[i]-length-alpha*lambda[i])/(2*w+alpha);
                lambda[i] += dl;
                float3 correction = edge*(w*dl/length);
                x[i] -= correction;
                x[j] += correction;

                int a = e.prior;
                if (a < 0 || settings.bending <= 0) continue;
                float3 l = x[a]-x[i], r = x[j]-x[i];
                float la = math.length(l), lb = math.length(r);
                float u = la/max(la+lb,1e-8f);
                // Nonuniform chords: straight segments have exactly zero residual.
                float3 curve = lerp(l,r,u);
                float radius = max(1e-7f,e.radius*settings.minBendRadii);
                float excess = max(0,math.length(curve)-la*lb/(2*radius));
                float stiffness = saturate(settings.bending);
                float compliance = lerp(12,.35f,stiffness);
                float3 goal = curve*(.24f+.76f*saturate(excess/max(math.length(curve),1e-8f)));
                float3 impulse = (goal-compliance*bend[i])/(w*(1+u*u+(1-u)*(1-u))+compliance);
                bend[i] += impulse;
                x[i] += w*impulse;
                x[a] -= w*(1-u)*impulse;
                x[j] -= w*u*impulse;
            }
        }

        bool FastMotion()
        {
            for (int i = 0; i < x.Length; i++)
                if (distancesq(start[i],x[i]) > .24f*minRadius*minRadius) return true;
            return false;
        }

        // Re-evaluate on reuse: reeling changes the intrinsic neighbourhood
        // even when the world-space bounds of a segment are unchanged.
        bool Intrinsic(int2 id)
        {
            var a = links[id.x];
            var b = links[id.y];
            if (a.strand != b.strand) return false;
            float gap = b.arc-a.arc-a.length;
            if (a.perimeter > 0) gap = min(gap,a.perimeter-b.arc-b.length+a.arc);
            return gap < 1.18f*(a.radius+b.radius) &&
                dot(x[a.next]-x[id.x],x[b.next]-x[id.y]) >= 0;
        }

        bool Escaped()
        {
            float threshold = .42f*minRadius;
            for (int i = 0; i < x.Length; i++)
                if (distancesq(reference[i],x[i]) > threshold*threshold) return true;
            return false;
        }

        void BuildPairs()
        {
            for (int i = 0; i < x.Length; i++) reference[i] = x[i];
            grid.Build(links,start,x,cell,.44f*minRadius);
            stats.longEdges = grid.LongCount;
            stats.pairs = grid.pairs.Length;
            contacts.Clear();
            nearby.Clear();
            for (int i = 0; i < x.Length; i++) travel[i] = 0;
            for (int k = 0; k < grid.pairs.Length; k++)
            {
                int2 id = grid.pairs[k];
                int a = id.x, b = links[a].next, c = id.y, d = links[c].next;
                float radius = links[a].radius+links[c].radius;
                float2 uv = RopeSolver.Closest(x[a],x[b],x[c],x[d]);
                float3 delta = Delta(id,uv,x);
                float3 va = x[a]-start[a], vb = x[b]-start[b];
                float3 vc = x[c]-start[c], vd = x[d]-start[d];
                float speed2 = max(max(lengthsq(va-vc),lengthsq(va-vd)),max(lengthsq(vb-vc),lengthsq(vb-vd)));
                var pair = new ContactPair { edges = id, uv = uv };
                bool local = Intrinsic(id);
                if (!local && !seed && speed2 > .25f*radius*radius)
                {
                    stats.sweeps++;
                    if (Sweep(id,radius,ref pair)) stats.impacts++;
                }
                float reach = radius+.9f*minRadius;
                if (!pair.swept && lengthsq(delta) > reach*reach) continue;
                nearby.Add(new NearbyEdges { edges = id, ends = int2(b,d),
                    slack = length(delta)-radius, local = local });
                contacts.Add(pair);
            }
        }

        float3 Delta(int2 id, float2 uv, NativeArray<float3> p) =>
            lerp(p[id.x],p[links[id.x].next],uv.x)-lerp(p[id.y],p[links[id.y].next],uv.y);

        // Conservative advancement along a supporting plane of the two
        // capsules. The greatest endpoint closing speed bounds all barycentrics.
        bool Sweep(int2 edges, float radius, ref ContactPair hit)
        {
            int a = edges.x, b = links[a].next, c = edges.y, d = links[c].next;
            float3 va = x[a]-start[a], vb = x[b]-start[b];
            float3 vc = x[c]-start[c], vd = x[d]-start[d];
            float t = 0;
            for (int it = 0; it < 20; it++)
            {
                float3 p = start[a]+va*t, q = start[b]+vb*t;
                float3 r = start[c]+vc*t, s = start[d]+vd*t;
                float2 uv = RopeSolver.Closest(p,q,r,s);
                float3 delta = lerp(p,q,uv.x)-lerp(r,s,uv.y);
                float len = length(delta);
                float3 normal = normalizesafe(delta,SafeNormal(edges,uv));
                float closing = max(dot(normal,vc),dot(normal,vd))-min(dot(normal,va),dot(normal,vb));
                if (closing <= 1e-8f) return false;
                if (len-radius <= 1e-4f*radius || it == 19)
                {
                    if (dot(normal,Delta(edges,uv,x)) >= radius) return false;
                    hit.swept = true;
                    hit.normal = normal;
                    hit.uv = uv;
                    return true;
                }
                t += (len-radius)/closing;
                if (t > 1) return false;
            }
            return false;
        }

        float3 SafeNormal(int2 id, float2 uv)
        {
            if (cache.TryGetValue(id,out var prior)) return prior.normal;
            float3 u = x[links[id.x].next]-x[id.x], v = x[links[id.y].next]-x[id.y];
            float3 line = lengthsq(u) > lengthsq(v) ? u : v;
            float3 side = cross(line,abs(line.x) < abs(line.y) ? float3(1,0,0) : float3(0,1,0));
            return normalizesafe(Delta(id,uv,start),normalizesafe(cross(u,v),normalizesafe(side,float3(0,0,1))));
        }

        float2 Closest(int2 id) => RopeSolver.Closest(x[id.x],x[links[id.x].next],x[id.y],x[links[id.y].next]);

        // A segment moves no farther than its most displaced endpoint.
        // Separation at broad-phase time is thus a conservative early out.
        bool CanTouch(int k)
        {
            ref var item = ref nearby.ElementAt(k);
            if (item.local) return false;
            if (item.slack <= 0 || contacts.ElementAt(k).swept) return true;
            return item.slack <= max(travel[item.edges.x],travel[item.ends.x])
                +max(travel[item.edges.y],travel[item.ends.y])+1e-7f;
        }

        void Separate(int k)
        {
            if (!CanTouch(k)) return;
            stats.tested++;
            ref var pair = ref contacts.ElementAt(k);
            int2 id = pair.edges;
            float gap = links[id.x].radius+links[id.y].radius;
            if (!pair.swept) pair.uv = Closest(id);
            float3 delta = Delta(id,pair.uv,x);
            if (!pair.swept)
            {
                if (lengthsq(delta) >= gap*gap) return;
                pair.normal = lengthsq(delta) > 1e-14f ? normalize(delta) : SafeNormal(id,pair.uv);
            }
            float depth = gap-dot(delta,pair.normal);
            if (depth <= 0) return;
            pair.depth = max(depth,pair.depth);
            Move(id,pair.uv,depth*pair.normal);
        }

        void Move(int2 id, float2 uv, float3 shift)
        {
            float4 g = float4(1-uv.x,uv.x,uv.y-1,-uv.y);
            float4 w = g*float4(links[id.x].weight,links[id.x].weight,links[id.y].weight,links[id.y].weight);
            float mass = dot(g,w);
            if (mass < 1e-8f) return;
            float3 dx = shift/mass;
            float4 range = abs(w)*length(dx);
            travel[id.x] += range.x;
            travel[links[id.x].next] += range.y;
            travel[id.y] += range.z;
            travel[links[id.y].next] += range.w;
            x[id.x] += w.x*dx;
            x[links[id.x].next] += w.y*dx;
            x[id.y] += w.z*dx;
            x[links[id.y].next] += w.w*dx;
        }

        // Lock to a material point when the strand has a longitudinal coordinate.
        // Closed and unmetered guides use the original barycentrics instead.
        public void BindMaterial(ref RopeCrossing crossing, NativeArray<ContactNode> sample)
        {
            crossing.metres = -1;
            if (crossing.mode == RopeCrossingMode.Free || crossing.mode == RopeCrossingMode.Sliding) return;
            for (int k = 0; k < 2; k++)
            {
                int i = crossing.edges[k], next = links[i].next;
                if (links[i].perimeter > 0 || sample[i].material < 0) continue;
                crossing.metres[k] = lerp(sample[i].material,sample[next].material,crossing.uv[k]);
            }
        }

        bool Locate(ref RopeCrossing crossing)
        {
            if (crossing.mode == RopeCrossingMode.Free || all(crossing.metres < 0)) return true;
            for (int k = 0; k < 2; k++)
            {
                float s = crossing.metres[k];
                if (s < 0) continue;
                int i = crossing.edges[k];
                while (links[i].prior >= 0 && staged[i].material > s) i = links[i].prior;
                while (links[i].next >= 0 && staged[links[i].next].material < s) i = links[i].next;
                int next = links[i].next;
                if (next < 0 || staged[i].material > s || staged[next].material <= staged[i].material)
                {
                    // Reeling a locked point off the active path is infeasible.
                    stats.failedPair = crossing.edges;
                    return false;
                }
                crossing.edges[k] = i;
                crossing.uv[k] = (s-staged[i].material)/(staged[next].material-staged[i].material);
            }
            int2 ids = crossing.edges;
            if (ids.x != ids.y && links[ids.x].next != ids.y && links[ids.y].next != ids.x) return true;
            stats.failedPair = ids;
            return false;
        }

        float2 CrossUV(RopeCrossing crossing)
        {
            if (crossing.mode != RopeCrossingMode.Sliding) return crossing.uv;
            int a = crossing.edges.x, b = links[a].next, c = crossing.edges.y, d = links[c].next;
            float3 n = crossing.axis;
            return RopeSolver.Closest(x[a]-n*dot(n,x[a]),x[b]-n*dot(n,x[b]),
                x[c]-n*dot(n,x[c]),x[d]-n*dot(n,x[d]));
        }

        void Order(RopeCrossing crossing)
        {
            if (crossing.mode == RopeCrossingMode.Free) return;
            var id = crossing.edges;
            float2 uv = CrossUV(crossing);
            float3 delta = Delta(id,uv,x);
            float gap = links[id.x].radius+links[id.y].radius;
            float along = dot(delta,crossing.axis);
            // Sliding recomputes both barycentrics. Only correct a tangential
            // offset once the projected intersection reaches a segment end.
            float3 shift = crossing.axis*max(0,gap-along)-(delta-along*crossing.axis);
            Move(id,uv,shift);
        }

        float3 Flow(int a, float t)
        {
            int b = links[a].next;
            if (seed || staged[a].material < 0) return 0;
            // Material moves opposite to increasing coordinate at a spatial sample.
            float ds = lerp(nodes[a].material-staged[a].material,nodes[b].material-staged[b].material,t);
            return normalizesafe(x[b]-x[a])*clamp(ds,-links[a].radius,links[a].radius);
        }

        void Friction()
        {
            float2 defaults = saturate(float2(settings.staticFriction,settings.dynamicFriction));
            defaults.y = min(defaults.x,defaults.y);
            for (int k = 0; k < contacts.Length; k++)
            {
                ref var pair = ref contacts.ElementAt(k);
                var id = pair.edges;
                if (pair.depth <= 0 || seed) continue;
                var fa = links[id.x].friction;
                var fb = links[id.y].friction;
                float2 mu = sqrt((fa.x < 0 ? defaults : fa)*(fb.x < 0 ? defaults : fb));
                float3 n = pair.normal;
                if (!cache.TryGetValue(id,out var history) || dot(history.normal,n) < .7f) history = default;
                float3 relative = Delta(id,pair.uv,x)-Delta(id,pair.uv,start)
                    +Flow(id.x,pair.uv.x)-Flow(id.y,pair.uv.y);
                float3 drag = relative+history.tangent;
                drag -= n*dot(drag,n);
                float magnitude = length(drag);
                float limit = pair.depth*(history.sliding ? mu.y : mu.x);
                pair.memory.sliding = magnitude > limit+1e-7f;
                float3 correction = pair.memory.sliding ?
                    drag*min(1,mu.y*pair.depth/max(magnitude,1e-9f)) : drag*.92f;
                pair.memory.tangent = pair.memory.sliding ? float3(0) : drag-correction;
                Move(id,pair.uv,-correction);
                Spin(id.x,pair.uv.x,n,correction);
                Spin(id.y,pair.uv.y,n,correction);
            }
        }

        void Spin(int a, float t, float3 n, float3 correction)
        {
            if (links[a].weight == 0) return;
            int b = links[a].next;
            float roll = dot(cross(n,correction),normalizesafe(x[b]-x[a]))/links[a].radius;
            torque[a] += (1-t)*roll;
            torque[b] += t*roll;
        }

        bool Validate()
        {
            for (int i = 0; i < x.Length; i++)
            {
                if (all(isfinite(x[i]))) continue;
                stats.invalid++;
                stats.failedPair = int2(i,-1);
                return false;
            }
            for (int i = 0; i < crossings.Length; i++)
            {
                var c = crossings[i];
                if (c.mode == RopeCrossingMode.Free) continue;
                if (!Locate(ref c)) return false;
                float3 d = Delta(c.edges,CrossUV(c),x);
                float gap = links[c.edges.x].radius+links[c.edges.y].radius;
                float along = dot(d,c.axis);
                if (along >= .95f*gap && lengthsq(d-c.axis*along) <= .01f*gap*gap) continue;
                stats.failedPair = c.edges;
                return false;
            }
            for (int i = 0; i < contacts.Length; i++)
            {
                ref var pair = ref contacts.ElementAt(i);
                if (!pair.swept) continue;
                float gap = links[pair.edges.x].radius+links[pair.edges.y].radius;
                if (dot(Delta(pair.edges,pair.uv,x),pair.normal) >= .95f*gap) continue;
                stats.failedPair = pair.edges;
                return false;
            }
            return true;
        }

        void Commit()
        {
            stats.self = stats.between = stats.sticking = stats.sliding = stats.retained = 0;
            for (int i = 0; i < contacts.Length; i++)
            {
                if (!CanTouch(i)) continue;
                ref var pair = ref contacts.ElementAt(i);
                int2 id = pair.edges;
                float3 delta = Delta(id,Closest(id),x);
                float depth = links[id.x].radius+links[id.y].radius-length(delta);
                stats.peakOverlap = max(stats.peakOverlap,depth);
                if (depth < -.005f*minRadius) continue;
                if (links[id.x].strand == links[id.y].strand) stats.self++;
                else stats.between++;
                if (cache.TryGetValue(id,out var prior))
                {
                    if (pair.depth <= 0) pair.memory = prior;
                    stats.retained++;
                }
                if (pair.memory.sliding) stats.sliding++;
                else stats.sticking++;
                pair.memory.normal = lengthsq(delta) > 1e-14f ? normalize(delta) : SafeNormal(id,pair.uv);
            }
            cache.Clear();
            for (int i = 0; i < contacts.Length; i++)
            {
                ref var pair = ref contacts.ElementAt(i);
                if (lengthsq(pair.memory.normal) > .5f) cache.Add(pair.edges,pair.memory);
            }
            for (int i = 0; i < x.Length; i++)
            {
                var link = links[i];
                var node = staged[i];
                float3 change = seed ? float3(0) : x[i]-start[i]-(node.guide-nodes[i].guide);
                stats.peakMotion = max(stats.peakMotion,distance(x[i],start[i]));
                node.velocity = change*min(1,link.radius/max(1e-9f,length(change)));
                stats.peakSpeed = max(stats.peakSpeed,length(node.velocity)/RopeContactWorld.Tick);
                if (link.next >= 0)
                    stats.peakStrain = max(stats.peakStrain,distance(x[i],x[link.next])/max(rest[i],1e-7f)-1);
                float angle = node.twist;
                float left = link.prior < 0 ? angle : staged[link.prior].twist;
                float right = link.next < 0 ? angle : staged[link.next].twist;
                // Scalar torsion about the tangent, with frictional rolling torque.
                float turn = (left+right-2*angle)*saturate(settings.twist)*.32f;
                node.twist = clamp(angle+turn+clamp(torque[i],-.4f,.4f)*.14f-.035f*angle,-1.3f,1.3f);
                node.spin = node.twist-nodes[i].twist;
                stats.peakTwist = max(stats.peakTwist,abs(node.twist));
                nodes[i] = node;
                start[i] = x[i];
            }
        }
    }
}
