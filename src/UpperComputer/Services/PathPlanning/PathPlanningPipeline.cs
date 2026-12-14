using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;
using UpperComputer.Services.PathPlanning.Strategies;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>Stateless orchestrator for CAD-to-machine mapping, contour chaining/sequencing, interpolation, bounds checking, and comparison.</summary>
    public sealed class PathPlanningPipeline
    {
        public IWorkspaceMapper Mapper { get; }
        public IContourExtractor Extractor { get; }
        public ContourSequencerRegistry Sequencers { get; }
        public InterpolationStrategyRegistry Strategies { get; }
        public PathBoundsValidator BoundsValidator { get; }
        public ITrajectoryComparer TrajectoryComparer { get; }

        public PathPlanningPipeline(
            IWorkspaceMapper mapper,
            IContourExtractor extractor,
            ContourSequencerRegistry sequencers,
            InterpolationStrategyRegistry strategies,
            PathBoundsValidator boundsValidator,
            ITrajectoryComparer trajectoryComparer)
        {
            if (mapper == null) throw new ArgumentNullException("mapper");
            if (extractor == null) throw new ArgumentNullException("extractor");
            if (sequencers == null) throw new ArgumentNullException("sequencers");
            if (strategies == null) throw new ArgumentNullException("strategies");
            if (boundsValidator == null) throw new ArgumentNullException("boundsValidator");
            if (trajectoryComparer == null) throw new ArgumentNullException("trajectoryComparer");

            Mapper = mapper;
            Extractor = extractor;
            Sequencers = sequencers;
            Strategies = strategies;
            BoundsValidator = boundsValidator;
            TrajectoryComparer = trajectoryComparer;
        }

        public static PathPlanningPipeline CreateDefault()
        {
            ContourSequencerRegistry sequencers = new ContourSequencerRegistry();
            sequencers.Register(new PreserveOrderSequencer());
            sequencers.Register(new NearestNeighborSequencer());
            sequencers.Register(new TwoOptSequencer());

            InterpolationStrategyRegistry strategies = new InterpolationStrategyRegistry();
            strategies.Register(new PmacLinearCircleStrategy());
            strategies.Register(new PmacPvtStrategy());
            strategies.Register(new PmacSplineStrategy());
            strategies.Register(new TimeDivisionStrategy());
            strategies.Register(new PointByPointStrategy());

            return new PathPlanningPipeline(
                new WorkspaceMapper(),
                new ContourExtractor(),
                sequencers,
                strategies,
                new PathBoundsValidator(),
                new TrajectoryComparisonService());
        }

        public MotionPlan Plan(
            IReadOnlyList<GeoShape> shapes,
            StageBounds activeBounds,
            PathPlanningOptions options)
        {
            if (activeBounds == null) throw new ArgumentNullException("activeBounds");

            PathPlanningOptions sanitized = options != null ? options.Sanitized() : new PathPlanningOptions().Sanitized();
            IInterpolationStrategy strategy = Strategies.Get(sanitized.StrategyId);
            IContourSequencer sequencer = Sequencers.Get(sanitized.SequencerId);

            PreparedStage prepared = PrepareContours(shapes, activeBounds, sanitized, sequencer);
            return BuildPlanForStrategy(prepared, strategy, sanitized, shapes != null ? shapes.Count : 0);
        }

        /// <summary>Runs mapping, extraction, and sequencing once, then evaluates every requested strategy on the identical contours.</summary>
        public IReadOnlyList<StrategyComparisonRow> CompareStrategies(
            IReadOnlyList<GeoShape> shapes,
            StageBounds activeBounds,
            PathPlanningOptions baseOptions,
            IEnumerable<string> strategyIds = null)
        {
            if (activeBounds == null) throw new ArgumentNullException("activeBounds");

            PathPlanningOptions sanitized = baseOptions != null ? baseOptions.Sanitized() : new PathPlanningOptions().Sanitized();
            IContourSequencer sequencer = Sequencers.Get(sanitized.SequencerId);
            PreparedStage prepared = PrepareContours(shapes, activeBounds, sanitized, sequencer);

            List<IInterpolationStrategy> targets = new List<IInterpolationStrategy>();
            if (strategyIds == null)
            {
                IReadOnlyList<IInterpolationStrategy> all = Strategies.GetAll();
                for (int i = 0; i < all.Count; i++)
                {
                    targets.Add(all[i]);
                }
            }
            else
            {
                foreach (string id in strategyIds)
                {
                    targets.Add(Strategies.Get(id));
                }
            }

            int inputCount = shapes != null ? shapes.Count : 0;
            List<StrategyComparisonRow> rows = new List<StrategyComparisonRow>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                IInterpolationStrategy strat = targets[i];
                PathPlanningOptions stratOpt = sanitized.Clone();
                stratOpt.StrategyId = strat.Id;
                MotionPlan plan = BuildPlanForStrategy(prepared, strat, stratOpt, inputCount);
                rows.Add(new StrategyComparisonRow(strat.Id, strat.DisplayName, plan));
            }

            return rows;
        }

        private sealed class PreparedStage
        {
            public StageBounds ActiveBounds;
            public WorkspaceTransform Transform;
            public IReadOnlyList<PathContour> OrderedContours;
            public string SequencerId;
            public double UnoptimizedRapidLengthMm;
            public List<PlanDiagnostic> BaseDiagnostics;
        }

        private PreparedStage PrepareContours(
            IReadOnlyList<GeoShape> shapes,
            StageBounds activeBounds,
            PathPlanningOptions options,
            IContourSequencer sequencer)
        {
            List<PlanDiagnostic> diagnostics = new List<PlanDiagnostic>();
            WorkspaceTransform transform = Mapper.ComputeTransform(shapes, activeBounds, options.Mapping, diagnostics);
            IReadOnlyList<PathContour> extracted = Extractor.Extract(shapes, transform, options.ChainToleranceMm);
            double unoptimizedRapid = NearestNeighborSequencer.ComputeTotalRapidDistance(extracted, options.StartPositionMm);

            if (string.Equals(sequencer.Id, "two-opt", StringComparison.OrdinalIgnoreCase)
                && extracted.Count > TwoOptSequencer.MaxTwoOptContours)
            {
                diagnostics.Add(new PlanDiagnostic(
                    DiagnosticSeverity.Info,
                    "TWO_OPT_FALLBACK",
                    string.Format("轮廓数 {0} 超过 2-opt 上限 {1}，已自动回退为最近邻排序。", extracted.Count, TwoOptSequencer.MaxTwoOptContours)));
            }

            IReadOnlyList<PathContour> ordered = sequencer.Sequence(extracted, options.StartPositionMm);

            if (transform.WasAutoScaledDown)
            {
                diagnostics.Add(new PlanDiagnostic(
                    DiagnosticSeverity.Info,
                    "AUTO_SCALED_DOWN",
                    string.Format("图纸超出安全区，已按比例 {0:0.####} 等比缩放居中。", transform.Scale)));
            }

            return new PreparedStage
            {
                ActiveBounds = activeBounds,
                Transform = transform,
                OrderedContours = ordered,
                SequencerId = sequencer.Id,
                UnoptimizedRapidLengthMm = unoptimizedRapid,
                BaseDiagnostics = diagnostics
            };
        }

        private MotionPlan BuildPlanForStrategy(
            PreparedStage prepared,
            IInterpolationStrategy strategy,
            PathPlanningOptions options,
            int inputShapeCount)
        {
            InterpolationResult interp = strategy.Generate(prepared.OrderedContours, options);
            BoundsValidationReport validation = BoundsValidator.Validate(
                prepared.ActiveBounds,
                interp.Blocks,
                interp.SimulatedTrajectory);
            TrajectoryComparisonReport accuracy = TrajectoryComparer.Compare(
                prepared.OrderedContours,
                interp.SimulatedTrajectory);

            List<PlanDiagnostic> diagnostics = new List<PlanDiagnostic>(prepared.BaseDiagnostics.Count + interp.Diagnostics.Count + 1);
            diagnostics.AddRange(prepared.BaseDiagnostics);
            diagnostics.AddRange(interp.Diagnostics);

            if (!validation.IsValid)
            {
                diagnostics.Add(new PlanDiagnostic(
                    DiagnosticSeverity.Error,
                    "BOUNDS_EXCEEDED",
                    string.Format("轨迹超出有效软限位 {0} 处，已禁止导出 .pmc。", validation.Violations.Count)));
            }

            double cuttingLen = 0.0;
            for (int i = 0; i < prepared.OrderedContours.Count; i++)
            {
                cuttingLen += prepared.OrderedContours[i].TotalLengthMm;
            }

            double rapidLen = 0.0;
            for (int i = 0; i < interp.Blocks.Count; i++)
            {
                if (interp.Blocks[i].Kind == MotionBlockKind.Rapid)
                {
                    rapidLen += interp.Blocks[i].PathLengthMm;
                }
            }

            double durationSec = 0.0;
            double peakSpeed = 0.0;
            double peakAccel = 0.0;
            for (int i = 0; i < interp.SimulatedTrajectory.Count; i++)
            {
                TrajectorySample s = interp.SimulatedTrajectory[i];
                if (s.TimeMs / 1000.0 > durationSec) durationSec = s.TimeMs / 1000.0;
                if (s.SpeedMmPerSec > peakSpeed) peakSpeed = s.SpeedMmPerSec;
                if (s.AccelMmPerSec2 > peakAccel) peakAccel = s.AccelMmPerSec2;
            }

            PlanStatistics stats = new PlanStatistics(
                inputShapeCount,
                prepared.OrderedContours.Count,
                interp.Blocks.Count,
                cuttingLen,
                rapidLen,
                prepared.UnoptimizedRapidLengthMm,
                durationSec,
                peakSpeed,
                peakAccel);

            return new MotionPlan(
                strategy.Id,
                strategy.DisplayName,
                prepared.SequencerId,
                options,
                prepared.ActiveBounds,
                prepared.Transform,
                prepared.OrderedContours,
                interp.Blocks,
                interp.SimulatedTrajectory,
                validation,
                accuracy,
                stats,
                diagnostics,
                strategy.Capabilities.RequiresBlendDisable);
        }
    }
}
