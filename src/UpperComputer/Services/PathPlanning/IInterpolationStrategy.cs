using System;
using System.Collections.Generic;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    public sealed class InterpolationCapabilities
    {
        public bool SupportsPreCompensation { get; }

        /// <summary>Blocks must run as exact-stop moves (staircase steps), so the emitted program disables move blending (Isx92) while it runs.</summary>
        public bool RequiresBlendDisable { get; }

        public InterpolationCapabilities(bool supportsPreCompensation, bool requiresBlendDisable = false)
        {
            SupportsPreCompensation = supportsPreCompensation;
            RequiresBlendDisable = requiresBlendDisable;
        }
    }

    public sealed class InterpolationResult
    {
        public IReadOnlyList<MotionBlock> Blocks { get; }
        public IReadOnlyList<TrajectorySample> SimulatedTrajectory { get; }
        public IReadOnlyList<PlanDiagnostic> Diagnostics { get; }

        public InterpolationResult(
            IReadOnlyList<MotionBlock> blocks,
            IReadOnlyList<TrajectorySample> simulatedTrajectory,
            IReadOnlyList<PlanDiagnostic> diagnostics = null)
        {
            Blocks = blocks ?? new MotionBlock[0];
            SimulatedTrajectory = simulatedTrajectory ?? new TrajectorySample[0];
            Diagnostics = diagnostics ?? new PlanDiagnostic[0];
        }
    }

    public interface IInterpolationStrategy
    {
        string Id { get; }
        string DisplayName { get; }
        InterpolationCapabilities Capabilities { get; }

        InterpolationResult Generate(
            IReadOnlyList<PathContour> orderedContours,
            PathPlanningOptions options);
    }

    public sealed class InterpolationStrategyRegistry
    {
        private readonly Dictionary<string, IInterpolationStrategy> _byId =
            new Dictionary<string, IInterpolationStrategy>(StringComparer.OrdinalIgnoreCase);
        private readonly List<IInterpolationStrategy> _ordered = new List<IInterpolationStrategy>();

        public void Register(IInterpolationStrategy strategy)
        {
            if (strategy == null) throw new ArgumentNullException("strategy");
            if (string.IsNullOrWhiteSpace(strategy.Id)) throw new ArgumentException("Strategy Id is required.");

            if (_byId.ContainsKey(strategy.Id))
            {
                _byId[strategy.Id] = strategy;
                for (int i = 0; i < _ordered.Count; i++)
                {
                    if (string.Equals(_ordered[i].Id, strategy.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        _ordered[i] = strategy;
                        break;
                    }
                }
            }
            else
            {
                _byId[strategy.Id] = strategy;
                _ordered.Add(strategy);
            }
        }

        public IInterpolationStrategy Get(string id)
        {
            IInterpolationStrategy strategy;
            if (id != null && _byId.TryGetValue(id, out strategy))
            {
                return strategy;
            }
            throw new KeyNotFoundException("Unknown interpolation strategy: " + id);
        }

        public bool TryGet(string id, out IInterpolationStrategy strategy)
        {
            if (id != null && _byId.TryGetValue(id, out strategy))
            {
                return true;
            }
            strategy = null;
            return false;
        }

        public IReadOnlyList<IInterpolationStrategy> GetAll()
        {
            return _ordered.AsReadOnly();
        }
    }
}
