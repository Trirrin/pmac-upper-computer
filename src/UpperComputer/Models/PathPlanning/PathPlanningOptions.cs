using System;
using UpperComputer.Models;

namespace UpperComputer.Models.PathPlanning
{
    public sealed class PmacEmitOptions
    {
        public int ProgramNumber { get; set; } = 10;
        public int CoordinateSystem { get; set; } = 1;
        public bool EmitSetupHeader { get; set; } = true;
        public bool EmitGatherCommands { get; set; }
        public bool ReturnToOriginAtEnd { get; set; }

        public PmacEmitOptions Clone()
        {
            return new PmacEmitOptions
            {
                ProgramNumber = ProgramNumber,
                CoordinateSystem = CoordinateSystem,
                EmitSetupHeader = EmitSetupHeader,
                EmitGatherCommands = EmitGatherCommands,
                ReturnToOriginAtEnd = ReturnToOriginAtEnd
            };
        }
    }

    public sealed class PathPlanningOptions
    {
        public WorkspaceMappingOptions Mapping { get; set; } = new WorkspaceMappingOptions();
        public double ChainToleranceMm { get; set; } = 0.05;
        public string SequencerId { get; set; } = "nearest-neighbor";
        public string StrategyId { get; set; } = "pmac-linear-circle";
        public GeoPoint StartPositionMm { get; set; } = new GeoPoint(0, 0);

        public double FeedrateMmPerSec { get; set; } = 25.0;
        public double RapidSpeedMmPerSec { get; set; } = 30.0;
        public double MaxAccelMmPerSec2 { get; set; } = 200.0;
        public int AccelTimeMs { get; set; } = 100;
        public int SCurveTimeMs { get; set; } = 50;
        public double SegmentationTimeMs { get; set; } = 10.0;
        public double CornerExactStopAngleDeg { get; set; } = 30.0;
        public double MaxChordErrorMm { get; set; } = 0.02;
        public double SplineSegmentTimeMs { get; set; } = 20.0;
        public bool EnableSplinePreCompensation { get; set; }
        public double SelfInterpCycleMs { get; set; } = 10.0;
        public double PulseStepMm { get; set; } = 0.1;
        public double SimulationSampleIntervalMs { get; set; } = 5.0;
        public PmacEmitOptions Emit { get; set; } = new PmacEmitOptions();

        public PathPlanningOptions Clone()
        {
            return new PathPlanningOptions
            {
                Mapping = Mapping != null ? Mapping.Clone() : new WorkspaceMappingOptions(),
                ChainToleranceMm = ChainToleranceMm,
                SequencerId = SequencerId,
                StrategyId = StrategyId,
                StartPositionMm = StartPositionMm != null ? new GeoPoint(StartPositionMm.X, StartPositionMm.Y) : new GeoPoint(0, 0),
                FeedrateMmPerSec = FeedrateMmPerSec,
                RapidSpeedMmPerSec = RapidSpeedMmPerSec,
                MaxAccelMmPerSec2 = MaxAccelMmPerSec2,
                AccelTimeMs = AccelTimeMs,
                SCurveTimeMs = SCurveTimeMs,
                SegmentationTimeMs = SegmentationTimeMs,
                CornerExactStopAngleDeg = CornerExactStopAngleDeg,
                MaxChordErrorMm = MaxChordErrorMm,
                SplineSegmentTimeMs = SplineSegmentTimeMs,
                EnableSplinePreCompensation = EnableSplinePreCompensation,
                SelfInterpCycleMs = SelfInterpCycleMs,
                PulseStepMm = PulseStepMm,
                SimulationSampleIntervalMs = SimulationSampleIntervalMs,
                Emit = Emit != null ? Emit.Clone() : new PmacEmitOptions()
            };
        }

        public PathPlanningOptions Sanitized()
        {
            PathPlanningOptions copy = Clone();
            copy.ChainToleranceMm = Math.Max(0.0, copy.ChainToleranceMm);
            copy.FeedrateMmPerSec = Clamp(copy.FeedrateMmPerSec, 0.5, 50.0);
            copy.RapidSpeedMmPerSec = Clamp(copy.RapidSpeedMmPerSec, 1.0, 50.0);
            copy.MaxAccelMmPerSec2 = Clamp(copy.MaxAccelMmPerSec2, 5.0, 2000.0);
            copy.AccelTimeMs = (int)Math.Round(Clamp(copy.AccelTimeMs, 5.0, 2000.0));
            copy.SCurveTimeMs = (int)Math.Round(Clamp(copy.SCurveTimeMs, 0.0, 1000.0));
            if (copy.AccelTimeMs < 2 * copy.SCurveTimeMs)
            {
                copy.SCurveTimeMs = copy.AccelTimeMs / 2;
            }
            copy.SegmentationTimeMs = Clamp(copy.SegmentationTimeMs, 1.0, 50.0);
            copy.CornerExactStopAngleDeg = Clamp(copy.CornerExactStopAngleDeg, 0.0, 180.0);
            copy.MaxChordErrorMm = Clamp(copy.MaxChordErrorMm, 0.001, 1.0);
            copy.SplineSegmentTimeMs = Clamp(copy.SplineSegmentTimeMs, 5.0, 500.0);
            copy.SelfInterpCycleMs = Clamp(copy.SelfInterpCycleMs, 1.0, 50.0);
            copy.PulseStepMm = Clamp(copy.PulseStepMm, 0.01, 2.0);
            copy.SimulationSampleIntervalMs = Clamp(copy.SimulationSampleIntervalMs, 1.0, 50.0);
            copy.Mapping.MarginMm = Math.Max(0.0, copy.Mapping.MarginMm);
            if (copy.Mapping.Scale <= 0.0 || double.IsNaN(copy.Mapping.Scale) || double.IsInfinity(copy.Mapping.Scale))
            {
                copy.Mapping.Scale = 1.0;
            }
            if (copy.Emit.ProgramNumber < 1)
            {
                copy.Emit.ProgramNumber = 1;
            }
            if (copy.Emit.CoordinateSystem < 1)
            {
                copy.Emit.CoordinateSystem = 1;
            }
            return copy;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return min;
            }
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
