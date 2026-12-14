using System;
using System.Collections.Generic;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// Maps a measured stage position onto the planned trajectory's timeline. The matched sample index only
    /// advances, so a run can be followed on the plan even when the controller's timing differs from the model.
    /// </summary>
    public sealed class TrajectoryTracker
    {
        // Below 100% feed override a run can only fall behind the plan, never get ahead of it. Samples later
        // than this gate stay out of the search, which keeps a standstill (dwell, exact stop) from matching a
        // later pass through the same point. The factor leaves room for timing differences in the model.
        private const double GateFactor = 2.0;
        private const double GateSlackMs = 300.0;

        private readonly IReadOnlyList<TrajectorySample> _samples;
        private int _index;

        public TrajectoryTracker(IReadOnlyList<TrajectorySample> samples)
        {
            _samples = samples ?? new TrajectorySample[0];
        }

        /// <summary>Time of the last sample; a run has ended once the axes rest there no earlier than this.</summary>
        public double TotalTimeMs
        {
            get { return _samples.Count == 0 ? 0.0 : _samples[_samples.Count - 1].TimeMs; }
        }

        /// <summary>
        /// Advances to the sample nearest to (xMm, yMm) between the last match and the time gate, preferring the
        /// earliest among equally distant ones. Returns -1 when there are no samples.
        /// </summary>
        public int Advance(double xMm, double yMm, double activeElapsedMs)
        {
            if (_samples.Count == 0)
            {
                return -1;
            }

            double gateMs = Math.Max(0.0, activeElapsedMs) * GateFactor + GateSlackMs;
            int lastIndex = _index;
            while (lastIndex + 1 < _samples.Count && _samples[lastIndex + 1].TimeMs <= gateMs)
            {
                lastIndex++;
            }

            int best = _index;
            double bestDistance = double.PositiveInfinity;
            for (int i = _index; i <= lastIndex; i++)
            {
                double dx = _samples[i].XMm - xMm;
                double dy = _samples[i].YMm - yMm;
                double distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            _index = best;
            return best;
        }
    }
}
