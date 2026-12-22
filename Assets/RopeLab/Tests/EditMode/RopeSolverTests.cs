using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Forest.Ropes.Tests
{
    public class RopeSolverTests
    {
        static readonly float3 A = new float3(-.8f,1.35f,0);
        static readonly float3 B = new float3(.8f,1.35f,0);

        [Test]
        public void FiniteSegmentQueriesCoverInteriorEndpointsParallelAndCollapsed()
        {
            float3 p = new float3(0,0,0), q = new float3(1,0,0);
            void Check(float3 a, float3 b, float expected)
            {
                var uv = RopeSolver.Closest(p,q,a,b);
                Assert.IsTrue(math.all(uv >= 0) && math.all(uv <= 1));
                float distance = math.distance(math.lerp(p,q,uv.x),math.lerp(a,b,uv.y));
                Assert.That(distance, Is.EqualTo(expected).Within(1e-5f));
            }
            Check(new float3(.5f,-1,0),new float3(.5f,1,0),0);
            Check(new float3(2,1,0),new float3(2,-1,0),1);
            Check(new float3(.6f,.1f,0),new float3(1.2f,.1f,0),.1f);
            Check(new float3(.3f,.1f,0),new float3(.3f,.1f,0),.1f);
            Assert.IsTrue(math.all(math.isfinite(RopeSolver.Closest(p,p,p,p))));
        }

        [Test]
        public void InteriorContactWorksWhenBothParticlesMiss()
        {
            using var rope = new RopeSolver(4,A,B);
            using var storage = new NativeArray<RopeCapsule>(1,Allocator.TempJob);
            var pose = storage;
            float3 c = new float3(0,1.32f,0);
            pose[0] = new RopeCapsule(c,c,.07f);
            var settings = RopeSettings.Default;
            for (int i = 0; i < 90; ++i)
                rope.Step(settings,1f/60,A,B,pose,pose);
            Assert.GreaterOrEqual(rope.Positions[1].y,1.32f+.07f+settings.radius-.002f);
            Assert.Greater(rope.Contacts[1].correction,0);
        }

        [Test]
        public void SixtySecondsWithMovingProxiesKeepsPinsAndSegmentClearance()
        {
            var settings = RopeSettings.Default;
            using var rope = new RopeSolver(settings.nodes,A,B);
            using var current = new NativeArray<RopeCapsule>(1,Allocator.TempJob);
            using var previous = new NativeArray<RopeCapsule>(1,Allocator.TempJob);
            var pose = current;
            var prev = previous;
            float peakDepth = 0, peakStretch = 0;
            int contactSteps = 0;
            for (int i = 0; i < 3600; i++)
            {
                float y = 1.13f + .14f * math.sin(i / 50f);
                pose[0] = new RopeCapsule(new float3(0,y,-.13f),new float3(0,y,.13f),.07f);
                if (i == 0) prev[0] = pose[0];
                rope.Step(settings,1f/60,A,B,prev,pose);
                prev[0] = pose[0];
                bool touched = false;
                for (int j = 0; j < rope.Count - 1; ++j)
                {
                    float3 p = rope.Positions[j], q = rope.Positions[j+1];
                    AssertFinite(p);
                    float2 uv = RopeSolver.Closest(p,q,pose[0].a,pose[0].b);
                    float d = math.distance(math.lerp(p,q,uv.x), math.lerp(pose[0].a,pose[0].b,uv.y));
                    peakDepth = math.max(peakDepth,.07f+settings.radius-d);
                    peakStretch = math.max(peakStretch,math.distance(p,q)*(rope.Count-1)/settings.restLength-1);
                    touched |= rope.Contacts[j].correction > 0;
                }
                if (touched) contactSteps++;
            }
            TestContext.WriteLine($"Contact steps {contactSteps}, peak depth {peakDepth:F6} m, peak stretch {peakStretch:P2}");
            Assert.That(contactSteps, Is.GreaterThan(500));
            Assert.That(peakDepth, Is.LessThan(.0036f));
            Assert.That(peakStretch, Is.LessThan(.10f));
            Assert.AreEqual(A,rope.Positions[0]);
            Assert.AreEqual(B,rope.Positions[settings.nodes-1]);
        }

        static void AssertFinite(float3 p)
        {
            if (!math.all(math.isfinite(p))) Assert.Fail("Non-finite position");
        }

        [Test]
        public void SoftGrabCanBeReleasedAndResetWithoutChangingParticleCount()
        {
            using var pose = new NativeArray<RopeCapsule>(0,Allocator.TempJob);
            using var rope = new RopeSolver(32,A,B);
            var settings = RopeSettings.Default;
            var target = new GrabTarget { active=true, fraction=.5f, position=new float3(0,1.4f,.25f) };
            for (int i=0;i<120;i++) rope.Step(settings,1f/60,A,B,pose,pose,target);
            Assert.That(rope.Positions[16].z,Is.GreaterThan(.12f));
            for (int i=0;i<240;i++) rope.Step(settings,1f/60,A,B,pose,pose);
            Assert.That(math.abs(rope.Positions[16].z),Is.LessThan(.01f));
            Assert.That(rope.Positions[16].y,Is.LessThan(A.y-.1f));
            rope.Reset(A,B);
            Assert.AreEqual(32,rope.Count);
            Assert.AreEqual(A,rope.Positions[0]);
            Assert.AreEqual(B,rope.Positions[31]);
        }

        [Test]
        public void BoneProxyFollowsTransformAndScale()
        {
            var go = new GameObject();
            try
            {
                var c = go.AddComponent<CapsuleCollider>();
                c.height = 2; c.radius = .1f;
                go.transform.localScale = new Vector3(2,1,1);
                go.transform.position = Vector3.right;
                var p = CharacterRopeRig.Sample(c);
                Assert.That(p.radius,Is.EqualTo(.2f).Within(1e-5));
                Assert.That(p.a.x,Is.EqualTo(1f).Within(1e-5));
                Assert.That(p.a.y,Is.EqualTo(-.8f).Within(1e-5));
                c.enabled = false;
                Assert.AreEqual(0,CharacterRopeRig.Sample(c).radius);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
