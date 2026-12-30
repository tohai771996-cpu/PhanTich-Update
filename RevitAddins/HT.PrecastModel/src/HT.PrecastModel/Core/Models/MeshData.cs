using System.Collections.Generic;

namespace HT.PrecastModel.Core.Models
{
    public readonly struct RgbColor
    {
        public byte R { get; }
        public byte G { get; }
        public byte B { get; }

        public RgbColor(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }
    }

    /// <summary>
    /// Pure C# triangulated mesh part (positions in meters, flat triangle index list,
    /// and material RGB + transparency extracted from Revit).
    /// </summary>
    public sealed class MeshPartData
    {
        public List<Vec3> Positions { get; } = new List<Vec3>();
        public List<int> TriangleIndices { get; } = new List<int>();
        public RgbColor Color { get; set; } = new RgbColor(180, 188, 198);
        public double Opacity { get; set; } = 1.0;

        public int TriangleCount => TriangleIndices.Count / 3;
    }

    public sealed class MeshGroupData
    {
        public List<MeshPartData> Parts { get; } = new List<MeshPartData>();
        public bool IsRealRevitMesh { get; set; }
        public string SourceLabel { get; set; } = string.Empty;

        public int TotalTriangles
        {
            get
            {
                int total = 0;
                foreach (var p in Parts)
                    total += p.TriangleCount;
                return total;
            }
        }
    }

    /// <summary>
    /// Row-major 4x4 affine transform matrix matching WPF Matrix3D row-vector convention:
    ///   x' = x*M11 + y*M21 + z*M31 + OffsetX
    ///   y' = x*M12 + y*M22 + z*M32 + OffsetY
    ///   z' = x*M13 + y*M23 + z*M33 + OffsetZ
    /// </summary>
    public readonly struct AffineMatrix3D
    {
        public double M11 { get; } public double M12 { get; } public double M13 { get; }
        public double M21 { get; } public double M22 { get; } public double M23 { get; }
        public double M31 { get; } public double M32 { get; } public double M33 { get; }
        public double OffsetX { get; } public double OffsetY { get; } public double OffsetZ { get; }

        public AffineMatrix3D(
            double m11, double m12, double m13,
            double m21, double m22, double m23,
            double m31, double m32, double m33,
            double offsetX, double offsetY, double offsetZ)
        {
            M11 = m11; M12 = m12; M13 = m13;
            M21 = m21; M22 = m22; M23 = m23;
            M31 = m31; M32 = m32; M33 = m33;
            OffsetX = offsetX; OffsetY = offsetY; OffsetZ = offsetZ;
        }

        public Vec3 TransformPoint(Vec3 p)
        {
            return new Vec3(
                p.X * M11 + p.Y * M21 + p.Z * M31 + OffsetX,
                p.X * M12 + p.Y * M22 + p.Z * M32 + OffsetY,
                p.X * M13 + p.Y * M23 + p.Z * M33 + OffsetZ);
        }

        public double Determinant3x3()
        {
            return M11 * (M22 * M33 - M23 * M32)
                 - M12 * (M21 * M33 - M23 * M31)
                 + M13 * (M21 * M32 - M22 * M31);
        }
    }

    public sealed class WallLocalFrame
    {
        public Vec3 OriginWorldFt { get; }
        public Vec3 AxisU { get; } // Along wall length (p0 -> p1)
        public Vec3 AxisN { get; } // Horizontal normal (Z x U, right-handed)
        public Vec3 AxisW { get; } // Vertical up (0, 0, 1)
        public double InteriorNormalSign { get; } // +1 if Interior face normal aligns with +AxisN, else -1

        public WallLocalFrame(Vec3 originWorldFt, Vec3 axisU, Vec3 axisN, Vec3 axisW, double interiorNormalSign)
        {
            OriginWorldFt = originWorldFt;
            AxisU = axisU;
            AxisN = axisN;
            AxisW = axisW;
            InteriorNormalSign = interiorNormalSign >= 0 ? 1.0 : -1.0;
        }
    }
}
