#if UNITY_EDITOR
using System.Collections;
using Forest.Ropes;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Forest.RopeLab.Tests
{
    public sealed class RopeStageTests
    {
        [UnityTest]
        public IEnumerator LiftContactPointerAndReplay()
        {
            yield return EditorSceneManager.LoadSceneInPlayMode("Assets/RopeLab/RopeLab.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            var demo = Object.FindAnyObjectByType<RopeLabControls>();
            Assert.IsNotNull(demo);
            Assert.IsTrue(demo.animator.isHuman);
            var rig = demo.rope.rig;
            Assert.AreEqual(14, rig.Count);
            demo.Restart(false);
            var solver = demo.rope.Solver;
            int count = solver.Count, center = count/2;
            var wrist = demo.animator.GetBoneTransform(HumanBodyBones.LeftHand);
            float startY = wrist.position.y, highY = startY;
            int hits = 0;
            float maxStretch = 0, maxDepth = 0;
            for (int i=0; i<360; i++)
            {
                demo.StepOnce();
                if (demo.ContactCount > 0) hits++;
                highY = Mathf.Max(highY,wrist.position.y);
                var points = solver.Positions;
                foreach (Collider proxy in rig.proxies)
                {
                    var c = CharacterRopeRig.Sample(proxy);
                    for (int j=0; j<count-1; j++)
                    {
                        float3 a = points[j], b = points[j+1];
                        if (!math.all(math.isfinite(a))) Assert.Fail("Diverged at step " + i);
                        float2 uv = RopeSolver.Closest(a,b,c.a,c.b);
                        float gap = math.distance(math.lerp(a,b,uv.x),math.lerp(c.a,c.b,uv.y)) - c.radius - demo.rope.settings.radius;
                        maxDepth = Mathf.Max(maxDepth,-gap);
                        maxStretch = Mathf.Max(maxStretch,math.distance(a,b)*(count-1)/demo.rope.settings.restLength-1);
                    }
                }
            }
            TestContext.WriteLine($"Touches {hits}/360, lift {highY-startY:F3} m, depth {maxDepth:F6} m, stretch {maxStretch:P1}");
            Assert.Greater(highY-startY,.1f);
            Assert.Greater(hits,100);
            Assert.Less(maxDepth,.0042f);
            Assert.Less(maxStretch,.10f);
            Assert.AreEqual(360,demo.rope.Steps);
            demo.IsPaused = true;
            Vector3 held = wrist.position;
            yield return null;
            yield return null;
            Assert.AreEqual(360,demo.rope.Steps);
            Assert.Less(Vector3.Distance(held,wrist.position),.0001f);
            Vector2 pixel = demo.view.WorldToScreenPoint(solver.Positions[center]);
            Assert.IsTrue(demo.TryGrab(pixel));
            Assert.IsTrue(demo.rope.IsGrabbing);
            float y0 = solver.Positions[center].y;
            demo.Drag(pixel + Vector2.up * (.1f*demo.view.pixelHeight));
            for (int i=0; i<45; i++) demo.StepOnce();
            Assert.Greater(solver.Positions[center].y, y0+.025f);
            demo.CancelGrab();
            Assert.IsFalse(demo.rope.IsGrabbing);
            demo.rope.Grab(.04f, new Vector3(10,20,10));
            for (int i=0; i<60; i++) demo.StepOnce();
            Assert.Less(Vector3.Distance(solver.Positions[2], demo.rope.startPin.position), .095f);
            demo.CancelGrab();
            demo.Restart(true);
            for (int i=0; i<360; i++) demo.StepOnce();
            var reference = solver.Positions[center];
            demo.Restart(true);
            for (int i=0; i<360; i++) demo.StepOnce();
            Assert.Less(math.distance(reference,solver.Positions[center]),1e-4f);
            Assert.IsFalse(demo.Replaying);
            Assert.IsFalse(demo.rope.IsGrabbing);
            Assert.AreEqual(count,solver.Count);
            var tube = demo.rope.tube.GetComponent<MeshFilter>().sharedMesh;
            Assert.AreEqual(count*(demo.rope.tube.sides+1),tube.vertexCount);
            Assert.Greater(tube.bounds.size.x,1.5f);
            demo.rope.enabled=false;
            Assert.IsFalse(solver.Positions.IsCreated);
            yield return null;
            demo.rope.enabled=true;
            yield return null;
            Assert.IsTrue(demo.rope.Solver.Positions.IsCreated);
            Assert.AreEqual(count, demo.rope.Solver.Count);
        }
    }
}
#endif
