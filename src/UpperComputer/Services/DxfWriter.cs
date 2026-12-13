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
                double l, b, r, t;
                GeometryAdvisor.GetBounds(s, out l, out b, out r, out t);
                left = Math.Min(left, l);
                right = Math.Max(right, r);
                bottom = Math.Min(bottom, b);
                top = Math.Max(top, t);
            }
            return any;
        }
    }
}
