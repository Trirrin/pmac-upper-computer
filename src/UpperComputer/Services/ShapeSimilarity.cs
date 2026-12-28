using System;
using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    /// <summary>
    /// Moves shapes into another frame that differs from theirs by a uniform scale, a rotation, an
    /// optional mirror and a translation, as an <see cref="Affine2D"/> describes. Circles and arcs keep
    /// their type; so does a rectangle as long as the frame leaves the axes where they were, which is
    /// what typed input needs and <see cref="ShapeTransform.Apply"/>, made for block references, does
    /// not do.
    /// </summary>
    public static class ShapeSimilarity
    {
        public static void Apply(IList<GeoShape> shapes, Affine2D frame)
        {
            if (shapes == null)
            {
                return;
            }
            double scale = frame.Scale;
            double rotation = frame.RotationDeg;
            bool reversed = frame.ReversesOrientation;

            for (int i = 0; i < shapes.Count; i++)
            {
                GeoShape s = shapes[i];
                if (s == null)
                {
                    continue;
                }
                if (s.Type == ShapeType.Line)
                {
                    LineShape l = (LineShape)s;
                    l.Start = frame.Apply(l.Start);
                    l.End = frame.Apply(l.End);
                }
                else if (s.Type == ShapeType.Polyline)
                {
                    PolylineShape p = (PolylineShape)s;
                    for (int k = 0; k < p.Points.Count; k++)
                    {
                        p.Points[k] = frame.Apply(p.Points[k]);
                    }
                }
                else if (s.Type == ShapeType.Circle)
                {
                    CircleShape c = (CircleShape)s;
                    c.Center = frame.Apply(c.Center);
                    c.Radius = c.Radius * scale;
                }
                else if (s.Type == ShapeType.Arc)
                {
                    ArcShape a = (ArcShape)s;
                    double sweep = a.EndAngle - a.StartAngle;
                    if (sweep <= 0)
                    {
                        sweep += 360;
                    }
                    double end = a.StartAngle + sweep;
                    a.Center = frame.Apply(a.Center);
                    a.Radius = a.Radius * scale;
                    // A direction at angle t goes to rotation + t, or rotation - t under a mirror. A mirror
                    // also turns the counter-clockwise arc into a clockwise one, so its ends swap.
                    a.StartAngle = ShapeTransform.Norm360(reversed ? rotation - end : rotation + a.StartAngle);
                    a.EndAngle = a.StartAngle + sweep;
                }
                else if (s.Type == ShapeType.Rectangle)
                {
                    RectangleShape rc = (RectangleShape)s;
                    if (frame.IsAxisAligned)
                    {
                        rc.Corner1 = frame.Apply(rc.Corner1);
                        rc.Corner2 = frame.Apply(rc.Corner2);
                    }
                    else
                    {
                        GeoPoint[] corners = rc.Corners();
                        PolylineShape p = new PolylineShape { Id = rc.Id, Layer = rc.Layer, Color = rc.Color };
                        for (int k = 0; k < corners.Length; k++)
                        {
                            p.Points.Add(frame.Apply(corners[k]));
                        }
                        p.Points.Add(p.Points[0]);
                        shapes[i] = p;
                    }
                }
            }
        }
    }
}
