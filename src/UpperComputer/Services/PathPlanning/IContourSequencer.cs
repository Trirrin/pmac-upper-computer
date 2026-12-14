using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    public interface IContourSequencer
    {
        string Id { get; }
        string DisplayName { get; }

        IReadOnlyList<PathContour> Sequence(
            IReadOnlyList<PathContour> contours,
            GeoPoint startPositionMm);
    }

    public sealed class ContourSequencerRegistry
    {
        private readonly Dictionary<string, IContourSequencer> _byId =
            new Dictionary<string, IContourSequencer>(StringComparer.OrdinalIgnoreCase);
        private readonly List<IContourSequencer> _ordered = new List<IContourSequencer>();

        public void Register(IContourSequencer sequencer)
        {
            if (sequencer == null) throw new ArgumentNullException("sequencer");
            if (string.IsNullOrWhiteSpace(sequencer.Id)) throw new ArgumentException("Sequencer Id is required.");

            if (_byId.ContainsKey(sequencer.Id))
            {
                _byId[sequencer.Id] = sequencer;
                for (int i = 0; i < _ordered.Count; i++)
                {
                    if (string.Equals(_ordered[i].Id, sequencer.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        _ordered[i] = sequencer;
                        break;
                    }
                }
            }
            else
            {
                _byId[sequencer.Id] = sequencer;
                _ordered.Add(sequencer);
            }
        }

        public IContourSequencer Get(string id)
        {
            IContourSequencer sequencer;
            if (id != null && _byId.TryGetValue(id, out sequencer))
            {
                return sequencer;
            }
            throw new KeyNotFoundException("Unknown contour sequencer: " + id);
        }

        public bool TryGet(string id, out IContourSequencer sequencer)
        {
            if (id != null && _byId.TryGetValue(id, out sequencer))
            {
                return true;
            }
            sequencer = null;
            return false;
        }

        public IReadOnlyList<IContourSequencer> GetAll()
        {
            return _ordered.AsReadOnly();
        }
    }

    public sealed class PreserveOrderSequencer : IContourSequencer
    {
        public string Id { get { return "preserve-order"; } }
        public string DisplayName { get { return "保持原序"; } }

        public IReadOnlyList<PathContour> Sequence(IReadOnlyList<PathContour> contours, GeoPoint startPositionMm)
        {
            if (contours == null || contours.Count == 0)
            {
                return new PathContour[0];
            }
            List<PathContour> list = new List<PathContour>(contours.Count);
            for (int i = 0; i < contours.Count; i++)
            {
                list.Add(contours[i].WithIndex(i));
            }
            return list;
        }
    }

    public sealed class NearestNeighborSequencer : IContourSequencer
    {
        public string Id { get { return "nearest-neighbor"; } }
        public string DisplayName { get { return "最近邻（可翻转）"; } }

        public IReadOnlyList<PathContour> Sequence(IReadOnlyList<PathContour> contours, GeoPoint startPositionMm)
        {
            if (contours == null || contours.Count == 0)
            {
                return new PathContour[0];
            }

            GeoPoint cur = startPositionMm != null ? new GeoPoint(startPositionMm.X, startPositionMm.Y) : new GeoPoint(0, 0);
            bool[] used = new bool[contours.Count];
            List<PathContour> ordered = new List<PathContour>(contours.Count);

            for (int step = 0; step < contours.Count; step++)
            {
                int bestIndex = -1;
                bool bestReversed = false;
                double bestDist = double.PositiveInfinity;

                for (int i = 0; i < contours.Count; i++)
                {
                    if (used[i])
                    {
                        continue;
                    }

                    bool reversed;
                    double dist = EvaluateEntry(contours[i], cur, out reversed);
                    if (bestIndex < 0 || dist < bestDist)
                    {
                        bestDist = dist;
                        bestIndex = i;
                        bestReversed = reversed;
                    }
                }

                used[bestIndex] = true;
                ordered.Add(ApplyOrientation(contours[bestIndex], cur, step, bestReversed));
                cur = ordered[ordered.Count - 1].EndPoint;
            }

            return ordered;
        }

        /// <summary>
        /// Rapid distance to the best entry of a contour. Open contours may be entered from either end;
        /// closed contours keep their direction and enter at the nearest vertex (circles: nearest circumference point).
        /// </summary>
        internal static double EvaluateEntry(PathContour contour, GeoPoint fromPosition, out bool reversed)
        {
            reversed = false;

            if (contour.IsSingleFullCircle)
            {
                ArcPrimitive circle = (ArcPrimitive)contour.Primitives[0];
                double gap = PathPrimitive.Distance(fromPosition, circle.Center) - circle.Radius;
                return Math.Max(0.0, gap);
            }

            if (contour.IsClosed && contour.Primitives.Count > 1)
            {
                double best = double.PositiveInfinity;
                for (int k = 0; k < contour.Primitives.Count; k++)
                {
                    double d = PathPrimitive.Distance(fromPosition, contour.Primitives[k].Start);
                    if (d < best)
                    {
                        best = d;
                    }
                }
                return best;
            }

            double dFwd = PathPrimitive.Distance(fromPosition, contour.StartPoint);
            double dRev = PathPrimitive.Distance(fromPosition, contour.EndPoint);
            if (dRev + 1e-9 < dFwd)
            {
                reversed = true;
                return dRev;
            }
            return dFwd;
        }

        /// <summary>Applies an entry decision: rotate closed contours to the vertex/circle point nearest the current position.</summary>
        internal static PathContour ApplyOrientation(PathContour contour, GeoPoint fromPosition, int newIndex, bool reversed)
        {
            if (contour.IsSingleFullCircle)
            {
                ArcPrimitive circle = (ArcPrimitive)contour.Primitives[0];
                double dx = fromPosition.X - circle.Center.X;
                double dy = fromPosition.Y - circle.Center.Y;
                double angleDeg = (dx * dx + dy * dy) > 1e-12
                    ? WorkspaceTransform.NormalizeAngle360(Math.Atan2(dy, dx) * 180.0 / Math.PI)
                    : circle.StartAngleDeg;
                return contour.RotatedToStart(0, angleDeg, newIndex);
            }

            if (contour.IsClosed && contour.Primitives.Count > 1)
            {
                int bestVertex = 0;
                double bestDist = double.PositiveInfinity;
                for (int k = 0; k < contour.Primitives.Count; k++)
                {
                    double d = PathPrimitive.Distance(fromPosition, contour.Primitives[k].Start);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestVertex = k;
                    }
                }
                return contour.RotatedToStart(bestVertex, null, newIndex);
            }

            return reversed ? contour.Reversed(newIndex) : contour.WithIndex(newIndex);
        }

        internal static double ComputeTotalRapidDistance(IReadOnlyList<PathContour> contours, GeoPoint startPositionMm)
        {
            if (contours == null || contours.Count == 0)
            {
                return 0.0;
            }
            GeoPoint cur = startPositionMm != null ? startPositionMm : new GeoPoint(0, 0);
            double total = 0.0;
            for (int i = 0; i < contours.Count; i++)
            {
                total += PathPrimitive.Distance(cur, contours[i].StartPoint);
                cur = contours[i].EndPoint;
            }
            return total;
        }
    }

    /// <summary>
    /// Nearest-neighbor tour improved by 2-opt segment reversals. Closed contours are modeled as point-like
    /// (their start rotates freely), open contours carry a forward/reversed state, so reversing a tour segment
    /// keeps every internal rapid identical and only the two boundary edges change: each move is an O(1) delta.
    /// After every sweep a 2-state dynamic program re-picks the optimal orientation of all open contours for the
    /// current order. The result is never worse than the nearest-neighbor tour it started from.
    /// </summary>
    public sealed class TwoOptSequencer : IContourSequencer
    {
        public const int MaxTwoOptContours = 400;
        public const int MaxIterations = 200;
        private const double CostEpsilon = 1e-6;

        public string Id { get { return "two-opt"; } }
        public string DisplayName { get { return "最近邻 + 2-opt"; } }

        public IReadOnlyList<PathContour> Sequence(IReadOnlyList<PathContour> contours, GeoPoint startPositionMm)
        {
            if (contours == null || contours.Count == 0)
            {
                return new PathContour[0];
            }

            GeoPoint start = startPositionMm != null ? new GeoPoint(startPositionMm.X, startPositionMm.Y) : new GeoPoint(0, 0);
            int n = contours.Count;

            int[] order = new int[n];
            bool[] reversed = new bool[n];
            BuildNearestNeighborTour(contours, start, order, reversed);

            List<PathContour> nearestNeighborTour = Assemble(contours, order, reversed, start);
            if (n <= 1 || n > MaxTwoOptContours)
            {
                return nearestNeighborTour;
            }

            double cost = TourCost(contours, order, reversed, start);
            for (int iter = 0; iter < MaxIterations; iter++)
            {
                bool improved = false;

                double dpCost = OptimizeOrientations(contours, order, reversed, start);
                if (dpCost < cost - CostEpsilon)
                {
                    cost = dpCost;
                    improved = true;
                }

                for (int i = 0; i < n - 1; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        double delta = ReversalDelta(contours, order, reversed, start, i, j);
                        if (delta < -CostEpsilon)
                        {
                            ReverseSegment(order, reversed, i, j);
                            cost += delta;
                            improved = true;
                        }
                    }
                }

                if (!improved)
                {
                    break;
                }
            }

            OptimizeOrientations(contours, order, reversed, start);
            List<PathContour> result = Assemble(contours, order, reversed, start);

            double resultCost = NearestNeighborSequencer.ComputeTotalRapidDistance(result, start);
            double baselineCost = NearestNeighborSequencer.ComputeTotalRapidDistance(nearestNeighborTour, start);
            return resultCost <= baselineCost + CostEpsilon ? result : nearestNeighborTour;
        }

        private static void BuildNearestNeighborTour(
            IReadOnlyList<PathContour> contours,
            GeoPoint start,
            int[] order,
            bool[] reversed)
        {
            int n = contours.Count;
            bool[] used = new bool[n];
            GeoPoint cur = start;

            for (int step = 0; step < n; step++)
            {
                int bestIndex = -1;
                bool bestReversed = false;
                double bestDist = double.PositiveInfinity;

                for (int i = 0; i < n; i++)
                {
                    if (used[i])
                    {
                        continue;
                    }
                    bool rev;
                    double dist = NearestNeighborSequencer.EvaluateEntry(contours[i], cur, out rev);
                    if (bestIndex < 0 || dist < bestDist)
                    {
                        bestDist = dist;
                        bestIndex = i;
                        bestReversed = rev;
                    }
                }

                used[bestIndex] = true;
                order[step] = bestIndex;
                reversed[step] = bestReversed;
                cur = contours[bestIndex].IsClosed
                    ? NearestNeighborSequencer.ApplyOrientation(contours[bestIndex], cur, step, false).EndPoint
                    : Exit(contours, bestIndex, bestReversed);
            }
        }

        private static bool IsPointLike(IReadOnlyList<PathContour> contours, int contourIndex)
        {
            return contours[contourIndex].IsClosed;
        }

        private static GeoPoint Entry(IReadOnlyList<PathContour> contours, int contourIndex, bool reversed)
        {
            if (IsPointLike(contours, contourIndex) || !reversed)
            {
                return contours[contourIndex].StartPoint;
            }
            return contours[contourIndex].EndPoint;
        }

        private static GeoPoint Exit(IReadOnlyList<PathContour> contours, int contourIndex, bool reversed)
        {
            if (IsPointLike(contours, contourIndex) || reversed)
            {
                return contours[contourIndex].StartPoint;
            }
            return contours[contourIndex].EndPoint;
        }

        private static double TourCost(
            IReadOnlyList<PathContour> contours,
            int[] order,
            bool[] reversed,
            GeoPoint start)
        {
            double total = PathPrimitive.Distance(start, Entry(contours, order[0], reversed[0]));
            for (int p = 0; p < order.Length - 1; p++)
            {
                total += PathPrimitive.Distance(Exit(contours, order[p], reversed[p]), Entry(contours, order[p + 1], reversed[p + 1]));
            }
            return total;
        }

        /// <summary>Change in tour cost from reversing positions [i, j] (flipping every open contour inside it).</summary>
        private static double ReversalDelta(
            IReadOnlyList<PathContour> contours,
            int[] order,
            bool[] reversed,
            GeoPoint start,
            int i,
            int j)
        {
            GeoPoint leftExit = i == 0 ? start : Exit(contours, order[i - 1], reversed[i - 1]);
            double before = PathPrimitive.Distance(leftExit, Entry(contours, order[i], reversed[i]));
            double after = PathPrimitive.Distance(leftExit, Entry(contours, order[j], !reversed[j]));

            if (j + 1 < order.Length)
            {
                GeoPoint rightEntry = Entry(contours, order[j + 1], reversed[j + 1]);
                before += PathPrimitive.Distance(Exit(contours, order[j], reversed[j]), rightEntry);
                after += PathPrimitive.Distance(Exit(contours, order[i], !reversed[i]), rightEntry);
            }

            return after - before;
        }

        private static void ReverseSegment(int[] order, bool[] reversed, int i, int j)
        {
            int left = i;
            int right = j;
            while (left < right)
            {
                int tmpIdx = order[left];
                order[left] = order[right];
                order[right] = tmpIdx;

                bool tmpRev = reversed[left];
                reversed[left] = !reversed[right];
                reversed[right] = !tmpRev;
                left++;
                right--;
            }
            if (left == right)
            {
                reversed[left] = !reversed[left];
            }
        }

        /// <summary>
        /// Exact 2-state dynamic program choosing forward vs reversed orientation for every open contour in a
        /// fixed order. Mutates <paramref name="reversed"/> and returns the resulting tour cost.
        /// </summary>
        private static double OptimizeOrientations(
            IReadOnlyList<PathContour> contours,
            int[] order,
            bool[] reversed,
            GeoPoint start)
        {
            int n = order.Length;
            double[] prevDp = new double[2];
            double[] curDp = new double[2];
            int[][] parent = new int[n][];

            prevDp[0] = PathPrimitive.Distance(start, Entry(contours, order[0], false));
            prevDp[1] = IsPointLike(contours, order[0])
                ? double.PositiveInfinity
                : PathPrimitive.Distance(start, Entry(contours, order[0], true));

            for (int p = 1; p < n; p++)
            {
                parent[p] = new int[2];
                bool pointLike = IsPointLike(contours, order[p]);
                for (int state = 0; state < 2; state++)
                {
                    if (state == 1 && pointLike)
                    {
                        curDp[state] = double.PositiveInfinity;
                        parent[p][state] = 0;
                        continue;
                    }

                    GeoPoint entry = Entry(contours, order[p], state == 1);
                    double from0 = prevDp[0] + PathPrimitive.Distance(Exit(contours, order[p - 1], false), entry);
                    double from1 = prevDp[1] + PathPrimitive.Distance(Exit(contours, order[p - 1], true), entry);
                    if (from0 <= from1)
                    {
                        curDp[state] = from0;
                        parent[p][state] = 0;
                    }
                    else
                    {
                        curDp[state] = from1;
                        parent[p][state] = 1;
                    }
                }

                prevDp[0] = curDp[0];
                prevDp[1] = curDp[1];
            }

            int lastState = prevDp[0] <= prevDp[1] ? 0 : 1;
            double totalCost = prevDp[lastState];

            int[] chosen = new int[n];
            chosen[n - 1] = lastState;
            for (int p = n - 1; p > 0; p--)
            {
                chosen[p - 1] = parent[p][chosen[p]];
            }

            for (int p = 0; p < n; p++)
            {
                reversed[p] = chosen[p] == 1;
            }
            return totalCost;
        }

        private static List<PathContour> Assemble(
            IReadOnlyList<PathContour> contours,
            int[] order,
            bool[] reversed,
            GeoPoint start)
        {
            List<PathContour> tour = new List<PathContour>(order.Length);
            GeoPoint cur = start;
            for (int p = 0; p < order.Length; p++)
            {
                PathContour contour = contours[order[p]];
                PathContour oriented = contour.IsClosed
                    ? NearestNeighborSequencer.ApplyOrientation(contour, cur, p, false)
                    : (reversed[p] ? contour.Reversed(p) : contour.WithIndex(p));
                tour.Add(oriented);
                cur = oriented.EndPoint;
            }
            return tour;
        }
    }
}
