using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// Measures how far the positions the controller recorded during a run lie from the planned path, over
    /// the whole drawing and separately over its lines and its arcs.
    /// </summary>
    public static class MachineTrajectoryComparison
    {
        public static MachineTrajectoryReport Compare(MotionPlan plan, MachineTrajectoryRecord record)
        {
            if (plan == null) throw new ArgumentNullException("plan");
            if (record == null) throw new ArgumentNullException("record");

            List<MachineDeviation> deviations = new List<MachineDeviation>(record.Samples.Count);
            List<double> everywhere = new List<double>(record.Samples.Count);
            List<double> onLines = new List<double>();
            List<double> onArcs = new List<double>();
            List<double> following = new List<double>(record.Samples.Count);
            int rapidCount = 0;
            MachineDeviation worst = null;
            bool hasPrevious = false;
            double previousXMm = 0.0;
            double previousYMm = 0.0;
            double previousTimeMs = 0.0;

            for (int i = 0; i < record.Samples.Count; i++)
            {
                MachineTrajectorySample sample = record.Samples[i];
                if (sample.IsRapid)
                {
                    rapidCount++;
                    // The axes have left the drawing: the next position on it is a first position.
                    hasPrevious = false;
                    continue;
                }

                bool onArc;
                GeoPoint nearest = NearestOnPath(plan.OrderedContours, sample.XMm, sample.YMm, out onArc);
                GeoPoint position = new GeoPoint(sample.XMm, sample.YMm);
                double errorMm = GeometryAdvisor.Dist(position, nearest);
                double followingMm = GeometryAdvisor.Dist(position, new GeoPoint(sample.CommandedXMm, sample.CommandedYMm));

                // At rest the controller samples the same position again and again; it is one point of the path.
                bool counted = !hasPrevious || sample.XMm != previousXMm || sample.YMm != previousYMm;
                double? speedMmPerSec = null;
                if (hasPrevious && sample.TimeMs > previousTimeMs)
                {
                    speedMmPerSec = GeometryAdvisor.Dist(position, new GeoPoint(previousXMm, previousYMm))
                        / ((sample.TimeMs - previousTimeMs) / 1000.0);
                }

                MachineDeviation deviation = new MachineDeviation(
                    sample, errorMm, nearest, onArc, followingMm, speedMmPerSec, counted);
                deviations.Add(deviation);

                if (counted)
                {
                    everywhere.Add(errorMm);
                    (onArc ? onArcs : onLines).Add(errorMm);
                    following.Add(followingMm);
                    if (worst == null || errorMm > worst.ErrorMm)
                    {
                        worst = deviation;
                    }
                }

                hasPrevious = true;
                previousXMm = sample.XMm;
                previousYMm = sample.YMm;
                previousTimeMs = sample.TimeMs;
            }

            return new MachineTrajectoryReport(
                record,
                TrajectoryComparisonService.Summarize(everywhere),
                TrajectoryComparisonService.Summarize(onLines),
                TrajectoryComparisonService.Summarize(onArcs),
                TrajectoryComparisonService.Summarize(following),
                rapidCount,
                deviations,
                worst);
        }

        /// <summary>The point of the planned contours nearest to (xMm, yMm), and whether it lies on an arc.</summary>
        private static GeoPoint NearestOnPath(
            IReadOnlyList<PathContour> contours,
            double xMm,
            double yMm,
            out bool onArc)
        {
            GeoPoint position = new GeoPoint(xMm, yMm);
            GeoPoint nearest = position;
            onArc = false;
            double bestMm = double.PositiveInfinity;

            for (int c = 0; c < contours.Count; c++)
            {
                IReadOnlyList<PathPrimitive> primitives = contours[c].Primitives;
                for (int p = 0; p < primitives.Count; p++)
                {
                    GeoPoint candidate = TrajectoryComparisonService.ClosestOnPrimitive(position, primitives[p]);
                    double distanceMm = GeometryAdvisor.Dist(position, candidate);
                    if (distanceMm < bestMm)
                    {
                        bestMm = distanceMm;
                        nearest = candidate;
                        onArc = primitives[p] is ArcPrimitive;
                    }
                }
            }
            return nearest;
        }
    }
}
