using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    /// <summary>
    /// Validates endpoints, arc cardinal extrema, programmed spline knots, and simulated trajectory samples against
    /// active StageBounds. Violations are de-duplicated: at most one per block and axis, and one per contour,
    /// axis, and side for trajectory samples, so the reported count stays meaningful on dense plans.
    /// </summary>
    public sealed class PathBoundsValidator
    {
        private const double BoundaryEpsilonMm = 1e-6;
        private const int MaxSampleViolationKeys = 256;
        private static readonly double[] CardinalAngles = { 0.0, 90.0, 180.0, 270.0 };

        public BoundsValidationReport Validate(
            StageBounds activeBounds,
            IReadOnlyList<MotionBlock> blocks,
            IReadOnlyList<TrajectorySample> trajectory)
        {
            if (activeBounds == null)
            {
                throw new ArgumentNullException("activeBounds");
            }

            List<BoundsViolation> violations = new List<BoundsViolation>();
            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;
            bool anyPoint = false;

            if (blocks != null)
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    MotionBlock block = blocks[i];
                    BoundsViolation worstX = null;
                    BoundsViolation worstY = null;

                    Accumulate(activeBounds, block.Start, "BlockStart", block.ContourIndex, ref worstX, ref worstY,
                        ref minX, ref minY, ref maxX, ref maxY, ref anyPoint);
                    Accumulate(activeBounds, block.End, "BlockEnd", block.ContourIndex, ref worstX, ref worstY,
                        ref minX, ref minY, ref maxX, ref maxY, ref anyPoint);

                    ArcBlock arc = block as ArcBlock;
                    if (arc != null)
                    {
                        ArcPrimitive helper = new ArcPrimitive(arc.Center, arc.Radius, arc.StartAngleDeg, arc.SweepAngleDeg);
                        for (int k = 0; k < CardinalAngles.Length; k++)
                        {
                            if (helper.ContainsAngleDeg(CardinalAngles[k]))
                            {
                                Accumulate(activeBounds, helper.PointAtAngleDeg(CardinalAngles[k]), "ArcExtremum", block.ContourIndex,
                                    ref worstX, ref worstY, ref minX, ref minY, ref maxX, ref maxY, ref anyPoint);
                            }
                        }
                    }

                    SplineBlock spline = block as SplineBlock;
                    if (spline != null)
                    {
                        Accumulate(activeBounds, spline.ProgrammedPoint, "SplineProgrammedPoint", block.ContourIndex,
                            ref worstX, ref worstY, ref minX, ref minY, ref maxX, ref maxY, ref anyPoint);
                    }

                    if (worstX != null) violations.Add(worstX);
                    if (worstY != null) violations.Add(worstY);
                }
            }

            if (trajectory != null)
            {
                Dictionary<string, BoundsViolation> worstSampleViolation = new Dictionary<string, BoundsViolation>();
                for (int i = 0; i < trajectory.Count; i++)
                {
                    TrajectorySample s = trajectory[i];
                    GeoPoint pt = new GeoPoint(s.XMm, s.YMm);
                    IncludeEnvelope(pt, ref minX, ref minY, ref maxX, ref maxY, ref anyPoint);

                    BoundsViolation violationX;
                    BoundsViolation violationY;
                    FindViolations(activeBounds, pt, "TrajectorySample", s.ContourIndex, out violationX, out violationY);
                    KeepWorst(worstSampleViolation, violationX);
                    KeepWorst(worstSampleViolation, violationY);
                }
                violations.AddRange(worstSampleViolation.Values);
            }

            GeoBounds envelope = anyPoint
                ? new GeoBounds(minX, minY, maxX, maxY)
                : GeoBounds.Empty;

            return new BoundsValidationReport(violations, envelope);
        }

        private static void Accumulate(
            StageBounds bounds,
            GeoPoint point,
            string source,
            int contourIndex,
            ref BoundsViolation worstX,
            ref BoundsViolation worstY,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY,
            ref bool any)
        {
            IncludeEnvelope(point, ref minX, ref minY, ref maxX, ref maxY, ref any);

            BoundsViolation violationX;
            BoundsViolation violationY;
            FindViolations(bounds, point, source, contourIndex, out violationX, out violationY);
            if (violationX != null && (worstX == null || violationX.OvershootMm > worstX.OvershootMm))
            {
                worstX = violationX;
            }
            if (violationY != null && (worstY == null || violationY.OvershootMm > worstY.OvershootMm))
            {
                worstY = violationY;
            }
        }

        private static void FindViolations(
            StageBounds bounds,
            GeoPoint point,
            string source,
            int contourIndex,
            out BoundsViolation violationX,
            out BoundsViolation violationY)
        {
            violationX = null;
            violationY = null;

            bool xInvalid = double.IsNaN(point.X) || double.IsInfinity(point.X);
            bool yInvalid = double.IsNaN(point.Y) || double.IsInfinity(point.Y);
            if (xInvalid)
            {
                violationX = new BoundsViolation(source, contourIndex, point, "X", bounds.XMaxMm, point.X, double.PositiveInfinity);
            }
            else if (point.X < bounds.XMinMm - BoundaryEpsilonMm)
            {
                violationX = new BoundsViolation(source, contourIndex, point, "X", bounds.XMinMm, point.X, bounds.XMinMm - point.X);
            }
            else if (point.X > bounds.XMaxMm + BoundaryEpsilonMm)
            {
                violationX = new BoundsViolation(source, contourIndex, point, "X", bounds.XMaxMm, point.X, point.X - bounds.XMaxMm);
            }

            if (yInvalid)
            {
                violationY = new BoundsViolation(source, contourIndex, point, "Y", bounds.YMaxMm, point.Y, double.PositiveInfinity);
            }
            else if (point.Y < bounds.YMinMm - BoundaryEpsilonMm)
            {
                violationY = new BoundsViolation(source, contourIndex, point, "Y", bounds.YMinMm, point.Y, bounds.YMinMm - point.Y);
            }
            else if (point.Y > bounds.YMaxMm + BoundaryEpsilonMm)
            {
                violationY = new BoundsViolation(source, contourIndex, point, "Y", bounds.YMaxMm, point.Y, point.Y - bounds.YMaxMm);
            }
        }

        private static void KeepWorst(Dictionary<string, BoundsViolation> worst, BoundsViolation candidate)
        {
            if (candidate == null)
            {
                return;
            }

            string key = candidate.ContourIndex + "|" + candidate.Axis + "|" + (candidate.ActualMm >= candidate.LimitMm ? "High" : "Low");
            BoundsViolation current;
            if (worst.TryGetValue(key, out current))
            {
                if (candidate.OvershootMm > current.OvershootMm)
                {
                    worst[key] = candidate;
                }
            }
            else if (worst.Count < MaxSampleViolationKeys)
            {
                worst[key] = candidate;
            }
        }

        private static void IncludeEnvelope(
            GeoPoint point,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY,
            ref bool any)
        {
            if (double.IsNaN(point.X) || double.IsInfinity(point.X) || double.IsNaN(point.Y) || double.IsInfinity(point.Y))
            {
                return;
            }
            if (!any)
            {
                minX = maxX = point.X;
                minY = maxY = point.Y;
                any = true;
                return;
            }
            if (point.X < minX) minX = point.X;
            if (point.X > maxX) maxX = point.X;
            if (point.Y < minY) minY = point.Y;
            if (point.Y > maxY) maxY = point.Y;
        }
    }
}
