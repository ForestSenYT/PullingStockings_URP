using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.Ropes
{
    [DefaultExecutionOrder(300)]
    public sealed class RopeSimulationDriver : MonoBehaviour
    {
        public Transform startPin, endPin;
        public CharacterRopeRig rig;
        public RopeTubeRenderer tube;
        public RopeSettings settings = RopeSettings.Default;
        public bool drawGizmos = true;
        public RopeSolver Solver { get; private set; }
        public int Steps { get; private set; }
        public int DroppedSteps { get; private set; }
        public bool IsGrabbing => grab.active;
        public bool Paused { get; set; }
        public const float Tick = 1f / 60f;
        const int MaxCatchup = 6;
        NativeArray<RopeCapsule> poses, previousPose, nextPose;
        float3 lastA, lastB;
        float accumulator;
        GrabTarget grab;
        Vector3 requestedTarget;

        void OnEnable()
        {
            if (!startPin || !endPin || !tube)
            {
                Debug.LogError("Assign both pins and a tube renderer before enabling the rope.", this);
                enabled = false;
                return;
            }
            int n = rig ? rig.Count : 0;
            poses = new NativeArray<RopeCapsule>(n, Allocator.Persistent);
            previousPose = new NativeArray<RopeCapsule>(n, Allocator.Persistent);
            nextPose = new NativeArray<RopeCapsule>(n, Allocator.Persistent);
            Solver = new RopeSolver(Mathf.Clamp(settings.nodes, 8, 256), startPin.position, endPin.position);
            ResetRope();
        }

        public void ResetRope()
        {
            if (Solver == null) return;
            Release();
            accumulator = 0;
            Steps = DroppedSteps = 0;
            lastA = startPin.position;
            lastB = endPin.position;
            if (rig) rig.Sample(previousPose);
            Solver.Reset(lastA, lastB);
            tube.Render(Solver.Positions, settings.radius, settings.restLength);
        }

        public void Grab(float fraction, Vector3 target)
        {
            if (Solver == null) return;
            fraction = Mathf.Clamp01(fraction);
            if (!grab.active || fraction != grab.fraction)
            {
                float s = fraction * (Solver.Count - 1);
                int i = Mathf.Min((int)s, Solver.Count - 2);
                grab.position = math.lerp(Solver.Positions[i], Solver.Positions[i+1], s-i);
            }
            grab.active = true;
            grab.fraction = fraction;
            requestedTarget = target;
        }
        public void Release() => grab = default;

        void AdvanceGrab(Vector3 a, Vector3 b)
        {
            // Each side has a separate length budget at a fixed material grab point.
            Vector3 feasible = Vector3.Lerp(a, b, grab.fraction);
            float total = Mathf.Max(settings.restLength, Vector3.Distance(a,b));
            float left = total * grab.fraction, right = total - left;
            Vector3 p = requestedTarget;
            if ((p-a).sqrMagnitude > left*left || (p-b).sqrMagnitude > right*right)
            {
                float lo = 0, hi = 1;
                for (int i=0; i<12; i++)
                {
                    float t = (lo+hi)*.5f;
                    Vector3 q = Vector3.Lerp(feasible,p,t);
                    if ((q-a).sqrMagnitude > left*left || (q-b).sqrMagnitude > right*right) hi=t;
                    else lo=t;
                }
                p = Vector3.Lerp(feasible,p,lo);
            }
            grab.position = Vector3.MoveTowards(grab.position,p,2f*Tick);
        }

        void LateUpdate()
        {
            if (!Paused) Advance(Time.deltaTime);
        }

        public void Advance(float elapsed)
        {
            if (Solver == null || !startPin || !endPin) return;
            accumulator += elapsed;
            int count = Mathf.FloorToInt(accumulator / Tick);
            if (count < 1) return;
            accumulator -= count * Tick;
            DroppedSteps += Mathf.Max(0, count - MaxCatchup);
            count = Mathf.Min(count, MaxCatchup);
            if (rig) rig.Sample(poses);
            else for (int i = 0; i < poses.Length; i++) poses[i] = default;
            float3 targetA = startPin.position, targetB = endPin.position;
            for (int step = count; step > 0; step--)
            {
                float t = 1f / step;
                for (int i = 0; i < poses.Length; i++)
                {
                    var p = poses[i];
                    var prev = previousPose[i];
                    if (prev.radius <= 0) previousPose[i] = prev = p;
                    nextPose[i] = new RopeCapsule(math.lerp(prev.a, p.a, t), math.lerp(prev.b, p.b, t), p.radius);
                }
                lastA = math.lerp(lastA, targetA, t);
                lastB = math.lerp(lastB, targetB, t);
                if (grab.active) AdvanceGrab(lastA,lastB);
                Solver.Step(settings, Tick, lastA, lastB, previousPose, nextPose, grab);
                (previousPose, nextPose) = (nextPose, previousPose);
                Steps++;
            }
            tube.Render(Solver.Positions, settings.radius, settings.restLength);
        }

        void OnDisable()
        {
            Release();
            Solver?.Dispose();
            Solver = null;
            if (previousPose.IsCreated) previousPose.Dispose();
            if (nextPose.IsCreated) nextPose.Dispose();
            if (poses.IsCreated) poses.Dispose();
            if (tube) tube.Clear();
        }

        void OnDrawGizmos()
        {
            if (!drawGizmos) return;
            if (Solver == null)
            {
                if (!Application.isPlaying && startPin && endPin)
                {
                    Gizmos.color = new Color(1f,.39f,.08f);
                    Gizmos.DrawLine(startPin.position,endPin.position);
                }
                return;
            }
            Gizmos.color = Color.yellow;
            for (int i = 0; i < Solver.Count; i++) Gizmos.DrawSphere(Solver.Positions[i], settings.radius * .52f);
            Gizmos.color = Color.cyan;
            for (int i = 0; i < Solver.Contacts.Length; i++)
            {
                var c = Solver.Contacts[i];
                if (c.correction > 0) Gizmos.DrawRay(c.point, .08f * c.normal);
            }
        }
    }
}
