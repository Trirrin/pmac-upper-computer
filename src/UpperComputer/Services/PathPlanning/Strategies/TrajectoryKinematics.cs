using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning.Strategies
{
    /// <summary>Contiguous C1-smooth chain of primitives inside a single contour (split at sharp corners).</summary>
    internal sealed class SmoothSubChain
    {
        private readonly List<PathPrimitive> _primitives;
        private readonly double[] _cumLengths;

        public int ContourIndex { get; }
        public IReadOnlyList<PathPrimitive> Primitives { get { return _primitives; } }
        public double TotalLengthMm { get { return _cumLengths[_cumLengths.Length - 1]; } }
        public GeoPoint StartPoint { get { return _primitives[0].Start; } }
        public GeoPoint EndPoint { get { return _primitives[_primitives.Count - 1].End; } }

        public SmoothSubChain(int contourIndex, List<PathPrimitive> primitives)
        {
            ContourIndex = contourIndex;
            _primitives = primitives;
            _cumLengths = new double[primitives.Count + 1];
            double acc = 0.0;
            for (int i = 0; i < primitives.Count; i++)
            {
                acc += primitives[i].Length;
                _cumLengths[i + 1] = acc;
            }
        }

        public GeoPoint EvaluatePosition(double sMm)
        {
            int idx;
            double localS;
            Locate(sMm, out idx, out localS);
            return _primitives[idx].EvaluateAtDistance(localS);
        }

        public GeoPoint EvaluateTangent(double sMm)
        {
            int idx;
            double localS;
            Locate(sMm, out idx, out localS);
            return _primitives[idx].TangentAtDistance(localS);
        }

        public double GetMaxCruiseSpeed(double feedrateMmPerSec, double maxAccelMmPerSec2)
        {
            double speed = feedrateMmPerSec;
            for (int i = 0; i < _primitives.Count; i++)
            {
                ArcPrimitive arc = _primitives[i] as ArcPrimitive;
                if (arc != null && arc.Radius > 1e-9)
                {
                    double curvSpeed = Math.Sqrt(maxAccelMmPerSec2 * arc.Radius);
                    if (curvSpeed < speed)
                    {
                        speed = curvSpeed;
                    }
                }
            }
            return Math.Max(0.5, speed);
        }

        private void Locate(double sMm, out int index, out double localS)
        {
            if (sMm <= 0.0)
            {
                index = 0;
                localS = 0.0;
                return;
            }
            if (sMm >= TotalLengthMm)
            {
                index = _primitives.Count - 1;
                localS = _primitives[index].Length;
                return;
            }

            int lo = 0;
            int hi = _primitives.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (_cumLengths[mid + 1] < sMm)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }
            index = lo;
            localS = Math.Max(0.0, Math.Min(_primitives[lo].Length, sMm - _cumLengths[lo]));
        }
    }

    /// <summary>
    /// Exact 1D rest-to-rest arc-length velocity profile (trapezoidal or raised-cosine S-curve).
    /// <paramref name="timeScale"/> slows the whole profile down uniformly (speeds divided by it), used to honour
    /// PMAC's minimum time per blended move segment.
    /// </summary>
    internal sealed class ArcLengthVelocityProfile
    {
        private readonly double _distance;
        private readonly double _vPeak;
        private readonly double _tRamp;
        private readonly double _tCruise;
        private readonly bool _sCurve;
        private readonly double _timeScale;

        public double TotalDistanceMm { get { return _distance; } }
        public double PeakSpeedMmPerSec { get { return _vPeak / _timeScale; } }
        public double TotalTimeSec { get { return (2.0 * _tRamp + _tCruise) * _timeScale; } }

        public ArcLengthVelocityProfile(
            double distanceMm,
            double cruiseSpeedMmPerSec,
            double maxAccelMmPerSec2,
            int accelTimeMs,
            int sCurveTimeMs,
            double timeScale = 1.0)
        {
            _distance = Math.Max(0.0, distanceMm);
            _sCurve = sCurveTimeMs > 0;
            _timeScale = timeScale > 0.0 && !double.IsNaN(timeScale) && !double.IsInfinity(timeScale) ? timeScale : 1.0;

            if (_distance <= 1e-12)
            {
                _vPeak = 0.0;
                _tRamp = 0.0;
                _tCruise = 0.0;
                return;
            }

            double vTarget = Math.Max(0.1, cruiseSpeedMmPerSec);
            double aMax = Math.Max(1.0, maxAccelMmPerSec2);
            double taMinSec = Math.Max(0.005, accelTimeMs / 1000.0);

            // Peak acceleration factor: 1.0 for linear ramp, pi/2 for raised-cosine S-curve.
            double peakFactor = _sCurve ? (Math.PI * 0.5) : 1.0;
            double tRampForTarget = Math.Max(taMinSec, peakFactor * vTarget / aMax);
            double rampDistFull = vTarget * tRampForTarget; // sum of accel + decel distances = 2 * (0.5 * v * tRamp)

            if (rampDistFull <= _distance)
            {
                _vPeak = vTarget;
                _tRamp = tRampForTarget;
                _tCruise = (_distance - rampDistFull) / _vPeak;
            }
            else
            {
                // Short move: triangular / pure S-curve with zero cruise phase.
                double effectiveAvgAccel = Math.Min(aMax / peakFactor, vTarget / taMinSec);
                effectiveAvgAccel = Math.Max(1e-3, effectiveAvgAccel);
                _vPeak = Math.Sqrt(_distance * effectiveAvgAccel);
                if (_vPeak > vTarget)
                {
                    _vPeak = vTarget;
                }
                _tRamp = _distance / _vPeak;
                _tCruise = 0.0;
            }
        }

        public void Evaluate(double timeSec, out double sMm, out double vMmPerSec, out double aMmPerSec2)
        {
            vMmPerSec = 0.0;
            aMmPerSec2 = 0.0;
            if (_distance <= 1e-12 || TotalTimeSec <= 1e-12)
            {
                sMm = _distance;
                return;
            }

            double total = TotalTimeSec;
            if (timeSec <= 0.0)
            {
                sMm = 0.0;
                return;
            }
            if (timeSec >= total)
            {
                sMm = _distance;
                return;
            }

            timeSec /= _timeScale;
            double sRamp = 0.5 * _vPeak * _tRamp;

            if (timeSec < _tRamp)
            {
                EvaluateRampUp(timeSec, out sMm, out vMmPerSec, out aMmPerSec2);
            }
            else if (timeSec <= _tRamp + _tCruise)
            {
                sMm = sRamp + _vPeak * (timeSec - _tRamp);
                vMmPerSec = _vPeak;
            }
            else
            {
                double sFromEnd;
                double vEnd;
                double aEnd;
                EvaluateRampUp(total / _timeScale - timeSec, out sFromEnd, out vEnd, out aEnd);
                sMm = _distance - sFromEnd;
                vMmPerSec = vEnd;
                aMmPerSec2 = -aEnd;
            }

            vMmPerSec /= _timeScale;
            aMmPerSec2 /= _timeScale * _timeScale;
        }

        private void EvaluateRampUp(double t, out double s, out double v, out double a)
        {
            if (_tRamp <= 1e-12)
            {
                s = 0.0;
                v = _vPeak;
                a = 0.0;
                return;
            }

            if (_sCurve)
            {
                double phase = Math.PI * t / _tRamp;
                v = _vPeak * 0.5 * (1.0 - Math.Cos(phase));
                s = _vPeak * 0.5 * (t - (_tRamp / Math.PI) * Math.Sin(phase));
                a = _vPeak * 0.5 * (Math.PI / _tRamp) * Math.Sin(phase);
            }
            else
            {
                double slope = _vPeak / _tRamp;
                v = slope * t;
                s = 0.5 * slope * t * t;
                a = slope;
            }
        }
    }

    internal static class TrajectoryKinematics
    {
        /// <summary>
        /// Conservative minimum block time for programs PMAC must calculate on the fly (CIRCLE, PVT, and
        /// short LINEAR/SPLINE blocks). Turbo PMAC User Manual p.340: a move whose trajectory is not calculated
        /// by the time it should start aborts the program; the limit is application-dependent ("generally
        /// several hundred blocks per second") and should be given at least 25% margin. 10 ms (100 blocks/s)
        /// matches the default segmentation time I5113 = 10 ms; not measured on hardware.
        /// </summary>
        public const double MinimumSafeBlockMs = 10.0;

        public const string ShortBlockTimeDiagnosticCode = "SHORT_BLOCK_TIME";

        public static void AddShortBlockTimeWarning(List<PlanDiagnostic> diagnostics, double blockTimeMs, string subject)
        {
            if (blockTimeMs < MinimumSafeBlockMs && !ContainsCode(diagnostics, ShortBlockTimeDiagnosticCode))
            {
                diagnostics.Add(new PlanDiagnostic(
                    DiagnosticSeverity.Warning,
                    ShortBlockTimeDiagnosticCode,
                    string.Format(
                        "{0} 为 {1:0.###} ms，低于 PMAC 安全最小块时间 {2:0} ms，实机运行可能因来不及计算下一段而中止（User Manual p.340）。",
                        subject,
                        blockTimeMs,
                        MinimumSafeBlockMs)));
            }
        }

        public static bool ContainsCode(List<PlanDiagnostic> diagnostics, string code)
        {
            if (diagnostics == null)
            {
                return false;
            }
            for (int i = 0; i < diagnostics.Count; i++)
            {
                if (string.Equals(diagnostics[i].Code, code, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Turbo PMAC User Manual p.276: the acceleration time (the larger of TA or 2*TS) is the minimum time for
        /// an individual blended move or blended move segment.
        /// </summary>
        public static double MinimumBlendedSegmentTimeMs(PathPlanningOptions options)
        {
            return Math.Max(options.AccelTimeMs, 2 * options.SCurveTimeMs);
        }

        /// <summary>
        /// Builds the profile for a blended LINEAR/CIRCLE sub-chain, stretched so no primitive runs faster than
        /// PMAC's minimum time per blended move segment (dense polylines would otherwise be simulated too fast).
        /// </summary>
        public static ArcLengthVelocityProfile CreateBlendedMoveProfile(
            SmoothSubChain chain,
            PathPlanningOptions options,
            double cruiseSpeedMmPerSec)
        {
            ArcLengthVelocityProfile nominal = new ArcLengthVelocityProfile(
                chain.TotalLengthMm,
                cruiseSpeedMmPerSec,
                options.MaxAccelMmPerSec2,
                options.AccelTimeMs,
                options.SCurveTimeMs);

            double nominalMs = nominal.TotalTimeSec * 1000.0;
            double floorMs = chain.Primitives.Count * MinimumBlendedSegmentTimeMs(options);
            if (nominalMs >= floorMs || nominalMs <= 1e-9)
            {
                return nominal;
            }

            return new ArcLengthVelocityProfile(
                chain.TotalLengthMm,
                cruiseSpeedMmPerSec,
                options.MaxAccelMmPerSec2,
                options.AccelTimeMs,
                options.SCurveTimeMs,
                floorMs / nominalMs);
        }

        public static double TurningAngleDeg(GeoPoint tangentA, GeoPoint tangentB)
        {
            double dot = tangentA.X * tangentB.X + tangentA.Y * tangentB.Y;
            if (dot > 1.0) dot = 1.0;
            if (dot < -1.0) dot = -1.0;
            return Math.Acos(dot) * 180.0 / Math.PI;
        }

        public static List<SmoothSubChain> SplitSmoothSubChains(PathContour contour, double cornerExactStopAngleDeg)
        {
            List<SmoothSubChain> chains = new List<SmoothSubChain>();
            if (contour == null || contour.Primitives.Count == 0)
            {
                return chains;
            }

            List<PathPrimitive> current = new List<PathPrimitive> { contour.Primitives[0] };
            for (int i = 1; i < contour.Primitives.Count; i++)
            {
                PathPrimitive prev = contour.Primitives[i - 1];
                PathPrimitive next = contour.Primitives[i];
                double turn = TurningAngleDeg(prev.TangentAtEnd(), next.TangentAtStart());
                if (turn > cornerExactStopAngleDeg + 1e-6)
                {
                    chains.Add(new SmoothSubChain(contour.Index, current));
                    current = new List<PathPrimitive> { next };
                }
                else
                {
                    current.Add(next);
                }
            }

            chains.Add(new SmoothSubChain(contour.Index, current));
            return chains;
        }

        public static void AppendRapidMove(
            List<MotionBlock> blocks,
            List<TrajectorySample> samples,
            ref double currentTimeMs,
            ref GeoPoint currentPos,
            GeoPoint targetPos,
            int contourIndex,
            PathPlanningOptions options)
        {
            double dist = PathPrimitive.Distance(currentPos, targetPos);
            if (dist < 1e-6)
            {
                currentPos = new GeoPoint(targetPos.X, targetPos.Y);
                return;
            }

            blocks.Add(new RapidBlock(contourIndex, currentPos, targetPos, options.RapidSpeedMmPerSec));
            blocks.Add(new DwellBlock(contourIndex, targetPos, 0.0));

            ArcLengthVelocityProfile profile = new ArcLengthVelocityProfile(
                dist,
                options.RapidSpeedMmPerSec,
                options.MaxAccelMmPerSec2,
                options.AccelTimeMs,
                options.SCurveTimeMs);

            double totalMs = Math.Max(options.SimulationSampleIntervalMs, profile.TotalTimeSec * 1000.0);
            int steps = Math.Max(1, (int)Math.Ceiling(totalMs / options.SimulationSampleIntervalMs));
            double ux = (targetPos.X - currentPos.X) / dist;
            double uy = (targetPos.Y - currentPos.Y) / dist;

            int startStep = samples.Count == 0 ? 0 : 1;
            for (int k = startStep; k <= steps; k++)
            {
                double localSec = profile.TotalTimeSec * k / steps;
                double s, v, a;
                profile.Evaluate(localSec, out s, out v, out a);
                double x = currentPos.X + ux * s;
                double y = currentPos.Y + uy * s;
                samples.Add(new TrajectorySample(
                    currentTimeMs + localSec * 1000.0,
                    x,
                    y,
                    ux * v,
                    uy * v,
                    Math.Abs(a),
                    true,
                    -1));
            }

            currentTimeMs += profile.TotalTimeSec * 1000.0;
            currentPos = new GeoPoint(targetPos.X, targetPos.Y);
        }

        public static void SampleSmoothSubChain(
            SmoothSubChain chain,
            ArcLengthVelocityProfile profile,
            List<TrajectorySample> samples,
            ref double currentTimeMs,
            double sampleIntervalMs)
        {
            double totalMs = profile.TotalTimeSec * 1000.0;
            int steps = Math.Max(2, (int)Math.Ceiling(totalMs / sampleIntervalMs));

            int startStep = samples.Count == 0 ? 0 : 1;
            for (int k = startStep; k <= steps; k++)
            {
                double localSec = profile.TotalTimeSec * k / steps;
                double s, v, a;
                profile.Evaluate(localSec, out s, out v, out a);
                GeoPoint p = chain.EvaluatePosition(s);
                GeoPoint t = chain.EvaluateTangent(s);
                samples.Add(new TrajectorySample(
                    currentTimeMs + localSec * 1000.0,
                    p.X,
                    p.Y,
                    t.X * v,
                    t.Y * v,
                    Math.Abs(a),
                    false,
                    chain.ContourIndex));
            }

            currentTimeMs += totalMs;
        }

        /// <summary>Evaluates a 2D cubic Hermite piece on normalized parameter tau in [0, 1] over duration T (seconds).</summary>
        public static void EvaluateCubicHermite(
            GeoPoint p0,
            GeoPoint p1,
            GeoPoint v0,
            GeoPoint v1,
            double durationSec,
            double tau,
            out double x,
            out double y,
            out double vx,
            out double vy,
            out double accelMag)
        {
            double t = Math.Max(0.0, Math.Min(1.0, tau));
            double t2 = t * t;
            double t3 = t2 * t;

            double h00 = 2.0 * t3 - 3.0 * t2 + 1.0;
            double h10 = t3 - 2.0 * t2 + t;
            double h01 = -2.0 * t3 + 3.0 * t2;
            double h11 = t3 - t2;

            x = h00 * p0.X + h10 * durationSec * v0.X + h01 * p1.X + h11 * durationSec * v1.X;
            y = h00 * p0.Y + h10 * durationSec * v0.Y + h01 * p1.Y + h11 * durationSec * v1.Y;

            if (durationSec <= 1e-12)
            {
                vx = v1.X;
                vy = v1.Y;
                accelMag = 0.0;
                return;
            }

            double dh00 = 6.0 * t2 - 6.0 * t;
            double dh10 = 3.0 * t2 - 4.0 * t + 1.0;
            double dh01 = -6.0 * t2 + 6.0 * t;
            double dh11 = 3.0 * t2 - 2.0 * t;

            vx = (dh00 * p0.X + dh10 * durationSec * v0.X + dh01 * p1.X + dh11 * durationSec * v1.X) / durationSec;
            vy = (dh00 * p0.Y + dh10 * durationSec * v0.Y + dh01 * p1.Y + dh11 * durationSec * v1.Y) / durationSec;

            double ddh00 = 12.0 * t - 6.0;
            double ddh10 = 6.0 * t - 4.0;
            double ddh01 = -12.0 * t + 6.0;
            double ddh11 = 6.0 * t - 2.0;

            double invT2 = 1.0 / (durationSec * durationSec);
            double ax = (ddh00 * p0.X + ddh10 * durationSec * v0.X + ddh01 * p1.X + ddh11 * durationSec * v1.X) * invT2;
            double ay = (ddh00 * p0.Y + ddh10 * durationSec * v0.Y + ddh01 * p1.Y + ddh11 * durationSec * v1.Y) * invT2;
            accelMag = Math.Sqrt(ax * ax + ay * ay);
        }

        public static void SampleCubicHermiteSegment(
            GeoPoint p0,
            GeoPoint p1,
            GeoPoint v0,
            GeoPoint v1,
            double durationMs,
            int contourIndex,
            List<TrajectorySample> samples,
            ref double currentTimeMs,
            double sampleIntervalMs)
        {
            double durationSec = durationMs / 1000.0;
            int steps = Math.Max(2, (int)Math.Ceiling(durationMs / sampleIntervalMs));
            int startStep = samples.Count == 0 ? 0 : 1;

            for (int k = startStep; k <= steps; k++)
            {
                double tau = (double)k / steps;
                double x, y, vx, vy, accel;
                EvaluateCubicHermite(p0, p1, v0, v1, durationSec, tau, out x, out y, out vx, out vy, out accel);
                samples.Add(new TrajectorySample(
                    currentTimeMs + durationMs * tau,
                    x,
                    y,
                    vx,
                    vy,
                    accel,
                    false,
                    contourIndex));
            }

            currentTimeMs += durationMs;
        }
    }
}
