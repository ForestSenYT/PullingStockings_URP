using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[DefaultExecutionOrder(-200)]
[DisallowMultipleComponent]
[RequireComponent(typeof(SkinnedMeshRenderer))]
public sealed class StockingMousePull : MonoBehaviour
{
    [Header("鼠标输入与拉拽")]
    [Tooltip("用于鼠标拾取丝袜的相机。留空时使用脚本自动查找的相机。")]
    public Camera interactionCamera;
    internal StockingCameraViewSwitcher DetailView { get; set; }
    Vector2 detailPullPointerOffset;
    Vector2 detailPullStartPointer;
    bool rebaseDetailPull;
    public bool enableMouseInput=true;
    [Min(.01f)] public float influenceRadius=.16f;
    [Min(.001f)] public float maximumPull=.16f;
    [Tooltip("Toe pull limit relative to maximumPull; blends back to the leg limit above the foot.")]
    [Range(.1f,1)] public float toePullRatio=.3f;
    [Tooltip("Rounded contact radius at the pinch tip, in metres.")]
    [Range(.001f,.02f)] public float pinchTipRadius=.004f;
    [Tooltip("Higher values concentrate the pull near the pinch and draw the sides inward.")]
    [Range(1,3)] public float pinchSharpness=2;
    [Tooltip("Lateral gathering around a foot pinch; zero disables gathering.")]
    [Range(0,1)] public float footPinchGather=.85f;
    [Header("布料回弹")]
    [Range(1,15)] public float returnFrequency=5;
    [Range(.2f,1.5f)] public float dampingRatio=.65f;
    [Range(1,20)] public float releaseFrequency=11;
    [Range(.2f,1.5f)] public float releaseDampingRatio=.85f;
    public bool enableStretchTransparency=true;
    [Header("腿部跟随与回弹")]
    [Range(0,.15f)] public float legFollow=.05f;
    [Tooltip("Foot/toe tissue follow and rebound, as a fraction of the leg response.")]
    [Range(0,1)] public float footFollowRatio=.2f;
    [Min(.05f)] public float legResponseRadius=.24f;
    [Min(.001f)] public float maximumLegOffset=.008f;
    [Range(1,15)] public float legReturnFrequency=7;
    [Range(.2f,1.5f)] public float legDampingRatio=.55f;
    [Range(0,1)] public float legReleaseImpulse=.35f;
    public SkinnedMeshRenderer legRenderer;
    StockingLegResponse legResponse;
    StockingLegClearance legClearance;
    StockingLegResponse.Topology legTopology;
    Vector3 legOffset,legVelocity,grabLocal;
    int grabTriangle;
    Vector3 grabBarycentric, pinnedWorldPoint;
    float[] legInfluence;
    float tissueResponse=1;
    float legRegionBlend=1;
    float pullLimitScale=1;
    float pinchRadius;
    float pullWeightGradient;
    bool deformationCached;
    Vector3 lastDeformOffset,lastDeformLegWorld,lastGrabShake;
    float lastGatherScale;
    public int SurfaceVersion {get;private set;}
    public bool IsDragging {get;private set;}
    public bool IsPinned {get;private set;}
    // The temporary leg mesh is still owned by this pull until the rebound finishes.
    internal bool IsRebounding => active != null && !IsDragging && !IsPinned;
    public float CurrentPullDistance=>offset.magnitude;
    SkinnedMeshRenderer skin;
    Bounds originalBounds,expandedBounds,pinnedBounds;
    Mesh source,working,baked;
    Material[] originalMaterials,previewMaterials;
    internal void GetAppearanceMaterials(List<Material> materials)
    {
        materials.Clear();
        if (skin && previewMaterials != null)
            skin.GetSharedMaterials(materials);
    }
    const int PullOpticalUvChannel = 3;
    const float PullOpticalUvMarker = -8f;
    Vector2[] pullOpticalUv;
    Vector3[] restGeometryNormals;
    StockingPullPearlEdges pearlEdges;
    Func<int,Vector3> pearlWorldPosition;
    Vector3[] rest,vertices,restNormals;
    Matrix4x4[] bind,boneMatrices,activeMatrices,activeInverses;
    int[] matrixVersions,inverseVersions;
    Vector3[] worldRestNormals;
    int boneVersion=1;
    Matrix4x4 cachedRootMatrix;
    bool cacheBones;
    Transform[] bones;
    byte[] boneCounts;
    BoneWeight1[] boneWeights;
    int[] weightOffsets;
    List<int>[] neighbors;
    int[] surfaceTriangles;
    readonly List<Vector3> pickPositions=new List<Vector3>();
    float[] influence;
    float[] distanceField;
    readonly StockingDistanceQueue distanceQueue=new StockingDistanceQueue();
    readonly List<int> selectedVertices=new List<int>();
    int[] active;
    int anchor;
    Vector3 normalLocal,offset,velocity,target;
    int lastSimulationFrame=-1;
    readonly List<Vector3> collisionNormals=new List<Vector3>();
    readonly List<Vector3> pullNormals=new List<Vector3>();
    int[] normalWeld;
    Vector3[] normalSums;
    readonly List<int> weldedNormalVertices=new List<int>();
    readonly List<RaycastResult> uiHits=new List<RaycastResult>();
    public int PullVersion {get;private set;}

    // Used by the Magica bridge before its jobs read collider transforms.
    public void SimulateForCurrentFrame()
    {
        if(lastSimulationFrame==Time.frameCount)return;
        lastSimulationFrame=Time.frameCount;
        Simulate(Time.deltaTime);
    }
    static readonly Unity.Profiling.ProfilerMarker StockingCollisionSurfaceMarker = new Unity.Profiling.ProfilerMarker("Stocking.CollisionSurface");
    public bool CopyCollisionSurface(List<Vector3> positions,List<Vector3> normals)
    {
        using var perfScope = StockingCollisionSurfaceMarker.Auto();
        positions.Clear();normals.Clear();
        if(!enabled || !working || active==null)return false;
        working.GetNormals(collisionNormals);
        foreach(int v in active)
        {
            if(influence[v]<.015f)continue;
            var m=activeMatrices[v];
            positions.Add(m.MultiplyPoint3x4(vertices[v]));
            normals.Add(activeInverses[v].transpose.MultiplyVector(collisionNormals[v]).normalized);
        }
        return positions.Count>0;
    }


    [Header("手势与接触")]
    [SerializeField, HideInInspector]
    float handFrontCoverage = .5f;
    [SerializeField, HideInInspector] float handContactDitherWidth = .004f;
    static readonly int HandFrontCoverageId = Shader.PropertyToID("_CartoonHandFrontCoverage");
    static readonly int HandWristFadeRatioId = Shader.PropertyToID("_CartoonHandWristFadeRatio");
    static readonly int HandContactWidthId = Shader.PropertyToID("_CartoonHandContactWidth");
    Vector4 handContactPlane;
    Vector4 handContactPoint;
    Vector3 handLegPointLocal, handLegNormalLocal;

    void SampleHandLegSurface(Vector3 hit, Vector3 outward, Matrix4x4 inverseAnchor)
    {
        handLegNormalLocal = Vector3.zero;
        if (!pinchHand || !legRenderer || !legRenderer.sharedMesh) return;
        var mesh = new Mesh();
        try
        {
            legRenderer.BakeMesh(mesh);
            var points = mesh.vertices;
            var triangles = mesh.triangles;
            var frame = legRenderer.transform;
            var ray = new Ray(hit + outward * .02f, -outward);
            float nearest = .055f;
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector3 a = frame.TransformPoint(points[triangles[i]]);
                Vector3 ab = frame.TransformPoint(points[triangles[i + 1]]) - a;
                Vector3 ac = frame.TransformPoint(points[triangles[i + 2]]) - a;
                Vector3 p = Vector3.Cross(ray.direction, ac);
                float det = Vector3.Dot(ab, p);
                if (Mathf.Abs(det) < 1e-10f) continue;
                Vector3 fromA = ray.origin - a;
                float u = Vector3.Dot(fromA, p) / det;
                if (u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(fromA, ab);
                float v = Vector3.Dot(ray.direction, q) / det;
                float distance = Vector3.Dot(ac, q) / det;
                if (v < 0f || u + v > 1f || distance < 0f || distance >= nearest) continue;
                Vector3 normal = Vector3.Cross(ab, ac).normalized;
                if (Vector3.Dot(normal, outward) <= 0f) continue;
                nearest = distance;
                handLegPointLocal = inverseAnchor.MultiplyPoint3x4(ray.GetPoint(distance));
                handLegNormalLocal = inverseAnchor.transpose.MultiplyVector(normal).normalized;
            }
        }
        finally { Destroy(mesh); }
    }
    Transform pinchHand, thumbTip, indexTip;
    readonly Transform[] tuckedFingerTips = new Transform[3];
    Transform handWrist;
    Renderer[] handRenderers;
    MaterialPropertyBlock handFadeBlock;
    float handVisibility;
    bool cursorHiddenByHand;
    bool cursorVisibilityBeforeHand;

    void SetHandCursorHidden(bool hidden)
    {
        if (hidden == cursorHiddenByHand) return;
        if (hidden) cursorVisibilityBeforeHand = Cursor.visible;
        Cursor.visible = hidden ? false : cursorVisibilityBeforeHand;
        cursorHiddenByHand = hidden;
    }
    bool handPoseReady;
    Vector3 handStartPosition;
    Quaternion handStartRotation;
    Vector3 wristBindPosition;
    bool handWasVisible;
    readonly Dictionary<Transform, Quaternion> handRestRotations = new Dictionary<Transform, Quaternion>();
    readonly Dictionary<Transform, Quaternion> handReleaseTargets = new Dictionary<Transform, Quaternion>();
    readonly Dictionary<Transform, Quaternion> handReleaseRotations = new Dictionary<Transform, Quaternion>();
    readonly Dictionary<Transform, Vector3> handRestPositions = new Dictionary<Transform, Vector3>();
    readonly Dictionary<Transform, Vector3> handReleasePositions = new Dictionary<Transform, Vector3>();
    readonly Dictionary<Transform, Vector3> handReleasePositionTargets = new Dictionary<Transform, Vector3>();
    float handReleaseTime;

    [SerializeField, Tooltip("在 Play Mode 调整手部骨骼后勾选，停止播放时保存抓取姿势。")]
    bool saveHandPoseOnExit;
    [SerializeField, Tooltip("锁定抓取后，将骨骼调成张手姿势。勾选后停止播放以保存松手姿势。")]
    bool saveReleasePoseOnExit;
    [SerializeField, Min(.01f)]
    float handOpenDuration = .065f;
    HandPose customReleasePose;
    Transform[] handPoseBones;

    [Serializable]
    sealed class HandPose
    {
        public string[] paths;
        public Quaternion[] rotations;
        public Vector3[] positions;
    }

    HandPose customHandPose;

    string HandBonePath(Transform bone)
    {
        string path = bone.name;
        while (bone.parent && bone.parent != pinchHand)
        {
            bone = bone.parent;
            path = bone.name + "/" + path;
        }
        return path;
    }

#if UNITY_EDITOR
    string HandPoseKey => Application.dataPath + "|" + gameObject.scene.path + "|CartoonHand.GripPose";

    [UnityEditor.InitializeOnLoadMethod]
    static void RegisterHandPoseSave()
    {
        UnityEditor.EditorApplication.playModeStateChanged -= SaveHandPoses;
        UnityEditor.EditorApplication.playModeStateChanged += SaveHandPoses;
    }

    static void SaveHandPoses(UnityEditor.PlayModeStateChange state)
    {
        if (state != UnityEditor.PlayModeStateChange.ExitingPlayMode) return;
        foreach (var pull in FindObjectsByType<StockingMousePull>(FindObjectsInactive.Include))
        {
            if ((!pull.saveHandPoseOnExit && !pull.saveReleasePoseOnExit) || pull.handPoseBones == null) continue;
            var pose = new HandPose
            {
                paths = new string[pull.handPoseBones.Length],
                rotations = new Quaternion[pull.handPoseBones.Length],
                positions = new Vector3[pull.handPoseBones.Length]
            };
            for (int i = 0; i < pull.handPoseBones.Length; i++)
            {
                var bone = pull.handPoseBones[i];
                if (!bone) continue;
                pose.paths[i] = pull.HandBonePath(bone);
                pose.rotations[i] = bone.localRotation;
                if (IsHandPositionBone(bone)) pose.positions[i] = bone.localPosition;
            }
            if (pull.saveHandPoseOnExit)
                UnityEditor.EditorPrefs.SetString(pull.HandPoseKey, JsonUtility.ToJson(pose));
            if (pull.saveReleasePoseOnExit)
                UnityEditor.EditorPrefs.SetString(pull.HandPoseKey + ".Release", JsonUtility.ToJson(pose));
        }
    }
#endif

    static bool IsHandPositionBone(Transform bone)
    {
        return bone.name == "wrist" || (bone.name == "hand" && bone.parent && bone.parent.name == "wrist");
    }

    static bool HasHandPosition(HandPose pose, int index, Transform bone)
    {
        return pose.positions != null && index < pose.positions.Length && IsHandPositionBone(bone);
    }

    void RestoreHandPositions()
    {
        foreach (var entry in handRestPositions)
            if (entry.Key) entry.Key.localPosition = entry.Value;
        handRestPositions.Clear();
        handReleasePositions.Clear();
        handReleasePositionTargets.Clear();
    }

    bool ApplyCustomHandPose()
    {
        if (handPoseBones == null || customHandPose?.paths == null || customHandPose.rotations == null ||
            customHandPose.paths.Length != customHandPose.rotations.Length) return false;

        foreach (var bone in handPoseBones)
        {
            int index = Array.IndexOf(customHandPose.paths, HandBonePath(bone));
            if (index < 0) return false;
        }
        foreach (var bone in handPoseBones)
        {
            handRestRotations[bone] = bone.localRotation;
            int index = Array.IndexOf(customHandPose.paths, HandBonePath(bone));
            bone.localRotation = customHandPose.rotations[index];
            if (HasHandPosition(customHandPose, index, bone))
            {
                handRestPositions[bone] = bone.localPosition;
                bone.localPosition = customHandPose.positions[index];
            }
        }
        return handPoseBones.Length > 0;
    }

    void InitializePinchHand()
    {
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            if (root.name != "CartoonHand" || root == gameObject) continue;
            Array.Clear(tuckedFingerTips, 0, tuckedFingerTips.Length);
            foreach (var joint in root.GetComponentsInChildren<Transform>(true))
            {
                if (joint.name == "wrist") handWrist = joint;
                if (joint.name == "thumb2_end") thumbTip = joint;
                if (joint.name == "index2_end") indexTip = joint;
                if (joint.name == "mid2_end") tuckedFingerTips[0] = joint;
                if (joint.name == "ring2_end") tuckedFingerTips[1] = joint;
                if (joint.name == "little2_end") tuckedFingerTips[2] = joint;
            }
            if (!thumbTip || !indexTip)
            {
                thumbTip = indexTip = null;
                continue;
            }

            pinchHand = root.transform;
            var rig = pinchHand.Find("CartoonHand_Rig") ?? handWrist;
            handPoseBones = rig ? rig.GetComponentsInChildren<Transform>(true) : null;
#if UNITY_EDITOR
            string savedPose = UnityEditor.EditorPrefs.GetString(HandPoseKey);
            customHandPose = handPoseBones != null && !string.IsNullOrEmpty(savedPose)
                ? JsonUtility.FromJson<HandPose>(savedPose) : null;
            string releasePose = UnityEditor.EditorPrefs.GetString(HandPoseKey + ".Release");
            customReleasePose = string.IsNullOrEmpty(releasePose) ? null : JsonUtility.FromJson<HandPose>(releasePose);
#endif
            handRenderers = root.GetComponentsInChildren<Renderer>(true);
            handFadeBlock ??= new MaterialPropertyBlock();
            handVisibility = 0f;
            handStartPosition = pinchHand.position;
            handStartRotation = pinchHand.rotation;
            if (handWrist) wristBindPosition = handWrist.localPosition;
            handWasVisible = root.activeSelf;
            root.SetActive(false);
            break;
        }
    }

    Vector3 GetTearShake(Vector3 pullDirection, out float wristShake)
    {
        wristShake = 0f;
        if (!IsDragging || IsPinned || tearHoldStarted < 0 || pullDirection.sqrMagnitude <= 0f)
            return Vector3.zero;

        float elapsed = (float)(Time.timeAsDouble - tearHoldStarted);
        float progress = elapsed / Mathf.Max(.01f, tearHoldSeconds);
        float tremble = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, .9f, progress));
        float recoil = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.72f, 1f, progress));
        Vector3 reference = Mathf.Abs(pullDirection.y) < .95f ? Vector3.up : Vector3.forward;
        Vector3 sideways = Vector3.Cross(pullDirection, reference).normalized;
        Vector3 across = Vector3.Cross(sideways, pullDirection);
        float phase = elapsed * 2f * Mathf.PI;
        wristShake = recoil * (7f * Mathf.Sin(phase * 9f) + 3f * Mathf.Sin(phase * 13f));
        return pullDirection * (.003f * recoil)
            + (sideways * Mathf.Sin(phase * 11f) + across * .65f * Mathf.Sin(phase * 7f)) * (.0018f * tremble);
    }

    void UpdatePinchHand(Vector3 clothPoint, Vector3 pullDirection, Vector3 surfaceNormal, float wristShake)
    {
        if (!pinchHand || !IsDragging) return;
        if (handReleaseRotations.Count > 0)
        {
            foreach (var entry in handRestRotations)
                if (entry.Key) entry.Key.localRotation = entry.Value;
            RestoreHandPositions();
            handRestRotations.Clear();
            handReleaseRotations.Clear();
            handReleaseTargets.Clear();
            handPoseReady = false;
        }
        if (!handPoseReady)
        {
            handPoseReady = true;
            if (!ApplyCustomHandPose())
            {
                Vector3 openIndex = indexTip.position;
                Vector3 midpoint = Vector3.Lerp(thumbTip.position, openIndex, .7f);
                Vector3 halfGap = (indexTip.position - thumbTip.position).normalized * .0005f;
                for (int iteration = 0; iteration < 12; iteration++)
                {
                    BendPinchFinger(thumbTip, midpoint - halfGap, 85f);
                    BendPinchFinger(indexTip, midpoint + halfGap, 35f);
                }
                TuckFreeFingers(indexTip.position - openIndex);
            }
        }
        Vector3 pinchPoint = (thumbTip.position + indexTip.position) * .5f;
        Vector3 wrist = handWrist ? handWrist.position : pinchHand.position;
        Vector3 wristAxis = Quaternion.Inverse(pinchHand.rotation) * (wrist - pinchPoint);
        if (wristAxis.sqrMagnitude > 1e-8f && surfaceNormal.sqrMagnitude > 1e-8f)
        {
            Vector3 restAxis = handStartRotation * wristAxis;
            pinchHand.rotation = Quaternion.FromToRotation(restAxis, surfaceNormal) * handStartRotation;
            pinchHand.rotation = Quaternion.AngleAxis(wristShake, pullDirection) * pinchHand.rotation;
        }
        // Keep the authored wrist translation visible after aligning the fingertips.
        if (handWrist && handWrist.parent)
            clothPoint += handWrist.parent.TransformVector(handWrist.localPosition - wristBindPosition);
        pinchHand.position += clothPoint - (thumbTip.position + indexTip.position) * .5f;
    }

    void TuckFreeFingers(Vector3 closingDirection)
    {
        Transform littleTip = tuckedFingerTips[2];
        if (!littleTip) return;

        Vector3 littleBase = littleTip.parent.parent.parent.position;
        Vector3 indexBase = indexTip.parent.parent.parent.position;
        Vector3 palmAcross = littleBase - indexBase;
        Vector3 palmInward = Vector3.Cross(littleTip.position - littleBase, palmAcross).normalized;
        if (palmInward.sqrMagnitude < 1e-8f) return;
        if (Vector3.Dot(palmInward, closingDirection) < 0f) palmInward = -palmInward;

        foreach (var tip in tuckedFingerTips)
        {
            if (!tip) continue;
            Transform joint = tip.parent;
            for (int segment = 0; segment < 3 && joint && joint != pinchHand && joint.name != "wrist"; segment++, joint = joint.parent)
            {
                handRestRotations[joint] = joint.localRotation;
                Transform next = segment == 0 ? tip : segment == 1 ? tip.parent : tip.parent.parent;
                Vector3 axis = Vector3.Cross(next.position - joint.position, palmInward).normalized;
                if (axis.sqrMagnitude < 1e-8f) continue;
                float bend = segment == 1 ? 75f : 55f;
                joint.rotation = Quaternion.AngleAxis(bend, axis) * joint.rotation;
            }
        }
    }

    void BendPinchFinger(Transform tip, Vector3 targetPoint, float maxJointBend)
    {
        Transform joint = tip.parent;
        for (int segment = 0; segment < 3 && joint && joint != pinchHand && joint.name != "wrist"; segment++, joint = joint.parent)
        {
            if (!handRestRotations.ContainsKey(joint)) handRestRotations.Add(joint, joint.localRotation);
            Vector3 tipOffset = tip.position - joint.position;
            Vector3 targetOffset = targetPoint - joint.position;
            if (tipOffset.sqrMagnitude < 1e-12f || targetOffset.sqrMagnitude < 1e-12f) continue;
            Quaternion rotation = Quaternion.FromToRotation(tipOffset, targetOffset);
            joint.rotation = Quaternion.RotateTowards(Quaternion.identity, rotation, 12f) * joint.rotation;
            joint.localRotation = Quaternion.RotateTowards(handRestRotations[joint], joint.localRotation, maxJointBend);
        }
    }

    void UpdateHandFade()
    {
        if (!pinchHand)
        {
            SetHandCursorHidden(false);
            return;
        }
        if (!IsDragging && handPoseReady && handRestRotations.Count > 0)
        {
            if (handReleaseRotations.Count == 0)
            {
                handReleaseTime = 0f;
                if (customReleasePose?.paths != null && customReleasePose.rotations != null)
                {
                    for (int i = 0; i < Mathf.Min(customReleasePose.paths.Length, customReleasePose.rotations.Length); i++)
                    {
                        var bone = pinchHand.Find(customReleasePose.paths[i]);
                        if (!bone) continue;
                        if (!handRestRotations.ContainsKey(bone)) handRestRotations.Add(bone, bone.localRotation);
                        handReleaseTargets[bone] = customReleasePose.rotations[i];
                        if (HasHandPosition(customReleasePose, i, bone))
                        {
                            if (!handRestPositions.ContainsKey(bone)) handRestPositions.Add(bone, bone.localPosition);
                            handReleasePositionTargets[bone] = customReleasePose.positions[i];
                        }
                    }
                }
                foreach (var entry in handRestRotations)
                    if (entry.Key) handReleaseRotations.Add(entry.Key, entry.Key.localRotation);
                foreach (var entry in handRestPositions)
                    if (entry.Key) handReleasePositions.Add(entry.Key, entry.Key.localPosition);
            }

            handReleaseTime += Time.unscaledDeltaTime;
            float progress = Mathf.Clamp01(handReleaseTime / Mathf.Max(.01f, handOpenDuration));
            float opening = 1f - (1f - progress) * (1f - progress);
            foreach (var entry in handReleasePositions)
                if (entry.Key)
                    entry.Key.localPosition = Vector3.Lerp(entry.Value,
                        handReleasePositionTargets.TryGetValue(entry.Key, out var position) ? position : handRestPositions[entry.Key], opening);
            foreach (var entry in handReleaseRotations)
                if (entry.Key)
                    entry.Key.localRotation = Quaternion.Slerp(entry.Value, handReleaseTargets.TryGetValue(entry.Key, out var rotation) ? rotation : handRestRotations[entry.Key], opening);
        }
        bool isOpening = !IsDragging && handReleaseRotations.Count > 0;
        float targetVisibility = handPoseReady && IsDragging ? 1f : 0f;
        handVisibility = Mathf.MoveTowards(handVisibility, targetVisibility, Time.unscaledDeltaTime / (isOpening ? Mathf.Max(.025f, handOpenDuration * .85f) : .14f));
        if (handVisibility <= 0f)
        {
            SetHandCursorHidden(false);
            if (handPoseReady && !IsDragging) HidePinchHand();
            return;
        }

        Vector3 wrist = handWrist ? handWrist.position : pinchHand.position;
        Vector3 wristToTips = (thumbTip.position + indexTip.position) * .5f - wrist;
        Vector3 forward = wristToTips.normalized;
        float front = 0f;
        Camera camera = CameraForInput();
        if (camera)
        {
            Vector3 toCamera = camera.orthographic ? -camera.transform.forward
                : (camera.transform.position - wrist).normalized;
            float facing = Vector3.Dot(-forward, toCamera);
            front = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, .9f, facing));
        }
        foreach (var renderer in handRenderers)
        {
            if (!renderer) continue;
            var material = renderer.sharedMaterial;
            float frontCoverage = material && material.HasProperty(HandFrontCoverageId)
                ? material.GetFloat(HandFrontCoverageId) : handFrontCoverage;
            float wristFadeRatio = material && material.HasProperty(HandWristFadeRatioId)
                ? material.GetFloat(HandWristFadeRatioId) : .25f;
            var contactPlane = handContactPlane;
            if (contactPlane.w > 0f)
                contactPlane.w = material && material.HasProperty(HandContactWidthId)
                    ? material.GetFloat(HandContactWidthId) : handContactDitherWidth;
            renderer.GetPropertyBlock(handFadeBlock);
            handFadeBlock.SetVector("_CartoonHandWrist", new Vector4(wrist.x, wrist.y, wrist.z, Mathf.Max(.001f, wristToTips.magnitude * wristFadeRatio)));
            handFadeBlock.SetVector("_CartoonHandForward", forward);
            handFadeBlock.SetVector("_CartoonHandContactPlane", contactPlane);
            handFadeBlock.SetVector("_CartoonHandContactPoint", handContactPoint);
            handFadeBlock.SetFloat("_CartoonHandVisibility", handVisibility * Mathf.Lerp(1f, frontCoverage, front));
            renderer.SetPropertyBlock(handFadeBlock);
        }
        if (!pinchHand.gameObject.activeSelf) pinchHand.gameObject.SetActive(true);
        SetHandCursorHidden(!IsPinned && Application.isFocused && pinchHand.gameObject.activeInHierarchy);
    }

    void HidePinchHand()
    {
        if (!pinchHand) return;
        handPoseReady = false;
        pinchHand.gameObject.SetActive(false);
        foreach (var entry in handRestRotations)
            if (entry.Key) entry.Key.localRotation = entry.Value;
        RestoreHandPositions();
        handRestRotations.Clear();
        handReleaseRotations.Clear();
        handReleaseTargets.Clear();
    }

    void OnEnable()
    {
        deformationCached=false;SurfaceVersion++;
        lastSimulationFrame=-1;offset=velocity=target=legOffset=legVelocity=Vector3.zero;
        skin=GetComponent<SkinnedMeshRenderer>();source=skin.sharedMesh;
        if(!source || !source.isReadable){Debug.LogError("丝袜拉拽需要可读的独立 SkinnedMeshRenderer。",this);enabled=false;return;}
        if (Application.isPlaying) InitializePinchHand();
        working=Instantiate(source);working.name=source.name+"_MousePull";working.MarkDynamic();
        rest=working.vertices;restNormals=working.normals;vertices=(Vector3[])rest.Clone();bind=working.bindposes;bones=skin.bones;
        boneMatrices=new Matrix4x4[bones.Length];activeMatrices=new Matrix4x4[rest.Length];activeInverses=new Matrix4x4[rest.Length];
        matrixVersions=new int[rest.Length];inverseVersions=new int[rest.Length];worldRestNormals=new Vector3[rest.Length];boneVersion=1;
        using(var counts=working.GetBonesPerVertex()) boneCounts=counts.ToArray();
        using(var weights=working.GetAllBoneWeights()) boneWeights=weights.ToArray();
        weightOffsets=new int[rest.Length];int start=0;
        for(int i=0;i<rest.Length;i++){weightOffsets[i]=start;start+=boneCounts[i];}
        surfaceTriangles=working.triangles;pickPositions.Capacity=Mathf.Max(pickPositions.Capacity,rest.Length);
        BuildNeighbors();
        restGeometryNormals = null;
        if (restNormals.Length == rest.Length)
        {
            RecalculatePullNormals();
            restGeometryNormals = working.normals;
            working.normals = restNormals;
        }
        baked=new Mesh();skin.sharedMesh=working;
        distanceField=new float[rest.Length];influence=new float[rest.Length];legInfluence=new float[rest.Length];
        originalBounds=skin.localBounds;expandedBounds=originalBounds;
        var inverseTransform=transform.worldToLocalMatrix;
        float padding=Mathf.Max(0,maximumPull)+Mathf.Max(0,maximumLegOffset);
        expandedBounds.Expand(new Vector3(((Vector3)inverseTransform.GetRow(0)).magnitude,
            ((Vector3)inverseTransform.GetRow(1)).magnitude,((Vector3)inverseTransform.GetRow(2)).magnitude)*padding*2);
        skin.localBounds=expandedBounds;
        if(!legRenderer && transform.parent)
            foreach(var candidate in transform.parent.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if(candidate.name=="Leg"){legRenderer=candidate;break;}
        originalMaterials=skin.sharedMaterials;
        pullOpticalUv = null;
        if (enableStretchTransparency && restNormals.Length == rest.Length
            && !working.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord3))
        {
            pullOpticalUv = new Vector2[rest.Length];
            Array.Fill(pullOpticalUv, new Vector2(0f, PullOpticalUvMarker));
            working.SetUVs(PullOpticalUvChannel, pullOpticalUv);
        }
        pearlEdges=new StockingPullPearlEdges(working,skin,originalMaterials);
        pearlWorldPosition=v=>SkinMatrix(v).MultiplyPoint3x4(vertices[v]);
        if(enableStretchTransparency || enableTearing)
        {
            previewMaterials=new Material[originalMaterials.Length];
            for(int i=0;i<previewMaterials.Length;i++)
            {
                if(!originalMaterials[i])continue;
                var material=previewMaterials[i]=Instantiate(originalMaterials[i]);
                if(!enableStretchTransparency || !material.HasProperty("_MODE"))continue;
                foreach(var mode in new[]{"BOTH","SQUASH","STRETCH","OFF"})material.DisableKeyword("_MODE_"+mode);
                material.SetFloat("_MODE",2);material.EnableKeyword("_MODE_STRETCH");
            }
            skin.sharedMaterials=previewMaterials;
        }
        if (enableTearing)
        {
            appliedTearEdgeLayers = new Vector4(-1f, -1f, -1f, -1f);
            BindSplitTearMasks();
            UpdateTearEdgeLayers();
        }
    }
    void BuildNeighbors()
    {
        neighbors=new List<int>[rest.Length];for(int i=0;i<rest.Length;i++)neighbors[i]=new List<int>();
        var triangles=surfaceTriangles;
        for(int t=0;t<triangles.Length;t+=3)for(int j=0;j<3;j++)
        {int a=triangles[t+j],b=triangles[t+(j+1)%3];if(!neighbors[a].Contains(b))neighbors[a].Add(b);if(!neighbors[b].Contains(a))neighbors[b].Add(a);}
        var seam=new Dictionary<Vector3,int>();
        normalWeld=new int[rest.Length];normalSums=new Vector3[rest.Length];
        for(int i=0;i<rest.Length;i++)
        {
            normalWeld[i]=i;
            if(seam.TryGetValue(rest[i],out int other))
            {
                neighbors[i].Add(other);neighbors[other].Add(i);
                if(restNormals.Length==rest.Length && Vector3.Dot(restNormals[i],restNormals[other])>.99f)normalWeld[i]=other;
            }
            else seam[rest[i]]=i;
        }
        weldedNormalVertices.Clear();var weldCounts=new int[rest.Length];
        for(int i=0;i<rest.Length;i++)weldCounts[normalWeld[i]]++;
        for(int i=0;i<rest.Length;i++)if(weldCounts[normalWeld[i]]>1)weldedNormalVertices.Add(i);
    }
    static readonly Unity.Profiling.ProfilerMarker StockingNormalsMarker = new Unity.Profiling.ProfilerMarker("Stocking.Normals");
    void RecalculatePullNormals()
    {
        using var perfScope = StockingNormalsMarker.Auto();
        working.RecalculateNormals();
        if (weldedNormalVertices.Count == 0 && restGeometryNormals == null) return;
        working.GetNormals(pullNormals);
        foreach(int i in weldedNormalVertices)normalSums[normalWeld[i]]=Vector3.zero;
        foreach(int i in weldedNormalVertices)normalSums[normalWeld[i]]+=pullNormals[i];
        foreach(int i in weldedNormalVertices)pullNormals[i]=normalSums[normalWeld[i]].normalized;

        if (restGeometryNormals != null)
        {
            // Apply the geometric change to the imported shading normal.
            // This retains the rest-pose shading outside the deformed patch.
            for (int i = 0; i < pullNormals.Count; i++)
            {
                Vector3 before = restGeometryNormals[i];
                Vector3 after = pullNormals[i];
                if ((before - after).sqrMagnitude < 1e-10f
                    || before.sqrMagnitude < 1e-8f || after.sqrMagnitude < 1e-8f)
                    pullNormals[i] = restNormals[i];
                else
                    pullNormals[i] = Quaternion.FromToRotation(before, after) * restNormals[i];
            }
        }
        working.SetNormals(pullNormals);
    }
    Matrix4x4 SkinMatrix(int v)
    {
        if(cacheBones && matrixVersions[v]==boneVersion)return activeMatrices[v];
        var result=new Matrix4x4();
        for(int j=0;j<boneCounts[v];j++)
        {
            var w=boneWeights[weightOffsets[v]+j];
            if(w.boneIndex>=bones.Length || w.boneIndex>=bind.Length || !bones[w.boneIndex])continue;
            var m=cacheBones ? boneMatrices[w.boneIndex] : bones[w.boneIndex].localToWorldMatrix*bind[w.boneIndex];
            for(int k=0;k<16;k++)result[k]+=m[k]*w.weight;
        }
        if(boneCounts[v]==0)result=transform.localToWorldMatrix;
        if(cacheBones){activeMatrices[v]=result;matrixVersions[v]=boneVersion;}
        return result;
    }
    Camera CameraForInput()=>interactionCamera ? interactionCamera : Camera.main;
    static readonly Unity.Profiling.ProfilerMarker StockingBeginPullMarker = new Unity.Profiling.ProfilerMarker("Stocking.BeginPull");
    public bool BeginPull(Ray ray,Camera camera)
    {
        using var perfScope = StockingBeginPullMarker.Auto();
        if(!working || active!=null)return false;
        skin.BakeMesh(baked,true);baked.GetVertices(pickPositions);var world=pickPositions;
        for(int i=0;i<world.Count;i++)world[i]=transform.TransformPoint(world[i]);
        var tri=surfaceTriangles;float closest=float.PositiveInfinity;int hitTriangle=-1;Vector3 hit=default;
        for(int t=0;t<tri.Length;t+=3)
        {
            var a=world[tri[t]];var ab=world[tri[t+1]]-a;var ac=world[tri[t+2]]-a;
            var p=Vector3.Cross(ray.direction,ac);float det=Vector3.Dot(ab,p);if(Mathf.Abs(det)<1e-10f)continue;
            var d=ray.origin-a;float u=Vector3.Dot(d,p)/det;if(u<0||u>1)continue;
            var q=Vector3.Cross(d,ab);float v=Vector3.Dot(ray.direction,q)/det;if(v<0||u+v>1)continue;
            float distance=Vector3.Dot(ac,q)/det;if(distance<=0||distance>=closest)continue;
            closest=distance;hitTriangle=t;hit=ray.GetPoint(distance);
            grabBarycentric=new Vector3(1-u-v,u,v);
        }
        if(hitTriangle<0)return false;
        if (tearCount > 0 && IsTornAt(hitTriangle, grabBarycentric))
            return false;
        grabTriangle=hitTriangle;
        var n=Vector3.Cross(world[tri[hitTriangle+1]]-world[tri[hitTriangle]],world[tri[hitTriangle+2]]-world[tri[hitTriangle]]).normalized;
        if(Vector3.Dot(n,ray.direction)>0)n=-n;
        anchor=tri[hitTriangle];for(int j=1;j<3;j++)if((world[tri[hitTriangle+j]]-hit).sqrMagnitude<(world[anchor]-hit).sqrMagnitude)anchor=tri[hitTriangle+j];
        var matrix=SkinMatrix(anchor);if(Mathf.Abs(matrix.determinant)<1e-10f)return false;
        normalLocal=matrix.inverse.MultiplyVector(n).normalized;grabLocal=matrix.inverse.MultiplyPoint3x4(hit);
        SampleHandLegSurface(hit, n, matrix.inverse);
        legRegionBlend=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.14f,.22f,rest[anchor].y));
        tissueResponse=Mathf.Lerp(footFollowRatio,1,legRegionBlend);
        pullLimitScale=Mathf.Lerp(toePullRatio,1,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.04f,.14f,rest[anchor].y)));
        // A short toe pull needs a correspondingly narrow tent, not the leg's broad dome.
        pinchRadius=Mathf.Lerp(Mathf.Min(influenceRadius,maximumPull*pullLimitScale*1.25f),influenceRadius,legRegionBlend);
        for(int i=0;i<world.Count;i++)distanceField[i]=float.PositiveInfinity;
        distanceQueue.Clear();
        for(int j=0;j<3;j++){int i=tri[hitTriangle+j];distanceField[i]=Vector3.Distance(hit,world[i]);distanceQueue.Push(distanceField[i],i);}
        while(distanceQueue.TryPop(out float distance,out int vertex))
        {
            if(distance!=distanceField[vertex])continue;
            if(distance>Mathf.Max(influenceRadius,legResponseRadius))break;
            foreach(int next in neighbors[vertex])
            {float d=distance+Vector3.Distance(world[vertex],world[next]);if(d>=distanceField[next]||d>Mathf.Max(influenceRadius,legResponseRadius))continue;distanceField[next]=d;distanceQueue.Push(d,next);}
        }
        Array.Clear(influence,0,influence.Length);Array.Clear(legInfluence,0,legInfluence.Length);selectedVertices.Clear();
        for(int i=0;i<rest.Length;i++)if(distanceField[i]<Mathf.Max(influenceRadius,legResponseRadius))
        {
            // A shortest edge path develops ridges where routes meet around the
            // curved instep. Use a smooth chord distance within the connected patch.
            float pullDistance=Mathf.Lerp(Vector3.Distance(hit,world[i]),distanceField[i],legRegionBlend);
            influence[i]=PinchWeight(pullDistance);
            float t=Mathf.Clamp01(1-distanceField[i]/legResponseRadius);legInfluence[i]=t*t*(3-2*t);selectedVertices.Add(i);
        }
        if(selectedVertices.Count==0)return false;
        active=selectedVertices.ToArray();
        pullWeightGradient = 0f;
        foreach (int v in active)
        {
            foreach (int neighbor in neighbors[v])
            {
                float length = Vector3.Distance(world[v], world[neighbor]);
                if (length > 0.0001f)
                    pullWeightGradient = Mathf.Max(pullWeightGradient,
                        Mathf.Abs(influence[v] - influence[neighbor]) / length);
            }
        }
        deformationCached=false;
        pearlEdges.Configure(influence);
        foreach(int v in active){activeMatrices[v]=SkinMatrix(v);activeInverses[v]=activeMatrices[v].inverse;}
        offset=velocity=target=Vector3.zero;IsDragging=true;PullVersion++;
        detailPullPointerOffset = Vector2.zero;
        rebaseDetailPull = false;
        legOffset=legVelocity=Vector3.zero;
        // Feet retain a subtle tissue response; the shape constraint is independent.
        legResponse?.Dispose();legResponse=null;
        if(legRenderer && legFollow*tissueResponse>0)
        {
            if(legRenderer.sharedMesh && legRenderer.sharedMesh.isReadable)
                legResponse=new StockingLegResponse(legRenderer,hit,legResponseRadius,ref legTopology);
            else Debug.LogWarning("腿部网格不可读，已跳过局部腿部回弹。",this);
        }
        return true;
    }
    float PinchWeight(float distance)
    {
        // A small rounded contact blends into a tapered membrane profile.
        // Unlike smoothstep, the whole centre is not a broad, flat dome.
        float radius=Mathf.Max(.001f,pinchRadius);
        float tip=Mathf.Clamp(pinchTipRadius,.001f,Mathf.Max(.001f,radius*Mathf.Lerp(.05f,.25f,legRegionBlend)));
        float roundedDistance=Mathf.Sqrt(distance*distance+tip*tip)-tip;
        float extent=Mathf.Sqrt(radius*radius+tip*tip)-tip;
        return Mathf.Pow(Mathf.Clamp01(1-roundedDistance/extent),Mathf.Clamp(pinchSharpness,1,3));
    }
    public void SetPullDistance(float distance)
    {
        if(!IsDragging || IsPinned)return;
        var matrix=SkinMatrix(anchor);var normal=matrix.MultiplyVector(normalLocal).normalized;
        float limit=Mathf.Min(maximumPull*pullLimitScale,influenceRadius*.8f);
        if(TryTear(distance,limit))return;
        target=matrix.inverse.MultiplyVector(normal*Mathf.Clamp(distance,0,limit));
    }
    public void SetPullVector(Vector3 worldDelta)
    {
        if(!IsDragging || IsPinned)return;
        var matrix=SkinMatrix(anchor);var normal=matrix.MultiplyVector(normalLocal).normalized;
        float inward=Vector3.Dot(worldDelta,normal);if(inward<0)worldDelta-=normal*inward;
        var tangent=Vector3.ProjectOnPlane(worldDelta,normal);
        float localLimit=maximumPull*pullLimitScale;
        float limit=Mathf.Min(localLimit,influenceRadius*1.25f);
        if(TryTear(worldDelta.magnitude,limit))return;
        float lateralTravel = tangent.magnitude;
        float lift = Mathf.Min(lateralTravel * .35f, localLimit * .4f);
        // Limit compression of the pull weights as a whole, rather than correcting individual faces.
        float compression = lateralTravel * pullWeightGradient;
        const float softStart = .55f;
        const float compressionLimit = .85f;
        if (compression > softStart)
        {
            float excess = compression - softStart;
            float headroom = compressionLimit - softStart;
            float limited = softStart + headroom * excess / (headroom + excess);
            tangent *= limited / compression;
        }
        float outwardTravel = Mathf.Max(0f, Vector3.Dot(worldDelta, normal));
        worldDelta = tangent + normal * (outwardTravel + lift);
        target=matrix.inverse.MultiplyVector(Vector3.ClampMagnitude(worldDelta,limit));
    }

    [Header("撕裂触发")]
    public bool enableTearing=true;
    [Tooltip("拉到撕裂阈值后，需要保持的秒数。")]
    [Min(.01f)] public float tearHoldSeconds=3f;
    [Tooltip("初始撕裂区域在丝袜网格 UV 中的宽度和高度。")]
    public Vector2 tearUvSize=new Vector2(.045f,.085f);
    [SerializeField, Range(0f, 4f), Tooltip("控制破洞处皮肤法线的光照对比。0 关闭此法线效果，1 为原强度。")]
    float tearSkinNormalStrength = 1.8f;
    [SerializeField, Range(0f, 4f), Tooltip("使用白丝预设时的破洞透肉法线强度。")]
    float whiteTearSkinNormalStrength = .47f;
    bool UseWhiteTearSkinNormal { get; set; }
    [SerializeField, Range(.5f, 3f), Tooltip("露肤边缘的法线过渡宽度倍率。1 为原宽度。")]
    float tearSkinNormalEdgeWidth = 1f;
    [SerializeField, Range(0f, .65f), Tooltip("实际顶点隆起上限，单位为毫米。设为 0 时只用法线表现圆鼓感。")]
    float tearSkinBulgeHeight = .35f;
    const int MaxTears = 16;
    const int MaxSavedRuns = 32;
    static readonly int TearDataId = Shader.PropertyToID("_StockingTearData");
    static readonly int RuntimeTearsId = Shader.PropertyToID("_StockingRuntimeTears");
    static readonly int RuntimeTearCountId = Shader.PropertyToID("_StockingRuntimeTearCount");
    static readonly int TearMaskId=Shader.PropertyToID("_StockingTearMask");
    int tearCount;
    readonly int[] pressureTriangles = new int[MaxTears];
    readonly Vector3[] pressureBarycentrics = new Vector3[MaxTears];
    readonly Vector4[] pressureTears = new Vector4[MaxTears];
    readonly int[] pressureLowerTriangles = new int[MaxTears];
    readonly Vector3[] pressureLowerBarycentrics = new Vector3[MaxTears];
    readonly Vector4[] pressureOrigins = new Vector4[MaxTears * 2];
    readonly Vector4[] pressureU = new Vector4[MaxTears * 2];
    readonly Vector4[] pressureV = new Vector4[MaxTears * 2];
    MaterialPropertyBlock pressureBlock;
    Texture pressureMask;
    [Tooltip("Opening alpha mask. Enable Read/Write for replacement textures.")]
    [SerializeField] Texture2D smallHoleTexture;
    [Tooltip("Opening alpha mask. Enable Read/Write for replacement textures.")]
    [SerializeField] Texture2D largeHoleTexture;
    [Tooltip("Opening alpha mask. Enable Read/Write for replacement textures.")]
    [SerializeField] Texture2D largestHoleTexture;
    [Tooltip("Run alpha mask. Enable Read/Write for grabbing the run to upgrade a tear.")]
    [SerializeField] Texture2D smallRunTexture;
    [SerializeField] Texture2D largeRunTexture;

    [SerializeField] Texture2D[] smallHoleVariants;
    [SerializeField] Texture2D[] largeHoleVariants;
    [SerializeField] Texture2D[] largestHoleVariants;
    [SerializeField] Texture2D[] smallRunVariants;
    [SerializeField] Texture2D[] largeRunVariants;

    readonly Texture2D[] tearHoleTextures = new Texture2D[MaxTears];
    readonly Texture2D[] tearRunTextures = new Texture2D[MaxTears];
    readonly float[] tearRunLengths = new float[MaxTears];
    static readonly int RunLengthId = Shader.PropertyToID("_StockingRunLength");
    Texture2D largeRun;
    Texture2D continuousRunDetail;

    static Texture2D ChooseTearTexture(Texture2D fallback, Texture2D[] variants, bool requireReadable)
    {
        Texture2D selected = fallback;
        int count = fallback ? 1 : 0;
        if (variants == null) return selected;
        foreach (var texture in variants)
        {
            if (!texture || texture == fallback || (requireReadable && !texture.isReadable)) continue;
            if (UnityEngine.Random.Range(0, ++count) == 0) selected = texture;
        }
        return selected;
    }

    Texture2D smallHole, largeHole, largestHole, smallRun;

    const int TearDistanceResolution = 128;
    Texture2DArray tearDistanceSlices;
    readonly Vector4[] tearDomeBounds = new Vector4[MaxTears];
    readonly Texture2D[] uploadedDistances = new Texture2D[MaxTears];
    readonly float[] tearDistanceWork = new float[TearDistanceResolution * TearDistanceResolution];
    readonly byte[] tearDistancePixels = new byte[TearDistanceResolution * TearDistanceResolution];

    void UploadTearDistances()
    {
        const int size = TearDistanceResolution;
        if (!tearDistanceSlices)
        {
            tearDistanceSlices = new Texture2DArray(size, size, MaxTears, TextureFormat.R8, true, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            Array.Clear(uploadedDistances, 0, uploadedDistances.Length);
        }

        bool changed = false;
        for (int slot = 0; slot < tearCount; slot++)
        {
            Texture2D mask = tearHoleTextures[slot];
            if (uploadedDistances[slot] == mask) continue;
            Vector2 minUV = Vector2.one, maxUV = Vector2.zero;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                bool inside = x > 0 && y > 0 && x < size - 1 && y < size - 1 &&
                    mask.GetPixelBilinear((x + .5f) / size, (y + .5f) / size).a >= .94f;
                tearDistanceWork[y * size + x] = inside ? size : 0f;
                if (inside)
                {
                    Vector2 uv = new Vector2((x + .5f) / size, (y + .5f) / size);
                    minUV = Vector2.Min(minUV, uv);
                    maxUV = Vector2.Max(maxUV, uv);
                }
            }

            Vector2 domeCenter = (minUV + maxUV) * .5f;
            Vector2 domeRadius = Vector2.Max((maxUV - minUV) * .65f, Vector2.one / size);
            tearDomeBounds[slot] = new Vector4(domeCenter.x, domeCenter.y, domeRadius.x, domeRadius.y);

            // Two chamfer passes approximate Euclidean distance to intact cloth.
            for (int pass = 0; pass < 2; pass++)
            {
                int stride = pass == 0 ? 1 : -1;
                for (int row = 1; row < size - 1; row++)
                for (int col = 1; col < size - 1; col++)
                {
                    int y = pass == 0 ? row : size - 1 - row;
                    int x = pass == 0 ? col : size - 1 - col;
                    int index = y * size + x;
                    int adjacentRow = index - stride * size;
                    float straight = Mathf.Min(tearDistanceWork[index - stride], tearDistanceWork[adjacentRow]) + 1f;
                    float diagonal = Mathf.Min(tearDistanceWork[adjacentRow - 1], tearDistanceWork[adjacentRow + 1]) + 1.4142f;
                    tearDistanceWork[index] = Mathf.Min(tearDistanceWork[index], Mathf.Min(straight, diagonal));
                }
            }

            for (int i = 0; i < tearDistancePixels.Length; i++)
                tearDistancePixels[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(tearDistanceWork[i] * 4f), 0, 255);
            tearDistanceSlices.SetPixelData(tearDistancePixels, 0, slot);
            uploadedDistances[slot] = mask;
            changed = true;
        }
        if (changed) tearDistanceSlices.Apply(true);
    }

    RenderTexture holeSlices, runSlices, highResolutionTearSlices;
    readonly Texture2D[] uploadedHoles = new Texture2D[MaxTears];
    readonly Texture2D[] uploadedRuns = new Texture2D[MaxTears];
    readonly Texture2D[] highResolutionTears = new Texture2D[MaxTears * 2];
    readonly Texture2D[] uploadedHighResolutionTears = new Texture2D[MaxTears * 2];
    readonly float[] highResolutionHoleSlots = new float[MaxTears];
    readonly float[] highResolutionRunSlots = new float[MaxTears];
    const string HighResolutionTearSlices = "_StockingHighResolutionTearSlices";
    const string HighResolutionHoleSlots = "_StockingHighResolutionHoleSlots";

    void UploadTearSlices(ref RenderTexture array, Texture2D[] uploaded, Texture2D[] selected,
        int count, int resolution = 1024, int capacity = MaxTears)
    {
        if (!array || !array.IsCreated() || array.volumeDepth < capacity)
        {
            if (array) DisposeCopy(array);
            array = new RenderTexture(resolution, resolution, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                dimension = UnityEngine.Rendering.TextureDimension.Tex2DArray,
                volumeDepth = capacity,
                useMipMap = true,
                autoGenerateMips = false
            };
            array.Create();
            Array.Clear(uploaded, 0, uploaded.Length);
        }

        RenderTexture staging = null;
        RenderTexture previousTarget = RenderTexture.active;
        try
        {
            for (int slot = 0; slot < count; slot++)
            {
                if (uploaded[slot] == selected[slot]) continue;
                if (!staging)
                    staging = RenderTexture.GetTemporary(array.width, array.height, 0, array.graphicsFormat);
                Graphics.Blit(selected[slot], staging);
                Graphics.CopyTexture(staging, 0, 0, array, slot, 0);
                uploaded[slot] = selected[slot];
            }
            if (staging) array.GenerateMips();
        }
        finally
        {
            RenderTexture.active = previousTarget;
            if (staging) RenderTexture.ReleaseTemporary(staging);
        }
    }

    void UploadHighResolutionTears()
    {
        Array.Clear(highResolutionHoleSlots, 0, highResolutionHoleSlots.Length);
        Array.Clear(highResolutionRunSlots, 0, highResolutionRunSlots.Length);
        int count = 0;
        for (int i = 0; i < tearCount; i++)
        {
            Texture2D mask = tearHoleTextures[i];
            if (pressureTears[i].w < 0f)
                highResolutionHoleSlots[i] = FindHighResolutionSlice(mask, ref count);
            highResolutionRunSlots[i] = FindHighResolutionSlice(tearRunTextures[i], ref count);
        }
        if (count > 0)
            UploadTearSlices(ref highResolutionTearSlices, uploadedHighResolutionTears, highResolutionTears, count, 2048, count);
    }

    int FindHighResolutionSlice(Texture2D texture, ref int count)
    {
        if (!texture || Mathf.Max(texture.width, texture.height) < 2048) return 0;
        int slice = Array.IndexOf(highResolutionTears, texture, 0, count);
        if (slice < 0)
        {
            slice = count++;
            highResolutionTears[slice] = texture;
        }
        return slice + 1;
    }

    [Header("洞口加深")]
    [SerializeField, Range(0f, 4f), Tooltip("破洞贴图 G 通道的加深倍率。1 为原始强度，大于 1 可加强灰阶区域。")]
    float tearInnerEdgeDarkness = .82f;
    [SerializeField, Range(0f, 1f), Tooltip("破洞贴图 R 通道的外缘渐暗强度。黑色无加深，白色最强。")]
    float tearOuterEdgeDarkness = .35f;
    [SerializeField, Range(2f, 6f), Tooltip("数值越大，越暗的 R 通道灰阶也会参与外缘加深。")]
    float tearOuterEdgeWidth = 4.5f;
    [SerializeField, Range(0f, 4f), Tooltip("抽丝贴图 G 通道的边缘加深倍率。")]
    float tearRunEdgeDarkness = 1f;
    [System.Serializable]
    internal struct TearAppearance
    {
        public float skinNormalStrength, skinNormalEdgeWidth, skinBulgeHeight;
        public float innerEdgeDarkness, outerEdgeDarkness, outerEdgeWidth, runEdgeDarkness;
    }

    internal TearAppearance ReadTearAppearance(bool white) => new TearAppearance
    {
        skinNormalStrength = white ? whiteTearSkinNormalStrength : tearSkinNormalStrength,
        skinNormalEdgeWidth = tearSkinNormalEdgeWidth,
        skinBulgeHeight = tearSkinBulgeHeight,
        innerEdgeDarkness = tearInnerEdgeDarkness,
        outerEdgeDarkness = tearOuterEdgeDarkness,
        outerEdgeWidth = tearOuterEdgeWidth,
        runEdgeDarkness = tearRunEdgeDarkness
    };

    internal void ApplyTearAppearance(bool white, TearAppearance settings)
    {
        UseWhiteTearSkinNormal = white;
        if (white) whiteTearSkinNormalStrength = settings.skinNormalStrength;
        else tearSkinNormalStrength = settings.skinNormalStrength;
        tearSkinNormalEdgeWidth = settings.skinNormalEdgeWidth;
        tearSkinBulgeHeight = settings.skinBulgeHeight;
        tearInnerEdgeDarkness = settings.innerEdgeDarkness;
        tearOuterEdgeDarkness = settings.outerEdgeDarkness;
        tearOuterEdgeWidth = settings.outerEdgeWidth;
        tearRunEdgeDarkness = settings.runEdgeDarkness;
    }

    Vector4 appliedTearEdgeLayers = new Vector4(-1f, -1f, -1f, -1f);

    void UpdateTearEdgeLayers()
    {
        Vector4 layers = new Vector4(tearInnerEdgeDarkness, tearOuterEdgeDarkness, tearOuterEdgeWidth, tearRunEdgeDarkness);
        if (layers == appliedTearEdgeLayers || previewMaterials == null) return;
        foreach (var material in skin.sharedMaterials)
            if (material && material.HasProperty(TearMaskId))
                material.SetVector("_StockingTearEdgeLayers", layers);
        appliedTearEdgeLayers = layers;
    }

    void BindSplitTearMasks()
    {
        smallHole = LoadReadableTearTexture(smallHoleTexture, "dong/StockingHoleSmall_01");
        largeHole = LoadReadableTearTexture(largeHoleTexture, "dong/StockingHoleLarge_01");
        largestHole = LoadReadableTearTexture(largestHoleTexture, "dong/StockingHoleLargest");
        smallRun = smallRunTexture ? smallRunTexture : Resources.Load<Texture2D>("dong/StockingRunSmall_01");
        partialRunSecond = Resources.Load<Texture2D>("dong/StockingRunSmall_02");
        partialRunThird = Resources.Load<Texture2D>("dong/StockingRunSmall_03");
        continuousRunDetail = Resources.Load<Texture2D>("dong/StockingRunDetail");
        largeRun = LoadReadableTearTexture(largeRunTexture, "dong/StockingRunLarge_01");
        bool ready = smallHole && largeHole && smallRun && largeRun;
        RefreshTearTextures(ready);
        if (!ready) smallHole = largeHole = null;
    }

    Texture2D LoadReadableTearTexture(Texture2D texture, string resourcePath)
    {
        if (texture && texture.isReadable) return texture;
        if (texture) Debug.LogWarning($"Enable Read/Write on {texture.name} to use it for tear hit testing.", this);
        Texture2D fallback = Resources.Load<Texture2D>(resourcePath);
        return fallback && fallback.isReadable ? fallback : null;
    }

    void RefreshTearTextures(bool ready)
    {
        if (ready && tearCount > 0)
        {
            UploadTearSlices(ref holeSlices, uploadedHoles, tearHoleTextures, tearCount);
            UploadHighResolutionTears();
            UploadTearDistances();
            UploadTearSlices(ref runSlices, uploadedRuns, tearRunTextures, tearCount);
        }
        // TensionData owns the per-material property blocks on the stocking renderer.
        // Those blocks take precedence over renderer-wide overrides.
        if (previewMaterials != null)
        {
            foreach (var material in skin.sharedMaterials)
            {
                if (!material || !material.HasProperty(TearMaskId)) continue;
                material.SetFloat("_StockingSplitTearMasks", ready ? 1f : 0f);
                if (!ready) continue;
                material.SetTexture("_StockingRunSmall", smallRun);
                material.SetTexture("_StockingPartialRunSecond", partialRunSecond ? partialRunSecond : smallRun);
                material.SetTexture("_StockingPartialRunThird", partialRunThird ? partialRunThird : smallRun);
                material.SetFloatArray(RunLengthId, tearRunLengths);
                material.SetFloat("_StockingHasContinuousRunDetail", continuousRunDetail ? 1f : 0f);
                material.SetTexture("_StockingContinuousRunDetail", continuousRunDetail ? continuousRunDetail : smallRun);
                if (holeSlices) material.SetTexture("_StockingHoleSlices", holeSlices);
                material.SetFloatArray(HighResolutionHoleSlots, highResolutionHoleSlots);
                material.SetFloatArray("_StockingHighResolutionRunSlots", highResolutionRunSlots);
                if (highResolutionTearSlices) material.SetTexture(HighResolutionTearSlices, highResolutionTearSlices);
                if (runSlices) material.SetTexture("_StockingRunSlices", runSlices);
            }
        }
    }

    Vector2[] pressureUv;
    static readonly int PressureCountId = Shader.PropertyToID("_SkinTearPressureCount");
    static readonly int PressureMaskId = Shader.PropertyToID("_SkinTearPressureMask");
    static readonly int PressureOriginId = Shader.PropertyToID("_SkinTearPressureOrigin");
    static readonly int PressureUId = Shader.PropertyToID("_SkinTearPressureU");
    static readonly int PressureVId = Shader.PropertyToID("_SkinTearPressureV");
    static readonly int PressureTearId = Shader.PropertyToID("_SkinTearPressureTear");
    static readonly int PressureLiftMapId = Shader.PropertyToID("_SkinTearLiftMap");
    static readonly int PressureLiftMapActiveId = Shader.PropertyToID("_SkinTearLiftMapActive");
    static readonly int PressureTearSidesId = Shader.PropertyToID("_SkinTearSides");
    const int PressureLiftResolution = 256;
    readonly float[] pressureTearSides = new float[MaxTears];
    Texture2D pressureLiftMap;
    Vector4[] pressureLiftSamples;
    Color32[] pressureLiftPixels;
    float[] pressureVertexLift;
    double tearHoldStarted=-1;
    bool tearSetupFailed;

    static readonly int TearPreviewId=Shader.PropertyToID("_StockingTearPreview");
    static readonly int TearPreviewTransparencyOffsetId = Shader.PropertyToID("_StockingTearPreviewTransparencyOffset");
    internal float TearPreviewTransparency { get; set; } = 1f;
    Material[] tearPreviewMaterials;
    Vector2 tearPreviewCenter;
    static readonly int SavedRunsId = Shader.PropertyToID("_StockingSavedRuns");
    static readonly int SavedRunCountId = Shader.PropertyToID("_StockingSavedRunCount");
    readonly Vector4[] savedRuns = new Vector4[MaxSavedRuns];
    int savedRunCount;
    int nextSavedRun;
    int nextPartialRunVariant, partialRunVariant;
    Texture2D partialRunSecond, partialRunThird;

    // Leave the early stretch intact before fading in the run animation.
    static float PartialRunProgress(float tearProgress) => Mathf.InverseLerp(.45f, 1f, tearProgress);

    void SavePartialRun()
    {
        if (!smallRun || tearPreviewMaterials == null || tearHoldStarted < 0) return;
        float progress = PartialRunProgress((float)(Time.timeAsDouble - tearHoldStarted) / Mathf.Max(.01f, tearHoldSeconds));
        if (progress < .3f) return;
        savedRuns[nextSavedRun] = new Vector4(tearPreviewCenter.x, tearPreviewCenter.y, progress + partialRunVariant * 2f, Mathf.Max(.001f, tearUvSize.y));
        nextSavedRun = (nextSavedRun + 1) % savedRuns.Length;
        savedRunCount = Mathf.Min(savedRunCount + 1, savedRuns.Length);
        foreach (var material in tearPreviewMaterials)
            if (material && material.HasProperty(TearPreviewId))
            {
                material.SetVectorArray(SavedRunsId, savedRuns);
                material.SetInt(SavedRunCountId, savedRunCount);
            }
    }

    void ClearPartialRuns()
    {
        if (savedRunCount == 0) return;
        Array.Clear(savedRuns, 0, savedRuns.Length);
        nextSavedRun = 0;
        savedRunCount = 0;
        if (!skin) return;
        foreach (var material in skin.sharedMaterials)
            if (material && material.HasProperty(TearPreviewId)) material.SetInt(SavedRunCountId, 0);
    }

    void SetTearPreview(float progress)
    {
        if(tearPreviewMaterials==null)return;
        var data=new Vector4(tearPreviewCenter.x,tearPreviewCenter.y,progress > 0f ? progress + partialRunVariant * 2f : 0f,Mathf.Max(.001f,tearUvSize.y));
        foreach(var material in tearPreviewMaterials)
            if (material && material.HasProperty(TearPreviewId))
            {
                material.SetVector(TearPreviewId, data);
                material.SetFloat(TearPreviewTransparencyOffsetId, TearPreviewTransparency - 1f);
            }
    }

    void ResetTearHold()
    {
        SetTearPreview(0f);
        tearPreviewMaterials=null;
        tearHoldStarted=-1;
    }

    bool IsTornAt(int triangle, Vector3 barycentric)
    {
        var mask = pressureMask as Texture2D;
        if (pressureUv == null || (!smallHole && (!mask || !mask.isReadable)))
            return false;

        Vector2 uv = pressureUv[surfaceTriangles[triangle]] * barycentric.x
            + pressureUv[surfaceTriangles[triangle + 1]] * barycentric.y
            + pressureUv[surfaceTriangles[triangle + 2]] * barycentric.z;
        float strongest = 0f;
        float second = 0f;
        // Match StockingTearWarpUV and StockingMergedCutout in StockingTear.hlsl.
        for (int i = 0; i < tearCount; i++)
        {
            Vector4 tear = pressureTears[i];
            float x = (uv.x - tear.x) / tear.z + 0.5f;
            float y = (uv.y - tear.y) / Mathf.Abs(tear.w) + 0.5f;
            if (smallHole)
            {
                y -= 0.17f;
            }
            else
            {
                float lower = Mathf.Max(0f, 0.34f - y);
                float upper = Mathf.Max(0f, y - 0.81f);
                y += lower * 0.64f * SmoothRange(lower, 0.09f);
                y -= upper * 0.48f * SmoothRange(upper, 0.06f);
                float taper = Mathf.Max(SmoothRange(lower, 0.48f), SmoothRange(upper, 0.20f));
                x = 0.5f + (x - 0.5f) / Mathf.Lerp(1f, 0.58f, taper);
                float hash = Mathf.Sin(tear.x * 113.5f + tear.y * 259.3f) * 43758.5453f;
                float seed = hash - Mathf.Floor(hash);
                float relativeY = y - 0.67f;
                float tilt = Mathf.Lerp(-0.24f, 0.24f, seed);
                y -= tilt * (x - 0.5f);
                x += tilt * relativeY + (seed - 0.5f) * relativeY * relativeY * 0.55f;
            }
            if (x <= 0f || x >= 1f || y <= 0f || y >= 1f)
                continue;

            var holeMask = smallHole ? tearHoleTextures[i] : mask;
            float cutout = holeMask.GetPixelBilinear(x, y).a;
            second = Mathf.Max(second, Mathf.Min(strongest, cutout));
            strongest = Mathf.Max(strongest, cutout);
        }

        const float blendWidth = 0.24f;
        float blend = Mathf.Max(0f, blendWidth - (strongest - second));
        return strongest + blend * blend / (4f * blendWidth) > 0.94f;
    }

    static float SmoothRange(float value, float end)
    {
        return Mathf.SmoothStep(0f, 1f, value / end);
    }

    void SyncRuntimeTears()
    {
        foreach (var material in skin.sharedMaterials)
        {
            if (!material || !material.HasProperty(TearDataId)) continue;
            material.SetVectorArray(RuntimeTearsId, pressureTears);
            // Zero is reserved for materials that still use the Shader Graph slots.
            material.SetInt(RuntimeTearCountId, tearCount + 1);
        }
    }

    void RestoreTears()
    {
        ClearPartialRuns();
        ResetTearHold();
        if (tearCount == 0)
            return;

        tearCount = 0;
        SyncRuntimeTears();
        ClearTearPressure();
    }

    void ClearTearPressure()
    {
        if (!legRenderer || pressureBlock == null)
            return;

        legRenderer.GetPropertyBlock(pressureBlock);
        pressureBlock.SetFloat(PressureCountId, 0f);
        pressureBlock.SetFloat("_StockingSplitTearMasks", 0f);
        legRenderer.SetPropertyBlock(pressureBlock);
    }

    bool PreservesOpening(int slot, Vector4 candidate, Texture2D candidateMask)
    {
        Vector4 previous = pressureTears[slot];
        Texture2D previousMask = tearHoleTextures[slot];
        const int samples = 16;
        int openingSamples = 0;
        int coveredSamples = 0;
        for (int y = 0; y < samples; y++)
        for (int x = 0; x < samples; x++)
        {
            Vector2 uv = new Vector2((x + .5f) / samples, (y + .5f) / samples);
            if (previousMask.GetPixelBilinear(uv.x, uv.y).a < .94f) continue;
            openingSamples++;
            float worldU = previous.x + (uv.x - .5f) * previous.z;
            float worldV = previous.y + (uv.y - .33f) * Mathf.Abs(previous.w);
            float u = (worldU - candidate.x) / candidate.z + .5f;
            float v = (worldV - candidate.y) / Mathf.Abs(candidate.w) + .33f;
            if (u > 0f && u < 1f && v > 0f && v < 1f && candidateMask.GetPixelBilinear(u, v).a >= .94f)
                coveredSamples++;
        }
        return openingSamples > 0 && coveredSamples * 4 >= openingSamples * 3;
    }

    Texture2D FindMergeTexture(Vector4 tear, int slot, int absorbedSlot, Texture2D preferred,
        Texture2D fallback, Texture2D[] variants, float side, Texture2D runMask)
    {
        bool Fits(Texture2D texture) => texture && texture.isReadable &&
            PreservesOpening(slot, tear, texture) &&
            (absorbedSlot < 0 || PreservesOpening(absorbedSlot, tear, texture)) &&
            !TouchesOppositeLeg(tear, side, texture, runMask);

        if (Fits(preferred)) return preferred;
        if (fallback != preferred && Fits(fallback)) return fallback;
        if (variants != null)
            foreach (var texture in variants)
                if (texture != preferred && texture != fallback && Fits(texture)) return texture;
        return null;
    }

    bool TryAlignUpgrade(int slot, Texture2D texture, Vector4 proposed, out Vector4 aligned)
    {
        aligned = proposed;
        if (!texture || !texture.isReadable) return false;
        Vector2 min = Vector2.one;
        Vector2 max = Vector2.zero;
        const int samples = 48;
        for (int y = 0; y < samples; y++)
        for (int x = 0; x < samples; x++)
        {
            var uv = new Vector2((x + .5f) / samples, (y + .5f) / samples);
            if (texture.GetPixelBilinear(uv.x, uv.y).a < .94f) continue;
            min = Vector2.Min(min, uv);
            max = Vector2.Max(max, uv);
        }
        Vector2 span = max - min;
        if (span.x <= 0f || span.y <= 0f) return false;

        Vector4 old = pressureTears[slot];
        Vector4 bounds = tearDomeBounds[slot];
        Vector2 oldCenter = new Vector2(old.x + (bounds.x - .5f) * old.z,
            old.y + (bounds.y - .33f) * Mathf.Abs(old.w));
        Vector2 candidateCenter = (min + max) * .5f;
        float width = Mathf.Max(Mathf.Abs(proposed.z), Mathf.Abs(old.z) * bounds.z * 2f / span.x);
        float height = Mathf.Max(Mathf.Abs(proposed.w), Mathf.Abs(old.w) * bounds.w * 2f / span.y);
        aligned = new Vector4(oldCenter.x + (candidateCenter.x - .5f) * width,
            oldCenter.y - (candidateCenter.y - .33f) * height, -width, proposed.w < 0f ? -height : height);
        return true;
    }

    int FindOpeningConflict(Vector4 candidate, Texture2D mask)
    {
        const int samples = 32;
        for (int slot = 0; slot < tearCount; slot++)
        {
            Vector4 existing = pressureTears[slot];
            var existingMask = tearHoleTextures[slot];
            if (!existingMask || !existingMask.isReadable) continue;
            float existingHeight = Mathf.Abs(existing.w);
            if (Mathf.Abs(candidate.x - existing.x) >= (Mathf.Abs(candidate.z) + Mathf.Abs(existing.z)) * .5f ||
                candidate.y + candidate.w * .67f <= existing.y - existingHeight * .33f ||
                candidate.y - candidate.w * .33f >= existing.y + existingHeight * .67f)
                continue;
            for (int y = 0; y < samples; y++)
            for (int x = 0; x < samples; x++)
            {
                float u = (x + .5f) / samples;
                float v = (y + .5f) / samples;
                float oldU = (candidate.x + (u - .5f) * candidate.z - existing.x) / existing.z + .5f;
                float oldV = (candidate.y + (v - .33f) * candidate.w - existing.y) / existingHeight + .33f;
                if (oldU <= 0f || oldU >= 1f || oldV <= 0f || oldV >= 1f) continue;
                // Include the feathered fabric between openings, where the shader can bridge them.
                if (mask.GetPixelBilinear(u, v).a >= .8f && existingMask.GetPixelBilinear(oldU, oldV).a >= .8f)
                    return slot;
            }
        }
        return -1;
    }

    float TearTriangleSide(int triangle)
        => rest[surfaceTriangles[triangle]].x
            + rest[surfaceTriangles[triangle + 1]].x
            + rest[surfaceTriangles[triangle + 2]].x;

    bool TouchesOppositeLeg(Vector4 tear, float side, Texture2D holeMask, Texture2D runMask)
    {
        float halfWidth = Mathf.Abs(tear.z) * .5f;
        float height = Mathf.Abs(tear.w);
        // Include the maximum reach of the run, in addition to the opening itself.
        float runScale = tear.z < 0f ? 1.6f / .78f : 1.6f;
        float minY = tear.y + (.17f - runScale * .5f) * height;
        float maxY = tear.y + (.17f + runScale * .5f) * height;
        for (int triangle = 0; triangle < surfaceTriangles.Length; triangle += 3)
        {
            if (TearTriangleSide(triangle) * side >= 0f) continue;
            Vector2 a = pressureUv[surfaceTriangles[triangle]];
            Vector2 b = pressureUv[surfaceTriangles[triangle + 1]];
            Vector2 c = pressureUv[surfaceTriangles[triangle + 2]];
            Vector2 min = Vector2.Min(a, Vector2.Min(b, c));
            Vector2 max = Vector2.Max(a, Vector2.Max(b, c));
            if (min.x >= tear.x + halfWidth || max.x <= tear.x - halfWidth ||
                min.y >= maxY || max.y <= minY) continue;

            // Bounding boxes include transparent padding. Test the authored damage
            // on the opposite triangle before rejecting an otherwise valid tear.
            if (!holeMask || !holeMask.isReadable || (runMask && !runMask.isReadable)) return true;
            int steps = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max((max.x - min.x) / (halfWidth * 2f),
                (max.y - min.y) / height) * 96f), 3, 32);
            for (int i = 0; i <= steps; i++)
            for (int j = 0; j <= steps - i; j++)
            {
                Vector2 uv = a + ((b - a) * i + (c - a) * j) / steps;
                float u = (uv.x - tear.x) / tear.z + .5f;
                if (u <= 0f || u >= 1f) continue;
                float v = (uv.y - tear.y) / height + .33f;
                if (v > 0f && v < 1f && holeMask.GetPixelBilinear(u, v).a >= .45f) return true;
                if (!runMask) continue;
                float centerOffset = v - .5f;
                // Test both the initial and extended run, plus an intermediate reach.
                for (int sample = 0; sample <= 2; sample++)
                {
                    float length = Mathf.Lerp(tear.z < 0f ? 1f / .78f : 1f, runScale, sample * .5f);
                    float runV = .5f + centerOffset / length;
                    if (runV > 0f && runV < 1f && runMask.GetPixelBilinear(u, runV).a >= .08f) return true;
                }
            }
        }
        return false;
    }

    bool TryFitStandaloneOpening(Vector2 center, Vector2 size, Texture2D mask, Texture2D runMask,
        float side, out Vector4 candidate)
    {
        candidate = default;
        if (!mask || !mask.isReadable) return false;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            float scale = 1f - .14f * attempt;
            Vector2 fitted = size * scale;
            candidate = new Vector4(center.x, center.y - .17f * fitted.y, fitted.x, fitted.y);
            if (FindOpeningConflict(candidate, mask) < 0 && !TouchesOppositeLeg(candidate, side, mask, runMask))
                return true;
        }
        return false;
    }

    static bool MaskNear(Texture2D texture, Vector2 uv, Vector2 reach, float threshold)
    {
        if (!texture || !texture.isReadable) return false;
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            Vector2 tap = uv + new Vector2(x * reach.x, y * reach.y);
            if (tap.x > 0f && tap.x < 1f && tap.y > 0f && tap.y < 1f &&
                texture.GetPixelBilinear(tap.x, tap.y).a >= threshold) return true;
        }
        return false;
    }

    Texture2D FindRunOpening(Vector2 center, Vector2 size, float side, Texture2D largeRunMask,
        Texture2D smallRunMask, out Vector4 tear, out Texture2D selectedRun)
    {
        tear = default;
        selectedRun = null;
        int count = largeHoleVariants?.Length ?? 0;
        Texture2D preferred = ChooseTearTexture(largeHole, largeHoleVariants, true);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            float scale = 1f - .08f * attempt;
            float height = size.y * 1.15f * scale;
            var candidate = new Vector4(center.x, center.y - .17f * height, -size.x * 1.2f * scale, height);
            for (int i = -2; i < count; i++)
            {
                Texture2D mask = i == -2 ? preferred : i == -1 ? largeHole : largeHoleVariants[i];
                if (!mask || !mask.isReadable || (i != -2 && mask == preferred) ||
                    FindOpeningConflict(candidate, mask) >= 0) continue;
                Texture2D run = largeRunMask;
                if (TouchesOppositeLeg(candidate, side, mask, run))
                {
                    run = smallRunMask;
                    if (TouchesOppositeLeg(candidate, side, mask, run)) continue;
                }
                tear = candidate;
                selectedRun = run;
                return mask;
            }
        }
        return null;
    }

    bool TryTear(float requestedDistance,float limit)
    {
        // Require deliberate extra travel past the visual limit before damage starts.
        float threshold=limit*(tearHoldStarted<0 ? 1.15f : 1.05f);
        if(!enableTearing || tearSetupFailed || requestedDistance<threshold)
        {
            ResetTearHold();
            return false;
        }
        // Time the requested pull, since compression can reduce the simulated offset.
        double now=Time.timeAsDouble;
        if(tearHoldStarted<0)
        {
            var uv=source.uv;
            if(uv.Length!=source.vertexCount)
            {
                tearSetupFailed=true;
                Debug.LogError("丝袜撕裂需要完整的 UV0。",this);
                return false;
            }
            tearPreviewCenter=uv[surfaceTriangles[grabTriangle]]*grabBarycentric.x
                +uv[surfaceTriangles[grabTriangle+1]]*grabBarycentric.y
                +uv[surfaceTriangles[grabTriangle+2]]*grabBarycentric.z;
            tearPreviewMaterials=skin.sharedMaterials;
            partialRunVariant = nextPartialRunVariant;
            nextPartialRunVariant = (nextPartialRunVariant + 1) % 3;
            tearHoldStarted=now;
        }
        double elapsed=now-tearHoldStarted;
        if(elapsed<tearHoldSeconds)
        {
            SetTearPreview(PartialRunProgress((float)(elapsed/tearHoldSeconds)));
            return false;
        }
        if (!smallHole) BindSplitTearMasks();
        pressureUv ??= source.uv;
        float tearSide = TearTriangleSide(grabTriangle);
        var center=tearPreviewCenter;
        // The main opening sits above the center of the decal, with runs below it.
        float width=Mathf.Max(.001f,tearUvSize.x);
        float height=Mathf.Max(.001f,tearUvSize.y);
        float variation=Mathf.Repeat(Mathf.Sin(center.x*127.1f+center.y*311.7f+tearCount*19.19f)*43758.5453f,1f);
        width*=Mathf.Lerp(.78f,1.22f,variation);
        height*=Mathf.Lerp(1.18f,.82f,variation);
        int runToGrow = -1;
        bool hitSeparateRun = false;
        bool nearOpening = false;
        float closestRun = float.PositiveInfinity;
        Vector2 newHoleCenter = center;
        Vector2 newHoleSize = new Vector2(width, height);
        int slot = tearCount;
        int nearbyLargest = -1;
        const float mergeReach = .62f * .62f;
        float nearest = mergeReach;
        if (smallHole)
        {
            for (int i = 0; i < tearCount; i++)
            {
                if (TearTriangleSide(pressureTriangles[i]) * tearSide < 0f) continue;
                Vector4 previous = pressureTears[i];
                float previousHeight = Mathf.Abs(previous.w);
                if (!largestHole && previous.z < 0f) continue;
                Vector2 previousCenter = new Vector2(previous.x, previous.y + .17f * previousHeight);
                Vector2 delta = center - previousCenter;
                float distance = new Vector2(delta.x / Mathf.Abs(previous.z), delta.y / previousHeight).sqrMagnitude;
                Texture2D runTexture = tearRunTextures[i];
                float runLength = Mathf.Max(1f, tearRunLengths[i]);
                if (previous.z < 0f) runLength /= .78f;
                Vector2 runUv = new Vector2(delta.x / previous.z + .5f, delta.y / (previousHeight * runLength) + .5f);
                bool hitRun = MaskNear(runTexture, runUv, new Vector2(.035f, .02f), .12f);
                if (hitRun) hitSeparateRun = true;
                var holeUv = new Vector2(runUv.x, delta.y / previousHeight + .5f);
                if (MaskNear(tearHoleTextures[i], holeUv, new Vector2(.05f, .04f), .65f))
                    nearOpening = true;
                if ((hitRun || distance < .45f * .45f) && distance < closestRun)
                {
                    closestRun = distance;
                    runToGrow = i;
                }
                if (previous.w < 0f)
                {
                    if (distance < mergeReach) nearbyLargest = i;
                    else continue;
                }
                if (distance >= nearest)
                {
                    if (slot < tearCount || previous.z < 0f || !hitRun) continue;
                    slot = i;
                    continue;
                }
                nearest = distance;
                slot = i;
            }
        }

        var standaloneTear = new Vector4(newHoleCenter.x, newHoleCenter.y - .17f * newHoleSize.y, newHoleSize.x, newHoleSize.y);
        Texture2D standaloneMask = smallHole ? ChooseTearTexture(smallHole, smallHoleVariants, true) : null;
        Texture2D standaloneRun = smallHole ? ChooseTearTexture(smallRun, smallRunVariants, true) : null;
        Texture2D upgradeRun = smallHole ? ChooseTearTexture(largeRun, largeRunVariants, true) : null;
        int openingConflict = standaloneMask ? FindOpeningConflict(standaloneTear, standaloneMask) : -1;
        if (openingConflict >= 0 && TearTriangleSide(pressureTriangles[openingConflict]) * tearSide >= 0f)
            slot = openingConflict;
        else openingConflict = -1;

        Vector4 runOpening = default;
        Texture2D runOpeningMask = null;
        Texture2D runOpeningRun = null;
        if (hitSeparateRun && !nearOpening && tearCount < MaxTears)
        {
            runOpeningMask = FindRunOpening(newHoleCenter, newHoleSize, tearSide, upgradeRun, standaloneRun,
                out runOpening, out runOpeningRun);
            if (runOpeningMask)
            {
                slot = tearCount;
                nearbyLargest = -1;
            }
        }

        if (slot < tearCount && pressureTears[slot].w < 0f)
        {
            if (TryFitStandaloneOpening(newHoleCenter, newHoleSize, standaloneMask, standaloneRun, tearSide, out var candidate))
            {
                standaloneTear = candidate;
                width = candidate.z;
                height = candidate.w;
                slot = tearCount;
                nearbyLargest = -1;
            }
            else
            {
                tearRunLengths[slot] = Mathf.Min(1.6f, Mathf.Max(1f, tearRunLengths[slot]) + .15f);
                RefreshTearTextures(true);
                ReleasePull();
                return true;
            }
        }

        bool merged = slot < tearCount;
        bool largest = merged && pressureTears[slot].z < 0f;
        if (merged)
        {
            Vector4 previous = pressureTears[slot];
            center = Vector2.Lerp(new Vector2(previous.x, previous.y + .17f * Mathf.Abs(previous.w)), center, .5f);
            width = Mathf.Max(width, Mathf.Abs(previous.z)) * 1.35f;
            height = Mathf.Max(height, Mathf.Abs(previous.w)) * 1.25f;
        }
        int absorbedSlot = -1;
        if (largestHole && (merged || nearbyLargest >= 0))
        {
            int baseSlot = merged ? slot : nearbyLargest;
            Vector4 baseTear = pressureTears[baseSlot];
            float baseWidth = merged ? width : Mathf.Abs(baseTear.z);
            float baseHeight = merged ? height : Mathf.Abs(baseTear.w);
            Vector2 baseCenter = merged ? center : new Vector2(baseTear.x, baseTear.y + .17f * baseHeight);
            float nearestLargeHole = 1f;
            for (int i = 0; i < tearCount; i++)
            {
                Vector4 other = pressureTears[i];
                if (i == baseSlot || other.z >= 0f || TearTriangleSide(pressureTriangles[i]) * tearSide < 0f) continue;

                float otherHeight = Mathf.Abs(other.w);
                float otherWidth = Mathf.Abs(other.z);
                Vector2 otherCenter = new Vector2(other.x, other.y + .17f * otherHeight);
                Vector2 delta = otherCenter - baseCenter;
                Vector2 reach = new Vector2((baseWidth + otherWidth) * .35f, (baseHeight + otherHeight) * .20f);
                float distance = new Vector2(delta.x / reach.x, delta.y / reach.y).sqrMagnitude;
                if (distance >= nearestLargeHole) continue;
                nearestLargeHole = distance;
                absorbedSlot = i;
            }

            if (absorbedSlot >= 0)
            {
                Vector4 other = pressureTears[absorbedSlot];
                float otherHeight = Mathf.Abs(other.w);
                Vector2 otherCenter = new Vector2(other.x, other.y + .17f * otherHeight);
                Vector2 separation = otherCenter - baseCenter;
                slot = baseSlot;
                merged = true;
                center = (baseCenter + otherCenter) * .5f;
                width = Mathf.Max(baseWidth, Mathf.Abs(other.z)) + Mathf.Abs(separation.x) * 1.5f;
                height = Mathf.Max(baseHeight, otherHeight) + Mathf.Abs(separation.y) * 2f;
                largest = true;
            }
        }
        float signedWidth = merged || (!smallHole && (tearCount & 1) != 0) ? -width : width;
        var tearData = new Vector4(center.x, center.y - .17f * height, signedWidth, largest ? -height : height);
        Texture2D selectedHole = null;
        bool openedFromRun = false;
        if (smallHole)
        {
            selectedHole = largest
                ? ChooseTearTexture(largestHole ? largestHole : largeHole, largestHoleVariants, true)
                : merged ? ChooseTearTexture(largeHole, largeHoleVariants, true)
                : standaloneMask;
            if (merged)
            {
                Texture2D fallback = largest && largestHole ? largestHole : largeHole;
                var variants = largest ? largestHoleVariants : largeHoleVariants;
                Texture2D preferred = selectedHole;
                selectedHole = FindMergeTexture(tearData, slot, absorbedSlot, preferred, fallback, variants, tearSide, upgradeRun);
                if (!selectedHole && absorbedSlot < 0)
                {
                    int variantCount = variants?.Length ?? 0;
                    for (int candidateIndex = -2; candidateIndex < variantCount; candidateIndex++)
                    {
                        Texture2D candidate = candidateIndex == -2 ? preferred : candidateIndex == -1 ? fallback : variants[candidateIndex];
                        if (!TryAlignUpgrade(slot, candidate, tearData, out var aligned) ||
                            !PreservesOpening(slot, aligned, candidate)) continue;
                        Texture2D compatibleRun = !TouchesOppositeLeg(aligned, tearSide, candidate, upgradeRun)
                            ? upgradeRun : standaloneRun;
                        if (TouchesOppositeLeg(aligned, tearSide, candidate, compatibleRun)) continue;
                        if (Mathf.Abs(aligned.z) > Mathf.Max(.001f, tearUvSize.x) * 3f ||
                            Mathf.Abs(aligned.w) > Mathf.Max(.001f, tearUvSize.y) * 3f) continue;

                        selectedHole = candidate;
                        upgradeRun = compatibleRun;
                        tearData = aligned;
                        height = Mathf.Abs(aligned.w);
                        center = new Vector2(aligned.x, aligned.y + .17f * height);
                        break;
                    }
                }
                for (int attempt = 1; !selectedHole && attempt <= 3; attempt++)
                {
                    float expandedHeight = height * (1f + .15f * attempt);
                    var expanded = new Vector4(center.x, center.y - .17f * expandedHeight, signedWidth * (1f + .2f * attempt),
                        largest ? -expandedHeight : expandedHeight);
                    selectedHole = FindMergeTexture(expanded, slot, absorbedSlot, preferred, fallback, variants, tearSide, upgradeRun);
                    if (selectedHole)
                    {
                        height = expandedHeight;
                        tearData = expanded;
                    }
                }
            }
            if (merged && !selectedHole)
            {
                // A failed texture swap still tears the existing opening wider.
                if (openingConflict >= 0) slot = openingConflict;
                absorbedSlot = -1;
                Vector4 old = pressureTears[slot];
                Vector4 bounds = tearDomeBounds[slot];
                float oldHeight = Mathf.Abs(old.w);
                float widthGrowth = .24f;
                float heightGrowth = .18f;
                Vector2 pivot = new Vector2(old.x + (bounds.x - .5f) * old.z,
                    old.y + (bounds.y - .33f) * oldHeight);
                Vector2 towardGrab = newHoleCenter - pivot;
                float grownWidth = old.z * (1f + widthGrowth);
                height = oldHeight * (1f + heightGrowth);
                pivot.x += Mathf.Clamp(towardGrab.x, -Mathf.Abs(old.z) * .06f, Mathf.Abs(old.z) * .06f);
                pivot.y += Mathf.Clamp(towardGrab.y, -oldHeight * .04f, oldHeight * .04f);
                tearData = new Vector4(pivot.x - (bounds.x - .5f) * grownWidth,
                    pivot.y - (bounds.y - .33f) * height, grownWidth, old.w < 0f ? -height : height);
                center = pivot;
                selectedHole = tearHoleTextures[slot];
            }
            if (merged && absorbedSlot < 0 && tearData.z < 0f)
                for (int i = 0; i < tearCount; i++)
                    if (i != slot && pressureTears[i].z > 0f &&
                        TearTriangleSide(pressureTriangles[i]) * tearSide >= 0f && PreservesOpening(i, tearData, selectedHole))
                    {
                        absorbedSlot = i;
                        break;
                    }
            if (!merged && runOpeningMask)
            {
                openedFromRun = true;
                height = runOpening.w;
                tearData = runOpening;
                selectedHole = runOpeningMask;
                upgradeRun = runOpeningRun;
            }
        }
        bool oversizedMerge = merged && (Mathf.Abs(tearData.z) > Mathf.Max(.001f, tearUvSize.x) * 3f ||
            Mathf.Abs(tearData.w) > Mathf.Max(.001f, tearUvSize.y) * 3f);
        Texture2D selectedRun = merged || openedFromRun ? upgradeRun : standaloneRun;
        if (TouchesOppositeLeg(tearData, tearSide, selectedHole, selectedRun) || oversizedMerge)
        {
            if (TryFitStandaloneOpening(newHoleCenter, newHoleSize, standaloneMask, standaloneRun, tearSide, out var fitted))
            {
                slot = tearCount;
                absorbedSlot = -1;
                merged = openedFromRun = false;
                center = newHoleCenter;
                height = fitted.w;
                tearData = fitted;
                selectedHole = standaloneMask;
                selectedRun = standaloneRun;
            }
            else
            {
                if (merged)
                {
                    tearRunLengths[slot] = Mathf.Min(1.6f, Mathf.Max(1f, tearRunLengths[slot]) + .15f);
                    RefreshTearTextures(true);
                }
                ReleasePull();
                return true;
            }
        }
        if (runToGrow >= 0)
            tearRunLengths[runToGrow] = Mathf.Min(1.6f, Mathf.Max(1f, tearRunLengths[runToGrow]) + .15f);
        if (slot >= MaxTears)
        {
            if (runToGrow >= 0)
            {
                RefreshTearTextures(true);
                ReleasePull();
                return true;
            }
            ResetTearHold();
            return false;
        }
        bool bound=false;
        foreach(var material in skin.sharedMaterials)
        {
            if(!material || !material.HasProperty(TearMaskId) || !material.HasProperty(TearDataId))continue;
            if(!material.GetTexture(TearMaskId))
            {
                var fallback=Resources.Load<Texture2D>("StockingTearMaskRefined");
                if(!fallback)continue;
                material.SetTexture(TearMaskId,fallback);
            }
            pressureMask = material.GetTexture(TearMaskId);
            bound=true;
        }
        if(!bound)
        {
            tearSetupFailed=true;
            ResetTearHold();
            Debug.LogError("当前丝袜材质缺少可用的破洞贴图或坐标属性。",this);
            return false;
        }
        if (smallHole)
        {
            tearHoleTextures[slot] = selectedHole;
            tearRunTextures[slot] = selectedRun;
        }
        if (!merged) tearRunLengths[slot] = 1f;
        if (absorbedSlot >= 0)
            tearRunLengths[slot] = Mathf.Max(tearRunLengths[slot], tearRunLengths[absorbedSlot]);
        pressureTears[slot] = tearData;
        if (merged)
        {
            pressureTriangles[slot] = FindPressureTriangle(center, grabTriangle, out pressureBarycentrics[slot]);
        }
        else
        {
            pressureTriangles[slot] = grabTriangle;
            pressureBarycentrics[slot] = grabBarycentric;
        }
        Vector2 lowerTarget = new Vector2(tearData.x, tearData.y - height * 0.22f);
        pressureLowerTriangles[slot] = FindPressureTriangle(lowerTarget, pressureTriangles[slot], out pressureLowerBarycentrics[slot]);
        if (!merged) tearCount++;
        if (absorbedSlot >= 0)
        {
            int last = --tearCount;
            if (absorbedSlot != last)
            {
                tearRunLengths[absorbedSlot] = tearRunLengths[last];
                tearHoleTextures[absorbedSlot] = tearHoleTextures[last];
                tearRunTextures[absorbedSlot] = tearRunTextures[last];
                pressureTears[absorbedSlot] = pressureTears[last];
                pressureTriangles[absorbedSlot] = pressureTriangles[last];
                pressureBarycentrics[absorbedSlot] = pressureBarycentrics[last];
                pressureLowerTriangles[absorbedSlot] = pressureLowerTriangles[last];
                pressureLowerBarycentrics[absorbedSlot] = pressureLowerBarycentrics[last];
            }
            tearHoleTextures[last] = tearRunTextures[last] = null;
            pressureTears[last] = Vector4.zero;
        }
        SyncRuntimeTears();
        if (smallHole) RefreshTearTextures(true);
        Debug.Log("丝袜撕裂已触发，破洞遮罩已传给渲染器。",this);
        ResetTearHold();
        ReleasePull();
        return true;
    }
    public void SetPointerPosition(Vector2 pointer,Camera camera)
    {
        if(!IsDragging || IsPinned || !camera)return;
        var point=SkinMatrix(anchor).MultiplyPoint3x4(grabLocal);
        var plane=new Plane(camera.transform.forward,point);
        var ray=camera.ScreenPointToRay(pointer);
        if(plane.Raycast(ray,out float distance))SetPullVector(ray.GetPoint(distance)-point);
        else ResetTearHold();
    }
    public void ReleasePull()
    {
        ResetTearHold();
        if(!IsDragging)return;
        if(IsPinned && skin.localBounds==pinnedBounds)skin.localBounds=expandedBounds;
        IsPinned=false;
        deformationCached=false;
        IsDragging=false;target=Vector3.zero;
        // Stored stretch releases toward the skin; repeat release events must not add energy.
        float omega=2*Mathf.PI*legReturnFrequency;
        var matrix=SkinMatrix(anchor);
        var impulse=Vector3.ClampMagnitude(matrix.MultiplyVector(offset*(legFollow*tissueResponse))*omega*legReleaseImpulse,
            maximumLegOffset*omega*.6f);
        legVelocity-=matrix.inverse.MultiplyVector(impulse);
    }
    void Update()
    {
        if(!enableMouseInput)return;
#if ENABLE_INPUT_SYSTEM
        bool togglePin=Keyboard.current?.digit1Key.wasPressedThisFrame==true;
        bool restoreTears=Keyboard.current?.digit2Key.wasPressedThisFrame==true;
#else
        bool togglePin=Input.GetKeyDown(KeyCode.Alpha1);
        bool restoreTears=Input.GetKeyDown(KeyCode.Alpha2);
#endif
        if(restoreTears)RestoreTears();
        if(togglePin && IsDragging)
        {
            if(IsPinned)
            {
                ReleasePull();
            }
            else
            {
                pinnedWorldPoint=ReadGrabWorldPoint();
                IsPinned=true;
                ResetTearHold();
                deformationCached=false;
                velocity=Vector3.zero;
            }
            return;
        }
        if(IsPinned)return;
        var camera=CameraForInput();if(!camera){ReleasePull();return;}
        Vector2 pointer;bool down,held;
#if ENABLE_INPUT_SYSTEM
        if(Mouse.current==null){ReleasePull();return;}
        pointer=Mouse.current.position.ReadValue();down=Mouse.current.leftButton.wasPressedThisFrame;held=Mouse.current.leftButton.isPressed;
#else
        pointer=Input.mousePosition;down=Input.GetMouseButtonDown(0);held=Input.GetMouseButton(0);
#endif
        if(down && EventSystem.current)
        {
            uiHits.Clear();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current){position=pointer},uiHits);
            if(uiHits.Count>0)return;
        }
        if (down && active == null && BeginPull(camera.ScreenPointToRay(pointer), camera) && DetailView)
        {
            Vector3 point = SkinMatrix(anchor).MultiplyPoint3x4(grabLocal);
            rebaseDetailPull = DetailView.BeginDetailPull(point, camera);
            detailPullStartPointer = pointer;
        }
        if (IsDragging && held)
        {
            if (rebaseDetailPull)
            {
                Vector3 point = SkinMatrix(anchor).MultiplyPoint3x4(grabLocal);
                detailPullPointerOffset = (Vector2)camera.WorldToScreenPoint(point) - detailPullStartPointer;
                rebaseDetailPull = DetailView && DetailView.IsDetailReturnAffectingPointer;
            }
            SetPointerPosition(pointer + detailPullPointerOffset, camera);
        }
        if(IsDragging && !held)
        {
            SavePartialRun();
            ReleasePull();
        }
    }
    Vector3 ReadGrabWorldPoint()
    {
        // Include blend shapes and the final skinning of the picked triangle.
        skin.BakeMesh(baked,true);
        baked.GetVertices(pickPositions);
        return transform.TransformPoint(
            pickPositions[surfaceTriangles[grabTriangle]]*grabBarycentric.x+
            pickPositions[surfaceTriangles[grabTriangle+1]]*grabBarycentric.y+
            pickPositions[surfaceTriangles[grabTriangle+2]]*grabBarycentric.z);
    }

    static readonly Unity.Profiling.ProfilerMarker StockingSimulateMarker = new Unity.Profiling.ProfilerMarker("Stocking.Simulate");
    public void Simulate(float deltaTime)
    {
        using var perfScope = StockingSimulateMarker.Auto();
        if(active==null || !working || deltaTime<=0 || float.IsNaN(deltaTime) || float.IsInfinity(deltaTime))return;
        if(IsPinned)
        {
            offset=target=SkinMatrix(anchor).inverse.MultiplyPoint3x4(pinnedWorldPoint)-grabLocal;
        }
        int steps=Mathf.Clamp(Mathf.CeilToInt(Mathf.Min(deltaTime,.1f)*240),1,24);float dt=Mathf.Min(deltaTime,.1f)/steps;
        float omega=2*Mathf.PI*(IsDragging ? returnFrequency : releaseFrequency);
        float damping=IsDragging ? dampingRatio : releaseDampingRatio;
        for(int step=0;step<steps;step++)
        {
            velocity+=(omega*omega*(target-offset)-2*damping*omega*velocity)*dt;
            offset+=velocity*dt;
            float inward=Vector3.Dot(offset,normalLocal);
            if(!IsPinned && inward<0){offset-=normalLocal*inward;float vn=Vector3.Dot(velocity,normalLocal);if(vn<0)velocity-=normalLocal*vn;}
            // On release tissue returns to rest immediately, instead of chasing the retracting cloth.
            var legTarget=IsDragging ? offset*(legFollow*tissueResponse) : Vector3.zero;
            float legOmega=2*Mathf.PI*legReturnFrequency;
            legVelocity+=(legOmega*legOmega*(legTarget-legOffset)-2*legDampingRatio*legOmega*legVelocity)*dt;
            legOffset+=legVelocity*dt;
        }
        var rootMatrix=transform.localToWorldMatrix;bool bonesChanged=!cachedRootMatrix.Equals(rootMatrix);cachedRootMatrix=rootMatrix;
        for(int i=0;i<boneMatrices.Length;i++)
        {
            var next=i<bind.Length && bones[i] ? bones[i].localToWorldMatrix*bind[i] : Matrix4x4.identity;
            if(!boneMatrices[i].Equals(next))bonesChanged=true;
            boneMatrices[i]=next;
        }
        if(bonesChanged && ++boneVersion==int.MaxValue)
        {Array.Clear(matrixVersions,0,matrixVersions.Length);Array.Clear(inverseVersions,0,inverseVersions.Length);boneVersion=1;}
        cacheBones=true;
        var anchorMatrix=SkinMatrix(anchor);var worldOffset=anchorMatrix.MultiplyVector(offset);
        const float settleDistance = 0.00025f;
        const float settleSpeed = 0.012f;
        if (!IsDragging && !IsPinned
            && worldOffset.sqrMagnitude <= settleDistance * settleDistance
            && anchorMatrix.MultiplyVector(legOffset).sqrMagnitude <= settleDistance * settleDistance
            && anchorMatrix.MultiplyVector(velocity).sqrMagnitude <= settleSpeed * settleSpeed
            && anchorMatrix.MultiplyVector(legVelocity).sqrMagnitude <= settleSpeed * settleSpeed)
        {
            FinishRebound();
            return;
        }
        var pullDirection=worldOffset.sqrMagnitude>1e-12f ? worldOffset.normalized : Vector3.zero;
        var grabPoint=anchorMatrix.MultiplyPoint3x4(grabLocal);
        Vector3 grabShake = GetTearShake(pullDirection, out float wristShake);
        float grabInfluence = influence[surfaceTriangles[grabTriangle]] * grabBarycentric.x
            + influence[surfaceTriangles[grabTriangle + 1]] * grabBarycentric.y
            + influence[surfaceTriangles[grabTriangle + 2]] * grabBarycentric.z;
        if (grabInfluence <= .000001f) grabShake = Vector3.zero;
        Vector3 shakePerInfluence = grabShake / Mathf.Max(.000001f, grabInfluence);
        if (pinchHand && IsDragging)
        {
            var normal = anchorMatrix.inverse.transpose.MultiplyVector(handLegNormalLocal).normalized;
            var legPoint = anchorMatrix.MultiplyPoint3x4(handLegPointLocal);
            handContactPlane = new Vector4(normal.x, normal.y, normal.z,
                normal.sqrMagnitude > 0f ? 1f : 0f);
            handContactPoint = new Vector4(legPoint.x, legPoint.y, legPoint.z, .055f);
        }
        float gatherScale=footPinchGather*(1-legRegionBlend)*Mathf.Clamp01(worldOffset.magnitude/Mathf.Max(pinchRadius*.5f,.001f));
        var legWorld=legResponse!=null ? Vector3.ClampMagnitude(anchorMatrix.MultiplyVector(legOffset),maximumLegOffset) : Vector3.zero;
        legResponse?.Apply(legWorld);
        bool checkLegClearance = legRenderer && legRenderer.sharedMesh && restNormals.Length == rest.Length;
        bool deformChanged=!deformationCached||bonesChanged||!lastDeformOffset.Equals(offset)
            || !lastGrabShake.Equals(grabShake)
            ||!lastDeformLegWorld.Equals(legWorld)||lastGatherScale!=gatherScale
            ||(IsPinned && working.blendShapeCount>0)||checkLegClearance;
        if(deformChanged)
        {
        foreach(int v in active)
        {
            var m=SkinMatrix(v);
            if(inverseVersions[v]!=boneVersion)
            {
                activeInverses[v]=m.inverse;inverseVersions[v]=boneVersion;
                if(restNormals.Length==rest.Length)worldRestNormals[v]=activeInverses[v].transpose.MultiplyVector(restNormals[v]).normalized;
            }
            var inverse=activeInverses[v];var delta=worldOffset*influence[v];
            if(restNormals.Length==rest.Length)
            {
                var normal=worldRestNormals[v];
                float inward=Vector3.Dot(delta,normal);
                var slidingDelta=inward<0 ? delta-normal*inward : delta;
                // Around the foot, per-vertex projection piles cloth up over the
                // instep. Keep one pull direction and leave inward-facing cloth attached.
                float outward=Vector3.Dot(pullDirection,normal);
                float contact=Mathf.InverseLerp(0,.25f,outward);
                // C2 contact easing avoids a curvature jump at the attached/free boundary.
                contact=contact*contact*contact*(contact*(contact*6-15)+10);
                var footDelta=delta*contact;
                delta=Vector3.Lerp(footDelta,slidingDelta,legRegionBlend);
                // Gather only the detached core sideways toward the pinch axis.
                // Fade with displacement so pressing/releasing never snaps the mesh.
                float w=influence[v];
                if(gatherScale>0 && w>.001f && contact>0)
                {
                    var lateral=Vector3.ProjectOnPlane(m.MultiplyPoint3x4(rest[v])-grabPoint,pullDirection);
                    var gather=-lateral*(gatherScale*w*w*w*contact);
                    float inwardGather=Vector3.Dot(gather,normal);
                    if(inwardGather<0)gather*=Mathf.Min(1,Mathf.Max(0,Vector3.Dot(delta,normal))/-inwardGather);
                    delta+=gather;
                }
            }
            vertices[v]=rest[v]+inverse.MultiplyVector(delta+legWorld*legInfluence[v]+shakePerInfluence*influence[v]);
        }
        if(IsPinned)
        {
            working.vertices=vertices;
            Vector3 correction=pinnedWorldPoint-ReadGrabWorldPoint();
            if(grabInfluence>0.000001f)
                foreach(int v in active)
                    vertices[v]+=activeInverses[v].MultiplyVector(correction*(influence[v]/grabInfluence));
            pinnedBounds=expandedBounds;
            pinnedBounds.Encapsulate(transform.InverseTransformPoint(pinnedWorldPoint));
            skin.localBounds=pinnedBounds;
        }
        Vector3 grabCorrection = checkLegClearance ? ResolveLegClearance() : Vector3.zero;
        if (pinchHand && IsDragging)
            UpdatePinchHand(grabPoint + worldOffset + grabShake + grabCorrection, pullDirection,
                anchorMatrix.MultiplyVector(normalLocal).normalized, wristShake);
        if (pullOpticalUv != null)
        {
            float pullAmount = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.002f, 0.025f, worldOffset.magnitude));
            float boundaryRadius = Mathf.Max(influenceRadius, legResponseRadius);
            foreach (int v in active)
            {
                float patch = Mathf.SmoothStep(0f, 1f, 1f - distanceField[v] / boundaryRadius);
                pullOpticalUv[v].y = PullOpticalUvMarker + pullAmount * patch;
                Vector3 relativePull = SkinMatrix(v).MultiplyVector(vertices[v] - rest[v])
                    - legWorld * legInfluence[v];
                pullOpticalUv[v].x = Mathf.Clamp(Vector3.Dot(relativePull, worldRestNormals[v]), 0f, 0.12f);
            }
            working.SetUVs(PullOpticalUvChannel, pullOpticalUv);
        }
        working.vertices=vertices;RecalculatePullNormals();working.RecalculateBounds();
        lastDeformOffset=offset;lastDeformLegWorld=legWorld;lastGatherScale=gatherScale;deformationCached=true;SurfaceVersion++;
        lastGrabShake = grabShake;
        }
        pearlEdges?.Update(CameraForInput(),pearlWorldPosition,worldOffset.magnitude,SurfaceVersion);
        cacheBones=false;
    }
    Vector3 ResolveLegClearance()
    {
        legClearance ??= new StockingLegClearance();
        legClearance.UpdateSurface(legRenderer);
        working.vertices = vertices;
        skin.BakeMesh(baked);
        baked.GetVertices(pickPositions);
        Matrix4x4 localToWorld = skin.transform.localToWorldMatrix;
        Vector3 grabCorrection = Vector3.zero;
        foreach (int vertex in active)
        {
            Vector3 normal = worldRestNormals[vertex];
            Vector3 point = localToWorld.MultiplyPoint3x4(pickPositions[vertex]);
            Vector3 movement = SkinMatrix(vertex).MultiplyVector(vertices[vertex] - rest[vertex]);
            Vector3 limited = legClearance.LimitPull(point - movement, movement);
            Vector3 pullCorrection = limited - movement;
            point += pullCorrection;
            float correction = legClearance.OutwardCorrection(point, normal, Mathf.Max(.04f, maximumPull));
            Vector3 totalCorrection = pullCorrection + normal * correction;
            vertices[vertex] += activeInverses[vertex].MultiplyVector(totalCorrection);
            for (int corner = 0; corner < 3; corner++)
                if (vertex == surfaceTriangles[grabTriangle + corner])
                    grabCorrection += totalCorrection * grabBarycentric[corner];
        }
        return grabCorrection;
    }

    void FinishRebound()
    {
        cacheBones = false;
        offset = velocity = target = legOffset = legVelocity = Vector3.zero;
        pearlEdges?.Clear();
        foreach(int v in active)vertices[v]=rest[v];working.vertices=vertices;
        if (pullOpticalUv != null)
        {
            foreach (int v in active) pullOpticalUv[v] = new Vector2(0f, PullOpticalUvMarker);
            working.SetUVs(PullOpticalUvChannel, pullOpticalUv);
        }
        if(restNormals.Length==rest.Length)working.normals=restNormals;else RecalculatePullNormals();
        working.RecalculateBounds();active=null;legResponse?.Dispose();legResponse=null;
        deformationCached=false;SurfaceVersion++;
    }
    void LateUpdate()
    {
        SimulateForCurrentFrame();
        UpdateHandFade();
        if (tearCount > 0 && smallHole && (!holeSlices || !holeSlices.IsCreated() || !runSlices || !runSlices.IsCreated()))
            RefreshTearTextures(true);
        else if (tearCount > 0 && highResolutionTearSlices && !highResolutionTearSlices.IsCreated())
            RefreshTearTextures(true);
        UpdateTearPressure();
        if (tearCount > 0 || savedRunCount > 0 || tearHoldStarted >= 0) UpdateTearEdgeLayers();
    }

    int FindPressureTriangle(Vector2 target, int fallback, out Vector3 barycentric)
    {
        int nearestTriangle = fallback;
        barycentric = Vector3.one / 3f;
        float nearestDistance = float.PositiveInfinity;
        for (int t = 0; t < surfaceTriangles.Length; t += 3)
        {
            Vector2 a = pressureUv[surfaceTriangles[t]];
            Vector2 ab = pressureUv[surfaceTriangles[t + 1]] - a;
            Vector2 ac = pressureUv[surfaceTriangles[t + 2]] - a;
            Vector2 delta = target - a;
            float area = ab.x * ac.y - ab.y * ac.x;
            if (Mathf.Abs(area) < 1e-12f) continue;
            float y = (delta.x * ac.y - delta.y * ac.x) / area;
            float z = (ab.x * delta.y - ab.y * delta.x) / area;
            float x = 1f - y - z;
            if (x >= 0f && y >= 0f && z >= 0f)
            {
                barycentric = new Vector3(x, y, z);
                return t;
            }

            Vector3 weights = new Vector3(Mathf.Max(0f, x), Mathf.Max(0f, y), Mathf.Max(0f, z));
            weights /= weights.x + weights.y + weights.z;
            float distance = (a + ab * weights.y + ac * weights.z - target).sqrMagnitude;
            if (distance >= nearestDistance) continue;
            nearestDistance = distance;
            nearestTriangle = t;
            barycentric = weights;
        }
        return nearestTriangle;
    }

    void UpdateTearPressure()
    {
        if (tearCount == 0 || !legRenderer || (!smallHole && !pressureMask) || pressureUv == null || pressureUv.Length != rest.Length)
            return;
        pressureBlock ??= new MaterialPropertyBlock();
        for (int i = 0; i < tearCount; i++)
        {
            int first = i * 2;
            SetPressureProjection(first, pressureTriangles[i], pressureBarycentrics[i]);
            SetPressureProjection(first + 1, pressureLowerTriangles[i], pressureLowerBarycentrics[i]);
            pressureTearSides[i] = TearTriangleSide(pressureTriangles[i]) < 0f ? 0f : 1f;
        }
        legRenderer.GetPropertyBlock(pressureBlock);
        bool useSplitMask = smallHole && holeSlices && holeSlices.IsCreated();
        if (!useSplitMask && smallHole)
        {
            pressureBlock.SetFloat(PressureCountId, 0f);
        }
        else
        {
            pressureBlock.SetFloat(PressureCountId, tearCount);
        }
        pressureBlock.SetFloat("_StockingSplitTearMasks", useSplitMask ? 1f : 0f);
        if (useSplitMask)
        {
            pressureBlock.SetTexture("_StockingHoleSlices", holeSlices);
            pressureBlock.SetFloatArray(HighResolutionHoleSlots, highResolutionHoleSlots);
            if (highResolutionTearSlices) pressureBlock.SetTexture(HighResolutionTearSlices, highResolutionTearSlices);
            pressureBlock.SetTexture("_SkinTearDistanceSlices", tearDistanceSlices);
            pressureBlock.SetVectorArray("_SkinTearDomeBounds", tearDomeBounds);
        }
        pressureBlock.SetFloat("_SkinTearNormalStrength", UseWhiteTearSkinNormal ? whiteTearSkinNormalStrength : tearSkinNormalStrength);
        pressureBlock.SetFloat("_SkinTearNormalEdgeWidth", tearSkinNormalEdgeWidth);
        pressureBlock.SetFloat("_SkinTearBulgeHeight", tearSkinBulgeHeight * .001f);
        if (pressureMask) pressureBlock.SetTexture(PressureMaskId, pressureMask);
        pressureBlock.SetVectorArray(PressureOriginId, pressureOrigins);
        pressureBlock.SetVectorArray(PressureUId, pressureU);
        pressureBlock.SetVectorArray(PressureVId, pressureV);
        pressureBlock.SetVectorArray(PressureTearId, pressureTears);
        bool hasLiftMap = active != null && UpdatePressureLiftMap();
        pressureBlock.SetFloat(PressureLiftMapActiveId, hasLiftMap ? 1f : 0f);
        if (hasLiftMap)
        {
            pressureBlock.SetTexture(PressureLiftMapId, pressureLiftMap);
            pressureBlock.SetFloatArray(PressureTearSidesId, pressureTearSides);
        }
        legRenderer.SetPropertyBlock(pressureBlock);
    }

    bool UpdatePressureLiftMap()
    {
        int size = PressureLiftResolution;
        if (!pressureLiftMap)
        {
            pressureLiftMap = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "Stocking pressure lift",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            pressureLiftSamples = new Vector4[size * size * 2];
            pressureLiftPixels = new Color32[size * size];
            pressureVertexLift = new float[rest.Length];
            RasterizePressureLiftSurface();
        }

        Array.Clear(pressureVertexLift, 0, pressureVertexLift.Length);
        foreach (int vertex in active)
            pressureVertexLift[vertex] = PressureLift(vertex);

        int pixels = pressureLiftPixels.Length;
        for (int i = 0; i < pixels; i++)
            pressureLiftPixels[i] = new Color32(ReadPressureLoss(pressureLiftSamples[i]),
                ReadPressureLoss(pressureLiftSamples[i + pixels]), 0, 255);
        pressureLiftMap.SetPixelData(pressureLiftPixels, 0);
        pressureLiftMap.Apply(false);
        return true;
    }

    byte ReadPressureLoss(Vector4 sample)
    {
        if (sample.w <= 0f) return 0;
        int triangle = (int)sample.w - 1;
        float gap = pressureVertexLift[surfaceTriangles[triangle]] * sample.x
            + pressureVertexLift[surfaceTriangles[triangle + 1]] * sample.y
            + pressureVertexLift[surfaceTriangles[triangle + 2]] * sample.z;
        return (byte)Mathf.RoundToInt(255f * (1f - PressureContact(gap)));
    }

    void RasterizePressureLiftSurface()
    {
        int size = PressureLiftResolution;
        for (int triangle = 0; triangle < surfaceTriangles.Length; triangle += 3)
        {
            Vector2 a = pressureUv[surfaceTriangles[triangle]] * size;
            Vector2 b = pressureUv[surfaceTriangles[triangle + 1]] * size;
            Vector2 c = pressureUv[surfaceTriangles[triangle + 2]] * size;
            Vector2 ab = b - a, ac = c - a;
            float determinant = ab.x * ac.y - ab.y * ac.x;
            if (Mathf.Abs(determinant) < 1e-6f) continue;
            int layer = TearTriangleSide(triangle) < 0f ? 0 : size * size;
            Vector2 min = Vector2.Min(a, Vector2.Min(b, c));
            Vector2 max = Vector2.Max(a, Vector2.Max(b, c));
            int endX = Mathf.Min(size - 1, Mathf.FloorToInt(max.x - .5f));
            int endY = Mathf.Min(size - 1, Mathf.FloorToInt(max.y - .5f));
            for (int y = Mathf.Max(0, Mathf.CeilToInt(min.y - .5f)); y <= endY; y++)
            for (int x = Mathf.Max(0, Mathf.CeilToInt(min.x - .5f)); x <= endX; x++)
            {
                Vector2 p = new Vector2(x + .5f, y + .5f) - a;
                float v = (p.x * ac.y - p.y * ac.x) / determinant;
                float w = (ab.x * p.y - ab.y * p.x) / determinant;
                float u = 1f - v - w;
                if (u >= 0f && v >= 0f && w >= 0f)
                    pressureLiftSamples[layer + y * size + x] = new Vector4(u, v, w, triangle + 1);
            }
        }
    }


    static float PressureContact(float gap)
        => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.0015f, .009f, gap));

    void SetPressureProjection(int index, int triangle, Vector3 bary)
    {
        int a = surfaceTriangles[triangle], b = surfaceTriangles[triangle + 1], c = surfaceTriangles[triangle + 2];
        Vector3 pa = SkinMatrix(a).MultiplyPoint3x4(rest[a]);
        Vector3 ab = SkinMatrix(b).MultiplyPoint3x4(rest[b]) - pa;
        Vector3 ac = SkinMatrix(c).MultiplyPoint3x4(rest[c]) - pa;
        Vector3 cross = Vector3.Cross(ab, ac);
        float area = cross.sqrMagnitude;
        if (area < 1e-14f)
        {
            pressureOrigins[index] = new Vector4(0f, 0f, 0f, -1f);
            return;
        }
        Vector3 dualB = Vector3.Cross(ac, cross) / area;
        Vector3 dualC = Vector3.Cross(cross, ab) / area;
        Vector2 uvB = pressureUv[b] - pressureUv[a], uvC = pressureUv[c] - pressureUv[a];
        Vector3 gradU = dualB * uvB.x + dualC * uvC.x;
        Vector3 gradV = dualB * uvB.y + dualC * uvC.y;
        Vector3 origin = pa + ab * bary.y + ac * bary.z;
        Vector2 uv = pressureUv[a] + uvB * bary.y + uvC * bary.z;
        float gap = PressureLift(a) * bary.x + PressureLift(b) * bary.y + PressureLift(c) * bary.z;
        float contact = PressureContact(gap);
        pressureOrigins[index] = new Vector4(origin.x, origin.y, origin.z, contact);
        pressureU[index] = new Vector4(gradU.x, gradU.y, gradU.z, uv.x);
        pressureV[index] = new Vector4(gradV.x, gradV.y, gradV.z, uv.y);
    }

    float PressureLift(int vertex)
    {
        float lift = pullOpticalUv == null ? 0f : pullOpticalUv[vertex].x;
        if (active == null || influence[vertex] <= 0f)
            return lift;

        Vector3 slide = SkinMatrix(vertex).MultiplyVector(vertices[vertex] - rest[vertex])
            - lastDeformLegWorld * legInfluence[vertex];
        return Mathf.Max(lift, 0.5f * slide.magnitude);
    }

    void OnApplicationFocus(bool focus){if(!focus && !IsPinned)ReleasePull();}
    static void DisposeCopy(UnityEngine.Object copy) { if(Application.isPlaying)Destroy(copy);else DestroyImmediate(copy); }
    void OnDisable()
    {
        legClearance?.Dispose();
        legClearance = null;
        if (tearDistanceSlices) DisposeCopy(tearDistanceSlices);
        tearDistanceSlices = null;
        if (holeSlices) DisposeCopy(holeSlices);
        if (highResolutionTearSlices) DisposeCopy(highResolutionTearSlices);
        highResolutionTearSlices = null;
        if (runSlices) DisposeCopy(runSlices);
        holeSlices = runSlices = null;
        SetHandCursorHidden(false);
        if (pinchHand)
        {
            HidePinchHand();
            foreach (var renderer in handRenderers)
            {
                if (!renderer) continue;
                renderer.GetPropertyBlock(handFadeBlock);
                handFadeBlock.SetVector("_CartoonHandContactPlane", Vector4.zero);
                handFadeBlock.SetFloat("_CartoonHandVisibility", 1f);
                handFadeBlock.SetVector("_CartoonHandForward", Vector4.zero);
                renderer.SetPropertyBlock(handFadeBlock);
            }
            pinchHand.SetPositionAndRotation(handStartPosition, handStartRotation);
            pinchHand.gameObject.SetActive(handWasVisible);
            pinchHand = thumbTip = indexTip = null;
        }
        ResetTearHold();
        ClearTearPressure();
        ClearPartialRuns();
        smallHole = null;
        if (pressureLiftMap) DisposeCopy(pressureLiftMap);
        pressureLiftMap = null;
        pressureLiftSamples = null;
        pressureLiftPixels = null;
        pressureVertexLift = null;
        pressureUv = null;
        pressureMask = null;
        tearCount=0;
        tearSetupFailed=false;
        if(IsPinned && skin && skin.localBounds==pinnedBounds)skin.localBounds=expandedBounds;
        IsPinned=false;
        deformationCached=false;SurfaceVersion++;
        pearlEdges?.Clear();pearlEdges=null;pearlWorldPosition=null;
        IsDragging=false;active=null;cacheBones=false;legTopology=null;offset=velocity=target=legOffset=legVelocity=Vector3.zero;legResponse?.Dispose();legResponse=null;
        if(skin && skin.sharedMesh==working)skin.sharedMesh=source;
        if(skin && skin.localBounds==expandedBounds)skin.localBounds=originalBounds;
        if(skin && previewMaterials!=null)skin.sharedMaterials=originalMaterials;
        if(previewMaterials!=null)foreach(var material in previewMaterials)if(material)DisposeCopy(material);
        if(working)DisposeCopy(working);if(baked)DisposeCopy(baked);working=null;previewMaterials=null;
    }
}
