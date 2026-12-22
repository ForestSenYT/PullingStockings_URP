using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

[DisallowMultipleComponent]
public sealed partial class StockingCameraViewSwitcher : MonoBehaviour
{
    public CinemachineCamera firstCamera;
    public CinemachineCamera secondCamera;
    public Button firstButton;
    public Button secondButton;
    public StockingMousePull[] pulls;
    public Color selectedColor=new Color(.28f,.43f,.53f,.96f);
    public Color idleColor=new Color(.07f,.09f,.12f,.86f);
    public int CurrentView {get;private set;}=-1;
    PrioritySettings firstPriority,secondPriority;
    bool prioritiesCaptured;
    Vector3 basePosition;
    Vector3 detailPoint;
    bool hasDetailPoint;
    int zoomStep;
    float zoom;
    [SerializeField, Min(.05f)] float detailPullReturnDuration = .30f;
    float detailReturnStarted = float.NegativeInfinity;
    int detailReturnFinishedFrame = -1;
    float detailReturnStartZoom;
    Vector3 detailReturnStartPosition;
    CinemachineBrain brain;
    [SerializeField] Volume detailVolume;
    DepthOfField detailFocus;

    CinemachineCamera CurrentCamera => CurrentView == 0 ? firstCamera : secondCamera;

    [SerializeField] Text chineseShortcut;
    [SerializeField] Text chineseRepairShortcut;
    [SerializeField] Text japaneseShortcut;
    [SerializeField] Text japaneseRepairShortcut;

    void Start()
    {
        InitializeAppearance();
        if (chineseShortcut)
            chineseShortcut.font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei", "DengXian", "SimHei", "PingFang SC", "Noto Sans CJK SC" }, chineseShortcut.fontSize);
        if (japaneseShortcut)
            japaneseShortcut.font = Font.CreateDynamicFontFromOSFont(
                new[] { "Yu Gothic", "MS Gothic", "Hiragino Sans", "Noto Sans CJK JP" }, japaneseShortcut.fontSize);
        if (chineseShortcut && chineseRepairShortcut)
            chineseRepairShortcut.font = chineseShortcut.font;
        if (japaneseShortcut && japaneseRepairShortcut)
            japaneseRepairShortcut.font = japaneseShortcut.font;
    }

    void OnEnable()
    {
        if(!Application.isPlaying || !firstCamera || !secondCamera)return;
        if (!detailVolume)
        {
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root.name == "Stocking Detail DOF" && root.TryGetComponent(out detailVolume))
                    break;
            }
        }
        firstPriority=firstCamera.Priority;secondPriority=secondCamera.Priority;prioritiesCaptured=true;
        if (pulls != null)
            foreach (var pull in pulls)
                if (pull) pull.DetailView = this;
        SelectFirstView();
    }
    public void SelectFirstView()=>SelectView(0);
    public void SelectSecondView()=>SelectView(1);
    public void SelectView(int index)
    {
        if(index<0||index>1||!firstCamera||!secondCamera)return;
        // End the current grab before the camera starts moving.
        if (CurrentView != index)
        {
            ResetZoom();
            if (pulls != null)
                foreach (var pull in pulls)
                    if (pull) pull.ReleasePull();
        }
        int priority=Mathf.Max(firstPriority.Value,secondPriority.Value)+10;
        firstCamera.Priority=index==0?priority:priority-1;
        secondCamera.Priority=index==1?priority:priority-1;
        if (CurrentView != index)
        {
            CurrentView = index;
            basePosition = CurrentCamera.transform.localPosition;
        }
        if(firstButton && firstButton.targetGraphic)firstButton.targetGraphic.color=index==0?selectedColor:idleColor;
        if(secondButton && secondButton.targetGraphic)secondButton.targetGraphic.color=index==1?selectedColor:idleColor;
    }

    internal bool BeginDetailPull(Vector3 point, Camera outputCamera)
    {
        bool wasZoomed = zoom > 0f && CurrentView >= 0 && CurrentCamera;
        if (wasZoomed)
        {
            zoomStep = 0;
            detailReturnStarted = Time.unscaledTime;
            detailReturnStartZoom = zoom;
            detailReturnStartPosition = CurrentCamera.transform.localPosition;
        }
        detailPoint = point;
        hasDetailPoint = true;
        brain = outputCamera ? outputCamera.GetComponent<CinemachineBrain>() : null;
        return wasZoomed;
    }

    bool IsDetailReturning => !float.IsNegativeInfinity(detailReturnStarted);
    internal bool IsDetailReturnAffectingPointer => IsDetailReturning || detailReturnFinishedFrame == Time.frameCount;

    void Update()
    {
        if (CurrentView < 0 || !hasDetailPoint || !CurrentCamera) return;
        if (brain && (brain.IsBlending || !ReferenceEquals(brain.ActiveVirtualCamera, CurrentCamera))) return;
        if (IsDetailReturning)
        {
            float progress = Mathf.Clamp01((Time.unscaledTime - detailReturnStarted) / Mathf.Max(.05f, detailPullReturnDuration));
            float eased = Mathf.SmoothStep(0f, 1f, progress);
            var cameraTransform = CurrentCamera.transform;
            cameraTransform.localPosition = Vector3.Lerp(detailReturnStartPosition, basePosition, eased);
            zoom = detailReturnStartZoom * (1f - eased);
            UpdateDetailFocus(Vector3.Dot(cameraTransform.forward, detailPoint - cameraTransform.position));
            if (detailVolume) detailVolume.weight *= (1f - eased);
            if (progress == 1f)
            {
                ResetZoom();
                detailReturnFinishedFrame = Time.frameCount;
            }
            return;
        }
        if (pulls != null)
            foreach (var pull in pulls)
                if (pull && pull.IsDragging) return;

#if ENABLE_INPUT_SYSTEM
        float scroll = Mouse.current != null ? Mouse.current.scroll.ReadValue().y : 0f;
#else
        float scroll = Input.mouseScrollDelta.y;
#endif
        if (scroll != 0f && (!EventSystem.current || !EventSystem.current.IsPointerOverGameObject()))
            zoomStep = Mathf.Clamp(zoomStep + (scroll > 0f ? 1 : -1), 0, 5);

        float targetZoom = zoomStep / 5f;
        if (zoom == targetZoom)
        {
            if (zoom > 0f)
            {
                var cameraTransform = CurrentCamera.transform;
                UpdateDetailFocus(Vector3.Dot(cameraTransform.forward, detailPoint - cameraTransform.position));
            }
            return;
        }
        zoom = Mathf.MoveTowards(zoom, targetZoom, 3f * Time.unscaledDeltaTime);
        var rig = CurrentCamera.transform;
        Vector3 origin = rig.parent ? rig.parent.TransformPoint(basePosition) : basePosition;
        Vector3 toDetail = detailPoint - origin;
        float depth = Vector3.Dot(rig.forward, toDetail);
        float nearestDepth = CurrentCamera.Lens.NearClipPlane + 0.05f;
        float push = Mathf.Min(0.72f, Mathf.Max(0f, 1f - nearestDepth / Mathf.Max(depth, nearestDepth)));
        Vector3 forwardOffset = rig.forward * depth;
        Vector3 lateralOffset = toDetail - forwardOffset;
        rig.position = origin + (forwardOffset * push + lateralOffset) * zoom;
        if (zoom == 0f) rig.localPosition = basePosition;
        UpdateDetailFocus(Vector3.Dot(rig.forward, detailPoint - rig.position));
    }

    void UpdateDetailFocus(float depth)
    {
        if (!detailVolume) return;
        if (zoom <= 0f || depth <= 0f)
        {
            detailVolume.weight = 0f;
            return;
        }

        if (!detailFocus && !detailVolume.profile.TryGet(out detailFocus)) return;

        // Keep the focal plane on the stocking and narrow the sharp range as the camera moves in.
        float sharpRange = Mathf.Lerp(0.65f, 0.045f, Mathf.SmoothStep(0f, 1f, zoom));
        detailFocus.nearFocusStart.Override(Mathf.Max(0f, depth - sharpRange - 0.15f));
        detailFocus.nearFocusEnd.Override(Mathf.Max(0f, depth - sharpRange));
        detailFocus.farFocusStart.Override(depth + sharpRange);
        detailFocus.farFocusEnd.Override(depth + sharpRange + 0.30f);
        detailVolume.weight = 1f;
    }

    void ResetZoom()
    {
        if (CurrentView >= 0 && CurrentCamera && zoom > 0f)
            CurrentCamera.transform.localPosition = basePosition;
        zoomStep = 0;
        zoom = 0f;
        detailReturnStarted = float.NegativeInfinity;
        detailReturnFinishedFrame = -1;
        if (detailVolume) detailVolume.weight = 0f;
    }

    void OnDisable()
    {
        ResetZoom();
        detailFocus = null;
        hasDetailPoint = false;
        if (pulls != null)
            foreach (var pull in pulls)
                if (pull && pull.DetailView == this) pull.DetailView = null;
        if(prioritiesCaptured)
        {if(firstCamera)firstCamera.Priority=firstPriority;if(secondCamera)secondCamera.Priority=secondPriority;prioritiesCaptured=false;}
        CurrentView=-1;
    }
}
