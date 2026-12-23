#if UNITY_EDITOR
using System.Collections.Generic;
using Forest.RopeLab;
using Forest.Ropes;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Assembly-CSharp adapter. The reusable rope assembly does not depend on the host's scripts.
[DefaultExecutionOrder(240)]
public sealed class GirlLegRopePreview : MonoBehaviour
{
    const string Menu = "Tools/Rope Lab/Girl_P 腿部测试";
    const string LoopMenu = "Tools/Rope Lab/Girl_P 单圈压痕";
    const string PairMenu = "Tools/Rope Lab/Girl_P 双腿多圈";
    enum Mode { Span, Loop, Pair }
    Mode mode;
    const string ScenePath = "Assets/Scene/Girl_P.unity";
    const string MaterialPath = "Assets/RopeLab/Stage/Marigold.mat";

    readonly RopePointer pointer = new RopePointer();
    readonly Transform[] bones = new Transform[6];
    readonly CapsuleCollider[] capsules = new CapsuleCollider[4];
    readonly float[] radii = new float[4];
    StockingCameraViewSwitcher views;
    StockingMousePull pull;
    RopeSimulationDriver rope;
    LegRopeLoop loop;
    int fittedLeg = -1;
    Camera view;
    Unity.Cinemachine.CinemachineCamera detailRig;
    Quaternion savedRotation;
    float savedFov;
    bool savedInput, ownsInput, calf, debug;
    readonly Vector2[] spans = new Vector2[RopeGatherSolver.Spans];
    readonly Vector2[] ring = new Vector2[RopeGatherSolver.RingNodes];
    float halfSpan, approach, frontSign;
    float sampleTime, frameMs;
    int sampledFrames;
    public RopeSimulationDriver Rope => rope;
    public bool Calf => calf;

    [MenuItem(Menu, true)]
    [MenuItem(LoopMenu, true)]
    [MenuItem(PairMenu, true)]
    static bool Available() => EditorApplication.isPlaying &&
        SceneManager.GetActiveScene().path == ScenePath;

    [MenuItem(Menu)]
    public static void Toggle() => TogglePreview(Mode.Span);

    [MenuItem(LoopMenu)]
    public static void ToggleLoop() => TogglePreview(Mode.Loop);

    [MenuItem(PairMenu)]
    public static void TogglePair() => TogglePreview(Mode.Pair);

    static void TogglePreview(Mode selected)
    {
        if (!Available()) return;
        var scene = SceneManager.GetActiveScene();
        GirlStockingAnimation actor = null;
        StockingCameraViewSwitcher switcher = null;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root.TryGetComponent(out GirlLegRopePreview live) && live.isActiveAndEnabled)
            {
                bool sameMode = live.mode == selected;
                live.StopTest();
                if (sameMode) return;
                continue;
            }
            if (!actor) actor = root.GetComponentInChildren<GirlStockingAnimation>();
            if (!switcher) switcher = root.GetComponentInChildren<StockingCameraViewSwitcher>();
        }
        var animator = actor ? actor.animator : null;
        var stocking = actor && actor.stockings != null && actor.stockings.Length > 0 ? actor.stockings[0] : null;
        var camera = stocking && stocking.interactionCamera ? stocking.interactionCamera : Camera.main;
        var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (!animator || !animator.isHuman || !stocking || !stocking.legRenderer || !camera || !material)
        {
            Debug.LogWarning("Rope Lab 找不到 Girl_P 的人形骨架、腿部渲染器、相机或绳材质。");
            return;
        }
        if (stocking.IsDragging || stocking.IsPinned)
        {
            Debug.LogWarning("请先松开或解除当前拉拽，再开启绳索测试。");
            return;
        }
        if (selected != Mode.Span && stocking.IsRebounding)
        {
            Debug.LogWarning("请等拉拽回弹结束后再开启压痕预览。");
            return;
        }

        var go = new GameObject(selected == Mode.Span ? "Rope Lab • Girl_P (Play only)" : $"Rope Lab • Girl_P {selected}");
        go.SetActive(false);
        var preview = go.AddComponent<GirlLegRopePreview>();
        try
        {
            preview.mode = selected;
            preview.Create(animator,stocking,switcher,camera,material);
            go.SetActive(true);
        }
        catch
        {
            go.SetActive(false);
            Destroy(go);
            throw;
        }
    }

    Transform Child(string label)
    {
        var t = new GameObject(label).transform;
        t.SetParent(transform,false);
        return t;
    }

    void Create(Animator animator, StockingMousePull stocking, StockingCameraViewSwitcher switcher,
        Camera camera, Material material)
    {
        pull = stocking;
        view = camera;
        views = switcher;
        HumanBodyBones[] chain = {
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
            HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot
        };
        for (int i=0;i<chain.Length;i++)
        {
            bones[i] = animator.GetBoneTransform(chain[i]);
            if (!bones[i]) throw new System.InvalidOperationException("Missing " + chain[i]);
        }

        var tube = gameObject.AddComponent<RopeTubeRenderer>();
        GetComponent<MeshRenderer>().sharedMaterial = material;
        if (mode != Mode.Span)
        {
            loop = gameObject.AddComponent<LegRopeLoop>();
            FitLoop();
            loop.detailCamera = view;
            return;
        }
        var rig = gameObject.AddComponent<CharacterRopeRig>();
        for (int i=0;i<4;i++)
        {
            var child = Child(chain[i].ToString());
            child.gameObject.layer = 2; // Ignore Raycast
            capsules[i] = child.gameObject.AddComponent<CapsuleCollider>();
            capsules[i].isTrigger = true;
        }
        rig.proxies = capsules;
        rope = gameObject.AddComponent<RopeSimulationDriver>();
        rope.rig = rig;
        rope.tube = tube;
        rope.startPin = Child("Pin A");
        rope.endPin = Child("Pin B");
        rope.settings = RopeSettings.Default;
        rope.settings.nodes = 36;
        rope.settings.radius = .006f;
        rope.settings.friction = .55f;
        rope.drawGizmos = false;
        FitLegs();
        ResetSpan();
    }

    // One shared skin sample at activation. Estimate the visible radius near each test band.
    // Only the four joint axes are updated when the pose changes.
    void FitLegs()
    {
        var mesh = new Mesh();
        try
        {
            var skin = pull.legRenderer;
            skin.BakeMesh(mesh);
            var vertices = mesh.vertices;
            var matrix = skin.localToWorldMatrix;
            var samples = new List<float>();
            for (int i=0;i<4;i++)
            {
                samples.Clear();
                Vector3 a = bones[i].position, ab = bones[i+2].position-a;
                float len = ab.magnitude;
                if (len < .001f) throw new System.InvalidOperationException("Invalid leg segment.");
                var center = Center(i);
                var other = Center(i^1);
                Vector3 axis = ab / len;
                Vector3 front = Vector3.ProjectOnPlane(view.transform.position-center,axis).normalized;
                foreach (var vertex in vertices)
                {
                    Vector3 v = matrix.MultiplyPoint3x4(vertex);
                    Vector3 offset = v-center;
                    if (Mathf.Abs(Vector3.Dot(offset,axis)) > .07f*len ||
                        offset.sqrMagnitude > .10f*len*len || offset.sqrMagnitude > (v-other).sqrMagnitude) continue;
                    float projection = Vector3.Dot(offset,front);
                    if (projection>0) samples.Add(projection);
                }
                samples.Sort();
                float radius = samples.Count >= 8 ? samples[(samples.Count-1)*97/100] : len * (i<2 ? .17f : .12f);
                radii[i] = Mathf.Clamp(radius,.065f*len,.245f*len);
            }
        }
        finally { Destroy(mesh); }
    }

    Vector3 Center(int i) => Vector3.Lerp(bones[i].position,bones[i+2].position,i<2 ? .60f : .44f);

    int SelectedLeg => (views && views.CurrentView == 1 ? 2 : 0) + (mode == Mode.Loop && loop.rightLeg ? 1 : 0);

    void FitLoop()
    {
        RestoreCloseup();
        loop.RestorePose();
        int i = SelectedLeg;
        calf = i >= 2;
        var stocking = pull.GetComponent<SkinnedMeshRenderer>();
        if (mode == Mode.Pair)
            loop.FitPair(bones,Center(i),Center(i+1),calf,pull.legRenderer,stocking);
        else
            loop.Fit(bones[i], Center(i), bones[i+2].position-bones[i].position, Center(i^1),
                view.transform.position, pull.legRenderer, stocking);
        fittedLeg = i;
    }

    void ResetSpan()
    {
        pointer.Release(rope);
        calf = views && views.CurrentView == 1;
        int i = calf ? 2 : 0;
        Vector3 line = Center(i+1) - Center(i);
        float radius = Mathf.Max(radii[i],radii[i+1]);
        halfSpan = line.magnitude*.5f + radius + .072f;
        rope.settings.restLength = halfSpan * 2.065f;
        frontSign = Mathf.Sign(Vector3.Dot(Vector3.Cross(line,Vector3.up),view.transform.position - Center(i)));
        approach = 0;
        UpdatePose();
        rope.ResetRope();
    }

    void UpdatePose()
    {
        for (int k=0;k<capsules.Length;k++)
        {
            Vector3 a = bones[k].position, b = bones[k+2].position;
            var capsule = capsules[k];
            capsule.transform.SetPositionAndRotation((a+b)*.5f, Quaternion.FromToRotation(Vector3.up,b-a));
            capsule.radius = radii[k];
            capsule.height = Vector3.Distance(a,b) + 2*radii[k];
        }
        int i = calf ? 2 : 0;
        Vector3 left = Center(i), right = Center(i+1);
        Vector3 across = (right-left).normalized;
        Vector3 front = Vector3.Cross(across,Vector3.up).normalized * frontSign;
        float radius = Mathf.Max(radii[i],radii[i+1]);
        float depth = Mathf.SmoothStep(radius+.03f, radius*.55f, approach);
        Vector3 center = (left+right)*.5f + front * depth + Vector3.up*.017f;
        rope.startPin.position = center - across*halfSpan;
        rope.endPin.position = center + across*halfSpan;
    }

    void OnEnable()
    {
        if (!pull) return;
        savedInput = pull.enableMouseInput;
        pull.enableMouseInput = false;
        ownsInput = true;
    }

    void ToggleCloseup()
    {
        if (detailRig) { RestoreCloseup(); return; }
        if (!views || !loop || !loop.Paired) return;
        detailRig = calf ? views.secondCamera : views.firstCamera;
        if (!detailRig) return;
        savedRotation = detailRig.transform.localRotation;
        savedFov = detailRig.Lens.FieldOfView;
        detailRig.transform.LookAt(loop.Center,detailRig.transform.up);
        detailRig.Lens.FieldOfView = Mathf.Max(1,savedFov/3.4f);
    }

    void RestoreCloseup()
    {
        if (!detailRig) return;
        detailRig.Lens.FieldOfView = savedFov;
        detailRig.transform.localRotation = savedRotation;
        detailRig = null;
    }

    void OnDisable()
    {
        RestoreCloseup();
        pointer.Release(rope);
        if (ownsInput && pull) pull.enableMouseInput = savedInput;
        ownsInput = false;
    }

    public void StopTest()
    {
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    void OnApplicationFocus(bool focused)
    {
        if (focused) return;
        pointer.Release(rope);
        if (loop) loop.Release();
    }

    void Update()
    {
        if (!pull || !view || !bones[0] || (!rope && (!loop || !loop.Ready))) { StopTest(); return; }
        var keys = Keyboard.current;
        if (keys != null)
        {
            if (keys.backspaceKey.wasPressedThisFrame) { StopTest(); return; }
            if (loop)
            {
                if (mode == Mode.Loop && keys.tabKey.wasPressedThisFrame) loop.rightLeg = !loop.rightLeg;
                if (loop.Paired && keys.gKey.wasPressedThisFrame) loop.testMotion = !loop.testMotion;
                if (loop.Paired && keys.dKey.wasPressedThisFrame) debug = !debug;
                if (loop.Paired && keys.vKey.wasPressedThisFrame) loop.continuous = !loop.continuous;
                if (loop.Continuous && keys.kKey.wasPressedThisFrame) loop.segmentDynamics = !loop.segmentDynamics;
                if (loop.Continuous && keys.bKey.wasPressedThisFrame)
                {
                    loop.automaticDetail = false;
                    loop.finish = (RopeFinish)(((int)loop.finish+1)%3);
                }
                if (loop.Continuous && keys.lKey.wasPressedThisFrame)
                {
                    loop.finish = RopeFinish.Plies;
                    loop.automaticDetail = !loop.automaticDetail;
                }
                if (loop.Continuous && keys.fKey.wasPressedThisFrame) loop.showFlyaways = !loop.showFlyaways;
                if (loop.Continuous && keys.cKey.wasPressedThisFrame) ToggleCloseup();
                if (loop.Paired && keys.tKey.wasPressedThisFrame && loop.Continuous) loop.heatMap = !loop.heatMap;
                if (keys.spaceKey.wasPressedThisFrame) loop.released = !loop.released;
                if (keys.hKey.wasPressedThisFrame) loop.hideRope = !loop.hideRope;
                if (keys.rKey.wasPressedThisFrame) fittedLeg = -1;
                float adjustment = keys.rightBracketKey.ReadValue() - keys.leftBracketKey.ReadValue();
                if (adjustment != 0)
                {
                    loop.released = false;
                    loop.tightness = Mathf.Clamp01(loop.tightness + adjustment*Time.deltaTime*.7f);
                }
            }
            else
            {
                if (keys.rKey.wasPressedThisFrame) ResetSpan();
                if (keys.dKey.wasPressedThisFrame) rope.drawGizmos = debug = !debug;
            }
        }
        if (loop && !loop.Paired) return;
        var mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.isPressed)
        {
            if (loop) loop.Release();
            if (pointer.Dragging) pointer.Release(rope);
            return;
        }
        var position = mouse.position.ReadValue();
        bool begin = mouse.leftButton.wasPressedThisFrame && (!EventSystem.current || !EventSystem.current.IsPointerOverGameObject());
        if (loop)
        {
            if (begin) loop.TryGrab(view,position,keys != null && keys.shiftKey.isPressed);
            if (loop.Dragging) loop.Drag(position);
            return;
        }
        if (begin) pointer.TryGrab(rope,view,position);
        if (pointer.Dragging) pointer.Drag(rope,view,position);
    }

    void LateUpdate()
    {
        if (loop)
        {
            if (fittedLeg != SelectedLeg || loop.Paired && loop.Continuous != loop.continuous ||
                loop.Continuous && loop.FullContact != loop.segmentDynamics)
            {
                try { FitLoop(); }
                catch { StopTest(); throw; }
            }
            loop.Advance(Time.deltaTime);
            if (loop.FullContact)
            {
                sampleTime += Time.unscaledDeltaTime;
                sampledFrames++;
                if (sampleTime >= .5f)
                {
                    frameMs = 1000*sampleTime/sampledFrames;
                    sampledFrames = 0;
                    sampleTime = 0;
                }
            }
            return;
        }
        if (calf != (views && views.CurrentView == 1)) ResetSpan();
        approach = Mathf.MoveTowards(approach,1,Time.deltaTime*1.8f);
        UpdatePose();
    }

    void DrawSection()
    {
        if (!loop.ReadSection(spans,ring)) return;
        float size = Mathf.Min(264,Mathf.Min(Screen.width-24,Screen.height-126));
        if (size < 144) return;
        var panel = new Rect(12,Screen.height-size-12,size,size);
        var origin = panel.center+Vector2.up*6;
        float scale = (size-36)/14;
        var ink = new Color(.055f,.063f,.08f,.96f);
        var gold = new Color(1,.74f,.42f);
        GUI.DrawTexture(panel,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,ink,0,8);
        GUI.Label(new Rect(panel.x+12,panel.y+6,size-24,20),"Center loop  /  Side");
        // Draw a capsule per solved segment and the actual crossings of the two rows.
        var matrix = GUI.matrix;
        float width = scale*RopeBundleSolver.TieDiameter;
        for (int i = 0; i < ring.Length; i++)
        {
            Vector2 p = origin+ring[i]*scale, d = (ring[(i+1)%ring.Length]-ring[i])*scale;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg,p);
            GUI.DrawTexture(new Rect(p.x-width/2,p.y-width/2,d.magnitude+width,width),
                Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,gold,0,width/2);
            GUI.matrix = matrix;
        }
        width = scale*RopeBundleSolver.Diameter;
        for (int i = 0; i < spans.Length; i++)
        {
            Vector2 p = origin+spans[i]*scale;
            Color tint = i%2 == 0 ? new Color(.4f,.82f,.83f) : new Color(.48f,.64f,.96f);
            GUI.DrawTexture(new Rect(p.x-width/2,p.y-width/2,width,width),
                Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,tint,0,width/2);
        }
    }

    static void DrawTransport(RopeInstance rope, string title, float y)
    {
        var budget = rope.Budget;
        var rect = new Rect(Screen.width-272,y,260,74+rope.Count*20);
        GUI.Box(rect,GUIContent.none);
        float x = rect.x+10;
        GUI.Label(new Rect(x,y+4,244,20),$"{title}   {budget.Active*1000:F1} mm   + {budget.Reserve*1000:F1} stored");
        GUI.Label(new Rect(x,y+22,244,20),$"Reel {budget.Granted*1000:+0.00;-0.00;0} mm/step    {budget.Limit}");
        GUI.Label(new Rect(x,y+42,244,20),"Turn         Strain           Slip at end (mm)");
        for (int i = 0; i < rope.Count; i++)
        {
            var d = rope.Read(i);
            float row = y+64+20*i;
            GUI.DrawTexture(new Rect(x,row+4,14,10),Texture2D.whiteTexture,ScaleMode.StretchToFill,
                true,0,LegRopeLoop.HeatColor(d.Tension),0,2);
            GUI.Label(new Rect(x+20,row,28,20),(i+1).ToString());
            GUI.Label(new Rect(x+57,row,72,20),d.strain.ToString("P2"));
            GUI.Label(new Rect(x+133,row,110,20),i+1 == rope.Count ? "end" :
                $"{d.transfer*1000:+0.00;-0.00;0}  {(d.sliding ? "slide" : "stick")}");
        }
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        if (loop)
        {
            string label = loop.Paired ? "Pair" : loop.rightLeg ? "Right" : "Left";
            string info = loop.Paired
                ? $"Drag strand    G motion {(loop.testMotion ? "on" : "off")}    {loop.Contacts} contacts    Span {loop.RequestedSpan*1000:F0} → {loop.ActualSpan*1000:F0} mm\n" +
                  $"Center loop {loop.BindingLength*1000:F1} mm    Target {loop.TargetLength*1000:F1} mm    Load {loop.BindingLoad:P0}    D section\n"
                : "Tab switch leg    ";
            string path = !loop.Paired ? "" : loop.Continuous ?
                "\nV continuous → closed    Shift + drag along rope    T strain" : "\nV closed → continuous";
            if (loop.Continuous) path += loop.FullContact ? "    K full" : "    K guide";
            if (loop.Continuous) path += $"\nC {(detailRig ? "return" : "close-up")}    L {(loop.automaticDetail ? "auto" : "manual")}    B {loop.DisplayedFinish}    F fibers {(loop.showFlyaways ? "on" : "off")}    {loop.FlyawayCount} strands";
            GUI.Box(new Rect((Screen.width-554)*.5f,12,554,loop.Continuous ? 104 : loop.Paired ? 98 : 45),
                $"{label} {(calf ? "calf" : "thigh")}    Pressure {loop.Pressure:P0}    [ ] adjust    Space release/tighten\n{info}H show/hide rope    R refit    Backspace exit{path}");
            if (loop.Continuous && loop.heatMap)
            {
                DrawTransport(loop.Band,"Band",118);
                DrawTransport(loop.Ties,"Ties",338);
            }
            if (loop.Paired && debug) DrawSection();
            if (loop.FullContact && (debug || loop.heatMap))
            {
                var s = loop.ContactStats;
                string timing = frameMs > 0 ? $"{1000/frameMs:F0} FPS    {frameMs:F1} ms/frame" : "Sampling...";
                GUI.Box(new Rect(12,118,270,132),
                    $"{timing}    {s.ticks} steps\n"+
                    $"{(loop.Sleeping ? "Rest" : "Live")}  {loop.ContactTime:F2} ms    {s.pairs} pairs    {s.longEdges} long\n"+
                    $"Self {s.self}    Between {s.between}    Kept {s.retained}\n"+
                    $"Stick {s.sticking}    Slide {s.sliding}    CCD {s.impacts}/{s.sweeps}\n"+
                    $"Overlap {s.peakOverlap*1000:F3} mm   Twist {Mathf.Rad2Deg*s.peakTwist:F1}°\n"+
                    $"Strain {s.beforeSlip:P1} → {s.peakStrain:P1}    Short {s.shortage*1000:F2} mm\n"+
                    $"Retry {s.retries}    Hold {s.rollbacks}    Lost ticks {s.droppedTicks}");
            }
            return;
        }
        if (!rope || rope.Solver == null) return;
        int count = 0;
        var contacts = rope.Solver.Contacts;
        Color saved = GUI.color;
        for (int i=0;i<contacts.Length;i++)
        {
            if (contacts[i].correction<=0) continue;
            count++;
            if (!debug) continue;
            Vector3 p = view.WorldToScreenPoint(contacts[i].point);
            GUI.color = Color.cyan;
            if (p.z>0) GUI.DrawTexture(new Rect(p.x-3,Screen.height-p.y-3,6,6),Texture2D.whiteTexture);
        }
        GUI.color = saved;
        GUI.Box(new Rect((Screen.width-368)*.5f,12,368,27),
            $"Rope  /  {(calf ? "Calf" : "Thigh")}   {count} contacts    D debug   R reset   Backspace exit");
    }
}
#endif
