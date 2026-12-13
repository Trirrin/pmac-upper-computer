using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using UpperComputer.Models;

namespace UpperComputer.Services
{
    [DataContract]
    public class ShapeDto
    {
        [DataMember(Order = 1)]
        public string Type { get; set; }

        [DataMember(Order = 2)]
        public string Layer { get; set; }

        [DataMember(Order = 3)]
        public int Argb { get; set; }

        [DataMember(Order = 4)]
        public double[] Data { get; set; }
    }

    [DataContract]
    public class DrawingDto
    {
        [DataMember(Order = 1)]
        public string Version { get; set; }

        [DataMember(Order = 2)]
        public string Created { get; set; }

        [DataMember(Order = 3)]
        public List<ShapeDto> Shapes { get; set; }
    }

    /// <summary>
    /// 工程文件（.ucg）读写：把图元表序列化为 JSON，便于保存绘制结果与下次继续编辑。
    /// 每种图元的 Data 数组含义固定：直线 x1,y1,x2,y2；整圆 cx,cy,r；圆弧 cx,cy,r,a1,a2；折线 x1,y1,...
    /// </summary>
    public static class ShapeFile
    {
        public const string Extension = ".ucg";

        public static void Save(string path, IEnumerable<GeoShape> shapes)
        {
            DrawingDto dto = new DrawingDto
            {
                Version = "1.0",
                Created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Shapes = new List<ShapeDto>()
            };
            foreach (GeoShape s in shapes)
            {
                dto.Shapes.Add(ToDto(s));
            }
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(DrawingDto));
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                ser.WriteObject(fs, dto);
            }
        }

        public static List<GeoShape> Load(string path)
        {
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(DrawingDto));
            DrawingDto dto;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            {
                dto = (DrawingDto)ser.ReadObject(fs);
            }
            List<GeoShape> shapes = new List<GeoShape>();
            if (dto == null || dto.Shapes == null)
            {
                return shapes;
            }
            int n = 0;
            foreach (ShapeDto d in dto.Shapes)
            {
                GeoShape s = FromDto(d, ref n);
                if (s != null)
                {
                    shapes.Add(s);
                }
            }
            return shapes;
        }

        public static ShapeDto ToDto(GeoShape s)
        {
            ShapeDto dto = new ShapeDto
            {
                Type = s.Type.ToString().ToUpperInvariant(),
                Layer = s.Layer,
                Argb = s.Color.ToArgb()
            };
            switch (s.Type)
            {
                case ShapeType.Line:
                {
                    LineShape l = (LineShape)s;
                    dto.Data = new double[] { l.Start.X, l.Start.Y, l.End.X, l.End.Y };
                    break;
                }
                case ShapeType.Circle:
                {
                    CircleShape c = (CircleShape)s;
                    dto.Data = new double[] { c.Center.X, c.Center.Y, c.Radius };
                    break;
                }
                case ShapeType.Arc:
                {
                    ArcShape a = (ArcShape)s;
                    dto.Data = new double[] { a.Center.X, a.Center.Y, a.Radius, a.StartAngle, a.EndAngle };
                    break;
                }
                case ShapeType.Polyline:
                {
                    PolylineShape p = (PolylineShape)s;
                    double[] arr = new double[p.Points.Count * 2];
                    for (int i = 0; i < p.Points.Count; i++)
                    {
                        arr[i * 2] = p.Points[i].X;
                        arr[i * 2 + 1] = p.Points[i].Y;
                    }
                    dto.Data = arr;
                    break;
                }
                case ShapeType.Rectangle:
                {
                    RectangleShape r = (RectangleShape)s;
                    dto.Data = new double[] { r.Corner1.X, r.Corner1.Y, r.Corner2.X, r.Corner2.Y };
                    break;
                }
            }
            return dto;
        }

        private static GeoShape FromDto(ShapeDto dto, ref int seq)
        {
            if (dto == null || dto.Data == null)
            {
                return null;
            }
            seq++;
            Color color = dto.Argb == 0 ? Color.FromArgb(30, 30, 30) : Color.FromArgb(dto.Argb);
            string layer = string.IsNullOrEmpty(dto.Layer) ? "0" : dto.Layer;
            double[] d = dto.Data;
            switch (dto.Type)
            {
                case "LINE":
                    if (d.Length < 4)
                    {
                        return null;
                    }
                    return new LineShape
                    {
                        Id = "L" + seq,
                        Layer = layer,
                        Color = color,
                        Start = new GeoPoint(d[0], d[1]),
                        End = new GeoPoint(d[2], d[3])
                    };
                case "CIRCLE":
                    if (d.Length < 3)
                    {
                        return null;
                    }
                    return new CircleShape
                    {
                        Id = "C" + seq,
                        Layer = layer,
                        Color = color,
                        Center = new GeoPoint(d[0], d[1]),
                        Radius = d[2]
                    };
                case "ARC":
                    if (d.Length < 5)
                    {
                        return null;
                    }
                    return new ArcShape
                    {
                        Id = "A" + seq,
                        Layer = layer,
                        Color = color,
                        Center = new GeoPoint(d[0], d[1]),
                        Radius = d[2],
                        StartAngle = d[3],
                        EndAngle = d[4]
                    };
                case "POLYLINE":
                    if (d.Length < 4)
                    {
                        return null;
                    }
                    PolylineShape pl = new PolylineShape
                    {
                        Id = "P" + seq,
                        Layer = layer,
                        Color = color
                    };
                    for (int i = 0; i + 1 < d.Length; i += 2)
                    {
                        pl.Points.Add(new GeoPoint(d[i], d[i + 1]));
                    }
                    return pl;
                case "RECTANGLE":
                    if (d.Length < 4)
                    {
                        return null;
                    }
                    return new RectangleShape
                    {
                        Id = "R" + seq,
                        Layer = layer,
                        Color = color,
                        Corner1 = new GeoPoint(d[0], d[1]),
                        Corner2 = new GeoPoint(d[2], d[3])
                    };
            }
            return null;
        }
    }
}
