#if UNITY_EDITOR
using Forest.Ropes;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.RopeLab
{
    // A fitted loop or a bundle with sliding contacts and a post-animation leg constraint.
    [RequireComponent(typeof(RopeTubeRenderer))]
    public sealed class LegRopeLoop : MonoBehaviour
    {
        const int Samples = RopeSection.Samples;
        const int TieSamples = 72;
        const float Radius = .006f;
        public const float MaxDepth = .0065f;
        [Range(0,1)] public float tightness = .85f;
        [Tooltip("压痕宽度倍率。1 为原宽度，修改后在 Game 视图按 R 重新贴合。")]
        [Range(.6f,1f)] public float imprintWidth = .75f;
        public bool released;
        public bool hideRope;
        public bool rightLeg;
        [Tooltip("双腿模式中预览向外迈步的幅度，G 键切换。")]
        public bool testMotion;
        public int Contacts => bundle?.Contacts ?? 0;
        public bool Dragging => bundle != null && bundle.Dragging;
        public float RequestedSpan => limit?.Requested ?? 0;
        public float ActualSpan => limit?.Actual ?? 0;
        public float Pressure { get; private set; }
        public bool Paired => second != null;
        public Vector3 Center => Paired ? (first.Center + second.Center)*.5f : first.Center;
        public Vector3 Axis => first.Frame * Vector3.forward;
        public bool Ready => first != null && first.Bone && (!Paired || second.Bone) &&
            skin != null && skin.Valid && cloth != null && cloth.Valid;

        RopeSection first, second;
        RopeBundleSolver bundle;
        LegPairLimit limit;
        Vector2 dragStart, dragDirection;
        float dragScale, dragInitial;
        NativeArray<float3> points, path;
        RopeTubeRenderer tube, knot;
        MeshRenderer tubeRenderer, knotRenderer;
        RopeImprint skin, cloth;
        float renderedPressure;
        Material flax;

        public void Fit(Transform anchor, Vector3 center, Vector3 axis, Vector3 otherCenter,
            Vector3 cameraPosition, SkinnedMeshRenderer body, SkinnedMeshRenderer stocking)
        {
            axis.Normalize();
            var front = Vector3.ProjectOnPlane(cameraPosition-center,axis).normalized;
            var lateral = Vector3.ProjectOnPlane(center-otherCenter,axis).normalized;
            FitSections(body,stocking,new RopeSection(anchor,center,axis,otherCenter,front+.35f*lateral));
        }

        public void FitPair(Transform[] bones, Vector3 a, Vector3 b, bool calf,
            SkinnedMeshRenderer body, SkinnedMeshRenderer stocking)
        {
            int i = calf ? 2 : 0;
            Transform left = bones[i], right = bones[i+1];
            Vector3 downA = bones[i+2].position-left.position, downB = bones[i+3].position-right.position;
            float pitch = calf ? .0062f : .0082f;
            // A common initial plane keeps the rows aligned when the knees point in different directions.
            Vector3 down = Vector3.ProjectOnPlane(downA.normalized+downB.normalized,b-a).normalized;
            Vector3 front = Vector3.Cross(down,b-a).normalized;
            FitSections(body,stocking,PairedRopeWrap.Section(left,a,down,b,front,pitch),
                PairedRopeWrap.Section(right,b,down,a,front,pitch));
            limit = new LegPairLimit(first,second,bones);
        }

        void FitSections(SkinnedMeshRenderer body, SkinnedMeshRenderer stocking, params RopeSection[] sections)
        {
            ClearFit();
            first = sections[0];
            second = sections.Length == 2 ? sections[1] : null;
            if (Paired) bundle = new RopeBundleSolver(PairedRopeWrap.TurnSamples,PairedRopeWrap.Gather);
            if (!tube)
            {
                tube = GetComponent<RopeTubeRenderer>();
                tubeRenderer = GetComponent<MeshRenderer>();
                var child = new GameObject(Paired ? "Center • 3 wraps" : "Tie • visual");
                child.transform.SetParent(transform,false);
                knot = child.AddComponent<RopeTubeRenderer>();
                knotRenderer = child.GetComponent<MeshRenderer>();
                if (Paired)
                {
                    flax = new Material(tubeRenderer.sharedMaterial) { name = "Rope Lab • Flax" };
                    var tint = new Color(.86f,.63f,.40f);
                    flax.SetColor("_BaseColor",tint);
                    flax.SetColor("_Color",tint);
                    tubeRenderer.sharedMaterial = flax;
                    tube.repeatLength = knot.repeatLength = .036f;
                }
                knotRenderer.sharedMaterial = tubeRenderer.sharedMaterial;
            }
            try
            {
                float width = Mathf.Clamp(imprintWidth,.6f,1f);
                skin = new RopeImprint(body,width,false,sections);
                cloth = new RopeImprint(stocking,width,true,sections);
                int turnCount = Paired ? PairedRopeWrap.Rows*PairedRopeWrap.TurnSamples : Samples;
                int tieCount = Paired ? PairedRopeWrap.Bindings*PairedRopeWrap.BindingSamples : TieSamples;
                points = new NativeArray<float3>(turnCount,Allocator.Persistent);
                path = new NativeArray<float3>(tieCount,Allocator.Persistent);
                Advance(0);
            }
            catch { ClearFit(); throw; }
        }

        public void Advance(float dt)
        {
            float target = released ? 0 : Mathf.Clamp01(tightness);
            float seconds = target > Pressure ? .085f : .17f;
            Pressure = Mathf.Lerp(Pressure,target,1-Mathf.Exp(-dt/seconds));
            if (Mathf.Abs(Pressure-target) < .0001f) Pressure = target;
            if (hideRope) Release();
            if (Paired)
            {
                limit?.Apply(dt,Pressure,bundle.Compression,testMotion);
                bundle.Advance(dt,Pressure,limit?.Load ?? 0);
            }
            float indentation = Mathf.Clamp01(Pressure + (limit?.Load ?? 0)*.12f);
            skin.SetPressure(indentation);
            cloth.SetPressure(indentation);
            tubeRenderer.enabled = knotRenderer.enabled = !hideRope;
            if (Paired)
            {
                if (!hideRope) PairedRopeWrap.Render(first,second,indentation,bundle,points,path,tube,knot);
                return;
            }
            var rotation = first.Frame;
            Vector3 center = Center;
            // Motion of the section is rigid. Once settled, only its transform needs to move.
            transform.SetPositionAndRotation(center, rotation);
            if (hideRope || renderedPressure == Pressure) return;

            float perimeter = 0;
            for (int i = 0; i < Samples; i++)
            {
                Vector3 side = Surface(i+1)-Surface(i+Samples-1);
                Vector3 outward = Vector3.Cross(side,Vector3.forward).normalized;
                // A small overlap avoids a hairline gap between the polygonal surface and the tube.
                points[i] = center + rotation * (Surface(i) + outward * (Radius-.00035f));
                if (i > 0) perimeter += math.distance(points[i-1],points[i]);
            }
            perimeter += math.distance(points[Samples-1],points[0]);
            tube.Render(points,Radius,perimeter,Axis);
            DrawTie(points[0], math.normalize(points[1]-points[Samples-1]), Axis);
            renderedPressure = Pressure;
        }

        Vector3 Surface(int i) => first.Surface(0,i,Pressure);

        public void RestorePose() => limit?.Restore();
        public void Release() => bundle?.Release();

        public bool TryGrab(Camera view, Vector2 screen)
        {
            if (!Ready || !Paired || hideRope || !view) return false;
            float depth = view.WorldToScreenPoint(Center).z;
            float best = float.PositiveInfinity;
            int hit = -1;
            bool binding = false;
            Vector3 world = default;
            Pick(points,PairedRopeWrap.TurnSamples,false);
            Pick(path,PairedRopeWrap.BindingSamples,true);
            if (hit < 0) return false;
            int count = binding ? PairedRopeWrap.BindingSamples : PairedRopeWrap.TurnSamples;
            int turn = hit/count, sample = hit%count;
            Vector3 axis = binding ? (second.Center-first.Center).normalized : Axis;
            Vector2 span = view.WorldToScreenPoint(world+axis*first.Pitch)-view.WorldToScreenPoint(world);
            if (span.sqrMagnitude < .01f) return false;
            dragStart = screen;
            dragDirection = span.normalized;
            dragScale = 1/span.magnitude;
            dragInitial = binding ? bundle.TieShift(turn) : bundle.Shift(turn,sample);
            bundle.Grab(binding,turn,sample);
            return true;

            // Only scan projected segments on mouse-down. Prefer the front strand at crossings.
            void Pick(NativeArray<float3> curve, int samples, bool isBinding)
            {
                for (int i = 0; i < curve.Length; i++)
                {
                    int next = (i+1)%samples == 0 ? i+1-samples : i+1;
                    Vector3 a = view.WorldToScreenPoint(curve[i]), b = view.WorldToScreenPoint(curve[next]);
                    if (a.z <= 0 || b.z <= 0) continue;
                    Vector2 edge = b-a;
                    float u = Mathf.Clamp01(Vector2.Dot(screen-(Vector2)a,edge)/Mathf.Max(.00001f,edge.sqrMagnitude));
                    float distance = (screen-((Vector2)a+edge*u)).sqrMagnitude;
                    float score = distance + (Mathf.Lerp(a.z,b.z,u)-depth)*250f;
                    if (distance > 14*14 || score >= best) continue;
                    best = score;
                    binding = isBinding;
                    hit = u < .5f ? i : next;
                    world = curve[hit];
                }
            }
        }

        public void Drag(Vector2 screen)
        {
            if (Dragging) bundle.Drag(dragInitial+Vector2.Dot(screen-dragStart,dragDirection)*dragScale);
        }

        // Small decorative trefoil at the join. Its over/under crossings are part of the mesh only.
        void DrawTie(Vector3 origin, Vector3 tangent, Vector3 axis)
        {
            Vector3 outwards = Vector3.Cross(tangent,axis);
            for (int i = 0; i < TieSamples; i++)
            {
                float a = i * (2*Mathf.PI/TieSamples);
                float x = 1.15f*(Mathf.Sin(a)+2*Mathf.Sin(2*a));
                float y = .94f*(Mathf.Cos(a)-2*Mathf.Cos(2*a));
                float z = 1.63f + .98f*Mathf.Sin(3*a);
                path[i] = origin + Radius*(x*tangent + y*axis + z*outwards);
            }
            knot.Render(path,Radius*.78f,Radius*34,outwards);
        }

        void ClearFit()
        {
            RestorePose();
            limit = null;
            bundle = null;
            if (points.IsCreated) points.Dispose();
            if (path.IsCreated) path.Dispose();
            cloth?.Dispose();
            skin?.Dispose();
            cloth = skin = null;
            renderedPressure = -1;
            Pressure = 0;
        }

        void OnDisable() => ClearFit();
        void OnDestroy() { if (flax) Destroy(flax); }
    }
}
#endif
