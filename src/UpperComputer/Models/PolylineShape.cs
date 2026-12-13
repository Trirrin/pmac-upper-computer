using System.Collections.Generic;

namespace UpperComputer.Models
{
    /// <summary>折线图元：有序点列（机床坐标）。</summary>
    public class PolylineShape : GeoShape
    {
        public List<GeoPoint> Points { get; set; }

        public PolylineShape()
        {
            Type = ShapeType.Polyline;
            Points = new List<GeoPoint>();
        }
    }
}
