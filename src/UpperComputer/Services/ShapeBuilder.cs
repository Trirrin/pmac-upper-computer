using System;
using System.Collections.Generic;
using System.Drawing;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    public static class ShapeBuilder
    {
        public const int DefaultStarPoints = 5;

        /// <summary>Inner-to-outer radius ratio of a regular 5-point star with collinear edges.</summary>
        public static readonly double RegularPentagramInnerRatio = (3.0 - Math.Sqrt(5.0)) / 2.0;

        /// <summary>Closes on vertex 0 so rendering and CAD export treat the star as a closed polyline.</summary>
        public static List<GeoPoint> BuildStarPoints(
            GeoPoint center,
            double outerRadius,
            double innerRadius,
            int points,
            double startAngleRad)
        {
            if (center == null
                || points < 3
                || !(outerRadius > 0) || double.IsInfinity(outerRadius)
                || !(innerRadius > 0) || innerRadius >= outerRadius)
            {
                return null;
            }

            int vertexCount = points * 2;
            double stepRad = Math.PI / points;
            List<GeoPoint> result = new List<GeoPoint>(vertexCount + 1);
            for (int i = 0; i < vertexCount; i++)
            {
                double r = (i % 2 == 0) ? outerRadius : innerRadius;
                double angle = startAngleRad + i * stepRad;
                result.Add(new GeoPoint(
                    center.X + r * Math.Cos(angle),
                    center.Y + r * Math.Sin(angle)));
            }
            result.Add(new GeoPoint(result[0].X, result[0].Y));
            return result;
        }

        public static PolylineShape CreateStar(
            GeoPoint center,
            double outerRadius,
            double innerRadius,
            int points,
            double startAngleRad,
            string layer,
            Color color)
        {
            List<GeoPoint> pts = BuildStarPoints(center, outerRadius, innerRadius, points, startAngleRad);
            if (pts == null)
            {
                return null;
            }
            PolylineShape shape = new PolylineShape
            {
                Layer = layer,
                Color = color
            };
            shape.Points.AddRange(pts);
            return shape;
        }

        /// <summary>Iterative Ramer-Douglas-Peucker simplification; preserves endpoints and closed loops.</summary>
        public static List<GeoPoint> SimplifyPolyline(IList<GeoPoint> points, double epsilonMm)
        {
            List<GeoPoint> result = new List<GeoPoint>();
            if (points == null || points.Count == 0)
            {
                return result;
            }
            if (points.Count <= 2 || epsilonMm <= 0)
            {
                for (int i = 0; i < points.Count; i++)
                {
                    result.Add(new GeoPoint(points[i].X, points[i].Y));
                }
                return result;
            }

            bool[] keep = new bool[points.Count];
            keep[0] = true;
            keep[points.Count - 1] = true;

            Stack<int> starts = new Stack<int>();
            Stack<int> ends = new Stack<int>();
            starts.Push(0);
            ends.Push(points.Count - 1);

            while (starts.Count > 0)
            {
                int start = starts.Pop();
                int end = ends.Pop();
                double maxDist = -1.0;
                int split = -1;
                GeoPoint a = points[start];
                GeoPoint b = points[end];

                for (int i = start + 1; i < end; i++)
                {
                    GeoPoint closest = GeometryAdvisor.ClosestOnSegment(points[i], a, b);
                    double d = GeometryAdvisor.Dist(points[i], closest);
                    if (d > maxDist)
                    {
                        maxDist = d;
                        split = i;
                    }
                }

                if (split > start && maxDist > epsilonMm)
                {
                    keep[split] = true;
                    starts.Push(start);
                    ends.Push(split);
                    starts.Push(split);
                    ends.Push(end);
                }
            }

            for (int i = 0; i < points.Count; i++)
            {
                if (keep[i])
                {
                    result.Add(new GeoPoint(points[i].X, points[i].Y));
                }
            }
            return result;
        }
    }
}
