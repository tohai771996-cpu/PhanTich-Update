namespace HT.PrecastModel.Core.Models
{
    public readonly struct Vec3
    {
        public double X { get; }
        public double Y { get; }
        public double Z { get; }

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double Dot(Vec3 other) => X * other.X + Y * other.Y + Z * other.Z;

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, double s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
    }

    public sealed class WallMetrics
    {
        public double LengthMm { get; set; }
        public double HeightMm { get; set; }
        public double WidthMm { get; set; }
        public double RecessZMm { get; set; } = 150.0;
        public bool HasRecess { get; set; }
        public double BottomZFt { get; set; }
        public double TopZFt { get; set; }

        public double LengthFt => LengthMm / 304.8;
        public double HeightFt => HeightMm / 304.8;
        public double WidthFt => WidthMm / 304.8;
    }
}
