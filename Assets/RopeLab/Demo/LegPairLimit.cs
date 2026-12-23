#if UNITY_EDITOR
using UnityEngine;

namespace Forest.RopeLab
{
    // A preview-only pass on the evaluated humanoid pose. Work at the two actual
    // wrap anchors, so translating or turning the character as a whole is free.
    sealed class LegPairLimit
    {
        readonly RopeSection left, right;
        readonly Transform[] joints;
        readonly Quaternion[] original = new Quaternion[4], applied = new Quaternion[4];
        readonly float fittedDistance;
        bool changed;
        float exercise;

        public float Requested { get; private set; }
        public float Actual { get; private set; }
        public float Load => Mathf.Clamp01((Requested-Actual)/.04f);

        public LegPairLimit(RopeSection left, RopeSection right, Transform[] bones)
        {
            this.left = left;
            this.right = right;
            joints = new[] { bones[0],bones[1],bones[4],bones[5] };
            fittedDistance = Vector3.Distance(left.Center,right.Center);
        }

        // Normally the Animator has already overwritten last frame's rotations.
        // Only undo our own pose when animation is paused, refitting or exiting.
        public void Restore()
        {
            if (!changed) return;
            for (int i = 0; i < joints.Length; i++)
                if (joints[i] && joints[i].localRotation.Equals(applied[i]))
                    joints[i].localRotation = original[i];
            changed = false;
        }

        public void Apply(float dt, float pressure, float bindingLoad, bool testMotion, bool fullContact)
        {
            Restore();
            exercise = Mathf.MoveTowards(exercise,testMotion ? 1 : 0,dt*2.5f);
            for (int i = 0; i < joints.Length; i++) original[i] = joints[i].localRotation;
            Quaternion footA = joints[2].rotation, footB = joints[3].rotation;

            // Optional outward movement before the constraint. The same limit applies
            // to normal animation and to the test signal, with no change to Animator speed.
            if (exercise > 0)
            {
                Vector3 across = (right.Center-left.Center).normalized;
                float reach = Mathf.SmoothStep(0,.078f,exercise);
                Swing(joints[0],joints[2].position,-across*reach);
                Swing(joints[1],joints[3].position,across*reach);
                changed = true;
            }

            Requested = Vector3.Distance(left.Center,right.Center);
            // The two spans take up slack together. The binding's solved tension
            // contributes a small amount of additional take-up at high pressure.
            float slack = 1-pressure;
            float limit = fittedDistance + .10f*slack*slack - .004f*bindingLoad*pressure;
            float allowed = Mathf.Lerp(Requested,Mathf.Min(limit,Requested),Mathf.SmoothStep(0,1,pressure*2));
            for (int pass = 0; pass < 4; pass++)
            {
                Vector3 a = left.Center, b = right.Center;
                Vector3 direction = (b-a).normalized;
                Vector2 room = PairedRopeWrap.BindingRoom(left,right,direction,pressure);
                float distance = Vector3.Distance(a,b);
                float minimum = distance+room.x-room.y;
                // Even slack bindings have finite thickness. Starting inside
                // the thighs makes the very first sweep infeasible. The older
                // guide-only previews still blend out their lower limit.
                float lower = fullContact ? minimum :
                    Mathf.Lerp(Requested,minimum,Mathf.SmoothStep(0,1,pressure*2));
                float excess = distance-Mathf.Max(allowed,lower);
                if (Mathf.Abs(excess) < .00001f) break;
                Vector3 da = Vector3.ProjectOnPlane(direction,a-joints[0].position);
                Vector3 db = Vector3.ProjectOnPlane(direction,b-joints[1].position);
                float correction = excess/Mathf.Max(.1f,da.sqrMagnitude+db.sqrMagnitude);
                Swing(joints[0],a,da*correction);
                Swing(joints[1],b,-db*correction);
                changed = true;
            }
            Actual = Vector3.Distance(left.Center,right.Center);
            if (!changed) return;
            // Preserve the animated knee bend, bone lengths and foot orientations.
            joints[2].rotation = footA;
            joints[3].rotation = footB;
            for (int i = 0; i < joints.Length; i++) applied[i] = joints[i].localRotation;
        }

        static void Swing(Transform hip, Vector3 point, Vector3 displacement)
        {
            Vector3 arm = point-hip.position;
            hip.rotation = Quaternion.FromToRotation(arm,arm+displacement)*hip.rotation;
        }
    }
}
#endif
