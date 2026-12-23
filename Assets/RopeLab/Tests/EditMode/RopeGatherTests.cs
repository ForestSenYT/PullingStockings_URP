using NUnit.Framework;
using Unity.Mathematics;
using static Unity.Mathematics.math;
using static Forest.Ropes.RopeGatherSolver;

namespace Forest.Ropes.Tests
{
    public class RopeGatherTests
    {
        static void Fit(RopeGatherSolver solver, float skew = 0)
        {
            for (int s = 0; s < Spans; s++)
            for (int i = 0; i < SpanNodes; i++)
            {
                float u = (i-SpanNodes/2)/(float)(SpanNodes/2);
                float side = s%2 == 0 ? 1 : -1;
                float row = s/2-3;
                solver.Guide(s,i,float3(side*u*7,-side*(3+1.5f*u*u)+skew*row,row));
            }
        }

        static void Run(RopeGatherSolver solver, int ticks, float pressure, int stride = 2)
        {
            for (int i = 0; i < ticks; i += stride)
                solver.Advance(Step*stride,pressure,0,.28f,.61f,.38f);
        }

        static float Depth(RopeGatherSolver solver)
        {
            int i = 6*SpanNodes+SpanNodes/2;
            return solver.Position(i+SpanNodes).y-solver.Position(i).y;
        }

        static float WorstOverlap(RopeGatherSolver solver)
        {
            float worst = 0;
            for (int i = 0; i < Count; i++)
            for (int j = max(i+1,RingStart); j < Count; j++)
            {
                if (i >= RingStart && (i-RingStart)/RingNodes == (j-RingStart)/RingNodes) continue;
                float radius = ((i < RingStart ? RopeBundleSolver.Diameter : RopeBundleSolver.TieDiameter)
                    + RopeBundleSolver.TieDiameter)*.5f;
                float3 p = solver.Position(i), q = solver.Position(Next(i));
                float3 a = solver.Position(j), b = solver.Position(Next(j));
                float2 uv = RopeSolver.Closest(p,q,a,b);
                worst = max(worst,radius-distance(lerp(p,q,uv.x),lerp(a,b,uv.y)));
            }
            return worst;
        }

        [Test]
        public void TighteningMovesTheSpansAndReleaseRecovers()
        {
            using var solver = new RopeGatherSolver();
            Fit(solver);
            Run(solver,60,0);
            float loose = solver.Current.length, depth = Depth(solver), idle = solver.Load;
            Run(solver,120,1);
            var tight = solver.Current;
            float error = WorstOverlap(solver);
            TestContext.WriteLine($"Length {loose:F3} -> {tight.length:F3} target {tight.target:F3}, " +
                $"depth {depth:F3} -> {Depth(solver):F3}, load {idle:F3} -> {solver.Load:F3}, " +
                $"peak strain {tight.peakStrain:P2}, overlap {error:F4}, contacts {tight.contacts}");
            Assert.Less(tight.length,loose*.9f);
            Assert.Less(Depth(solver),depth-.5f);
            Assert.Greater(solver.Load,idle+.05f);
            Assert.Greater(tight.contacts,0);
            Assert.Less(error,.04f);
            Assert.Less(tight.peakStrain,.05f);
            Assert.Less(abs(tight.length/tight.target-1),.02f);
            Run(solver,180,0);
            Assert.That(Depth(solver),Is.EqualTo(depth).Within(.15f));
            Assert.Less(solver.Load,idle+.05f);
        }

        [Test]
        public void FittedSideCapsulesPushTheOuterBindingsAndReceiveSlide()
        {
            using var solver = new RopeGatherSolver(2);
            Fit(solver);
            for (int s = 0; s < Spans; s++)
            for (int i = 0; i < 2; i++)
                solver.ArcPoint(s,i,float3(20+s,i,0));
            Run(solver,90,.85f);
            float clearance = .5f*(RopeBundleSolver.Diameter+RopeBundleSolver.TieDiameter);
            for (int side = 0; side < 2; side++)
            {
                int start = RingStart+side*2*RingNodes;
                float3 top = solver.Position(start);
                for (int i = start+1; i < start+RingNodes; i++)
                    if (solver.Position(i).z < top.z) top = solver.Position(i);
                float3 p = top-float3(0,0,clearance-.16f);
                float3 a = p-float3(0,.45f,0), b = p+float3(0,.45f,0);
                solver.ArcPoint(side,0,a);
                solver.ArcPoint(side,1,b);
                Run(solver,2,.85f);
                Assert.Greater(solver.Current.arcContacts,0);
                float dist = float.MaxValue;
                for (int i = start; i < start+RingNodes; i++)
                {
                    float3 c = solver.Position(i), d = solver.Position(Next(i));
                    float2 uv = RopeSolver.Closest(a,b,c,d);
                    dist = min(dist,distance(lerp(a,b,uv.x),lerp(c,d,uv.y)));
                }
                float push = solver.TakeSlide(Count+2*side)+solver.TakeSlide(Count+2*side+1);
                TestContext.WriteLine($"Side {side}: separation {dist:F3} pitches, reaction {push:F3}");
                Assert.Greater(dist,clearance-.025f);
                Assert.Less(push,-.001f);
                Assert.AreEqual(0,solver.TakeSlide(Count+2*side));
                var bundle = new RopeBundleSolver(152,69);
                int sample = side*76+30;
                bundle.Push(0,sample,push);
                bundle.Advance(Step,0,0);
                Assert.Less(bundle.Shift(0,sample),0);
            }
        }

        [Test]
        public void BendingSmoothsTheLoopUnderTheSameLoad()
        {
            using var soft = new RopeGatherSolver();
            using var firm = new RopeGatherSolver();
            Fit(soft);
            Fit(firm);
            for (int i = 0; i < 60; i++)
            {
                float p = saturate(i/30f);
                soft.Advance(2*Step,p,0,.28f,.25f,.38f);
                firm.Advance(2*Step,p,0,.28f,.98f,.38f);
            }
            Assert.Less(firm.Current.bendEnergy,soft.Current.bendEnergy);
            Assert.AreEqual(soft.Current.target,firm.Current.target,1e-4f);
        }

        [Test]
        public void RepeatedPullsKeepTheBindingOnTheBundle()
        {
            using var solver = new RopeGatherSolver();
            Fit(solver,.1f);
            float worst = 0, strain = 0;
            for (int frame = 0; frame < 360; frame++)
            {
                float t = frame*(2*PI/120);
                float pressure = .5f-.5f*cos(t);
                Fit(solver,.1f*cos(t));
                solver.Advance(Step*2,pressure,float3(.35f,.25f,.2f)*sin(t),.28f,.61f,.38f);
                strain = max(strain,solver.Current.peakStrain);
                if (frame%30 == 0) worst = max(worst,WorstOverlap(solver));
                for (int i = RingStart; i < Count; i++)
                {
                    float3 p = solver.Position(i);
                    Assert.IsTrue(all(isfinite(p)) && lengthsq(p) < 100);
                }
            }
            TestContext.WriteLine($"Peak strain {strain:P2}, sampled overlap {worst:F4} pitches");
            Assert.Less(strain,.10f);
            Assert.Less(worst,.05f);
            Assert.Less(solver.Load,.10f);
        }

        [Test]
        public void AsymmetricFitUsesTheCrossingsAndClosesEachRing()
        {
            using var solver = new RopeGatherSolver();
            Fit(solver,.35f);
            Run(solver,90,.85f);
            for (int k = 0; k < Rings; k++)
            {
                int start = RingStart+k*RingNodes;
                Assert.AreEqual(start,Next(start+RingNodes-1));
                float2 lo = solver.Position(start).yz, hi = lo;
                for (int j = start; j < start+RingNodes; j++)
                {
                    float2 p = solver.Position(j).yz;
                    if (p.y < lo.y) lo = p;
                    if (p.y > hi.y) hi = p;
                }
                Assert.Greater(hi.x-lo.x,.4f);
            }
        }

        [Test]
        public void SameFixedTicksAtThirtyAndOneHundredTwentyFrames()
        {
            using var slow = new RopeGatherSolver();
            using var fast = new RopeGatherSolver();
            Fit(slow);
            Fit(fast);
            Run(slow,60,.85f,4);
            Run(fast,60,.85f,1);
            Assert.AreEqual(fast.Load,slow.Load,1e-4f);
            for (int i = 0; i < Count; i++)
                Assert.Less(distance(slow.Position(i),fast.Position(i)),1e-4f);
        }
    }
}
