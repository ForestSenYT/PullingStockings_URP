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
        [Tooltip("双腿模式满收紧时收回的中央绳圈静长比例。")]
        [Range(0,.36f)] public float takeUp = .28f;
        [Tooltip("中央绳圈的抗弯强度。")]
        [Range(0,1)] public float bending = .61f;
        [Tooltip("中央绳段之间的切向摩擦。")]
        [Range(0,1)] public float friction = .38f;
        [Tooltip("使用两条连续绳。切换时重新贴合并清除滑移历史。")]
        public bool continuous = true;
        [Tooltip("启用全绳段接触、摩擦历史、弯曲、扭转与高速扫掠。切换后重新贴合。")]
        public bool segmentDynamics = true;
        [Tooltip("两腿相对姿态、材料和接触稳定后暂停迭代。动作、抓取和修改参数会唤醒。")]
        public bool allowSleep = true;
        public bool Sleeping => wrap?.Sleeping ?? false;
        public RopeDynamics dynamics = RopeDynamics.Default;
        public bool FullContact => wrap?.World != null;
        public RopeContactStats ContactStats => wrap?.World?.Stats ?? default;
        public double ContactTime => wrap?.World?.ElapsedMilliseconds ?? 0;
        [Range(0,.08f)] public float bandTakeUp = .04f;
        public bool heatMap;
        [Tooltip("连续绳外观。B 切换原贴图、纤维着色、三股起伏。")]
        public RopeFinish finish = RopeFinish.Plies;
        public Material fiberMaterial;
        [Tooltip("按屏幕绳径切换显示网格和毛羽，L 切换自动或手动。")]
        public bool automaticDetail = true;
        [Tooltip("F 切换几何毛羽。默认机位保留轮廓细丝，靠近时增加密度。")]
        public bool showFlyaways = true;
        [Range(0,1)] public float flyawayStrength = 1;
        public Camera detailCamera;
        public float DiameterPixels { get; private set; }
        public RopeFinish DisplayedFinish => tube ? tube.Finish : finish;
        public int FlyawayCount => tube && knot ? tube.VisibleFlyaways+knot.VisibleFlyaways : 0;
        bool distant;
        float fuzzAmount;
        public RopeInstance Band => wrap?.Band?.Rope;
        public RopeInstance Ties => wrap?.Ties?.Rope;
        public bool Continuous => Band != null;
        public static Color32 HeatColor(float strain) => ContinuousWrapPath.Tint(strain);
        public int Contacts => (bundle?.Contacts ?? 0) + (gather?.Current.contacts ?? 0);
        public float BindingLength => FullContact ? (Ties.Read(0).length+Ties.Read(1).length+Ties.Read(2).length)/3 :
            gather == null ? 0 : gather.Current.length*first.Pitch;
        public float TargetLength => gather == null ? 0 : gather.Current.target*first.Pitch;
        public float BindingLoad => gather?.Load ?? 0;
        public bool Dragging => materialGrab != null || bundle != null && bundle.Dragging;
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
        RopeGatherSolver gather;
        PairedRopeWrap wrap;
        LegPairLimit limit;
        Vector2 dragStart, dragDirection;
        float dragScale, dragInitial;
        NativeArray<float3> points, path;
        RopeTubeRenderer tube, knot;
        MeshRenderer tubeRenderer, knotRenderer;
        RopeImprint skin, cloth;
        float renderedPressure;
        Material flax, heat;
        MaterialPropertyBlock flatProfile;
        RopeInstance materialGrab;

        public void Fit(Transform anchor, Vector3 center, Vector3 axis, Vector3 otherCenter,
            Vector3 cameraPosition, SkinnedMeshRenderer body, SkinnedMeshRenderer stocking)
        {
            axis.Normalize();
            var front = Vector3.ProjectOnPlane(cameraPosition-center,axis).normalized;
            var lateral = Vector3.ProjectOnPlane(center-otherCenter,axis).normalized;
            FitSections(body,stocking,null,new RopeSection(anchor,center,axis,otherCenter,front+.35f*lateral));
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
            FitSections(body,stocking,bones,PairedRopeWrap.Section(left,a,down,b,front,pitch),
                PairedRopeWrap.Section(right,b,down,a,front,pitch));
        }

        void FitSections(SkinnedMeshRenderer body, SkinnedMeshRenderer stocking, Transform[] pairBones,
            params RopeSection[] sections)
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
                    if (!fiberMaterial)
                        fiberMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/RopeLab/Stage/Flax.mat");
                    if (!fiberMaterial || !fiberMaterial.shader.isSupported)
                        Debug.LogWarning("Rope Lab 麻绳着色器不可用，继续使用原绳材质。");
                }
                knotRenderer.sharedMaterial = tubeRenderer.sharedMaterial;
            }
            try
            {
                if (Paired)
                {
                    // Advance(0) seeds both guides and swept contacts. They must
                    // start in the same constrained pose as the first live step.
                    limit = new LegPairLimit(first,second,pairBones);
                    gather = new RopeGatherSolver(PairedRopeWrap.Arc);
                    wrap = new PairedRopeWrap(continuous,segmentDynamics,first.Pitch);
                }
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
                limit.Apply(dt,Pressure,BindingLoad,testMotion,FullContact);
                wrap.CheckRest(first,second,bundle,this,limit?.Load ?? 0);
                if (!wrap.Sleeping) bundle.Advance(dt,BindingLoad,limit?.Load ?? 0);
            }
            // Feed back only a bounded, filtered load from the previous step. Release
            // always returns to the unmodified surface, including during drag.
            float indentation = Paired ? Mathf.Clamp01(Pressure*(.9f+.14f*BindingLoad+.12f*(limit?.Load ?? 0))) : Pressure;
            skin.SetPressure(indentation);
            cloth.SetPressure(indentation);
            tubeRenderer.enabled = knotRenderer.enabled = !hideRope;
            if (Paired)
            {
                if (heatMap && wrap.Band != null && !heat)
                {
                    var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/RopeLab/Stage/RopeTension.shader");
                    if (shader && shader.isSupported) heat = new Material(shader) { name = "Rope Lab • Strain" };
                    else
                    {
                        heatMap = false;
                        Debug.LogWarning("Rope Lab 张力着色器不可用，继续使用原绳材质。");
                    }
                }
                ApplyFinish();
                wrap.Advance(first,second,indentation,bundle,gather,dt,Pressure,takeUp,bending,
                    friction,points,path,tube,knot,hideRope,heatMap,bandTakeUp,dynamics);
                tube.DrawFlyaways(detailCamera,fiberMaterial,fuzzAmount,3841,DiameterPixels);
                knot.DrawFlyaways(detailCamera,fiberMaterial,fuzzAmount,8047,DiameterPixels);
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
        public void Release()
        {
            bundle?.Release();
            materialGrab?.Release();
            materialGrab = null;
        }

        // YZ section through the middle binding. Values are in strand pitches.
        public bool ReadSection(Vector2[] spans, Vector2[] ring)
        {
            if (gather == null) return false;
            if (FullContact)
            {
                wrap.ReadSolvedSection(spans,ring);
                return true;
            }
            float plane = 0;
            for (int i = 0; i < RopeGatherSolver.RingNodes; i++)
            {
                float3 p = gather.Position(RopeGatherSolver.RingStart+RopeGatherSolver.RingNodes+i);
                ring[i] = new Vector2(p.y,p.z);
                plane += p.x/RopeGatherSolver.RingNodes;
            }
            for (int s = 0; s < RopeGatherSolver.Spans; s++)
            {
                int first = s*RopeGatherSolver.SpanNodes;
                float best = float.PositiveInfinity;
                for (int j = first; j < first+RopeGatherSolver.SpanNodes-1; j++)
                {
                    float3 a = gather.Position(j), b = gather.Position(j+1);
                    float3 p = math.lerp(a,b,Mathf.InverseLerp(a.x,b.x,plane));
                    float error = math.abs(p.x-plane);
                    if (error >= best) continue;
                    spans[s] = new Vector2(p.y,p.z);
                    best = error;
                }
            }
            return true;
        }

        public bool TryGrab(Camera view, Vector2 screen, bool along = false)
        {
            if (!Ready || !Paired || hideRope || !view) return false;
            Release();
            float depth = view.WorldToScreenPoint(Center).z;
            float best = float.PositiveInfinity;
            int hit = -1;
            bool binding = false;
            Vector3 world = default;
            if (Continuous && (along || FullContact))
            {
                Pick(wrap.Band.Points,0,false);
                Pick(wrap.Ties.Points,0,true);
            }
            else
            {
                Pick(points,PairedRopeWrap.TurnSamples,false);
                Pick(path,PairedRopeWrap.BindingSamples,true);
            }
            if (hit < 0) return false;
            if (along && Continuous)
            {
                var route = binding ? wrap.Ties : wrap.Band;
                hit = Mathf.Min(hit,route.Points.Length-2);
                Vector3 tangent = (Vector3)(route.Points[hit+1]-route.Points[Mathf.Max(0,hit-1)]);
                Vector2 axisScreen = view.WorldToScreenPoint(world+tangent.normalized*first.Pitch)-view.WorldToScreenPoint(world);
                if (axisScreen.sqrMagnitude < .04f) return false;
                dragStart = screen;
                dragDirection = axisScreen.normalized;
                dragScale = first.Pitch/axisScreen.magnitude;
                materialGrab = route.Rope;
                materialGrab.Grab(hit/route.Samples,Mathf.Clamp01(route.Fraction(hit)));
                return true;
            }
            int count = binding ? PairedRopeWrap.BindingSamples : PairedRopeWrap.TurnSamples;
            int turn = hit/count, sample = hit%count;
            if (FullContact)
            {
                var route = binding ? wrap.Ties : wrap.Band;
                turn = Mathf.Min(hit,route.Points.Length-2)/route.Samples;
                sample = wrap.GuideSample(binding,hit);
            }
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
                int end = samples == 0 ? curve.Length-1 : curve.Length;
                for (int i = 0; i < end; i++)
                {
                    int next = samples != 0 && (i+1)%samples == 0 ? i+1-samples : i+1;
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
            if (!Dragging) return;
            float delta = Vector2.Dot(screen-dragStart,dragDirection)*dragScale;
            if (materialGrab != null) materialGrab.Drag(delta);
            else bundle.Drag(dragInitial+delta);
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
            Release();
            RestorePose();
            limit = null;
            bundle = null;
            wrap?.Dispose();
            wrap = null;
            gather?.Dispose();
            gather = null;
            if (points.IsCreated) points.Dispose();
            if (path.IsCreated) path.Dispose();
            cloth?.Dispose();
            skin?.Dispose();
            cloth = skin = null;
            renderedPressure = -1;
            Pressure = 0;
        }

        void ApplyFinish()
        {
            bool strain = heatMap && wrap.Band != null;
            var mode = !strain && wrap.Band != null && fiberMaterial && fiberMaterial.shader.isSupported
                ? finish : RopeFinish.Twill;
            fuzzAmount = 0;
            if (detailCamera && mode == RopeFinish.Plies && !hideRope)
            {
                // Use camera-space pixel size so zoom, resolution and orthographic
                // views agree. The two strands share one tier at their crossing.
                float diameter = first.Pitch*RopeBundleSolver.Diameter;
                Vector3 center = Center;
                Vector3 p = detailCamera.WorldToScreenPoint(center);
                Vector3 q = detailCamera.WorldToScreenPoint(center+detailCamera.transform.right*diameter);
                DiameterPixels = p.z > 0 ? Mathf.Abs(q.x-p.x) : 0;
                // The normal calf shot is about 8 px at 720p. Keep the lobed
                // profile through the fade so the fringe can stay rooted in it.
                distant = DiameterPixels < (distant ? 8 : 6);
                if (automaticDetail && distant) mode = RopeFinish.Fiber;
                else if (showFlyaways)
                    fuzzAmount = flyawayStrength * (automaticDetail ?
                        Mathf.SmoothStep(0,1,Mathf.InverseLerp(6,8,DiameterPixels)) : 1);
            }
            var display = strain ? heat : mode == RopeFinish.Twill ? flax : fiberMaterial;
            if (tube.Finish == mode && tubeRenderer.sharedMaterial == display) return;
            tube.Finish = knot.Finish = mode;
            tube.sides = knot.sides = mode == RopeFinish.Plies ? 18 : 12;
            tubeRenderer.sharedMaterial = knotRenderer.sharedMaterial = display;
            if (mode == RopeFinish.Fiber && flatProfile == null)
            {
                flatProfile = new MaterialPropertyBlock();
                flatProfile.SetFloat("_Profile",0);
            }
            var block = mode == RopeFinish.Fiber ? flatProfile : null;
            tubeRenderer.SetPropertyBlock(block);
            knotRenderer.SetPropertyBlock(block);
        }

        void OnDisable() => ClearFit();

        void OnDestroy()
        {
            if (flax) Destroy(flax);
            if (heat) Destroy(heat);
        }
    }
}
#endif
