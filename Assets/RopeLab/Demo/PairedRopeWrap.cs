#if UNITY_EDITOR
using Forest.Ropes;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.RopeLab
{
    // The two +X axes point into the gap. Walking the same arc on both legs therefore
    // traverses the outside of the pair in one direction, with a front and a back bridge.
    sealed class PairedRopeWrap : System.IDisposable
    {
        float bandLength, bindingLength;
        public const int Rows = RopeBundleSolver.Rows, Bindings = RopeBundleSolver.Bindings;
        const int Cut = 9, MaxCut = 18, Steps = (RopeGatherSolver.SpanNodes-3)/2;
        public const int Arc = RopeSection.Samples-2*Cut+1;
        const int Half = Arc+2*Steps+1;
        public const int Gather = Arc+Steps;
        public const int TurnSamples = 2*Half, BindingSamples = RopeGatherSolver.RingNodes;
        const int Detail = 3;
        // Refine the bridges and one fitted edge at each end, including the seam.
        const int ShoulderEdges = Half-Arc+3;
        readonly NativeArray<float3> smoothBand = new NativeArray<float3>(
            Rows*2*(Half+ShoulderEdges*(Detail-1)),Allocator.Persistent);
        readonly NativeArray<float3> smoothTies = new NativeArray<float3>(
            Bindings*BindingSamples*Detail,Allocator.Persistent);
        public ContinuousWrapPath Band { get; }
        public ContinuousWrapPath Ties { get; }
        public RopeContactWorld World { get; }
        float materialTime;
        readonly float pitchMetres;
        const int FineHalf = Half+ShoulderEdges*(Detail-1);
        public bool Sleeping { get; private set; }
        int solveBudget = 8;
        int stableTicks;
        Vector3 relativeCentre;
        Quaternion relativeFrame;
        float priorTightness, priorLoad;
        float4 tuning;
        RopeDynamics priorSettings;

        public PairedRopeWrap(bool continuous, bool segmentDynamics, float pitch)
        {
            pitchMetres = pitch;
            if (!continuous) return;
            // Join on the rear of the fitted arc, away from the solved shoulders.
            Band = new ContinuousWrapPath(smoothBand.Length,Rows,46,13);
            Ties = new ContinuousWrapPath(smoothTies.Length,Bindings,BindingSamples*Detail/2,12);
            if (segmentDynamics)
                World = new RopeContactWorld(
                    new RopeStrand(Band.Points.Length,.5f*pitch*RopeBundleSolver.Diameter,samplesPerTurn:Band.Samples),
                    new RopeStrand(Ties.Points.Length,.5f*pitch*RopeBundleSolver.TieDiameter,samplesPerTurn:Ties.Samples));
        }

        public void Dispose()
        {
            smoothBand.Dispose();
            smoothTies.Dispose();
            Band?.Dispose();
            Ties?.Dispose();
            World?.Dispose();
        }

        // Compare against a fixed reference, not just the preceding frame, so
        // a series of very small gestures cannot travel unnoticed. A rigid
        // transform of the whole character is applied even while resting.
        public void CheckRest(RopeSection a, RopeSection b, RopeBundleSolver solver, LegRopeLoop loop, float load)
        {
            if (World == null) return;
            Quaternion inv = Quaternion.Inverse(a.Frame);
            var centre = inv*(b.Center-a.Center);
            var rotation = inv*b.Frame;
            var parameters = new float4(loop.takeUp,loop.bandTakeUp,loop.bending,loop.friction);
            var s = loop.dynamics;
            var last = World.Stats;
            float movementSq = (relativeCentre-centre).sqrMagnitude;
            float rotationSq = (Components(rotation)-Components(relativeFrame)).sqrMagnitude;
            bool changing = !loop.allowSleep || Band.Rope == null || solver.Dragging ||
                Band.Rope.Held || Ties.Rope.Held || loop.Pressure != priorTightness ||
                Mathf.Abs(load-priorLoad) > .0005f ||
                math.any(parameters != tuning) || priorSettings.iterations != s.iterations ||
                priorSettings.staticFriction != s.staticFriction || priorSettings.dynamicFriction != s.dynamicFriction ||
                priorSettings.memory != s.memory || priorSettings.bending != s.bending ||
                priorSettings.minBendRadii != s.minBendRadii || priorSettings.twist != s.twist ||
                priorSettings.strainLimit != s.strainLimit || last.invalid > 0 || last.rollbacks > 0 ||
                last.peakOverlap > .05f*a.Pitch ||
                Band.Rope.Budget.Granted != 0 || Ties.Rope.Budget.Granted != 0;
            // Idle animation keeps waking the anchors. Budget one solve for a
            // small change (5% of the pitch and about 0.23 degrees), two for
            // motion or input. Material, pressure and joint clocks are unchanged.
            float smallMotion = .05f*a.Pitch;
            solveBudget = changing || loop.testMotion || movementSq > smallMotion*smallMotion ||
                rotationSq > 4e-6f || last.peakMotion > smallMotion ? 2 : 1;
            bool reset = changing || movementSq > 4e-10f || rotationSq > 1e-8f ||
                last.peakMotion > .02f*a.Pitch;
            if (reset)
            {
                relativeCentre = centre;
                relativeFrame = rotation;
                tuning = parameters;
                priorTightness = loop.Pressure;
                priorLoad = load;
                priorSettings = s;
                stableTicks = 0;
                Sleeping = false;
            }
            else if (!Sleeping)
            {
                stableTicks += last.ticks;
                Sleeping = stableTicks >= 30;
            }
            static Vector4 Components(Quaternion q) => new Vector4(q.x,q.y,q.z,q.w);
        }

        // The fitted arc has unit sampling in the middle and three samples
        // per segment on each shoulder. Invert exactly the refinement below.
        public int GuideSample(bool binding, int hit)
        {
            if (binding) return (Ties.SourceIndex(hit)+Detail/2)/Detail%BindingSamples;
            int sample = Band.SourceIndex(hit), k = sample%FineHalf;
            int original = k < Detail ? (k+Detail/2)/Detail :
                k < Arc-2+Detail-1 ? k-(Detail-1) :
                Arc-2+(k-(Arc-2+Detail-1)+Detail/2)/Detail;
            return (original+sample/FineHalf*Half)%TurnSamples;
        }

        public void ReadSolvedSection(Vector2[] spans, Vector2[] ring)
        {
            float plane = 0;
            for (int i = 0; i < BindingSamples; i++)
            {
                int k = World.Offset(1)+Ties.PathIndex(1,i*Detail);
                float3 p = World.LocalPosition(k)/pitchMetres;
                ring[i] = new Vector2(p.y,p.z);
                plane += p.x/BindingSamples;
            }
            for (int s = 0; s < RopeGatherSolver.Spans; s++)
            {
                int centre = Band.PathIndex(s/2,(s%2+1)*FineHalf-(Half-Gather)*Detail);
                float best = float.PositiveInfinity;
                for (int i = centre-(Steps+1)*Detail; i < centre+(Steps+1)*Detail; i++)
                {
                    float3 a = World.LocalPosition(i)/pitchMetres, b = World.LocalPosition(i+1)/pitchMetres;
                    float3 p = math.lerp(a,b,Mathf.InverseLerp(a.x,b.x,plane));
                    float error = math.abs(p.x-plane);
                    if (error >= best) continue;
                    spans[s] = new Vector2(p.y,p.z);
                    best = error;
                }
            }
        }

        // Interval for the centre of the three bindings, measured from the first leg.
        // Include every row, since a tilted thigh can pinch the top before the middle.
        public static Vector2 BindingRoom(RopeSection a, RopeSection b, Vector3 across, float pressure)
        {
            float innerA = float.MinValue, innerB = float.MaxValue;
            Vector3 ax = Quaternion.Inverse(a.Frame)*across, bx = Quaternion.Inverse(b.Frame)*across;
            for (int row = 0; row < Rows; row++)
            for (int k = -Cut; k <= Cut; k++)
            {
                innerA = Mathf.Max(innerA,Vector3.Dot(ax,a.Surface(row,k,pressure)));
                innerB = Mathf.Min(innerB,Vector3.Dot(bx,b.Surface(row,k,pressure)));
            }
            // Each shoulder turns around the outer binding. Reserve its radius as well.
            float half = (RopeBundleSolver.TiePitch+.5f*(RopeBundleSolver.TieDiameter+RopeBundleSolver.Diameter))*a.Pitch;
            return new Vector2(innerA+half,Vector3.Dot(b.Center-a.Center,across)+innerB-half);
        }

        public static RopeSection Section(Transform bone, Vector3 center, Vector3 down, Vector3 other, Vector3 front, float pitch)
        {
            var inward = Vector3.ProjectOnPlane(other-center,down).normalized;
            // Lift the front of each arc and dip towards the gather in the character's frame.
            var axis = (down-.115f*inward+.25f*front).normalized;
            return new RopeSection(bone,center,axis,other,inward,Rows,pitch);
        }

        public void Advance(RopeSection a, RopeSection b, float pressure, RopeBundleSolver solver,
            RopeGatherSolver gather, float dt, float tightness, float takeUp, float bending, float friction,
            NativeArray<float3> turns, NativeArray<float3> ties, RopeTubeRenderer band, RopeTubeRenderer binding,
            bool hidden, bool heat, float bandTakeUp, RopeDynamics dynamics)
        {
            Quaternion qa = a.Frame, qb = b.Frame;
            Vector3 ca = a.Center, cb = b.Center;
            Vector3 down = (qa*Vector3.forward + qb*Vector3.forward).normalized;
            Vector3 across = Vector3.ProjectOnPlane(cb-ca,down).normalized;
            Vector3 face = Vector3.Cross(down,across);
            float pitch = a.Pitch, radius = pitch*RopeBundleSolver.Diameter*.5f;
            const int mid = Rows/2, quarter = RopeSection.Samples/4;
            // Locate the gather at the actual inner surfaces, even for asymmetric leg radii.
            Vector3 middle = (ca+qa*a.Surface(mid,0,pressure)+cb+qb*b.Surface(mid,0,pressure))*.5f;
            Vector3 near = (ca+qa*a.Surface(mid,quarter,pressure)+cb+qb*b.Surface(mid,-quarter,pressure))*.5f;
            Vector3 far = (ca+qa*a.Surface(mid,-quarter,pressure)+cb+qb*b.Surface(mid,quarter,pressure))*.5f;
            middle += face*Vector3.Dot((near+far)*.5f-middle,face) + down*(.55f*pitch);
            Vector2 room = BindingRoom(a,b,across,pressure);
            float origin = Vector3.Dot(middle-ca,across);
            float desired = origin+solver.BindingOffset*pitch;
            float actual = room.x <= room.y ? Mathf.Clamp(desired,room.x,room.y) : (room.x+room.y)*.5f;
            middle += across*(actual-origin);
            // These are loose guide paths, not the final section. The solved bridges
            // may move across all three axes between the two fitted contact arcs.
            float depth = Vector3.Dot(near-far,face)*.19f;
            Quaternion frame = Quaternion.LookRotation(down,face);
            Quaternion inv = Quaternion.Inverse(frame);
            if (Sleeping)
            {
                World.Advance(0,dynamics,middle,frame);
                if (hidden) return;
                Band.ReadSolved(World,0);
                Ties.ReadSolved(World,1);
                Band.Draw(band,radius,down,heat);
                Ties.Draw(binding,pitch*RopeBundleSolver.TieDiameter*.5f,across,heat);
                return;
            }
            Wall(gather,0,a,inv*(ca-middle)/pitch,inv*qa,pressure);
            Wall(gather,1,b,inv*(cb-middle)/pitch,inv*qb,pressure);
            var cutsA = Tangencies(a,Quaternion.Inverse(qa),middle-ca,face*depth,pressure,radius);
            var cutsB = Tangencies(b,Quaternion.Inverse(qb),middle-cb,-face*depth,pressure,radius);
            for (int row = 0; row < Rows; row++)
            {
                int start = row*TurnSamples;
                WriteArc(turns,start,a,ca,qa,row,pressure,radius,solver,cutsA);
                WriteArc(turns,start+Half,b,cb,qb,row,pressure,radius,solver,cutsB);
                Vector3 p = middle + down*((row-mid)*pitch);
                Bridge(turns,start+Arc,start+Half,p-face*depth,across,pitch,down,row,solver);
                Bridge(turns,start+Half+Arc,start,p+face*depth,-across,pitch,down,row,solver);
            }

            for (int s = 0; s < RopeGatherSolver.Spans; s++)
            for (int i = 0; i < RopeGatherSolver.SpanNodes; i++)
            {
                Vector3 p = turns[SpanIndex(s,i)];
                gather.Guide(s,i,inv*(p-middle)/pitch);
            }
            for (int s = 0; s < RopeGatherSolver.Spans; s++)
            for (int i = 0; i < Arc; i++)
            {
                Vector3 p = turns[s*Half+i];
                gather.ArcPoint(s,i,inv*(p-middle)/pitch);
            }
            float3 shift = new float3(solver.TieShift(0),solver.TieShift(1),solver.TieShift(2))-solver.BindingOffset;
            // Reduce additional space between turns before forcing an outer turn through a wall.
            shift.x = Mathf.Max(shift.x,Mathf.Min(0,(room.x-actual)/pitch));
            shift.z = Mathf.Min(shift.z,Mathf.Max(0,(room.y-actual)/pitch));
            // Use the last solved lengths. The next gather projection consumes
            // only granted rest lengths, never the unclamped take-up command.
            if (Band?.Rope != null)
            {
                const float step = RopeGatherSolver.Step;
                materialTime += Mathf.Clamp(dt,0,8*step);
                int ticks = Mathf.FloorToInt(materialTime/step);
                materialTime -= ticks*step;
                for (int i = 0; i < ticks; i++)
                {
                    Band.Rope.Step(Band.Rope.Budget.Fitted*(1-bandTakeUp*tightness),step,friction,tightness);
                    Ties.Rope.Step(Ties.Rope.Budget.Fitted*(1-takeUp*tightness),step,friction,tightness);
                }
            }
            gather.Advance(dt,tightness,shift,takeUp,bending,friction,Band?.Rope,Ties?.Rope,solveBudget);
            for (int s = 0; s < RopeGatherSolver.Spans; s++)
            {
                for (int i = 0; i < RopeGatherSolver.SpanNodes; i++)
                    solver.Push(s/2,SpanIndex(s,i)%TurnSamples,gather.TakeSlide(s*RopeGatherSolver.SpanNodes+i));
                if (gather.Current.arcContacts == 0) continue;
                for (int i = 0; i < Arc; i++)
                    solver.Push(s/2,(s%2)*Half+i,gather.TakeSlide(RopeGatherSolver.Count+s*Arc+i));
            }
            if (hidden && Band == null) return;
            for (int s = 0; s < RopeGatherSolver.Spans; s++)
            for (int i = 1; i < RopeGatherSolver.SpanNodes-1; i++)
                turns[SpanIndex(s,i)] = middle + frame*(Vector3)(pitch*gather.Position(s*RopeGatherSolver.SpanNodes+i));
            for (int i = 0; i < ties.Length; i++)
                ties[i] = middle + frame*(Vector3)(pitch*gather.Position(RopeGatherSolver.RingStart+i));

            Refine(turns,smoothBand,TurnSamples,pitch);
            Refine(ties,smoothTies,BindingSamples,pitch);
            if (Band != null)
            {
                Band.Update(smoothBand,null,pitch,World);
                Ties.Update(smoothTies,gather,pitch,World,Band,across);
                if (World != null)
                {
                    World.Advance(dt,dynamics,middle,frame,solveBudget);
                    Band.ReadSolved(World,0);
                    Ties.ReadSolved(World,1);
                }
                if (hidden) return;
                Band.Draw(band,radius,down,heat);
                Ties.Draw(binding,pitch*RopeBundleSolver.TieDiameter*.5f,across,heat);
                return;
            }
            // Keep an integral, constant number of texture repeats as the loops tighten.
            if (bandLength == 0)
            {
                for (int i = 0; i < TurnSamples; i++)
                    bandLength += math.distance(turns[i],turns[(i+1)%TurnSamples]);
                for (int i = 0; i < BindingSamples; i++)
                    bindingLength += math.distance(ties[i],ties[(i+1)%BindingSamples]);
            }
            band.Render(smoothBand,radius,bandLength,down,Rows);
            binding.Render(smoothTies,pitch*RopeBundleSolver.TieDiameter*.5f,bindingLength,across,Bindings);
        }

        // Round the solved corners with a shared tangent on both sides of each knot.
        // Limit the offset in pitch units so a tight bend cannot cut through the binding.
        static void Refine(NativeArray<float3> src, NativeArray<float3> dst, int count, float pitch)
        {
            bool band = count == TurnSamples;
            int write = 0;
            for (int start = 0; start < src.Length; start += count)
            for (int i = 0; i < count; i++)
            {
                float3 a = src[start+i];
                int k = i%Half;
                if (band && k > 0 && k < Arc-2)
                {
                    dst[write++] = a;
                    continue;
                }
                float3 b = src[start+(i+1)%count];
                float3 prev = a-src[start+(i+count-1)%count];
                float3 next = src[start+(i+2)%count]-b;
                float3 d = b-a;
                float len = math.length(d);
                float3 dir = math.normalizesafe(d);
                float3 incoming = math.normalizesafe(prev,dir), outgoing = math.normalizesafe(next,dir);
                float3 ta = math.normalizesafe(incoming+dir,dir)*len;
                float3 tb = math.normalizesafe(dir+outgoing,dir)*len;
                if (!band || k != Arc-2) a += Round(dir-incoming,math.min(len,math.length(prev)),pitch);
                if (!band || k != 0) b += Round(outgoing-dir,math.min(len,math.length(next)),pitch);
                for (int j = 0; j < Detail; j++)
                {
                    float t = j/(float)Detail;
                    dst[write++] = math.lerp(a,b,t*t*(3-2*t))+t*(1-t)*((1-t)*ta-t*tb);
                }
            }
        }

        static float3 Round(float3 bend, float length, float pitch) =>
            bend*math.min(.075f*length,.025f*pitch/math.max(math.length(bend),1e-6f));

        static int SpanIndex(int span, int i) =>
            (span/2)*TurnSamples+((span%2)*Half+Arc-1+i)%TurnSamples;

        static void Wall(RopeGatherSolver gather, int side, RopeSection section, Vector3 origin, Quaternion frame, float pressure)
        {
            for (int row = 0; row < Rows; row++)
            for (int j = 0; j < RopeGatherSolver.WallSamples; j++)
            {
                int k = Mathf.RoundToInt(Mathf.Lerp(-MaxCut,MaxCut,j/(RopeGatherSolver.WallSamples-1f)));
                Vector3 point = section.Surface(row,k,pressure);
                Vector3 tangent = section.Surface(row,k+1,pressure)-section.Surface(row,k-1,pressure);
                Vector3 along = section.Surface(row+1,k,pressure)-section.Surface(row-1,k,pressure);
                Vector3 normal = Vector3.Cross(tangent,along).normalized;
                gather.SetWall(side,row,j,origin+frame*point/section.Pitch,frame*normal);
            }
        }

        // Find where a line to the gather grazes the fitted cross-section. Use one
        // exit per side for all rows so the seven turns stay aligned while moving.
        static Vector2 Tangencies(RopeSection section, Quaternion inv, Vector3 center, Vector3 depth, float pressure, float radius)
        {
            float Exit(int sign)
            {
                Vector3 target = inv*(center+sign*depth);
                // A sampled stocking profile can have several grazing points. Taking
                // the first sign change jumps over whole edges as the leg sways.
                // Integrate the exposed fraction instead, softening the silhouette
                // over a rope radius. This is continuous in the pose, with no lag.
                float exit = Cut;
                for (int i = Cut; i <= MaxCut; i++)
                {
                    int k = sign*i;
                    Vector3 tangent = section.Surface(Rows/2,k+1,pressure)-section.Surface(Rows/2,k-1,pressure);
                    Vector3 normal = Vector3.Cross(tangent,Vector3.forward).normalized;
                    float d = Vector3.Dot(target-section.Surface(Rows/2,k,pressure),normal)-radius;
                    float exposed = Mathf.SmoothStep(0,1,Mathf.InverseLerp(-radius,radius,d));
                    exit += (i == Cut || i == MaxCut ? .5f : 1f)*exposed;
                }
                return exit;
            }
            return new Vector2(Exit(1),RopeSection.Samples-Exit(-1));
        }

        static void WriteArc(NativeArray<float3> points, int start, RopeSection section, Vector3 center,
            Quaternion frame, int row, float pressure, float radius, RopeBundleSolver solver, Vector2 cuts)
        {
            for (int i = 0; i < Arc; i++)
            {
                float sample = Mathf.Lerp(cuts.x,cuts.y,i/(Arc-1f));
                int k = (int)sample;
                Vector3 Surface(int r, int s) => Vector3.LerpUnclamped(section.Surface(r,s,pressure),
                    section.Surface(r,s+1,pressure),sample-k);
                Vector3 p = Surface(row,k);
                float shift = solver.Shift(row,(start+i)%TurnSamples);
                p = Vector3.Lerp(p,Surface(row+(shift < 0 ? -1 : 1),k),Mathf.Abs(shift));
                Vector3 tangent = Surface(row,k+1)-Surface(row,k-1);
                Vector3 normal = Vector3.Cross(tangent,Vector3.forward).normalized;
                points[start+i] = center + frame*(p+normal*(radius-.0002f));
            }
        }

        static void Bridge(NativeArray<float3> points, int start, int next, Vector3 center, Vector3 across, float pitch,
            Vector3 down, int row, RopeBundleSolver solver)
        {
            // Leave the contact arc tangentially, then flatten the bundle underneath the binding.
            Vector3 a = points[start-1], b = points[next];
            float left = solver.Shift(row,(start-1)%TurnSamples);
            float right = solver.Shift(row,next%TurnSamples);
            // Remove the endpoint displacement before applying the sampled slide along the span.
            Vector3 lead = a + Vector3.ProjectOnPlane(a-(Vector3)points[start-2],down).normalized*(Vector3.Distance(a,center)*.29f);
            Vector3 trail = b + Vector3.ProjectOnPlane(b-(Vector3)points[next+1],down).normalized*(Vector3.Distance(b,center)*.29f);
            a -= down*(left*pitch);
            lead -= down*(left*pitch);
            b -= down*(right*pitch);
            trail -= down*(right*pitch);
            Vector3 offset = across*pitch;
            for (int i = 1; i <= Steps; i++)
            {
                float t = (float)i/Steps;
                points[start+i-1] = Cubic(a,lead,center-1.6f*offset,center-offset,t);
                points[start+2*Steps+1-i] = Cubic(b,trail,center+1.6f*offset,center+offset,t);
            }
            points[start+Steps] = center;
            for (int i = start; i <= start+2*Steps; i++)
                points[i] = (Vector3)points[i] + down*(solver.Shift(row,i%TurnSamples)*pitch);
        }

        static Vector3 Cubic(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
        {
            float u = 1-t;
            return u*u*u*a+3*u*u*t*b+3*u*t*t*c+t*t*t*d;
        }
    }
}
#endif
