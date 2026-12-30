using System;
using HT.PrecastModel.Core.Models;

namespace HT.PrecastModel.Core.Services
{
    public readonly struct CurvedArcSpec
    {
        public Vec3 CenterWorldFt { get; }
        public double RadiusFt { get; }
        public double StartAngleRad { get; }
        public double SweepAngleRad { get; } // Signed: +CCW, -CW from P0 -> P1
        public double RadialNormalSign { get; } // +1 convex (outward), -1 concave (inward toward center)

        public double RadiusMm => RadiusFt * PrecastCalculator.MmPerFoot;
        public double ArcLengthFt => RadiusFt * Math.Abs(SweepAngleRad);
        public double ArcLengthMm => ArcLengthFt * PrecastCalculator.MmPerFoot;

        public CurvedArcSpec(
            Vec3 centerWorldFt,
            double radiusFt,
            double startAngleRad,
            double sweepAngleRad,
            double radialNormalSign)
        {
            CenterWorldFt = centerWorldFt;
            RadiusFt = radiusFt;
            StartAngleRad = startAngleRad;
            SweepAngleRad = sweepAngleRad;
            RadialNormalSign = radialNormalSign >= 0.0 ? 1.0 : -1.0;
        }
    }

    public readonly struct SurfaceEvalPoint
    {
        public Vec3 PointWorldFt { get; }
        public Vec3 NormalWorld { get; }
        public Vec3 TangentAlongWallWorld { get; }

        public SurfaceEvalPoint(Vec3 pointWorldFt, Vec3 normalWorld, Vec3 tangentAlongWallWorld)
        {
            PointWorldFt = pointWorldFt;
            NormalWorld = normalWorld;
            TangentAlongWallWorld = tangentAlongWallWorld;
        }
    }

    /// <summary>
    /// Pure geometric calculator for cylindrical/arc precast walls.
    /// Computes exact host-face arc length L = R_face * |sweep| and evaluates exact 3D points,
    /// outward radial normals, and horizontal tangent vectors along P0 -> P1.
    /// </summary>
    public static class CurvedWallMath
    {
        public static double WrapAngleToMinusPiPi(double angleRad)
        {
            while (angleRad > Math.PI) angleRad -= 2.0 * Math.PI;
            while (angleRad <= -Math.PI) angleRad += 2.0 * Math.PI;
            return angleRad;
        }

        /// <summary>
        /// Computes signed sweep angle from P0 through Mid to P1 around Center (handles CCW, CW, and ±pi wrap).
        /// </summary>
        public static (double startAngleRad, double sweepAngleRad) ComputeStartAndSignedSweep(
            Vec3 centerWorldFt,
            Vec3 p0WorldFt,
            Vec3 midWorldFt,
            Vec3 p1WorldFt)
        {
            double a0 = Math.Atan2(p0WorldFt.Y - centerWorldFt.Y, p0WorldFt.X - centerWorldFt.X);
            double aMid = Math.Atan2(midWorldFt.Y - centerWorldFt.Y, midWorldFt.X - centerWorldFt.X);
            double a1 = Math.Atan2(p1WorldFt.Y - centerWorldFt.Y, p1WorldFt.X - centerWorldFt.X);

            double d1 = WrapAngleToMinusPiPi(aMid - a0);
            double d2 = WrapAngleToMinusPiPi(a1 - aMid);
            return (a0, d1 + d2);
        }

        /// <summary>
        /// Evaluates a point on a vertical CylindricalFace at arc distance sMm along P0 -> P1
        /// and elevation zWorldFt.
        /// </summary>
        public static SurfaceEvalPoint EvaluateOnCylinder(CurvedArcSpec arc, double sMm, double zWorldFt)
        {
            double totalArcMm = arc.ArcLengthMm;
            double t = totalArcMm > 1e-6 ? sMm / totalArcMm : 0.0;
            double theta = arc.StartAngleRad + t * arc.SweepAngleRad;

            double cosT = Math.Cos(theta);
            double sinT = Math.Sin(theta);

            var pt = new Vec3(
                arc.CenterWorldFt.X + arc.RadiusFt * cosT,
                arc.CenterWorldFt.Y + arc.RadiusFt * sinT,
                zWorldFt);

            var normal = new Vec3(
                arc.RadialNormalSign * cosT,
                arc.RadialNormalSign * sinT,
                0.0);

            double sweepSign = arc.SweepAngleRad >= 0.0 ? 1.0 : -1.0;
            var tangent = new Vec3(
                sweepSign * (-sinT),
                sweepSign * cosT,
                0.0);

            return new SurfaceEvalPoint(pt, normal, tangent);
        }
    }
}
