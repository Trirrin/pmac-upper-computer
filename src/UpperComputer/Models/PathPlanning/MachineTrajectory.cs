using System;
using System.Collections.Generic;

namespace UpperComputer.Models.PathPlanning
{
    /// <summary>
    /// One sample the controller's data gathering took while a program ran: where the axes were, and
    /// where they were commanded to be. Time is counted from the start of the gathering, by the
    /// controller's servo counter, which is gathered with the positions.
    /// </summary>
    public sealed class MachineTrajectorySample
    {
        public double TimeMs { get; }
        public double XMm { get; }
        public double YMm { get; }
        public double CommandedXMm { get; }
        public double CommandedYMm { get; }

        /// <summary>A position on a RAPID move between contours: it is not on the drawing.</summary>
        public bool IsRapid { get; }

        public MachineTrajectorySample(
            double timeMs,
            double xMm,
            double yMm,
            double commandedXMm,
            double commandedYMm,
            bool isRapid)
        {
            TimeMs = timeMs;
            XMm = xMm;
            YMm = yMm;
            CommandedXMm = commandedXMm;
            CommandedYMm = commandedYMm;
            IsRapid = isRapid;
        }
    }

    /// <summary>The samples the controller took while one program ran, from its start to its end.</summary>
    public sealed class MachineTrajectoryRecord
    {
        public MotionPlan Plan { get; }
        public int ProgramNumber { get; }
        public DateTime StartedAt { get; }

        /// <summary>
        /// True when the program ran from the rotary buffer, its lines entered while it ran; its program
        /// number is then 0, the number PMAC gives the rotary program.
        /// </summary>
        public bool IsStreamed { get; }

        /// <summary>True when the program reached its end; false when it was stopped or could no longer be watched.</summary>
        public bool CompletedNormally { get; }

        public IReadOnlyList<MachineTrajectorySample> Samples { get; }

        /// <summary>Time between two samples: I5049 servo cycles of the controller.</summary>
        public double SamplePeriodMs { get; }

        /// <summary>True when the record stops before the run did, because a page of the buffer did not come back whole.</summary>
        public bool IsTruncated { get; }

        /// <summary>
        /// Samples the buffer wrapped over before they were read, so the record has gaps of that many
        /// periods.
        /// </summary>
        public int LostSamples { get; }

        public double DurationMs
        {
            get { return Samples.Count == 0 ? 0.0 : Samples[Samples.Count - 1].TimeMs; }
        }

        public MachineTrajectoryRecord(
            MotionPlan plan,
            int programNumber,
            DateTime startedAt,
            bool completedNormally,
            IReadOnlyList<MachineTrajectorySample> samples,
            double samplePeriodMs,
            bool isTruncated,
            int lostSamples,
            bool isStreamed = false)
        {
            if (plan == null) throw new ArgumentNullException("plan");
            Plan = plan;
            ProgramNumber = programNumber;
            StartedAt = startedAt;
            IsStreamed = isStreamed;
            CompletedNormally = completedNormally;
            Samples = samples ?? new MachineTrajectorySample[0];
            SamplePeriodMs = samplePeriodMs;
            IsTruncated = isTruncated;
            LostSamples = lostSamples;
        }
    }

    /// <summary>A recorded position on the drawing, and how far it lies from the planned path.</summary>
    public sealed class MachineDeviation
    {
        public MachineTrajectorySample Sample { get; }
        public double ErrorMm { get; }

        /// <summary>The point of the planned path nearest to the recorded position.</summary>
        public GeoPoint NearestPoint { get; }

        /// <summary>True when that nearest point lies on an arc, false when it lies on a line.</summary>
        public bool OnArc { get; }

        /// <summary>How far the axes were from where the controller commanded them to be at this sample.</summary>
        public double FollowingErrorMm { get; }

        /// <summary>
        /// Mean speed since the previous recorded position on the drawing; null for the first one and for the
        /// first after a RAPID move, which has no neighbour before it on the path.
        /// </summary>
        public double? SpeedMmPerSec { get; }

        /// <summary>
        /// False when the axes rested on a position that was recorded before: the statistics count each
        /// position once.
        /// </summary>
        public bool IsCounted { get; }

        public MachineDeviation(
            MachineTrajectorySample sample,
            double errorMm,
            GeoPoint nearestPoint,
            bool onArc,
            double followingErrorMm,
            double? speedMmPerSec,
            bool isCounted)
        {
            if (sample == null) throw new ArgumentNullException("sample");
            if (nearestPoint == null) throw new ArgumentNullException("nearestPoint");
            Sample = sample;
            ErrorMm = errorMm;
            NearestPoint = new GeoPoint(nearestPoint.X, nearestPoint.Y);
            OnArc = onArc;
            FollowingErrorMm = followingErrorMm;
            SpeedMmPerSec = speedMmPerSec;
            IsCounted = isCounted;
        }
    }

    public sealed class MachineTrajectoryReport
    {
        public MachineTrajectoryRecord Record { get; }

        /// <summary>Over every counted position on the drawing: its distance from the planned path.</summary>
        public TrajectoryComparisonReport Overall { get; }

        /// <summary>Over the counted positions nearest to a line of the drawing.</summary>
        public TrajectoryComparisonReport OnLines { get; }

        /// <summary>Over the counted positions nearest to an arc of the drawing.</summary>
        public TrajectoryComparisonReport OnArcs { get; }

        /// <summary>Over the counted positions: their distance from where the controller commanded the axes.</summary>
        public TrajectoryComparisonReport FollowingError { get; }

        /// <summary>Recorded positions on RAPID moves, which take part in none of the statistics.</summary>
        public int RapidSampleCount { get; }

        /// <summary>The recorded positions on the drawing, in the order they were recorded.</summary>
        public IReadOnlyList<MachineDeviation> Deviations { get; }

        /// <summary>The counted deviation with the largest error; null when nothing on the drawing was recorded.</summary>
        public MachineDeviation Worst { get; }

        public MachineTrajectoryReport(
            MachineTrajectoryRecord record,
            TrajectoryComparisonReport overall,
            TrajectoryComparisonReport onLines,
            TrajectoryComparisonReport onArcs,
            TrajectoryComparisonReport followingError,
            int rapidSampleCount,
            IReadOnlyList<MachineDeviation> deviations,
            MachineDeviation worst)
        {
            if (record == null) throw new ArgumentNullException("record");
            Record = record;
            Overall = overall ?? new TrajectoryComparisonReport(0.0, 0.0, 0.0, 0.0, 0, new double[0]);
            OnLines = onLines ?? new TrajectoryComparisonReport(0.0, 0.0, 0.0, 0.0, 0, new double[0]);
            OnArcs = onArcs ?? new TrajectoryComparisonReport(0.0, 0.0, 0.0, 0.0, 0, new double[0]);
            FollowingError = followingError ?? new TrajectoryComparisonReport(0.0, 0.0, 0.0, 0.0, 0, new double[0]);
            RapidSampleCount = rapidSampleCount;
            Deviations = deviations ?? new MachineDeviation[0];
            Worst = worst;
        }
    }
}
