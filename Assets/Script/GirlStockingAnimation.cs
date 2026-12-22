using UnityEngine;

[DisallowMultipleComponent]
public sealed class GirlStockingAnimation : MonoBehaviour
{
    public Animator animator;
    public StockingMousePull[] stockings;
    [Tooltip("拉扯触发看脚时的过渡时间。")]
    [Min(0)] public float blendDuration = .3f;
    [Tooltip("待机动作之间，以及看脚返回呼吸时的过渡时间。")]
    [Min(0)] public float idleBlendDuration = .65f;
    [Min(0)] public float releaseDelay = .8f;
    [Tooltip("站立待机与看脚时固定双脚，保留上半身和重心动画。")]
    public bool plantFeet = true;
    [Tooltip("01 呼吸、02 左右看、03 看手、05 伸懒腰；呼吸权重更高。")]
    public float[] idleWeights = { 5, 1, 1, 1 };
    static readonly int[] idleStates = {
        Animator.StringToHash("Base Layer.Idle01"), Animator.StringToHash("Base Layer.Idle02"),
        Animator.StringToHash("Base Layer.Idle03"), Animator.StringToHash("Base Layer.Idle05") };
    static readonly int lookState = Animator.StringToHash("Base Layer.LookAtFeet");
    int lastIdle = -1;
    bool reacting;
    float releasedAt = -1;
    bool feetCaptured;
    Vector3 leftFootPosition, rightFootPosition;
    Quaternion leftFootRotation, rightFootRotation;

    void OnEnable()
    {
        if (!animator) animator = GetComponent<Animator>();
        if (!animator || !animator.runtimeAnimatorController) { enabled = false; return; }
        animator.applyRootMotion = false;
        animator.speed = 1;
        reacting = false;
        releasedAt = -1;
        lastIdle = 0;
        feetCaptured = false;
        animator.Play(idleStates[0], 0, 0);
    }

    void OnAnimatorIK(int layerIndex)
    {
        if (layerIndex != 0 || !animator || !animator.isHuman) return;
        if (!plantFeet)
        {
            feetCaptured = false;
            animator.SetIKPositionWeight(AvatarIKGoal.LeftFoot, 0);
            animator.SetIKPositionWeight(AvatarIKGoal.RightFoot, 0);
            animator.SetIKRotationWeight(AvatarIKGoal.LeftFoot, 0);
            animator.SetIKRotationWeight(AvatarIKGoal.RightFoot, 0);
            return;
        }
        // Capture effector poses after the first animation evaluation, not the import/T-pose.
        // Local anchors follow deliberate movement of Girl without following animated hips.
        if (!feetCaptured)
        {
            leftFootPosition = transform.InverseTransformPoint(animator.GetIKPosition(AvatarIKGoal.LeftFoot));
            rightFootPosition = transform.InverseTransformPoint(animator.GetIKPosition(AvatarIKGoal.RightFoot));
            leftFootRotation = Quaternion.Inverse(transform.rotation) * animator.GetIKRotation(AvatarIKGoal.LeftFoot);
            rightFootRotation = Quaternion.Inverse(transform.rotation) * animator.GetIKRotation(AvatarIKGoal.RightFoot);
            feetCaptured = true;
        }
        PlantFoot(AvatarIKGoal.LeftFoot, leftFootPosition, leftFootRotation);
        PlantFoot(AvatarIKGoal.RightFoot, rightFootPosition, rightFootRotation);
    }

    void PlantFoot(AvatarIKGoal goal, Vector3 position, Quaternion rotation)
    {
        animator.SetIKPositionWeight(goal, 1);
        animator.SetIKRotationWeight(goal, 1);
        animator.SetIKPosition(goal, transform.TransformPoint(position));
        animator.SetIKRotation(goal, transform.rotation * rotation);
    }

    void Update()
    {
        bool dragging = false;
        if (stockings != null)
            foreach (var stocking in stockings)
                if (stocking && stocking.isActiveAndEnabled && stocking.IsDragging && !stocking.IsPinned)
                {
                    dragging = true;
                    break;
                }
        if (dragging)
        {
            releasedAt = -1;
            if (!reacting)
            {
                reacting = true;
                animator.speed = 1;
                animator.CrossFadeInFixedTime(lookState, blendDuration, 0, 0);
            }
            // A non-looping look clip holds its final pose while the grab continues.
            return;
        }
        if (reacting)
        {
            if (releasedAt < 0) releasedAt = Time.time;
            if (Time.time - releasedAt < releaseDelay) return;
            reacting = false;
            // Return through the neutral breathing pose rather than another large gesture.
            PlayIdle(true);
            return;
        }
        if (animator.IsInTransition(0)) return;
        var state = animator.GetCurrentAnimatorStateInfo(0);
        // Start blending before the loop boundary. Waiting until normalizedTime == 1
        // lets a non-seamless source clip snap back to its first pose before fading out.
        float speed = Mathf.Abs(state.speed * state.speedMultiplier * animator.speed);
        float remaining = (1f - state.normalizedTime) * state.length / Mathf.Max(speed, .0001f);
        float duration = Mathf.Min(idleBlendDuration, state.length * .25f);
        if (speed > .0001f && remaining <= duration) PlayIdle(false, duration);
    }

    void PlayIdle(bool returnToBreathing = false, float duration = -1)
    {
        if (returnToBreathing)
        {
            lastIdle = 0;
            animator.CrossFadeInFixedTime(idleStates[0], idleBlendDuration, 0, 0);
            return;
        }
        float total = 0;
        for (int i = 0; i < idleStates.Length; i++)
            if (i != lastIdle) total += Weight(i);
        if (total <= 0) return;
        float pick = Random.value * total;
        int selected = lastIdle;
        for (int i = 0; i < idleStates.Length; i++)
        {
            if (i == lastIdle || Weight(i) <= 0) continue;
            selected = i;
            if ((pick -= Weight(i)) <= 0) break;
        }
        lastIdle = selected;
        animator.CrossFadeInFixedTime(idleStates[selected], duration >= 0 ? duration : idleBlendDuration, 0, 0);
    }

    float Weight(int index) => idleWeights != null && index < idleWeights.Length ? Mathf.Max(0, idleWeights[index]) : 1;
}
