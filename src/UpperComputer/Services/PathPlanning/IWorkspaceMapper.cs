using System;
using System.Collections.Generic;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    public interface IWorkspaceMapper
    {
        WorkspaceTransform ComputeTransform(
            IReadOnlyList<GeoShape> shapes,
            StageBounds activeBounds,
            WorkspaceMappingOptions options,
            IList<PlanDiagnostic> diagnostics = null);
    }

    public sealed class WorkspaceMapper : IWorkspaceMapper
    {
        private static readonly double[] CardinalAngles = { 0.0, 90.0, 180.0, 270.0 };

        public WorkspaceTransform ComputeTransform(
            IReadOnlyList<GeoShape> shapes,
            StageBounds activeBounds,
            WorkspaceMappingOptions options,
            IList<PlanDiagnostic> diagnostics = null)
        {
            if (activeBounds == null)
            {
                throw new ArgumentNullException("activeBounds");
            }

            WorkspaceMappingOptions opt = options != null ? options.Clone() : new WorkspaceMappingOptions();
            double margin = Math.Max(0.0, opt.MarginMm);
            if (2.0 * margin >= activeBounds.WidthMm || 2.0 * margin >= activeBounds.HeightMm)
            {
                if (diagnostics != null)
                {
                    diagnostics.Add(new PlanDiagnostic(
                        DiagnosticSeverity.Warning,
                        "MARGIN_CLAMPED",
                        "安全边距超过工作台有效尺寸，已自动归零。"));
                }
                margin = 0.0;
            }

            GeoBounds safeBounds = new GeoBounds(
                activeBounds.XMinMm + margin,
                activeBounds.YMinMm + margin,
                activeBounds.XMaxMm - margin,
                activeBounds.YMaxMm - margin);

            GeoBounds drawingBounds = ComputeDrawingBounds(shapes, 0.0, new GeoPoint(0, 0));
            if (drawingBounds.IsEmpty)
            {
                GeoPoint center = safeBounds.Center;
                return new WorkspaceTransform(
                    new GeoPoint(0, 0),
                    opt.Mode == WorkspaceMappingMode.AnchorToMachineOrigin || opt.Mode == WorkspaceMappingMode.Manual
                        ? new GeoPoint(opt.OffsetXMm, opt.OffsetYMm)
                        : center,
                    opt.Mode == WorkspaceMappingMode.Manual && opt.Scale > 0 ? opt.Scale : 1.0,
                    opt.RotationDeg,
                    opt.InvertY,
                    GeoBounds.Empty,
                    GeoBounds.Empty,
                    safeBounds,
                    false);
            }

            GeoPoint pivot;
            GeoPoint machineAnchor;
            double scale;
            bool wasAutoScaledDown = false;

            if (opt.Mode == WorkspaceMappingMode.AnchorToMachineOrigin)
            {
                // The anchor is settled once the drawing's extent on the stage is known.
                pivot = new GeoPoint(0, 0);
                machineAnchor = new GeoPoint(0, 0);
                scale = 1.0;
            }
            else if (opt.Mode == WorkspaceMappingMode.Manual)
            {
                pivot = new GeoPoint(0, 0);
                machineAnchor = new GeoPoint(opt.OffsetXMm, opt.OffsetYMm);
                scale = opt.Scale > 0 && !double.IsNaN(opt.Scale) && !double.IsInfinity(opt.Scale)
                    ? opt.Scale
                    : 1.0;
            }
            else
            {
                pivot = drawingBounds.Center;
                GeoBounds rotatedBounds = ComputeDrawingBounds(shapes, opt.RotationDeg, pivot);
                double rotW = rotatedBounds.Width;
                double rotH = rotatedBounds.Height;

                if (rotW <= 1e-9 && rotH <= 1e-9)
                {
                    scale = 1.0;
                }
                else
                {
                    double sx = rotW > 1e-9 ? safeBounds.Width / rotW : double.PositiveInfinity;
                    double sy = rotH > 1e-9 ? safeBounds.Height / rotH : double.PositiveInfinity;
                    double fitScale = Math.Min(sx, sy);
                    if (double.IsInfinity(fitScale) || fitScale <= 0)
                    {
                        fitScale = 1.0;
                    }

                    if (opt.Mode == WorkspaceMappingMode.FitFillWorkspace)
                    {
                        scale = fitScale;
                        wasAutoScaledDown = scale < 1.0 - 1e-9;
                    }
                    else
                    {
                        if (fitScale < 1.0)
                        {
                            scale = fitScale;
                            wasAutoScaledDown = true;
                        }
                        else
                        {
                            scale = 1.0;
                            wasAutoScaledDown = false;
                        }
                    }
                }

                // Shift machineAnchor so the rotated bounding box center lands on safeBounds.Center.
                double rotCenterX = (rotatedBounds.MinX + rotatedBounds.MaxX) * 0.5;
                double rotCenterY = (rotatedBounds.MinY + rotatedBounds.MaxY) * 0.5;
                GeoPoint safeCenter = safeBounds.Center;
                machineAnchor = new GeoPoint(
                    safeCenter.X - scale * rotCenterX,
                    safeCenter.Y - (opt.InvertY ? -scale * rotCenterY : scale * rotCenterY));
            }

            WorkspaceTransform provisional = new WorkspaceTransform(
                pivot,
                machineAnchor,
                scale,
                opt.RotationDeg,
                opt.InvertY,
                drawingBounds,
                GeoBounds.Empty,
                safeBounds,
                wasAutoScaledDown);

            if (opt.Mode == WorkspaceMappingMode.AnchorToMachineOrigin)
            {
                // The drawing's corner that ends up top-left on the stage, once turned and flipped, goes
                // to the anchor, so it spreads over +X/+Y from there. Manual mode keeps the drawing's
                // own (0, 0) as the reference.
                GeoBounds asDrawn = ComputeMappedBounds(shapes, provisional);
                machineAnchor = new GeoPoint(opt.OffsetXMm - asDrawn.MinX, opt.OffsetYMm - asDrawn.MinY);
                provisional = new WorkspaceTransform(
                    pivot,
                    machineAnchor,
                    scale,
                    opt.RotationDeg,
                    opt.InvertY,
                    drawingBounds,
                    GeoBounds.Empty,
                    safeBounds,
                    wasAutoScaledDown);
            }

            GeoBounds mappedBounds = ComputeMappedBounds(shapes, provisional);

            return new WorkspaceTransform(
                pivot,
                machineAnchor,
                scale,
                opt.RotationDeg,
                opt.InvertY,
                drawingBounds,
                mappedBounds,
                safeBounds,
                wasAutoScaledDown);
        }

        private static GeoBounds ComputeDrawingBounds(
            IReadOnlyList<GeoShape> shapes,
            double rotationDeg,
            GeoPoint pivot)
        {
            if (shapes == null || shapes.Count == 0)
            {
                return GeoBounds.Empty;
            }

            double rad = rotationDeg * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);

            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;
            bool any = false;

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
                    IncludeRotated(line.Start, pivot, cos, sin, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    IncludeRotated(line.End, pivot, cos, sin, ref minX, ref minY, ref maxX, ref maxY, ref any);
                }
                else if (shape.Type == ShapeType.Rectangle)
                {
                    RectangleShape rect = (RectangleShape)shape;
                    GeoPoint[] corners = rect.Corners();
                    for (int k = 0; k < corners.Length; k++)
                    {
                        IncludeRotated(corners[k], pivot, cos, sin, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    }
                }
                else if (shape.Type == ShapeType.Polyline)
                {
                    PolylineShape poly = (PolylineShape)shape;
                    for (int k = 0; k < poly.Points.Count; k++)
                    {
                        IncludeRotated(poly.Points[k], pivot, cos, sin, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    }
                }
                else if (shape.Type == ShapeType.Circle)
                {
                    CircleShape circle = (CircleShape)shape;
                    if (circle.Radius <= 0)
                    {
                        continue;
                    }
                    GeoPoint c = RotateRelative(circle.Center, pivot, cos, sin);
                    IncludePoint(c.X - circle.Radius, c.Y - circle.Radius, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    IncludePoint(c.X + circle.Radius, c.Y + circle.Radius, ref minX, ref minY, ref maxX, ref maxY, ref any);
                }
                else if (shape.Type == ShapeType.Arc)
                {
                    ArcShape arc = (ArcShape)shape;
                    double sweep;
                    if (!TryGetPositiveArcSweep(arc, out sweep))
                    {
                        continue;
                    }
                    GeoPoint c = RotateRelative(arc.Center, pivot, cos, sin);
                    double startRot = WorkspaceTransform.NormalizeAngle360(arc.StartAngle + rotationDeg);
                    IncludeArcPoint(c, arc.Radius, startRot, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    IncludeArcPoint(c, arc.Radius, startRot + sweep, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    for (int k = 0; k < CardinalAngles.Length; k++)
                    {
                        double rel = WorkspaceTransform.NormalizeAngle360(CardinalAngles[k] - startRot);
                        if (rel <= sweep + 1e-9)
                        {
                            IncludeArcPoint(c, arc.Radius, CardinalAngles[k], ref minX, ref minY, ref maxX, ref maxY, ref any);
                        }
                    }
                }
            }

            return any ? new GeoBounds(minX, minY, maxX, maxY) : GeoBounds.Empty;
        }

        private static GeoBounds ComputeMappedBounds(IReadOnlyList<GeoShape> shapes, WorkspaceTransform transform)
        {
            if (shapes == null || shapes.Count == 0)
            {
                return GeoBounds.Empty;
            }

            double minX = double.PositiveInfinity;
            double minY = double.PositiveInfinity;
            double maxX = double.NegativeInfinity;
            double maxY = double.NegativeInfinity;
            bool any = false;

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
                    IncludePoint(p1.X, p1.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    IncludePoint(p2.X, p2.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
                }
                else if (shape.Type == ShapeType.Rectangle)
                {
                    RectangleShape rect = (RectangleShape)shape;
                    GeoPoint[] corners = rect.Corners();
                    for (int k = 0; k < corners.Length; k++)
                    {
                        GeoPoint p = transform.TransformPoint(corners[k]);
                        IncludePoint(p.X, p.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    }
                }
                else if (shape.Type == ShapeType.Polyline)
                {
                    PolylineShape poly = (PolylineShape)shape;
                    for (int k = 0; k < poly.Points.Count; k++)
                    {
                        GeoPoint p = transform.TransformPoint(poly.Points[k]);
                        IncludePoint(p.X, p.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    }
                }
                else if (shape.Type == ShapeType.Circle)
                {
                    CircleShape circle = (CircleShape)shape;
                    if (circle.Radius <= 0)
                    {
                        continue;
                    }
                    GeoPoint c = transform.TransformPoint(circle.Center);
                    double r = circle.Radius * transform.Scale;
                    IncludePoint(c.X - r, c.Y - r, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    IncludePoint(c.X + r, c.Y + r, ref minX, ref minY, ref maxX, ref maxY, ref any);
                }
                else if (shape.Type == ShapeType.Arc)
                {
                    ArcShape arc = (ArcShape)shape;
                    double sweep;
                    if (!TryGetPositiveArcSweep(arc, out sweep))
                    {
                        continue;
                    }
                    ArcPrimitive mapped = transform.TransformArc(arc.Center, arc.Radius, arc.StartAngle, sweep);
                    GeoPoint s = mapped.Start;
                    GeoPoint e = mapped.End;
                    IncludePoint(s.X, s.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    IncludePoint(e.X, e.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
                    for (int k = 0; k < CardinalAngles.Length; k++)
                    {
                        if (mapped.ContainsAngleDeg(CardinalAngles[k]))
                        {
                            GeoPoint cp = mapped.PointAtAngleDeg(CardinalAngles[k]);
                            IncludePoint(cp.X, cp.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
                        }
                    }
                }
            }

            return any ? new GeoBounds(minX, minY, maxX, maxY) : GeoBounds.Empty;
        }

        internal static bool TryGetPositiveArcSweep(ArcShape arc, out double sweepDeg)
        {
            sweepDeg = 0.0;
            if (arc == null || arc.Radius <= 1e-9)
            {
                return false;
            }
            double raw = arc.EndAngle - arc.StartAngle;
            if (Math.Abs(raw) < 1e-6)
            {
                return false;
            }
            if (raw > 0.0)
            {
                sweepDeg = raw >= 360.0 - 1e-6 ? 360.0 : raw;
                return true;
            }
            double norm = WorkspaceTransform.NormalizeAngle360(raw);
            if (norm < 1e-6)
            {
                return false;
            }
            sweepDeg = norm;
            return true;
        }

        private static GeoPoint RotateRelative(GeoPoint pt, GeoPoint pivot, double cos, double sin)
        {
            double dx = pt.X - pivot.X;
            double dy = pt.Y - pivot.Y;
            return new GeoPoint(dx * cos - dy * sin, dx * sin + dy * cos);
        }

        private static void IncludeRotated(
            GeoPoint pt,
            GeoPoint pivot,
            double cos,
            double sin,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY,
            ref bool any)
        {
            GeoPoint r = RotateRelative(pt, pivot, cos, sin);
            IncludePoint(r.X, r.Y, ref minX, ref minY, ref maxX, ref maxY, ref any);
        }

        private static void IncludeArcPoint(
            GeoPoint center,
            double radius,
            double angleDeg,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY,
            ref bool any)
        {
            double rad = angleDeg * Math.PI / 180.0;
            IncludePoint(
                center.X + radius * Math.Cos(rad),
                center.Y + radius * Math.Sin(rad),
                ref minX, ref minY, ref maxX, ref maxY, ref any);
        }

        private static void IncludePoint(
            double x,
            double y,
            ref double minX,
            ref double minY,
            ref double maxX,
            ref double maxY,
            ref bool any)
        {
            if (!any)
            {
                minX = maxX = x;
                minY = maxY = y;
                any = true;
                return;
            }
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
    }
}
