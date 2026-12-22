using NUnit.Framework;
using UnityEngine;

namespace Forest.Ropes.Tests
{
    public class RopeBundleTests
    {
        const int Samples = 152, Gather = 69;
        const float Tick = 1f/120;

        [Test]
        public void SlidingAHorizontalTurnPushesItsNeighboursAndRecovers()
        {
            var bundle = new RopeBundleSolver(Samples,Gather);
            bundle.Grab(false,2,1);
            bundle.Drag(1);
            float smallest = 1;
            for (int i = 0; i < 90; i++)
            {
                bundle.Advance(Tick,0,0);
                for (int row = 1; row < RopeBundleSolver.Rows; row++)
                for (int j = 0; j < Samples; j++)
                    smallest = Mathf.Min(smallest,1+bundle.Shift(row,j)-bundle.Shift(row-1,j));
            }
            TestContext.WriteLine($"Pushed row delta={bundle.Shift(3,1):F3}, minimum spacing={smallest:F4} pitches");
            Assert.Greater(bundle.Shift(3,1),.15f);
            Assert.Greater(bundle.Shift(3,Samples-1),.07f);
            Assert.Less(Mathf.Abs(bundle.Shift(1,1)),.001f);
            Assert.GreaterOrEqual(smallest,RopeBundleSolver.Diameter-.01f);
            bundle.Release();
            for (int i = 0; i < 160; i++) bundle.Advance(Tick,0,0);
            Assert.Less(Mathf.Abs(bundle.Shift(3,1)),.001f);
        }

        [Test]
        public void BindingAndRowsReactToEachOtherOnBothSides()
        {
            var bundle = new RopeBundleSolver(Samples,Gather);
            for (int i = 0; i < 120; i++) bundle.Advance(Tick,.7f,.2f);
            Assert.Greater(bundle.Contacts,0);
            Assert.Greater(bundle.Compression,.4f);
            Assert.Greater(bundle.Shift(0,Gather),.05f);
            Assert.Less(bundle.Shift(6,Gather+Samples/2),-.05f);
            bundle.Grab(false,3,Gather);
            bundle.Drag(1);
            for (int i = 0; i < 45; i++) bundle.Advance(Tick,.7f,0);
            Assert.Greater(bundle.BindingCenter,.03f);
            bundle.Grab(true,0,0);
            bundle.Drag(.8f);
            for (int i = 0; i < 30; i++) bundle.Advance(Tick,.7f,0);
            Assert.Greater(bundle.TieShift(1),.1f);
            Assert.Greater(bundle.TieShift(2),.05f);
            Assert.Greater(bundle.BindingOffset,.1f);
            bundle.Release();
            for (int i = 0; i < 180; i++) bundle.Advance(Tick,0,0);
            Assert.AreEqual(3,bundle.BindingHalfSpan,.001);
            Assert.AreEqual(0,bundle.BindingOffset,.001);
        }

        [Test]
        public void FrameRateDoesNotChangeTheFixedStepResult()
        {
            var a = new RopeBundleSolver(Samples,Gather);
            var b = new RopeBundleSolver(Samples,Gather);
            a.Grab(false,4,77);
            b.Grab(false,4,77);
            a.Drag(-.95f);
            b.Drag(-.95f);
            for (int i = 0; i < 30; i++) a.Advance(1f/30,.85f,0);
            for (int i = 0; i < 120; i++) b.Advance(Tick,.85f,0);
            for (int row = 0; row < RopeBundleSolver.Rows; row++)
            for (int j = 0; j < Samples; j++)
                Assert.AreEqual(a.Shift(row,j),b.Shift(row,j),1e-5f);
        }
    }
}
