using System;

namespace HT.PrecastModel.Core.CopyComponents
{
    /// <summary>
    /// Pure 3D &amp; Curvilinear (Straight + Arc Wall) coordinate mapping engine.
    /// Exact C# port of the geometric core in Copy Assembly Components/script.py.
    /// </summary>
    public static class CopyCoordinateMath
    {
        public const double FeetToMm = 304.8;
        public const double DupRadiusFt = 25.0 / FeetToMm; // 25 mm tolerance

        /// <summary>
        /// Lesson 11: Filter out VOID cutting families while keeping 'tube' accessories (e.g. Void Tube).
        /// </summary>
        public static bool IsVoidNameIgnored(string familyName, string typeName, string elementName)
        {
            string combined = $"{familyName ?? string.Empty} {typeName ?? string.Empty} {elementName ?? string.Empty}".ToLowerInvariant();
            return combined.Contains("void") && !combined.Contains("tube");
        }

        /// <summary>
        /// Return a copy of the frame rotated 180 degrees around Z (flips front/back normal Wy &amp; axis Wx).
        /// Works seamlessly for both Straight Walls and Curved Arc Walls.
        /// </summary>
        public static CurvilinearFrameMetrics FlipFrame180(CurvilinearFrameMetrics fr)
        {
            if (fr == null) return null;
            CurvilinearFrameMetrics fNew = fr.Clone();
            fNew.Wx = -fr.Wx;
            fNew.Wy = -fr.Wy;
            fNew.MinU = -fr.MaxU;
            fNew.MaxU = -fr.MinU;
            fNew.MinV = -fr.MaxV;
            fNew.MaxV = -fr.MinV;
            if (fr.IsCurved)
                fNew.RadialSign = -fr.RadialSign;
            return fNew;
        }

        /// <summary>
        /// Project 3D point pt into frame's (u, v, w) and local triad (eu, ev, ew).
        /// </summary>
        public static (double U, double V, double W, Vec3 Eu, Vec3 Ev, Vec3 Ew) ProjectToFrame(
            CurvilinearFrameMetrics fr,
            Vec3 pt)
        {
            if (!fr.IsCurved)
            {
                double u = pt.Dot(fr.Wx);
                double v = pt.Dot(fr.Wy);
                double w = pt.Dot(fr.Wz);
                return (u, v, w, fr.Wx, fr.Wy, fr.Wz);
            }

            Vec3 c = fr.ArcCenter;
            double r0 = fr.ArcRadius;
            Vec3 v0 = fr.ArcV0;
            Vec3 t0 = fr.ArcT0;
            double nz = fr.ArcNz;
            double rs = fr.RadialSign;

            var vec = new Vec3(pt.X - c.X, pt.Y - c.Y, 0.0);
            double r = vec.Length;
            Vec3 er = r > 1e-6 ? vec.Normalize() : v0;
            double ang = Math.Atan2(er.Dot(t0), er.Dot(v0));
            if (ang < -0.5)
                ang += 2.0 * Math.PI;

            double uCurved = (rs * nz < 0) ? (r0 * ang) : (-r0 * ang);
            double vCurved = rs * (r - r0);
            double wCurved = pt.Z;

            Vec3 ev = er * rs;
            Vec3 ew = fr.Wz;
            Vec3 eu = ev.Cross(ew).Normalize();
            return (uCurved, vCurved, wCurved, eu, ev, ew);
        }

        /// <summary>
        /// Evaluate 3D point pt and local triad (eu, ev, ew) at curvilinear coordinates (u, v, w).
        /// </summary>
        public static (Vec3 Point, Vec3 Eu, Vec3 Ev, Vec3 Ew) EvaluateAtUvw(
            CurvilinearFrameMetrics fr,
            double u,
            double v,
            double w)
        {
            if (!fr.IsCurved)
            {
                Vec3 pt = fr.Wx * u + fr.Wy * v + fr.Wz * w;
                return (pt, fr.Wx, fr.Wy, fr.Wz);
            }

            Vec3 c = fr.ArcCenter;
            double r0 = fr.ArcRadius;
            Vec3 v0 = fr.ArcV0;
            Vec3 t0 = fr.ArcT0;
            double nz = fr.ArcNz;
            double rs = fr.RadialSign;

            double ang = (rs * nz < 0) ? (u / r0) : (-u / r0);
            Vec3 er = (v0 * Math.Cos(ang) + t0 * Math.Sin(ang)).Normalize();
            double r = r0 + rs * v;
            var ptCurved = new Vec3(c.X + r * er.X, c.Y + r * er.Y, w);

            Vec3 ev = er * rs;
            Vec3 ew = fr.Wz;
            Vec3 eu = ev.Cross(ew).Normalize();
            return (ptCurved, eu, ev, ew);
        }

        /// <summary>
        /// Map 1D coordinate from source span [minS, maxS] to target span [minD, maxD].
        /// Supports Smart 9-Zone (25% edge anchor), Center-Relative, and Bottom-Left Origin modes.
        /// </summary>
        public static double MapCoordinate1D(
            double valS,
            double minS,
            double maxS,
            double minD,
            double maxD,
            CoordinateMappingMode mode = CoordinateMappingMode.NineZone,
            bool clamp = true)
        {
            double spanS = maxS - minS;
            double spanD = maxD - minD;
            double midS = 0.5 * (minS + maxS);
            double midD = 0.5 * (minD + maxD);

            if (Math.Abs(spanS - spanD) < (2.0 / FeetToMm))
                return minD + (valS - minS);

            double valD;
            if (mode == CoordinateMappingMode.Origin)
            {
                valD = minD + (valS - minS);
            }
            else if (mode == CoordinateMappingMode.Center)
            {
                valD = midD + (valS - midS);
            }
            else
            {
                double rel = spanS > 1e-6 ? (valS - minS) / spanS : 0.5;
                if (rel <= 0.25)
                    valD = minD + (valS - minS);
                else if (rel >= 0.75)
                    valD = maxD - (maxS - valS);
                else
                    valD = midD + (valS - midS);
            }

            if (clamp && spanD > 0.02)
            {
                if (valS >= minS - 0.01 && valS <= maxS + 0.01)
                {
                    double margin = Math.Min(
                        Math.Min(Math.Max(valS - minS, 0.0), Math.Max(maxS - valS, 0.0)),
                        spanD * 0.45);
                    valD = Math.Max(minD + margin, Math.Min(maxD - margin, valD));
                }
            }

            return valD;
        }

        /// <summary>
        /// Compute target 3D point, HandOrientation vector, and workplane normal vector.
        /// </summary>
        public static (Vec3 TargetPoint, Vec3 TargetHand, Vec3 TargetNormal) ComputeTargetPointAndVectors(
            Vec3 srcPoint,
            Vec3 srcHand,
            Vec3 srcNormal,
            CurvilinearFrameMetrics srcFrame,
            CurvilinearFrameMetrics dstFrame,
            CoordinateMappingMode mode = CoordinateMappingMode.NineZone)
        {
            var (uS, vS, wS, euS, evS, ewS) = ProjectToFrame(srcFrame, srcPoint);

            double hu = srcHand.Dot(euS);
            double hv = srcHand.Dot(evS);
            double hw = srcHand.Dot(ewS);

            Vec3 nS = srcNormal.Normalize();
            double nu = nS.Dot(euS);
            double nv = nS.Dot(evS);
            double nw = nS.Dot(ewS);

            double uD = MapCoordinate1D(uS, srcFrame.MinU, srcFrame.MaxU, dstFrame.MinU, dstFrame.MaxU, mode, clamp: true);
            double vD = MapCoordinate1D(vS, srcFrame.MinV, srcFrame.MaxV, dstFrame.MinV, dstFrame.MaxV, CoordinateMappingMode.NineZone, clamp: false);
            double wD = MapCoordinate1D(wS, srcFrame.MinW, srcFrame.MaxW, dstFrame.MinW, dstFrame.MaxW, mode, clamp: true);

            var (ptD, euD, evD, ewD) = EvaluateAtUvw(dstFrame, uD, vD, wD);
            Vec3 handD = (euD * hu + evD * hv + ewD * hw).Normalize();
            Vec3 normalD = (euD * nu + evD * nv + ewD * nw).Normalize();
            return (ptD, handD, normalD);
        }
    }
}
