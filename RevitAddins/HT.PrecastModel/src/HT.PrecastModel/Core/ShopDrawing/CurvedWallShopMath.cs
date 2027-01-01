using System;
using System.Collections.Generic;
using System.Linq;

namespace HT.PrecastModel.Core.ShopDrawing
{
    /// <summary>
    /// Complete geometric description of a curved precast wall (DB.Arc) in its own canonical
    /// top-down section frame where:
    /// - Right (+U) = ChordRightDir (parallel to View.RightDirection)
    /// - Up    (+V) = ViewUpDir (orthogonal to ChordRightDir in XY; usually points toward ArcCenter when wall curves downward on sheet)
    /// - RadialMidDir = unit XY vector from ArcCenter through arc midpoint (points toward convex/outer arc face).
    /// </summary>
    public sealed class CurvedWallArcMetrics
    {
        public Vec3D ArcCenter { get; set; }
        public double MidRadiusFt { get; set; }
        public double WallThicknessFt { get; set; }
        public double InnerRadiusFt { get; set; }
        public double OuterRadiusFt { get; set; }
        public double SweepAngleRad { get; set; }

        /// <summary>Unit XY vector from ArcCenter through arc midpoint (toward outer convex face).</summary>
        public Vec3D RadialMidDir { get; set; }

        /// <summary>Unit XY vector along the chord (+U in view coordinates).</summary>
        public Vec3D ChordRightDir { get; set; }

        /// <summary>Unit XY vector pointing +V in top-down section view.</summary>
        public Vec3D SectionUpDir { get; set; }

        /// <summary>+1 if RadialMidDir aligns with +SectionUpDir (convex UP), -1 if convex DOWN (typical HPCE section).</summary>
        public double ConvexSignV { get; set; } = -1.0;

        public double CenterU { get; set; }
        public double CenterV { get; set; }

        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }

        public double OuterEndLeftU { get; set; }
        public double OuterEndRightU { get; set; }
        public double OuterEndV { get; set; }

        public double InnerEndLeftU { get; set; }
        public double InnerEndRightU { get; set; }
        public double InnerEndV { get; set; }

        public double OuterApexV { get; set; }
        public double InnerApexV { get; set; }

        public double WidthFt => MaxU - MinU;
        public double DepthFt => MaxV - MinV;
        public double OuterArcLengthFt => OuterRadiusFt * SweepAngleRad;
        public double InnerArcLengthFt => InnerRadiusFt * SweepAngleRad;
    }

    /// <summary>
    /// Pure C# math for Curved Precast Wall Shop Drawings (zero RevitAPI/WPF dependencies).
    /// Completely isolated from straight-wall ShopDrawingMath so straight walls are 100% unaffected.
    /// </summary>
    public static class CurvedWallShopMath
    {
        public const double FeetToMm = 304.8;
        public const string ZeroWidthSpace = "\u200B";

        /// <summary>
        /// Computes the canonical radial bisector direction (unit XY vector from arc center to arc midpoint).
        /// </summary>
        public static Vec3D ComputeArcRadialMidDir(Vec3D arcCenter, Vec3D arcMidPoint)
        {
            var v = new Vec3D(arcMidPoint.X - arcCenter.X, arcMidPoint.Y - arcCenter.Y, 0.0);
            double len = v.Length;
            return len > 1e-9 ? new Vec3D(v.X / len, v.Y / len, 0.0) : new Vec3D(0.0, 1.0, 0.0);
        }

        /// <summary>
        /// Computes exact curved-wall section metrics projected onto a top-down section basis (viewRight, viewUp).
        /// Works for any arc radius, wall thickness, sweep angle, and XY orientation.
        /// </summary>
        public static CurvedWallArcMetrics ComputeArcMetrics(
            Vec3D arcCenter,
            Vec3D arcMidPoint,
            double midRadiusFt,
            double wallThicknessFt,
            double arcLengthFt,
            Vec3D viewRight,
            Vec3D viewUp)
        {
            double halfT = 0.5 * Math.Max(0.01, wallThicknessFt);
            double rMid = Math.Max(halfT + 0.01, midRadiusFt);
            double rIn = Math.Max(0.01, rMid - halfT);
            double rOut = rMid + halfT;
            double sweep = Math.Max(1e-4, Math.Min(Math.PI * 1.99, arcLengthFt / rMid));
            double halfSweep = 0.5 * sweep;

            Vec3D radMid = ComputeArcRadialMidDir(arcCenter, arcMidPoint);
            Vec3D vr = new Vec3D(viewRight.X, viewRight.Y, 0.0).Normalize();
            Vec3D vu = new Vec3D(viewUp.X, viewUp.Y, 0.0).Normalize();

            double convexSignV = radMid.Dot(vu) >= 0.0 ? 1.0 : -1.0;

            double cU = arcCenter.Dot(vr);
            double cV = arcCenter.Dot(vu);

            double sinH = Math.Sin(halfSweep);
            double cosH = Math.Cos(halfSweep);

            double outerEndLeftU = cU - rOut * sinH;
            double outerEndRightU = cU + rOut * sinH;
            double outerEndV = cV + convexSignV * rOut * cosH;

            double innerEndLeftU = cU - rIn * sinH;
            double innerEndRightU = cU + rIn * sinH;
            double innerEndV = cV + convexSignV * rIn * cosH;

            double outerApexV = cV + convexSignV * rOut;
            double innerApexV = cV + convexSignV * rIn;

            double minU = Math.Min(outerEndLeftU, innerEndLeftU);
            double maxU = Math.Max(outerEndRightU, innerEndRightU);
            if (halfSweep >= Math.PI * 0.5)
            {
                minU = Math.Min(minU, cU - rOut);
                maxU = Math.Max(maxU, cU + rOut);
            }

            double minV = Math.Min(Math.Min(outerEndV, innerEndV), Math.Min(outerApexV, innerApexV));
            double maxV = Math.Max(Math.Max(outerEndV, innerEndV), Math.Max(outerApexV, innerApexV));

            return new CurvedWallArcMetrics
            {
                ArcCenter = arcCenter,
                MidRadiusFt = rMid,
                WallThicknessFt = wallThicknessFt,
                InnerRadiusFt = rIn,
                OuterRadiusFt = rOut,
                SweepAngleRad = sweep,
                RadialMidDir = radMid,
                ChordRightDir = vr,
                SectionUpDir = vu,
                ConvexSignV = convexSignV,
                CenterU = cU,
                CenterV = cV,
                MinU = minU,
                MaxU = maxU,
                MinV = minV,
                MaxV = maxV,
                OuterEndLeftU = outerEndLeftU,
                OuterEndRightU = outerEndRightU,
                OuterEndV = outerEndV,
                InnerEndLeftU = innerEndLeftU,
                InnerEndRightU = innerEndRightU,
                InnerEndV = innerEndV,
                OuterApexV = outerApexV,
                InnerApexV = innerApexV
            };
        }

        /// <summary>
        /// Evaluates a point at polar coordinates (radiusFt, thetaFromMidRad) in section (U, V) coordinates,
        /// where thetaFromMidRad = 0 at arc midpoint, negative toward Left (-U), positive toward Right (+U).
        /// </summary>
        public static (double U, double V) EvaluatePolarUV(CurvedWallArcMetrics m, double radiusFt, double thetaFromMidRad)
        {
            double u = m.CenterU + radiusFt * Math.Sin(thetaFromMidRad);
            double v = m.CenterV + m.ConvexSignV * radiusFt * Math.Cos(thetaFromMidRad);
            return (u, v);
        }

        /// <summary>
        /// Computes signed angle theta (radians) from arc midpoint radial vector toward +U (ChordRightDir).
        /// </summary>
        public static double ComputeThetaFromMid(CurvedWallArcMetrics m, double ptU, double ptV)
        {
            double du = ptU - m.CenterU;
            double dv = (ptV - m.CenterV) * m.ConvexSignV;
            return Math.Atan2(du, dv);
        }

        /// <summary>
        /// Formats exact arc length L = R * angle (mm) with trailing zero-width space so Revit accepts
        /// numeric ValueOverride on AngularDimension segments without rendering any visible extra character.
        /// </summary>
        public static string FormatArcLengthOverrideMm(double radiusFt, double angleRad)
        {
            int mm = (int)Math.Round(Math.Abs(radiusFt * angleRad) * FeetToMm);
            return mm.ToString() + ZeroWidthSpace;
        }

        /// <summary>
        /// Deduplicates items whose 1D projected coordinate is closer than tolFt (prevents 0 mm segments
        /// when multiple accessories share the same horizontal U, such as stacked Bracing Props on SL3-CP002).
        /// </summary>
        public static List<T> DeduplicateByCoord<T>(IEnumerable<T> items, Func<T, double> getCoord, double tolFt = 0.03)
        {
            var result = new List<T>();
            if (items == null) return result;
            foreach (T item in items.OrderBy(getCoord))
            {
                double c = getCoord(item);
                if (result.Count == 0 || Math.Abs(c - getCoord(result[result.Count - 1])) >= tolFt)
                    result.Add(item);
            }
            return result;
        }
    }
}
