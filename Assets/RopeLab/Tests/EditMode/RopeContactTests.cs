using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Forest.Ropes.Tests
{
    public class RopeContactTests
    {
        const float Tick = RopeContactWorld.Tick, R = .005f;
        static NativeArray<float3> Points(params float3[] p) => new NativeArray<float3>(p,Allocator.TempJob);
        static void Translate(NativeArray<float3> p, float3 d)
        {
            for (int i = 0; i < p.Length; i++) p[i] += d;
        }

        static void Stage(RopeContactWorld world, NativeArray<float3> a, NativeArray<float3> b,
            int ticks = 1)
        {
            world.Stage(0,a);
            world.Stage(1,b);
            world.Advance(ticks*Tick,RopeDynamics.Default);
        }

        static float Distance(RopeContactWorld world, int i, int j)
        {
            float3 a = world.Position(i), b = world.Position(world.Next(i));
            float3 c = world.Position(j), d = world.Position(world.Next(j));
            float2 uv = RopeSolver.Closest(a,b,c,d);
            return distance(lerp(a,b,uv.x),lerp(c,d,uv.y));
        }

        [Test]
        public void HashIncludesEveryBruteForceContactOnceEvenForLongOrCollapsedSegments()
        {
            const int n = 32;
            var specs = new RopeStrand[n];
            var random = new Random(45871);
            for (int i = 0; i < n; i++) specs[i] = new RopeStrand(2,R,false,0);
            using var world = new RopeContactWorld(specs);
            using var buffer = new NativeArray<float3>(2,Allocator.TempJob);
            var line = buffer;
            for (int i = 0; i < n; i++)
            {
                line[0] = random.NextFloat3(-.02f,.02f);
                line[1] = i == 0 ? new float3(-4,0,0) : i%5 == 0 ? line[0] : random.NextFloat3(-.02f,.02f);
                world.Stage(i,line);
            }
            world.Advance(0,RopeDynamics.Default);
            var pairs = new HashSet<int2>();
            for (int i = 0; i < world.Stats.pairs; i++)
            {
                var p = world.Candidate(i);
                Assert.Less(p.x,p.y);
                Assert.IsTrue(pairs.Add(p));
            }
            int hits = 0;
            for (int i = 0; i < n*2; i += 2)
            for (int j = i+2; j < n*2; j += 2)
            {
                if (Distance(world,i,j) > 2*R) continue;
                Assert.IsTrue(pairs.Contains(int2(i,j)));
                hits++;
            }
            Assert.Greater(hits,25);
            Assert.Greater(world.Stats.longEdges,0);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HairpinSeparatesButAdjacentAndClosedSeamEdgesAreExcluded(bool closed)
        {
            using var world = new RopeContactWorld(new RopeStrand(5,R,closed));
            using var line = Points(float3(-.03f,0,0),float3(.03f,0,0),float3(.03f,.006f,0),
                float3(-.03f,.006f,0),float3(-.06f,.003f,0));
            world.Stage(0,line);
            var settings = RopeDynamics.Default;
            settings.bending = 0;
            world.Advance(0,settings);
            Assert.AreEqual(closed ? 0 : -1,world.Next(4));
            Assert.Greater(Distance(world,0,2),1.8f*R);
            for (int k = 0; k < world.Stats.pairs; k++)
            {
                int2 pair = world.Candidate(k);
                Assert.AreNotEqual(world.Next(pair.x),pair.y);
                Assert.AreNotEqual(world.Next(pair.y),pair.x);
            }
        }

        [Test]
        public void TwoMobileStrandsShareCorrectionWithoutArtificiallyLockingFreeContact()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R));
            using var a = Points(float3(-.04f,.002f,0),float3(.04f,.002f,0));
            using var b = Points(float3(0,0,-.04f),float3(0,0,.04f));
            Stage(world,a,b);
            Assert.Greater(world.Position(0).y,.005f);
            Assert.Less(world.Position(2).y,-.003f);
            Assert.AreEqual(2*R,Distance(world,0,2),.00001f);
            Translate(a,float3(0,.1f,0));
            Stage(world,a,b);
            Assert.AreEqual(0,world.Stats.between);
            Assert.AreEqual(0,world.Stats.retained);
        }

        [TestCase(0f)]
        [TestCase(.5f)]
        public void SweptCapsulesStopFastCrossingWithTangentialMotion(float lateral)
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.05f,.05f,0),float3(.05f,.05f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            Stage(world,a,b);
            Translate(a,float3(lateral*.04f,-.1f,0));
            Stage(world,a,b);
            Assert.Greater(world.Stats.impacts,0);
            Assert.Greater(world.Position(0).y+world.Position(1).y,0);
            Assert.GreaterOrEqual(Distance(world,0,2),1.95f*R);
            Assert.AreEqual(0,world.Stats.rollbacks);
        }

        [Test]
        public void LowerFrictionLetsTheSameLoadSlideFurtherOnAnIncline()
        {
            float Run(float grip)
            {
                using var world = new RopeContactWorld(new RopeStrand(2,R),
                    new RopeStrand(2,R,inverseMass:0,friction:float2(grip,.6f*grip)));
                var incline = Unity.Mathematics.quaternion.RotateX(.42f);
                float3 normal = mul(incline,float3(0,1,0));
                float3 downhill = mul(incline,float3(0,0,1));
                float3 across = float3(.04f,0,0);
                using var a = Points(.007f*normal-across,.007f*normal+across);
                using var b = Points(-.05f*downhill,.05f*downhill);
                Stage(world,a,b);
                Translate(a,.0012f*downhill);
                Stage(world,a,b);
                Assert.AreEqual(1,world.Stats.retained);
                return dot(.5f*(world.Position(0)+world.Position(1)),downhill);
            }
            float free = Run(0), smooth = Run(.04f), rough = Run(.85f);
            Assert.AreEqual(.0012f,free,.00001f);
            Assert.Greater(free,smooth);
            Assert.Greater(smooth,rough+.0003f);
        }

        [Test]
        public void PinnedSweepRejectsPartialPenetrationWithoutAnAuthoredOrder()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R,false,0),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.04f,.016f,0),float3(.04f,.016f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            Stage(world,a,b);
            Translate(a,float3(0,-.014f,0));
            Stage(world,a,b);
            Assert.Greater(world.Stats.impacts,0);
            Assert.Greater(world.Stats.rollbacks,0);
            Assert.AreEqual(.016f,world.Position(0).y,1e-6f);
            Translate(a,float3(0,.014f,0));
            Stage(world,a,b);
            Assert.AreEqual(0,world.Stats.rollbacks);
            Assert.AreEqual(1,world.Stats.ticks);
        }

        [Test]
        public void SlidingStopsAtIntervalEndWhileFreeContactCanDisengage()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.02f,.012f,0),float3(.02f,.012f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            world.AddCrossing(0,2,float3(0,1,0),RopeCrossingMode.Sliding,.5f);
            Stage(world,a,b);
            Translate(a,float3(.015f,0,0));
            Stage(world,a,b);
            Assert.AreEqual(-.005f,world.Position(0).x,.00001f);
            Translate(a,float3(.015f,0,0));
            Stage(world,a,b);
            Assert.AreEqual(0,world.Position(0).x,.00001f);
            Assert.AreEqual(0,world.Stats.rollbacks);
        }

        [Test]
        public void ContactResticksAfterSlidingAndTransfersRollingTorque()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.035f,.007f,0),float3(.035f,.007f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            Stage(world,a,b);
            Translate(b,float3(0,0,.003f));
            Stage(world,a,b);
            Assert.AreEqual(1,world.Stats.retained);
            Assert.AreEqual(1,world.Stats.sliding);
            Assert.Greater(world.Stats.peakTwist,.00001f);
            for (int i = 0; i < 24; i++) Stage(world,a,b);
            Assert.AreEqual(1,world.Stats.sticking);
            Assert.AreEqual(0,world.Stats.sliding);
        }

        [TestCase(RopeCrossingMode.Sliding)]
        [TestCase(RopeCrossingMode.Locked)]
        [TestCase(RopeCrossingMode.Releasable)]
        public void PrescribedOrderSurvivesReversePullAndOnlyReleasableCanUnlock(RopeCrossingMode mode)
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.05f,.015f,0),float3(.05f,.015f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            int id = world.AddCrossing(0,2,float3(0,1,0),mode,.5f);
            Stage(world,a,b);
            for (int j = 0; j < 15; j++)
            {
                Translate(a,float3(.0005f,-.0015f,0));
                Stage(world,a,b);
                Assert.Greater(world.Position(0).y+world.Position(1).y,0);
            }
            Assert.AreEqual(mode == RopeCrossingMode.Releasable,world.ReleaseCrossing(id));
            if (mode != RopeCrossingMode.Sliding) Assert.AreEqual(0,(world.Position(0).x+world.Position(1).x)*.5f,.00001f);
        }

        [Test]
        public void LockedMaterialCrossesSampleBoundaryAndCannotBeReeledAwayUntilReleased()
        {
            using var world = new RopeContactWorld(new RopeStrand(3,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.015f,.012f,0),float3(.005f,.012f,0),float3(.025f,.012f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            int id = world.AddCrossing(0,3,float3(0,1,0),RopeCrossingMode.Releasable,float2(.75f,.5f));
            world.Stage(0,a,new[] { 0f,.02f,.04f });
            world.Stage(1,b);
            world.Advance(Tick,RopeDynamics.Default);
            world.Stage(0,a,new[] { 0f,.01f,.04f });
            world.Advance(Tick,RopeDynamics.Default);
            Assert.AreEqual(0,world.Stats.rollbacks);
            float t = (.015f-world.Material(1))/(world.Material(2)-world.Material(1));
            Assert.Greater(t,0);
            Assert.Less(t,1);
            Assert.AreEqual(0,lerp(world.Position(1),world.Position(2),t).x,1e-5f);
            world.Stage(0,a,new[] { 0f,.004f,.008f });
            world.Advance(Tick,RopeDynamics.Default);
            Assert.AreEqual(1,world.Stats.rollbacks);
            Assert.GreaterOrEqual(world.Material(2),.015f);
            Assert.IsTrue(world.ReleaseCrossing(id));
            world.Advance(Tick,RopeDynamics.Default);
            Assert.AreEqual(0,world.Stats.rollbacks);
            Assert.AreEqual(.008f,world.Material(2),1e-6f);
        }

        [Test]
        public void TrefoilPresetMaintainsThreeCrossingsThroughLoadUnloadAndUnlock()
        {
            const int count = 96;
            using var world = new RopeContactWorld(new RopeStrand(count,R,true));
            using var storage = new NativeArray<float3>(count,Allocator.TempJob);
            var path = storage;
            var ids = new int[3];
            var anchors = new float2[3];
            // Three identical lobes of a closed trefoil, projected onto XZ.
            // At each crossing the descending arc passes beneath the next lobe.
            float3 plane = float3(1,0,1);
            for (int frame = 0; frame <= 96; frame++)
            {
                float pull = max(0,sin(PI*frame/72f));
                for (int i = 0; i < count; i++)
                {
                    float t = 2*PI*(i+.2f)/count;
                    path[i] = float3((sin(t)+2*sin(2*t))*(.032f+.002f*pull),
                        -sin(3*t)*(.009f-.006f*pull),(cos(t)-2*cos(2*t))*.032f);
                }
                if (frame == 0)
                for (int k = 0; k < 3; k++)
                {
                    int upper = 27+32*k, lower = (67+32*k)%count;
                    anchors[k] = RopeSolver.Closest(plane*path[upper],plane*path[upper+1],
                        plane*path[lower],plane*path[lower+1]);
                    ids[k] = world.AddCrossing(upper,lower,float3(0,1,0),
                        RopeCrossingMode.Releasable,anchors[k]);
                }
                if (frame == 73)
                    foreach (int id in ids) Assert.IsTrue(world.ReleaseCrossing(id));
                world.Stage(0,path);
                world.Advance(Tick,RopeDynamics.Default);
                Assert.AreEqual(count,world.Count);
                Assert.AreEqual(0,world.Stats.rollbacks);
                if (frame > 72) continue;
                for (int k = 0; k < 3; k++)
                {
                    int upper = 27+32*k, lower = (67+32*k)%count;
                    var a = lerp(world.Position(upper),world.Position(upper+1),anchors[k].x);
                    var b = lerp(world.Position(lower),world.Position(lower+1),anchors[k].y);
                    Assert.GreaterOrEqual(a.y-b.y,1.9f*R);
                    Assert.Less(length(plane*(a-b)),.1f*R);
                }
            }
            foreach (int id in ids) Assert.IsFalse(world.ReleaseCrossing(id));
        }

        [Test]
        public void ThreeStrandsHoldLayerOrderWithoutDroppingContacts()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R),new RopeStrand(2,R));
            using var top = Points(float3(-.04f,.011f,0),float3(.04f,.011f,0));
            using var centre = Points(float3(0,0,-.04f),float3(0,0,.04f));
            using var bottom = Points(float3(-.04f,-.011f,.001f),float3(.04f,-.011f,-.001f));
            world.AddCrossing(0,2,float3(0,1,0),RopeCrossingMode.Sliding,.5f);
            world.AddCrossing(2,4,float3(0,1,0),RopeCrossingMode.Sliding,.5f);
            for (int i = 0; i < 30; i++)
            {
                if (i < 12)
                {
                    Translate(top,float3(0,-.0006f,0));
                    Translate(bottom,float3(0,.0006f,0));
                }
                world.Stage(2,bottom);
                Stage(world,top,centre);
                Assert.AreEqual(0,world.Stats.rollbacks);
                Assert.Greater(world.Position(0).y-world.Position(2).y,1.9f*R);
                Assert.Greater(world.Position(2).y-world.Position(4).y,1.9f*R);
            }
            Assert.AreEqual(2,world.Stats.between);
            Assert.Greater(world.Stats.retained,0);
        }

        [Test]
        public void CachedBoundsWakeBeforeTwoSeparatedStrandsTouch()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.04f,.03f,0),float3(.04f,.03f,0));
            using var b = Points(float3(0,0,-.04f),float3(0,0,.04f));
            Stage(world,a,b);
            int reused = 0;
            for (int i = 0; i < 48; i++)
            {
                Translate(a,float3(0,-.0005f,0));
                Stage(world,a,b);
                reused += world.Stats.reused;
                Assert.GreaterOrEqual(Distance(world,0,2),1.99f*R);
            }
            Assert.Greater(reused,0);
            Assert.AreEqual(1,world.Stats.between);
        }

        [Test]
        public void MovingFrameKeepsRestingContactsStableAcrossRefreshRates()
        {
            using var slow = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var fast = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.035f,.007f,0),float3(.035f,.007f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            Stage(slow,a,b);
            Stage(fast,a,b);
            for (int i = 1; i <= 120; i++)
            {
                Translate(a,float3(.00003f,0,0));
                Stage(fast,a,b);
                if (i%4 != 0) continue;
                Stage(slow,a,b,4);
                Assert.Less(distance(fast.Position(0),slow.Position(0)),.001f*R);
            }
            for (int i = 0; i < 60; i++) Stage(fast,a,b);
            float3 rest = fast.Position(0);
            float3 offset = float3(2,-1,4);
            var frame = Unity.Mathematics.quaternion.RotateZ(.83f);
            using var pa = Points(offset+mul(frame,a[0]),offset+mul(frame,a[1]));
            using var pb = Points(offset+mul(frame,b[0]),offset+mul(frame,b[1]));
            fast.Stage(0,pa);
            fast.Stage(1,pb);
            for (int i = 0; i < 120; i++)
            {
                fast.Advance(Tick,RopeDynamics.Default,offset,frame);
                Assert.Less(distance(offset+mul(frame,rest),fast.Position(0)),.01f*R);
                Assert.AreEqual(0,fast.Stats.impacts);
            }
        }

        [Test]
        public void BendingSoftensSharpCornerAndStraightUnequalChordsRemainStraight()
        {
            using var world = new RopeContactWorld(new RopeStrand(3,R));
            using var a = Points(float3(-.02f,0,0),float3(0,.02f,0),float3(.02f,0,0));
            world.Stage(0,a);
            var settings = RopeDynamics.Default;
            settings.bending = 1;
            world.Advance(0,settings);
            Assert.Less(world.Position(1).y,.019f);
            using var line = new RopeContactWorld(new RopeStrand(3,R));
            using var b = Points(float3(-.004f,0,0),float3(0),float3(.03f,0,0));
            line.Stage(0,b);
            line.Advance(0,settings);
            Assert.Less(length(line.Position(1)),.00001f);
        }

        [Test]
        public void MaterialSlipUsesOnlyTheAffectedTurnAndReportsARealShortage()
        {
            using var world = new RopeContactWorld(new RopeStrand(5,R,false,0,2));
            using var a = Points(float3(0),float3(.036f,0,0),float3(.04f,0,0),float3(.06f,0,0),float3(.08f,0,0));
            var coordinates = new [] {0f,.02f,.04f,.06f,.08f};
            world.Stage(0,a,coordinates);
            world.Advance(Tick,RopeDynamics.Default);
            Assert.Greater(world.Stats.beforeSlip,.7f);
            Assert.LessOrEqual(world.Stats.peakStrain,.05f);
            Assert.Greater(world.Material(1),.034f);
            for (int i = 2; i < 5; i++) Assert.AreEqual(coordinates[i],world.Material(i),1e-6f);
            Assert.AreEqual(0,world.Stats.shortage);
            coordinates[4] = .07f;
            world.Stage(0,a,coordinates);
            world.Advance(Tick,RopeDynamics.Default);
            Assert.AreEqual(.07f,world.Material(4));
            Assert.Greater(world.Stats.shortage,.007f);
            Assert.Greater(world.Stats.peakStrain,.3f);
        }

        [Test]
        public void LimitedCatchupReachesCurrentPoseAndKeepsOnlyTheFractionalTick()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R,false,0));
            using var path = Points(float3(0,0,0),float3(.03f,0,0));
            world.Stage(0,path);
            world.Advance(Tick,RopeDynamics.Default);
            Translate(path,float3(0,.002f,0));
            world.Stage(0,path);
            world.Advance(10.5f*Tick,RopeDynamics.Default,0,Unity.Mathematics.quaternion.identity,1);
            Assert.AreEqual(1,world.Stats.ticks);
            Assert.AreEqual(9,world.Stats.droppedTicks);
            Assert.Less(distance(path[0],world.Position(0)),1e-7f);
            world.Advance(.25f*Tick,RopeDynamics.Default);
            Assert.AreEqual(0,world.Stats.ticks);
            Assert.AreEqual(0,world.Stats.droppedTicks);
            world.Advance(.5f*Tick,RopeDynamics.Default);
            Assert.AreEqual(1,world.Stats.ticks);
        }

        [Test]
        public void WarmWorldReusesBuffersAndLimitsCatchup()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.035f,.007f,0),float3(.035f,.007f,0));
            using var b = Points(float3(0,0,-.05f),float3(0,0,.05f));
            for (int i = 0; i < 5; i++) Stage(world,a,b);
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 240; i++) Stage(world,a,b);
            long bytes = System.GC.GetAllocatedBytesForCurrentThread()-before;
            Assert.AreEqual(0,bytes);
            Stage(world,a,b,24);
            Assert.AreEqual(8,world.Stats.ticks);
            Assert.AreEqual(16,world.Stats.droppedTicks);
        }

        [Test]
        public void ImpossiblePinnedOrderAndInvalidTargetsKeepCommittedPositions()
        {
            using var world = new RopeContactWorld(new RopeStrand(2,R,false,0),new RopeStrand(2,R,false,0));
            using var a = Points(float3(-.02f,.015f,0),float3(.02f,.015f,0));
            using var b = Points(float3(0,0,-.02f),float3(0,0,.02f));
            Stage(world,a,b);
            world.AddCrossing(0,2,float3(0,1,0),RopeCrossingMode.Sliding,.5f);
            float3 saved = world.Position(0);
            Translate(a,float3(0,-.05f,0));
            Stage(world,a,b);
            Assert.Greater(world.Stats.retries,0);
            Assert.Greater(world.Stats.rollbacks,0);
            Assert.AreEqual(saved,world.Position(0));
            Translate(a,float3(float.NaN,0,0));
            Stage(world,a,b);
            Assert.AreEqual(1,world.Stats.invalid);
            Assert.AreEqual(saved,world.Position(0));
        }
    }
}
