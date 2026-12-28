using System;

namespace UpperComputer.Models
{
    /// <summary>
    /// An affine map between two frames in millimetres: target = M * point + T. M is a uniform scale, a
    /// rotation and an optional mirror, so a circle stays a circle.
    /// </summary>
    public struct Affine2D
    {
        public readonly double Mxx;
        public readonly double Mxy;
        public readonly double Myx;
        public readonly double Myy;
        public readonly double Tx;
        public readonly double Ty;

        public static readonly Affine2D Identity = new Affine2D(1, 0, 0, 1, 0, 0);

        /// <summary>Reflects about the X axis: +Y lies where the other frame's -Y was.</summary>
        public static readonly Affine2D MirrorY = new Affine2D(1, 0, 0, -1, 0, 0);

        public Affine2D(double mxx, double mxy, double myx, double myy, double tx, double ty)
        {
            Mxx = mxx;
            Mxy = mxy;
            Myx = myx;
            Myy = myy;
            Tx = tx;
            Ty = ty;
        }

        public GeoPoint Apply(GeoPoint p)
        {
            return new GeoPoint(Mxx * p.X + Mxy * p.Y + Tx, Myx * p.X + Myy * p.Y + Ty);
        }

        /// <summary>The map that sends every target point back to its source; undefined for a singular M.</summary>
        public Affine2D Inverse
        {
            get
            {
                double det = Mxx * Myy - Mxy * Myx;
                if (Math.Abs(det) < 1e-12 || double.IsNaN(det))
                {
                    throw new InvalidOperationException("The affine map is singular and has no inverse.");
                }
                return new Affine2D(
                    Myy / det,
                    -Mxy / det,
                    -Myx / det,
                    Mxx / det,
                    -(Myy * Tx - Mxy * Ty) / det,
                    -(-Myx * Tx + Mxx * Ty) / det);
            }
        }

        /// <summary>How many millimetres of the target one millimetre of the source makes.</summary>
        public double Scale
        {
            get { return Math.Sqrt(Math.Abs(Mxx * Myy - Mxy * Myx)); }
        }

        /// <summary>
        /// The math angle, in the target frame, of the image of the source +X axis: a direction at source
        /// angle t goes to this angle plus t, or this angle minus t under a mirror.
        /// </summary>
        public double RotationDeg
        {
            get { return Math.Atan2(Myx, Mxx) * 180.0 / Math.PI; }
        }

        /// <summary>True for a map with a mirror: it turns a counter-clockwise arc into a clockwise one.</summary>
        public bool ReversesOrientation
        {
            get { return Mxx * Myy - Mxy * Myx < 0; }
        }

        /// <summary>True when the map keeps the axes where they were, apart from signs and scale.</summary>
        public bool IsAxisAligned
        {
            get { return Math.Abs(Mxy) < 1e-12 && Math.Abs(Myx) < 1e-12; }
        }

        /// <summary>
        /// The affine a point map carries, read off from where it sends the origin and the two unit
        /// points. The point map must be affine.
        /// </summary>
        public static Affine2D FromPointMap(Func<GeoPoint, GeoPoint> map)
        {
            if (map == null)
            {
                throw new ArgumentNullException("map");
            }
            GeoPoint o = map(new GeoPoint(0, 0));
            GeoPoint ex = map(new GeoPoint(1, 0));
            GeoPoint ey = map(new GeoPoint(0, 1));
            return new Affine2D(ex.X - o.X, ey.X - o.X, ex.Y - o.Y, ey.Y - o.Y, o.X, o.Y);
        }
    }
}
