using System;
using System.Collections.Generic;
using ACadSharp;
using ACadSharp.IO;
using UpperComputer.Models;
using AcDxfWriter = ACadSharp.IO.DxfWriter;

namespace UpperComputer.Services
{
    /// <summary>Exports shapes to AC1032 UTF-8 ASCII DXF (mm) via ACadSharp.</summary>
    public static class DxfWriter
    {
        public static void Save(string path, List<GeoShape> shapes)
        {
            CadDocument doc = DwgWriterEx.BuildDocument(shapes, ACadVersion.AC1032);
            AcDxfWriter.Write(path, doc, binary: false, new DxfWriterConfiguration(), null);
        }

        /// <summary>包围盒，供 HEADER 的 $EXTMIN / $EXTMAX 与调用方校验使用。</summary>
        public static bool Bounds(List<GeoShape> shapes, out double left, out double bottom, out double right, out double top)
        {
            left = double.MaxValue;
            bottom = double.MaxValue;
            right = double.MinValue;
            top = double.MinValue;
            bool any = false;
            foreach (GeoShape s in shapes)
            {
                any = true;
                if (s.Type == ShapeType.Line)
                {
                    LineShape l = (LineShape)s;
                    left = Math.Min(left, Math.Min(l.Start.X, l.End.X));
                    right = Math.Max(right, Math.Max(l.Start.X, l.End.X));
                    bottom = Math.Min(bottom, Math.Min(l.Start.Y, l.End.Y));
                    top = Math.Max(top, Math.Max(l.Start.Y, l.End.Y));
                }
                else if (s.Type == ShapeType.Circle || s.Type == ShapeType.Arc)
                {
                    GeoPoint c = s.Type == ShapeType.Circle ? ((CircleShape)s).Center : ((ArcShape)s).Center;
                    double rad = s.Type == ShapeType.Circle ? ((CircleShape)s).Radius : ((ArcShape)s).Radius;
                    left = Math.Min(left, c.X - rad);
                    right = Math.Max(right, c.X + rad);
                    bottom = Math.Min(bottom, c.Y - rad);
                    top = Math.Max(top, c.Y + rad);
                }
                else if (s.Type == ShapeType.Rectangle)
                {
                    RectangleShape rc = (RectangleShape)s;
                    left = Math.Min(left, rc.Left);
                    right = Math.Max(right, rc.Right);
                    bottom = Math.Min(bottom, rc.Bottom);
                    top = Math.Max(top, rc.Top);
                }
                else
                {
                    PolylineShape p = (PolylineShape)s;
                    foreach (GeoPoint q in p.Points)
                    {
                        left = Math.Min(left, q.X);
                        right = Math.Max(right, q.X);
                        bottom = Math.Min(bottom, q.Y);
                        top = Math.Max(top, q.Y);
                    }
                }
            }
            return any;
        }
    }
}
