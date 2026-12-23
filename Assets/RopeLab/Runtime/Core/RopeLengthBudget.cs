using System;

namespace Forest.Ropes
{
    [Flags]
    public enum ReelLimit { None = 0, Empty = 1, Full = 2, Rate = 4 }

    // Rest metres, independent of the deformed centreline. Only the far end reels.
    public sealed class RopeLengthBudget
    {
        public double Fitted { get; }
        public double Total { get; }
        public double Minimum { get; }
        public double Active { get; private set; }
        public double Reserve => Total - Active;
        public double Granted { get; private set; }
        public ReelLimit Limit { get; private set; }
        readonly double speed;

        public RopeLengthBudget(double fitted, double minimum, double reserve, double metresPerSecond)
        {
            if (!(minimum > 0 && fitted >= minimum && reserve >= 0 && metresPerSecond >= 0 &&
                fitted+reserve < double.PositiveInfinity && metresPerSecond < double.PositiveInfinity))
                throw new ArgumentOutOfRangeException(nameof(fitted));
            Fitted = Active = fitted;
            Minimum = minimum;
            Total = fitted+reserve;
            speed = metresPerSecond;
        }

        public double MoveTo(double target, double seconds)
        {
            if (double.IsNaN(target) || double.IsInfinity(target) || !(seconds >= 0 && seconds < double.PositiveInfinity))
                throw new ArgumentOutOfRangeException();
            Limit = target > Total ? ReelLimit.Empty : target < Minimum ? ReelLimit.Full : ReelLimit.None;
            double delta = Math.Clamp(target,Minimum,Total)-Active;
            double step = speed*seconds;
            if (Math.Abs(delta) > step) Limit |= ReelLimit.Rate;
            double prior = Active;
            Active = Math.Clamp(Active+Math.Clamp(delta,-step,step),Minimum,Total);
            return Granted = Active-prior;
        }
    }
}
