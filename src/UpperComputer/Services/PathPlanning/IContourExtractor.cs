using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    public interface IContourExtractor
    {
        IReadOnlyList<PathContour> Extract(
            IReadOnlyList<GeoShape> shapes,
            WorkspaceTransform transform,
            double chainToleranceMm);
    }

    /// <summary>Converts drawing-space GeoShapes into mapped machine-space contours with tangent-aware endpoint chaining.</summary>
    public sealed class ContourExtractor : IContourExtractor
    {
        private const double MinSegmentLengthMm = 1e-6;

        public IReadOnlyList<PathContour> Extract(
            IReadOnlyList<GeoShape> shapes,
            WorkspaceTransform transform,
            double chainToleranceMm)
        {
            if (transform == null)
            {
                throw new ArgumentNullException("transform");
            }

            List<PathContour> closedContours = new List<PathContour>();
            List<List<PathPrimitive>> openChains = new List<List<PathPrimitive>>();

            if (shapes != null)
            {
                for (int i = 0; i < shapes.Count; i++)
                {
                    GeoShape shape = shapes[i];
                    if (shape == null)
                    {
                        continue;
                    }

                    if (shape.Type == ShapeType.Line)
                    {
                        LineShape line = (LineShape)shape;
                        GeoPoint p1 = transform.TransformPoint(line.Start);
                        GeoPoint p2 = transform.TransformPoint(line.End);
                        if (PathPrimitive.Distance(p1, p2) >= MinSegmentLengthMm)
                        {
                            openChains.Add(new List<PathPrimitive>
                            {
                                new LinePrimitive(p1, p2, shape.Id, shape.Layer)
                            });
                        }
                    }
                    else if (shape.Type == ShapeType.Rectangle)
                    {
                        RectangleShape rect = (RectangleShape)shape;
                        GeoPoint[] corners = rect.Corners();
                        List<PathPrimitive> edges = new List<PathPrimitive>(4);
                        for (int k = 0; k < corners.Length; k++)
                        {
                            GeoPoint a = transform.TransformPoint(corners[k]);
                            GeoPoint b = transform.TransformPoint(corners[(k + 1) % corners.Length]);
                            if (PathPrimitive.Distance(a, b) >= MinSegmentLengthMm)
                            {
                                edges.Add(new LinePrimitive(a, b, shape.Id, shape.Layer));
                            }
                        }
                        if (edges.Count >= 3)
                        {
                            closedContours.Add(new PathContour(0, edges, true));
                        }
                        else if (edges.Count > 0)
                        {
                            openChains.Add(edges);
                        }
                    }
                    else if (shape.Type == ShapeType.Circle)
                    {
                        CircleShape circle = (CircleShape)shape;
                        double mappedR = circle.Radius * transform.Scale;
                        if (mappedR >= MinSegmentLengthMm)
                        {
                            ArcPrimitive fullCircle = new ArcPrimitive(
                                transform.TransformPoint(circle.Center),
                                mappedR,
                                0.0,
                                transform.FlipsOrientation ? -360.0 : 360.0,
                                shape.Id,
                                shape.Layer);
                            closedContours.Add(new PathContour(0, new PathPrimitive[] { fullCircle }, true));
                        }
                    }
                    else if (shape.Type == ShapeType.Arc)
                    {
                        ArcShape arc = (ArcShape)shape;
                        double sweep;
                        if (!WorkspaceMapper.TryGetPositiveArcSweep(arc, out sweep))
                        {
                            continue;
                        }
                        double mappedR = arc.Radius * transform.Scale;
                        if (mappedR < MinSegmentLengthMm)
                        {
                            continue;
                        }
                        ArcPrimitive mappedArc = transform.TransformArc(
                            arc.Center,
                            arc.Radius,
                            arc.StartAngle,
                            sweep,
                            shape.Id,
                            shape.Layer);
                        if (mappedArc.IsFullCircle)
                        {
                            closedContours.Add(new PathContour(0, new PathPrimitive[] { mappedArc }, true));
                        }
                        else
                        {
                            openChains.Add(new List<PathPrimitive> { mappedArc });
                        }
                    }
                    else if (shape.Type == ShapeType.Polyline)
                    {
                        PolylineShape poly = (PolylineShape)shape;
                        if (poly.Points.Count < 2)
                        {
                            continue;
                        }

                        List<PathPrimitive> segs = new List<PathPrimitive>();
                        GeoPoint prev = transform.TransformPoint(poly.Points[0]);
                        for (int k = 1; k < poly.Points.Count; k++)
                        {
                            GeoPoint curr = transform.TransformPoint(poly.Points[k]);
                            if (PathPrimitive.Distance(prev, curr) >= MinSegmentLengthMm)
                            {
                                segs.Add(new LinePrimitive(prev, curr, shape.Id, shape.Layer));
                                prev = curr;
                            }
                        }
                        if (segs.Count == 0)
                        {
                            continue;
                        }

                        double closeTol = Math.Max(chainToleranceMm, MinSegmentLengthMm);
                        GeoPoint firstStart = segs[0].Start;
                        GeoPoint lastEnd = segs[segs.Count - 1].End;
                        if (segs.Count >= 2
                            && TotalLength(segs) > 2.0 * closeTol
                            && PathPrimitive.Distance(firstStart, lastEnd) <= closeTol)
                        {
                            SnapClosingPrimitive(segs, firstStart);
                            closedContours.Add(new PathContour(0, segs, true));
                        }
                        else
                        {
                            openChains.Add(segs);
                        }
                    }
                }
            }

            List<PathContour> result = new List<PathContour>(closedContours.Count + openChains.Count);
            result.AddRange(closedContours);

            if (chainToleranceMm <= 0.0 || openChains.Count <= 1)
            {
                for (int i = 0; i < openChains.Count; i++)
                {
                    List<PathPrimitive> chain = openChains[i];
                    bool isClosed = chain.Count >= 2
                        && PathPrimitive.Distance(chain[0].Start, chain[chain.Count - 1].End) <= MinSegmentLengthMm;
                    result.Add(new PathContour(0, chain, isClosed));
                }
            }
            else
            {
                result.AddRange(ChainOpenPrimitives(openChains, chainToleranceMm));
            }

            for (int i = 0; i < result.Count; i++)
            {
                result[i] = result[i].WithIndex(i);
            }
            return result;
        }

        private static List<PathContour> ChainOpenPrimitives(
            List<List<PathPrimitive>> chains,
            double toleranceMm)
        {
            bool[] used = new bool[chains.Count];
            List<PathContour> mergedContours = new List<PathContour>();

            for (int seed = 0; seed < chains.Count; seed++)
            {
                if (used[seed])
                {
                    continue;
                }

                used[seed] = true;
                List<PathPrimitive> current = new List<PathPrimitive>(chains[seed]);

                // Extend tail greedily, then reverse once to extend original head as well.
                for (int directionPass = 0; directionPass < 2; directionPass++)
                {
                    while (true)
                    {
                        // Stop extending once the chain closes onto its own start. A chain shorter than two
                        // tolerances is too small for the gap test to mean anything, so it never self-closes.
                        if (TotalLength(current) > 2.0 * toleranceMm && IsChainClosed(current, toleranceMm))
                        {
                            break;
                        }

                        GeoPoint tail = current[current.Count - 1].End;
                        GeoPoint tailTangent = current[current.Count - 1].TangentAtEnd();

                        int bestIndex = -1;
                        bool bestReverse = false;
                        double bestAngle = double.PositiveInfinity;
                        double bestDist = double.PositiveInfinity;

                        for (int j = 0; j < chains.Count; j++)
                        {
                            if (used[j])
                            {
                                continue;
                            }

                            List<PathPrimitive> cand = chains[j];
                            double dStart = PathPrimitive.Distance(tail, cand[0].Start);
                            if (dStart <= toleranceMm)
                            {
                                double angle = TurningAngleRad(tailTangent, cand[0].TangentAtStart());
                                if (IsBetterCandidate(angle, dStart, bestAngle, bestDist))
                                {
                                    bestIndex = j;
                                    bestReverse = false;
                                    bestAngle = angle;
                                    bestDist = dStart;
                                }
                            }

                            double dEnd = PathPrimitive.Distance(tail, cand[cand.Count - 1].End);
                            if (dEnd <= toleranceMm)
                            {
                                GeoPoint revTangent = Negate(cand[cand.Count - 1].TangentAtEnd());
                                double angle = TurningAngleRad(tailTangent, revTangent);
                                if (IsBetterCandidate(angle, dEnd, bestAngle, bestDist))
                                {
                                    bestIndex = j;
                                    bestReverse = true;
                                    bestAngle = angle;
                                    bestDist = dEnd;
                                }
                            }
                        }

                        if (bestIndex < 0)
                        {
                            break;
                        }

                        used[bestIndex] = true;
                        List<PathPrimitive> next = chains[bestIndex];
                        if (bestReverse)
                        {
                            for (int k = next.Count - 1; k >= 0; k--)
                            {
                                current.Add(next[k].Reversed());
                            }
                        }
                        else
                        {
                            current.AddRange(next);
                        }
                    }

                    if (directionPass == 0)
                    {
                        if (TotalLength(current) > 2.0 * toleranceMm && IsChainClosed(current, toleranceMm))
                        {
                            break;
                        }
                        current = ReversePrimitiveList(current);
                    }
                    else
                    {
                        // Restore original seed orientation after extending the head side.
                        current = ReversePrimitiveList(current);
                    }
                }

                bool isClosed = TotalLength(current) > 2.0 * toleranceMm && IsChainClosed(current, toleranceMm);

                if (isClosed)
                {
                    SnapClosingPrimitive(current, current[0].Start);
                }

                mergedContours.Add(new PathContour(0, current, isClosed));
            }

            return mergedContours;
        }

        private static bool IsChainClosed(List<PathPrimitive> primitives, double toleranceMm)
        {
            return primitives.Count >= 2
                && PathPrimitive.Distance(primitives[0].Start, primitives[primitives.Count - 1].End) <= toleranceMm;
        }

        private static double TotalLength(List<PathPrimitive> primitives)
        {
            double total = 0.0;
            for (int i = 0; i < primitives.Count; i++)
            {
                total += primitives[i].Length;
            }
            return total;
        }

        /// <summary>
        /// Removes a micro-gap at a closed chain's seam by extending the final primitive onto the chain start:
        /// a line is re-aimed, an arc is refitted through its own start, midpoint, and the target point.
        /// </summary>
        private static void SnapClosingPrimitive(List<PathPrimitive> primitives, GeoPoint targetStart)
        {
            if (primitives.Count == 0)
            {
                return;
            }

            PathPrimitive last = primitives[primitives.Count - 1];
            if (PathPrimitive.Distance(last.End, targetStart) <= 1e-9)
            {
                return;
            }

            LinePrimitive lastLine = last as LinePrimitive;
            if (lastLine != null)
            {
                if (PathPrimitive.Distance(lastLine.Start, targetStart) >= MinSegmentLengthMm)
                {
                    primitives[primitives.Count - 1] = new LinePrimitive(
                        lastLine.Start,
                        targetStart,
                        lastLine.SourceShapeId,
                        lastLine.SourceLayer);
                }
                else if (primitives.Count > 1)
                {
                    primitives.RemoveAt(primitives.Count - 1);
                }
                return;
            }

            ArcPrimitive lastArc = last as ArcPrimitive;
            if (lastArc == null || lastArc.IsFullCircle)
            {
                return;
            }

            GeoPoint mid = lastArc.EvaluateAtDistance(lastArc.Length * 0.5);
            ArcPrimitive refitted = FitArcThrough(lastArc.Start, mid, targetStart, lastArc.SweepAngleDeg);
            if (refitted != null)
            {
                primitives[primitives.Count - 1] = new ArcPrimitive(
                    refitted.Center,
                    refitted.Radius,
                    refitted.StartAngleDeg,
                    refitted.SweepAngleDeg,
                    lastArc.SourceShapeId,
                    lastArc.SourceLayer);
            }
        }

        /// <summary>Circular arc from a to b through mid, traversed in the rotational direction of sweepSign.</summary>
        internal static ArcPrimitive FitArcThrough(GeoPoint a, GeoPoint mid, GeoPoint b, double sweepSign)
        {
            double d = 2.0 * (a.X * (mid.Y - b.Y) + mid.X * (b.Y - a.Y) + b.X * (a.Y - mid.Y));
            if (Math.Abs(d) < 1e-9)
            {
                return null;
            }

            double a2 = a.X * a.X + a.Y * a.Y;
            double m2 = mid.X * mid.X + mid.Y * mid.Y;
            double b2 = b.X * b.X + b.Y * b.Y;
            double cx = (a2 * (mid.Y - b.Y) + m2 * (b.Y - a.Y) + b2 * (a.Y - mid.Y)) / d;
            double cy = (a2 * (b.X - mid.X) + m2 * (a.X - b.X) + b2 * (mid.X - a.X)) / d;

            GeoPoint center = new GeoPoint(cx, cy);
            double radius = PathPrimitive.Distance(center, a);
            if (radius <= 1e-9)
            {
                return null;
            }

            double angA = WorkspaceTransform.NormalizeAngle360(Math.Atan2(a.Y - cy, a.X - cx) * 180.0 / Math.PI);
            double angM = WorkspaceTransform.NormalizeAngle360(Math.Atan2(mid.Y - cy, mid.X - cx) * 180.0 / Math.PI);
            double angB = WorkspaceTransform.NormalizeAngle360(Math.Atan2(b.Y - cy, b.X - cx) * 180.0 / Math.PI);

            double sweepDeg;
            if (sweepSign >= 0.0)
            {
                double span = WorkspaceTransform.NormalizeAngle360(angB - angA);
                if (span <= 360.0 && WorkspaceTransform.NormalizeAngle360(angM - angA) > span + 1e-6)
                {
                    return null;
                }
                sweepDeg = span;
            }
            else
            {
                double span = WorkspaceTransform.NormalizeAngle360(angA - angB);
                if (WorkspaceTransform.NormalizeAngle360(angA - angM) > span + 1e-6)
                {
                    return null;
                }
                sweepDeg = -span;
            }

            if (Math.Abs(sweepDeg) < 1e-6 || Math.Abs(sweepDeg) >= 360.0)
            {
                return null;
            }

            return new ArcPrimitive(center, radius, angA, sweepDeg);
        }

        private static List<PathPrimitive> ReversePrimitiveList(List<PathPrimitive> list)
        {
            List<PathPrimitive> rev = new List<PathPrimitive>(list.Count);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                rev.Add(list[i].Reversed());
            }
            return rev;
        }

        private static bool IsBetterCandidate(double angle, double dist, double bestAngle, double bestDist)
        {
            if (angle < bestAngle - 1e-4)
            {
                return true;
            }
            if (Math.Abs(angle - bestAngle) <= 1e-4 && dist < bestDist)
            {
                return true;
            }
            return false;
        }

        private static double TurningAngleRad(GeoPoint t1, GeoPoint t2)
        {
            double dot = t1.X * t2.X + t1.Y * t2.Y;
            if (dot > 1.0) dot = 1.0;
            if (dot < -1.0) dot = -1.0;
            return Math.Acos(dot);
        }

        private static GeoPoint Negate(GeoPoint v)
        {
            return new GeoPoint(-v.X, -v.Y);
        }
    }
}
