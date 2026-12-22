using UnityEngine;

namespace Forest.RopeLab
{
    // A repeatable test motion authored in the sample's local T-pose frame.
    // The simulation reads the resulting bone transforms, never the animation curves.
    public sealed class ArmMotion : MonoBehaviour
    {
        [Range(0,1)] public float lift;
        public float breath;
        public Transform hips, leftUpper, leftLower, rightUpper, rightLower;
        Transform[] standingPose;

        void Awake()
        {
            var animator = GetComponent<Animator>();
            standingPose = new[] {
                hips, animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                animator.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                animator.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                animator.GetBoneTransform(HumanBodyBones.LeftFoot),
                animator.GetBoneTransform(HumanBodyBones.RightFoot)
            };
        }

        public void Apply()
        {
            if (standingPose != null)
                foreach (var bone in standingPose) bone.localRotation = Quaternion.identity;
            hips.localPosition = new Vector3(0,.965f + .007f * breath,0);
            Pose(leftUpper, leftLower, -1, lift);
            Pose(rightUpper, rightLower, 1, lift * .74f);
        }

        static void Pose(Transform upper, Transform lower, int side, float weight)
        {
            Vector3 axis = side * Vector3.right;
            upper.rotation = Quaternion.FromToRotation(axis,new Vector3(side * .13f, -.278f, .06f + .085f * weight));
            lower.rotation = Quaternion.FromToRotation(axis,new Vector3(side * .018f, .018f + .21f * weight, .30f));
        }
    }
}
