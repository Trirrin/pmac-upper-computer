using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    public interface ITrajectoryComparer
    {
        TrajectoryComparisonReport Compare(
            IReadOnlyList<PathContour> referenceContours,
            IReadOnlyList<TrajectorySample> actualSamples);
    }

    /// <summary>Computes exact Euclidean contour deviation from sampled trajectories to mapped reference lines and circular arcs.</summary>
    public sealed class TrajectoryComparisonService : ITrajectoryComparer
    {
        public TrajectoryComparisonReport Compare(
            IReadOnlyList<PathContour> referenceContours,
            IReadOnlyList<TrajectorySample> actualSamples)
        {
            if (actualSamples == null || actualSamples.Count == 0 || referenceContours == null || referenceContours.Count == 0)
            {
                return new TrajectoryComparisonReport(0.0, 0.0, 0.0, 0.0, 0, new double[0]);
            }

            double[] sampleErrors = new double[actualSamples.Count];
            List<double> cuttingErrors = new List<double>(actualSamples.Count);
            double maxErr = 0.0;
            double sumErr = 0.0;
            double sumSq = 0.0;

            for (int i = 0; i < actualSamples.Count; i++)
            {
                TrajectorySample sample = actualSamples[i];
                if (sample.IsRapid)
                {
                    sampleErrors[i] = 0.0;
                    continue;
                }

                double dist;
                if (sample.ContourIndex >= 0 && sample.ContourIndex < referenceContours.Count)
                {
                    dist = DistanceToContour(sample.XMm, sample.YMm, referenceContours[sample.ContourIndex]);
                }
                else
                {
                    dist = double.PositiveInfinity;
                    for (int c = 0; c < referenceContours.Count; c++)
                    {
                        double d = DistanceToContour(sample.XMm, sample.YMm, referenceContours[c]);
                        if (d < dist)
                        {
                            dist = d;
                        }
                    }
                    if (double.IsPositiveInfinity(dist))
                    {
                        dist = 0.0;
                    }
                }

                sampleErrors[i] = dist;
                cuttingErrors.Add(dist);
                if (dist > maxErr)
                {
                    maxErr = dist;
                }
                sumErr += dist;
                sumSq += dist * dist;
            }

            int cuttingCount = cuttingErrors.Count;
            if (cuttingCount == 0)
            {
                return new TrajectoryComparisonReport(0.0, 0.0, 0.0, 0.0, 0, sampleErrors);
            }

            double mean = sumErr / cuttingCount;
            double rms = Math.Sqrt(sumSq / cuttingCount);

            cuttingErrors.Sort();
            int p95Idx = (int)Math.Ceiling(cuttingCount * 0.95) - 1;
            if (p95Idx < 0) p95Idx = 0;
            if (p95Idx >= cuttingCount) p95Idx = cuttingCount - 1;
            double p95 = cuttingErrors[p95Idx];

            return new TrajectoryComparisonReport(maxErr, rms, mean, p95, cuttingCount, sampleErrors);
        }

        internal static double DistanceToContour(double x, double y, PathContour contour)
        {
            double best = double.PositiveInfinity;
            IReadOnlyList<PathPrimitive> prims = contour.Primitives;
            for (int i = 0; i < prims.Count; i++)
            {
                double d = DistanceToPrimitive(x, y, prims[i]);
                if (d < best)
                {
                    best = d;
                }
            }
            return double.IsPositiveInfinity(best) ? 0.0 : best;
        }

        internal static double DistanceToPrimitive(double x, double y, PathPrimitive primitive)
        {
            LinePrimitive line = primitive as LinePrimitive;
            if (line != null)
            {
                GeoPoint p = new GeoPoint(x, y);
                return GeometryAdvisor.Dist(p, GeometryAdvisor.ClosestOnSegment(p, line.Start, line.End));
            }

            ArcPrimitive arc = (ArcPrimitive)primitive;
            return DistanceToArc(x, y, arc);
        }

        private static double DistanceToArc(double px, double py, ArcPrimitive arc)
        {
            GeoPoint c = arc.Center;
            double dx = px - c.X;
            double dy = py - c.Y;
            double radialDist = Math.Sqrt(dx * dx + dy * dy);

            if (arc.IsFullCircle)
            {
                return Math.Abs(radialDist - arc.Radius);
            }

            if (radialDist > 1e-12)
            {
                double angleDeg = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                if (arc.ContainsAngleDeg(angleDeg))
                {
                    return Math.Abs(radialDist - arc.Radius);
                }
            }

            GeoPoint s = arc.Start;
            GeoPoint e = arc.End;
            double ds = Math.Sqrt((px - s.X) * (px - s.X) + (py - s.Y) * (py - s.Y));
            double de = Math.Sqrt((px - e.X) * (px - e.X) + (py - e.Y) * (py - e.Y));
            return Math.Min(ds, de);
        }
    }

    /// <summary>Exports invariant-culture UTF-8 CSV files for trajectory time series and multi-strategy benchmark tables.</summary>
    public static class TrajectoryCsvExporter
    {
        public static string BuildTrajectoryCsv(MotionPlan plan)
        {
            if (plan == null) throw new ArgumentNullException("plan");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("time_ms,x_mm,y_mm,vx_mm_s,vy_mm_s,speed_mm_s,accel_mm_s2,is_rapid,contour_idx,contour_error_mm");

            IReadOnlyList<TrajectorySample> samples = plan.SimulatedTrajectory;
            IReadOnlyList<double> errors = plan.Accuracy.SampleErrorsMm;
            for (int i = 0; i < samples.Count; i++)
            {
                TrajectorySample s = samples[i];
                double err = i < errors.Count ? errors[i] : 0.0;
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0:0.###},{1:0.#####},{2:0.#####},{3:0.####},{4:0.####},{5:0.####},{6:0.###},{7},{8},{9:0.######}",
                    s.TimeMs,
                    s.XMm,
                    s.YMm,
                    s.VxMmPerSec,
                    s.VyMmPerSec,
                    s.SpeedMmPerSec,
                    s.AccelMmPerSec2,
                    s.IsRapid ? 1 : 0,
                    s.ContourIndex,
                    err);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        public static string BuildComparisonCsv(IReadOnlyList<StrategyComparisonRow> rows)
        {
            if (rows == null) throw new ArgumentNullException("rows");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("strategy_id,display_name,block_count,duration_sec,max_error_mm,rms_error_mm,p95_error_mm,peak_speed_mm_s,within_bounds,can_export");

            for (int i = 0; i < rows.Count; i++)
            {
                StrategyComparisonRow r = rows[i];
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0},\"{1}\",{2},{3:0.####},{4:0.######},{5:0.######},{6:0.######},{7:0.###},{8},{9}",
                    r.StrategyId,
                    (r.DisplayName ?? string.Empty).Replace("\"", "\"\""),
                    r.BlockCount,
                    r.EstimatedDurationSec,
                    r.MaxErrorMm,
                    r.RmsErrorMm,
                    r.P95ErrorMm,
                    r.PeakSpeedMmPerSec,
                    r.IsWithinBounds ? 1 : 0,
                    r.CanExport ? 1 : 0);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        public static void SaveTrajectoryCsv(string path, MotionPlan plan)
        {
            File.WriteAllText(path, BuildTrajectoryCsv(plan), Encoding.UTF8);
        }

        public static void SaveComparisonCsv(string path, IReadOnlyList<StrategyComparisonRow> rows)
        {
            File.WriteAllText(path, BuildComparisonCsv(rows), Encoding.UTF8);
        }
    }
}
