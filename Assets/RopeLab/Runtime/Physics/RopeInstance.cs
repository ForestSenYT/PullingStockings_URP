using System;
using Unity.Profiling;

namespace Forest.Ropes
{
    public readonly struct RopeDiagnostics
    {
        public readonly float rest, length, strain, transfer;
        public readonly bool sliding;
        public float Tension => Math.Max(0,strain);

        internal RopeDiagnostics(double rest, double length, double transfer, bool sliding)
        {
            this.rest = (float)rest;
            this.length = (float)length;
            this.transfer = (float)transfer;
            strain = (float)(length/rest-1);
            this.sliding = sliding;
        }
    }

    // Coarse material solve. The cuts are material coordinates at sliding contacts
    // between successive turns. Moving one cut debits exactly what its neighbour gains.
    public sealed class RopeInstance
    {
        static readonly ProfilerMarker Solve = new ProfilerMarker("Rope.MaterialTransport");
        readonly double[] cuts, fitted, measured;
        readonly bool[] sliding;
        int grabbed = -1;
        double fraction, marker, displacement;
        public int Count => measured.Length;
        public RopeLengthBudget Budget { get; }
        public bool Held => grabbed >= 0;

        public RopeInstance(float[] turns, float maxTakeUp, float reserve, float speed)
        {
            if (turns == null || turns.Length < 2 || !(maxTakeUp >= 0 && maxTakeUp < 1))
                throw new ArgumentException("A continuous wrap needs at least two positive lengths and a finite take-up range.");
            measured = new double[turns.Length];
            fitted = new double[Count+1];
            sliding = new bool[Count+1];
            for (int i = 0; i < Count; i++)
            {
                if (!(turns[i] > 0 && turns[i] < float.PositiveInfinity))
                    throw new ArgumentOutOfRangeException(nameof(turns));
                measured[i] = turns[i];
                fitted[i+1] = fitted[i]+turns[i];
            }
            cuts = (double[])fitted.Clone();
            Budget = new RopeLengthBudget(cuts[Count],cuts[Count]*(1-maxTakeUp),reserve,speed);
        }

        public void Measure(int turn, float metres)
        {
            if (!(metres > 0 && metres < float.PositiveInfinity)) throw new ArgumentOutOfRangeException(nameof(metres));
            measured[turn] = metres;
        }

        public float Coordinate(int turn, float t) => (float)(cuts[turn]+Rest(turn)*Math.Clamp(t,0,1));
        public float Scale(int turn) => (float)(Rest(turn)/(fitted[turn+1]-fitted[turn]));
        public RopeDiagnostics Read(int turn) => new RopeDiagnostics(Rest(turn),measured[turn],
            cuts[turn+1]-fitted[turn+1]*Budget.Active/Budget.Fitted,sliding[turn+1]);
        double Rest(int i) => cuts[i+1]-cuts[i];

        public void Grab(int turn, float t)
        {
            if ((uint)turn >= Count || !(t >= 0 && t <= 1)) throw new ArgumentOutOfRangeException();
            grabbed = turn;
            fraction = t;
            marker = Coordinate(turn,t);
            displacement = 0;
        }

        public void Drag(float metres)
        {
            if (Held && !float.IsNaN(metres) && !float.IsInfinity(metres)) displacement = metres;
        }

        public void Release() => grabbed = -1;

        // Called once per fixed step. Feed the end, then transmit the imbalance
        // in both directions. A smaller kinetic threshold allows slip to persist.
        public void Step(double target, float seconds, float friction, float pressure)
        {
            if (!(seconds > 0 && seconds <= .1f) || !(friction >= 0 && friction <= 1 && pressure >= 0 && pressure <= 1))
                throw new ArgumentOutOfRangeException();
            using var scope = Solve.Auto();
            Budget.MoveTo(target,seconds);
            double scale = Budget.Active/Budget.Fitted;
            cuts[Count] = Budget.Active;
            double stick = friction*(.004+.024*pressure);
            double rate = 1-Math.Exp(-seconds*54);
            // A fast reel can sweep past several old cut positions. Project
            // all cuts into ordered intervals before evaluating any strain.
            for (int k = 1; k < Count; k++)
                cuts[k] = ClampCut(k,cuts[k],scale);
            for (int pass = 0; pass < 6; pass++)
            for (int j = 1; j < Count; j++)
            {
                int k = (pass&1) == 0 ? Count-j : j;
                double left = Rest(k-1), right = Rest(k);
                double drive = Stress(measured[k-1]/left-1)-Stress(measured[k]/right-1);
                double compliance = left*right/(left+right);
                if (grabbed == k || grabbed+1 == k)
                {
                    double w = grabbed == k ? 1-fraction : fraction;
                    double here = cuts[grabbed]+Rest(grabbed)*fraction;
                    drive += 2*w*(marker-displacement-here)/compliance;
                }
                double threshold = sliding[k] ? .55*stick : stick;
                sliding[k] = Math.Abs(drive) > threshold+1e-6;
                if (!sliding[k]) continue;
                double delta = (drive-Math.Sign(drive)*.55*stick)*compliance*rate;
                double next = ClampCut(k,cuts[k]+delta,scale);
                if (next == cuts[k]) sliding[k] = false;
                cuts[k] = next;
            }
        }

        double ClampCut(int k, double position, double scale)
        {
            double centre = fitted[k]*scale;
            double range = .065*scale*Math.Min(fitted[k]-fitted[k-1],fitted[k+1]-fitted[k]);
            return Math.Clamp(position,centre-range,centre+range);
        }

        // Slack straightens at much lower load than a taut strand stretches.
        static double Stress(double strain) => strain < 0 ? .18*strain : strain;
    }
}
