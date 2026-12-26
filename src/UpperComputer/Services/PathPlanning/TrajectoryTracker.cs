using System;
using System.Collections.Generic;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// Maps a measured stage position onto the planned trajectory's timeline. The matched sample index only
    /// advances, and no faster than the axes, so a run can be followed on the plan even when the controller's
    /// timing differs from the model.
    /// </summary>
    public sealed class TrajectoryTracker
    {
        // The axes can lead the plan's time as well as lag it, the controller's RAPID moves ending sooner
        // than the model says. Samples later than this gate stay out of the search, which keeps a standstill
        // (dwell, exact stop) from matching a later pass through the same point; the factor leaves room for
        // that lead.
        private const double GateFactor = 2.0;
        private const double GateSlackMs = 300.0;

        // Late in a run the gate covers all that is left of the plan. Nearest alone then matches a cutting
        // position onto a RAPID move further on beside the same line (dp-stool.dxf: its last traverse lies
        // along a contour), never to come back. So the plan also advances no further than the axes travelled
        // since the last call plus this margin, several times the 0.15 mm a nearest sample shifts per call.
        private const double ReachSlackMm = 1.0;

        private readonly IReadOnlyList<TrajectorySample> _samples;
        private readonly double[] _pathMm;
        private int _index;
        private bool _hasPosition;
        private double _lastXMm;
        private double _lastYMm;

        public TrajectoryTracker(IReadOnlyList<TrajectorySample> samples)
        {
            _samples = samples ?? new TrajectorySample[0];
            _pathMm = new double[_samples.Count];
            for (int i = 1; i < _samples.Count; i++)
            {
                double dx = _samples[i].XMm - _samples[i - 1].XMm;
                double dy = _samples[i].YMm - _samples[i - 1].YMm;
                _pathMm[i] = _pathMm[i - 1] + Math.Sqrt(dx * dx + dy * dy);
            }
        }

        /// <summary>Time of the last sample; a run has ended once the axes rest there no earlier than this.</summary>
        public double TotalTimeMs
        {
            get { return _samples.Count == 0 ? 0.0 : _samples[_samples.Count - 1].TimeMs; }
        }

        /// <summary>
        /// Advances to the sample nearest to (xMm, yMm) between the last match and the time gate, preferring
        /// the earliest among equally distant ones, and no further along the plan than the axes travelled
        /// since the last call. Returns -1 when there are no samples.
        /// </summary>
        public int Advance(double xMm, double yMm, double activeElapsedMs)
        {
            if (_samples.Count == 0)
            {
                return -1;
            }

            double gateMs = Math.Max(0.0, activeElapsedMs) * GateFactor + GateSlackMs;
            double reachMm = double.PositiveInfinity;
            if (_hasPosition)
            {
                double travelledX = xMm - _lastXMm;
                double travelledY = yMm - _lastYMm;
                reachMm = _pathMm[_index] + Math.Sqrt(travelledX * travelledX + travelledY * travelledY) + ReachSlackMm;
            }
            _lastXMm = xMm;
            _lastYMm = yMm;
            _hasPosition = true;

            // Both the time and the distance along the plan only grow with the index.
            int lastIndex = _index;
            while (lastIndex + 1 < _samples.Count
                && _samples[lastIndex + 1].TimeMs <= gateMs
                && _pathMm[lastIndex + 1] <= reachMm)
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
