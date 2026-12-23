using System;
using NUnit.Framework;

namespace Forest.Ropes.Tests
{
    public class RopeLengthTests
    {
        const float Tick = 1f/120;

        static RopeInstance Fit(int turns)
        {
            var lengths = new float[turns];
            for (int i = 0; i < turns; i++) lengths[i] = .25f;
            return new RopeInstance(lengths,.36f,.06f,.9f);
        }

        [Test]
        public void ReelAccountsForEveryMetreAndReportsStops()
        {
            var reel = new RopeLengthBudget(2,1.5,.125,.5);
            Assert.AreEqual(.05,reel.MoveTo(3,.1),1e-9);
            Assert.AreEqual(ReelLimit.Empty|ReelLimit.Rate,reel.Limit);
            Assert.AreEqual(.075,reel.MoveTo(3,1),1e-9);
            Assert.AreEqual(0,reel.Reserve,1e-9);
            Assert.AreEqual(0,reel.MoveTo(3,1),1e-9);
            Assert.AreEqual(-.625,reel.MoveTo(1,2),1e-9);
            Assert.AreEqual(ReelLimit.Full,reel.Limit);
            Assert.AreEqual(2.125,reel.Active+reel.Reserve,1e-9);
            Assert.Throws<ArgumentOutOfRangeException>(() => reel.MoveTo(double.NaN,1));
        }

        [TestCase(7)]
        [TestCase(3)]
        public void ChangingDirectionAndReelingCannotLoseLengthOrReverseCoordinates(int count)
        {
            var rope = Fit(count);
            rope.Grab(1,.65f);
            for (int frame = 0; frame < 2400; frame++)
            {
                rope.Drag((float)Math.Sin(frame*.024)*.1f);
                rope.Measure(1,.24f+.025f*(float)Math.Cos(frame*.1));
                rope.Step(frame%240 < 120 ? 0 : 100,Tick,.38f,.8f);
                double sum = 0;
                for (int i = 0; i < count; i++)
                {
                    sum += rope.Read(i).rest;
                    Assert.Greater(rope.Coordinate(i,1),rope.Coordinate(i,0));
                    if (i > 0) Assert.AreEqual(rope.Coordinate(i-1,1),rope.Coordinate(i,0),1e-6);
                }
                Assert.AreEqual(rope.Budget.Total,sum+rope.Budget.Reserve,1e-6);
            }
        }

        [Test]
        public void SuddenReelStopAndExtremeDragKeepAsymmetricTurnsOrdered()
        {
            var rope = new RopeInstance(new[] {.4f,.005f,.02f,.8f,.03f},.36f,.1f,1000);
            rope.Grab(2,.7f);
            for (int i = 0; i < 80; i++)
            {
                rope.Drag(i%2 == 0 ? -1 : 1);
                rope.Step(i%2 == 0 ? 0 : 10,Tick,.2f,.5f);
                double sum = 0;
                for (int k = 0; k < rope.Count; k++)
                {
                    Assert.Greater(rope.Read(k).rest,0);
                    sum += rope.Read(k).rest;
                }
                Assert.AreEqual(rope.Budget.Active,sum,1e-6);
            }
        }

        [Test]
        public void SteadyMaterialSolveDoesNotAllocate()
        {
            var rope = Fit(7);
            rope.Step(1.75,Tick,.38f,1);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 240; i++)
            {
                rope.Measure(3,.25f+.02f*(i%2));
                rope.Step(1.75,Tick,.38f,1);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread()-before;
            Assert.AreEqual(0,bytes);
        }

        [Test]
        public void OverloadedTurnDrawsFromBothNeighboursAndTransmitsTension()
        {
            var rope = Fit(7);
            rope.Measure(3,.266f);
            for (int k = 0; k < 90; k++) rope.Step(1.75,Tick,.1f,1);
            Assert.Greater(rope.Read(3).rest,.255f);
            Assert.Greater(rope.Read(2).Tension,.001f);
            Assert.Greater(rope.Read(4).Tension,.001f);
            Assert.Greater(rope.Read(5).Tension,.0001f);
        }

        [Test]
        public void GrabMovesMaterialAndSticksAfterReleaseWithoutChangingOtherRope()
        {
            var band = Fit(7);
            var ties = Fit(3);
            float marker = band.Coordinate(3,.55f);
            band.Grab(3,.55f);
            band.Drag(.012f);
            for (int i = 0; i < 45; i++) band.Step(1.75,Tick,.45f,1);
            float held = band.Coordinate(3,.55f);
            Assert.Less(held,marker-.004f);
            band.Release();
            for (int i = 0; i < 150; i++) band.Step(1.75,Tick,.45f,1);
            float settled = band.Coordinate(3,.55f);
            Assert.Greater(settled,held);
            Assert.Less(settled,marker-.0001f);
            Assert.IsFalse(band.Read(3).sliding);
            Assert.AreEqual(.25f,ties.Read(0).rest);
            Assert.AreEqual(.75,ties.Budget.Active);
            for (int i = 0; i < 300; i++) band.Step(1.75,Tick,0,1);
            Assert.AreEqual(marker,band.Coordinate(3,.55f),.0001f);
        }

        [Test]
        public void StaticThresholdHoldsUntilSlipThenResticks()
        {
            var rope = Fit(3);
            rope.Measure(1,.254f);
            rope.Step(.75,Tick,1,1);
            Assert.AreEqual(0,rope.Read(0).transfer);
            rope.Measure(1,.258f);
            rope.Step(.75,Tick,1,1);
            Assert.Less(rope.Read(0).transfer,0);
            Assert.IsTrue(rope.Read(0).sliding);
            for (int i = 0; i < 120; i++) rope.Step(.75,Tick,1,1);
            Assert.IsFalse(rope.Read(0).sliding);
            Assert.Throws<ArgumentOutOfRangeException>(() => rope.Measure(1,float.NaN));
        }
    }
}
