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
            }

            return Summarize(cuttingErrors, sampleErrors);
        }

        /// <summary>
        /// Largest, mean, root-mean-square, and 95th-percentile deviation of the given errors. The report
        /// carries <paramref name="sampleErrors"/> as its SampleErrorsMm, or the errors themselves.
        /// </summary>
        internal static TrajectoryComparisonReport Summarize(
            IReadOnlyList<double> cuttingErrors,
            IReadOnlyList<double> sampleErrors = null)
        {
            int count = cuttingErrors.Count;
            if (count == 0)
            {
                return new TrajectoryComparisonReport(0.0, 0.0, 0.0, 0.0, 0, sampleErrors ?? new double[0]);
            }

            double maxErr = 0.0;
            double sumErr = 0.0;
            double sumSq = 0.0;
            double[] sorted = new double[count];
            for (int i = 0; i < count; i++)
            {
                double err = cuttingErrors[i];
                if (err > maxErr)
                {
                    maxErr = err;
                }
                sumErr += err;
                sumSq += err * err;
                sorted[i] = err;
            }

            Array.Sort(sorted);
            int p95Idx = (int)Math.Ceiling(count * 0.95) - 1;
            if (p95Idx < 0) p95Idx = 0;
            if (p95Idx >= count) p95Idx = count - 1;

            return new TrajectoryComparisonReport(
                maxErr,
                Math.Sqrt(sumSq / count),
                sumErr / count,
                sorted[p95Idx],
                count,
                sampleErrors ?? cuttingErrors);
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
            GeoPoint p = new GeoPoint(x, y);
            return GeometryAdvisor.Dist(p, ClosestOnPrimitive(p, primitive));
        }

        /// <summary>The point of the line or arc nearest to <paramref name="point"/>.</summary>
        internal static GeoPoint ClosestOnPrimitive(GeoPoint point, PathPrimitive primitive)
        {
            LinePrimitive line = primitive as LinePrimitive;
            return line != null
                ? GeometryAdvisor.ClosestOnSegment(point, line.Start, line.End)
                : ClosestOnArc(point, (ArcPrimitive)primitive);
        }

        private static GeoPoint ClosestOnArc(GeoPoint point, ArcPrimitive arc)
        {
            GeoPoint c = arc.Center;
            double dx = point.X - c.X;
            double dy = point.Y - c.Y;
            double radialDist = Math.Sqrt(dx * dx + dy * dy);

            if (radialDist <= 1e-12)
            {
                // Every point of the arc is a radius away; the start is as near as any.
                return arc.Start;
            }

            bool onSweep = arc.IsFullCircle
                || arc.ContainsAngleDeg(Math.Atan2(dy, dx) * 180.0 / Math.PI);
            if (onSweep)
            {
                double scale = arc.Radius / radialDist;
                return new GeoPoint(c.X + dx * scale, c.Y + dy * scale);
            }

            return GeometryAdvisor.Dist(point, arc.Start) <= GeometryAdvisor.Dist(point, arc.End)
                ? arc.Start
                : arc.End;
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

        /// <summary>
        /// One row per recorded position. speed_mm_s is empty for the first position on the drawing and for the
        /// first one after a RAPID move, and the columns from follow_err_mm on are empty for a position on a
        /// RAPID move.
        /// </summary>
        public static string BuildMachineTrajectoryCsv(MachineTrajectoryReport report)
        {
            if (report == null) throw new ArgumentNullException("report");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("time_ms,x_mm,y_mm,cmd_x_mm,cmd_y_mm,follow_err_mm,is_rapid,speed_mm_s,deviation_mm,ref_x_mm,ref_y_mm,on_arc,counted");

            IReadOnlyList<MachineTrajectorySample> samples = report.Record.Samples;
            IReadOnlyList<MachineDeviation> deviations = report.Deviations;
            int next = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                MachineTrajectorySample s = samples[i];
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0:0.###},{1:0.#####},{2:0.#####},{3:0.#####},{4:0.#####}",
                    s.TimeMs,
                    s.XMm,
                    s.YMm,
                    s.CommandedXMm,
                    s.CommandedYMm);

                if (s.IsRapid)
                {
                    sb.Append(",,1,,,,,");
                }
                else
                {
                    MachineDeviation d = deviations[next++];
                    sb.AppendFormat(
                        CultureInfo.InvariantCulture,
                        ",{0:0.######},0,", d.FollowingErrorMm);
                    if (d.SpeedMmPerSec.HasValue)
                    {
                        sb.Append(d.SpeedMmPerSec.Value.ToString("0.##", CultureInfo.InvariantCulture));
                    }
                    sb.AppendFormat(
                        CultureInfo.InvariantCulture,
                        ",{0:0.######},{1:0.#####},{2:0.#####},{3},{4}",
                        d.ErrorMm,
                        d.NearestPoint.X,
                        d.NearestPoint.Y,
                        d.OnArc ? 1 : 0,
                        d.IsCounted ? 1 : 0);
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        public static void SaveComparisonCsv(string path, IReadOnlyList<StrategyComparisonRow> rows)
        {
            File.WriteAllText(path, BuildComparisonCsv(rows), Encoding.UTF8);
        }

        public static void SaveMachineTrajectoryCsv(string path, MachineTrajectoryReport report)
        {
            File.WriteAllText(path, BuildMachineTrajectoryCsv(report), Encoding.UTF8);
        }
    }
}
