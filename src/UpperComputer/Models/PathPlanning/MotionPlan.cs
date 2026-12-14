using System;
using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Models.PathPlanning
{
    public sealed class PlanStatistics
    {
        public int InputShapeCount { get; }
        public int ContourCount { get; }
        public int BlockCount { get; }
        public double CuttingLengthMm { get; }
        public double RapidLengthMm { get; }
        public double UnoptimizedRapidLengthMm { get; }
        public double RapidSavingsPercent { get; }
        public double EstimatedDurationSec { get; }
        public double PeakSpeedMmPerSec { get; }
        public double PeakAccelMmPerSec2 { get; }

        public PlanStatistics(
            int inputShapeCount,
            int contourCount,
            int blockCount,
            double cuttingLengthMm,
            double rapidLengthMm,
            double unoptimizedRapidLengthMm,
            double estimatedDurationSec,
            double peakSpeedMmPerSec,
            double peakAccelMmPerSec2)
        {
            InputShapeCount = inputShapeCount;
            ContourCount = contourCount;
            BlockCount = blockCount;
            CuttingLengthMm = cuttingLengthMm;
            RapidLengthMm = rapidLengthMm;
            UnoptimizedRapidLengthMm = unoptimizedRapidLengthMm;
            RapidSavingsPercent = unoptimizedRapidLengthMm > 1e-6
                ? Math.Max(0.0, (unoptimizedRapidLengthMm - rapidLengthMm) / unoptimizedRapidLengthMm * 100.0)
                : 0.0;
            EstimatedDurationSec = estimatedDurationSec;
            PeakSpeedMmPerSec = peakSpeedMmPerSec;
            PeakAccelMmPerSec2 = peakAccelMmPerSec2;
        }
    }

    public sealed class TrajectoryComparisonReport
    {
        public double MaxErrorMm { get; }
        public double RmsErrorMm { get; }
        public double MeanErrorMm { get; }
        public double P95ErrorMm { get; }
        public int CuttingSampleCount { get; }
        public IReadOnlyList<double> SampleErrorsMm { get; }

        public TrajectoryComparisonReport(
            double maxErrorMm,
            double rmsErrorMm,
            double meanErrorMm,
            double p95ErrorMm,
            int cuttingSampleCount,
            IReadOnlyList<double> sampleErrorsMm)
        {
            MaxErrorMm = maxErrorMm;
            RmsErrorMm = rmsErrorMm;
            MeanErrorMm = meanErrorMm;
            P95ErrorMm = p95ErrorMm;
            CuttingSampleCount = cuttingSampleCount;
            SampleErrorsMm = sampleErrorsMm ?? new double[0];
        }
    }

    public sealed class MotionPlan
    {
        public string StrategyId { get; }
        public string StrategyDisplayName { get; }
        public string SequencerId { get; }
        public PathPlanningOptions Options { get; }
        public StageBounds ActiveBounds { get; }
        public WorkspaceTransform Transform { get; }
        public IReadOnlyList<PathContour> OrderedContours { get; }
        public IReadOnlyList<MotionBlock> Blocks { get; }
        public IReadOnlyList<TrajectorySample> SimulatedTrajectory { get; }
        public BoundsValidationReport Validation { get; }
        public TrajectoryComparisonReport Accuracy { get; }
        public PlanStatistics Statistics { get; }
        public IReadOnlyList<PlanDiagnostic> Diagnostics { get; }

        /// <summary>Blocks must run as exact-stop moves on PMAC, so the program disables move blending.</summary>
        public bool RequiresBlendDisable { get; }

        public bool HasErrors
        {
            get
            {
                if (!Validation.IsValid)
                {
                    return true;
                }
                for (int i = 0; i < Diagnostics.Count; i++)
                {
                    if (Diagnostics[i].Severity == DiagnosticSeverity.Error)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public MotionPlan(
            string strategyId,
            string strategyDisplayName,
            string sequencerId,
            PathPlanningOptions options,
            StageBounds activeBounds,
            WorkspaceTransform transform,
            IReadOnlyList<PathContour> orderedContours,
            IReadOnlyList<MotionBlock> blocks,
            IReadOnlyList<TrajectorySample> simulatedTrajectory,
            BoundsValidationReport validation,
            TrajectoryComparisonReport accuracy,
            PlanStatistics statistics,
            IReadOnlyList<PlanDiagnostic> diagnostics,
            bool requiresBlendDisable = false)
        {
            StrategyId = strategyId ?? string.Empty;
            StrategyDisplayName = strategyDisplayName ?? string.Empty;
            SequencerId = sequencerId ?? string.Empty;
            RequiresBlendDisable = requiresBlendDisable;
            Options = options;
            ActiveBounds = activeBounds;
            Transform = transform;
            OrderedContours = orderedContours ?? new PathContour[0];
            Blocks = blocks ?? new MotionBlock[0];
            SimulatedTrajectory = simulatedTrajectory ?? new TrajectorySample[0];
            Validation = validation ?? new BoundsValidationReport(new BoundsViolation[0], GeoBounds.Empty);
            Accuracy = accuracy ?? new TrajectoryComparisonReport(0, 0, 0, 0, 0, new double[0]);
            Statistics = statistics;
            Diagnostics = diagnostics ?? new PlanDiagnostic[0];
        }
    }

    public sealed class StrategyComparisonRow
    {
        public string StrategyId { get; }
        public string DisplayName { get; }
        public MotionPlan Plan { get; }
        public int BlockCount { get { return Plan.Statistics.BlockCount; } }
        public double EstimatedDurationSec { get { return Plan.Statistics.EstimatedDurationSec; } }
        public double MaxErrorMm { get { return Plan.Accuracy.MaxErrorMm; } }
        public double RmsErrorMm { get { return Plan.Accuracy.RmsErrorMm; } }
        public double P95ErrorMm { get { return Plan.Accuracy.P95ErrorMm; } }
        public double PeakSpeedMmPerSec { get { return Plan.Statistics.PeakSpeedMmPerSec; } }
        public bool IsWithinBounds { get { return Plan.Validation.IsValid; } }
        public bool CanExport { get { return !Plan.HasErrors && Plan.Blocks.Count > 0; } }

        public StrategyComparisonRow(string strategyId, string displayName, MotionPlan plan)
        {
            StrategyId = strategyId;
            DisplayName = displayName;
            Plan = plan;
        }
    }
}
