using System;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;

namespace HT.PrecastModel.Revit
{
    public static class GeometryHelper
    {
        private static readonly string[] XDimensionAliases =
        {
            "X dimenstion",
            "X_Dimension",
            "X dimension"
        };

        public static double? GetRecessCenterZ(Element recessElement)
        {
            if (recessElement == null)
                return null;

            BoundingBoxXYZ bbox = recessElement.get_BoundingBox(null);
            if (bbox == null)
                return null;

            return (bbox.Max.Z + bbox.Min.Z) / 2.0;
        }

        public static WallMetrics ExtractWallMetrics(Element targetWall, Element targetRecess)
        {
            if (targetWall == null)
                throw new ArgumentNullException(nameof(targetWall));

            if (!(targetWall.Location is LocationCurve locCurve) || locCurve.Curve == null)
                throw new InvalidOperationException("Đối tượng đã chọn không có đường tim (LocationCurve).");

            BoundingBoxXYZ bbox = targetWall.get_BoundingBox(null);
            if (bbox == null)
                throw new InvalidOperationException("Không đọc được BoundingBox của tường đã chọn.");

            double lengthFt = locCurve.Curve.Length;
            double bottomZ = bbox.Min.Z;
            double topZ = bbox.Max.Z;
            double heightFt = topZ - bottomZ;
            double widthFt = (targetWall is Wall wall) ? wall.Width : 0.0;

            double recessZMm = 150.0;
            bool hasRecess = false;
            double? recessCenterZ = GetRecessCenterZ(targetRecess);
            if (recessCenterZ.HasValue)
            {
                recessZMm = PrecastCalculator.FtToMm(recessCenterZ.Value - bottomZ);
                hasRecess = true;
            }

            return new WallMetrics
            {
                LengthMm = PrecastCalculator.FtToMm(lengthFt),
                HeightMm = PrecastCalculator.FtToMm(heightFt),
                WidthMm = PrecastCalculator.FtToMm(widthFt),
                BottomZFt = bottomZ,
                TopZFt = topZ,
                RecessZMm = recessZMm,
                HasRecess = hasRecess
            };
        }

        public static XYZ ProjectPointOnFace(XYZ pt, XYZ faceNormal, XYZ faceOrigin)
        {
            if (pt == null || faceNormal == null || faceOrigin == null)
                return pt;

            Vec3 projected = PrecastCalculator.ProjectPointOnPlane(
                new Vec3(pt.X, pt.Y, pt.Z),
                new Vec3(faceNormal.X, faceNormal.Y, faceNormal.Z),
                new Vec3(faceOrigin.X, faceOrigin.Y, faceOrigin.Z));

            return new XYZ(projected.X, projected.Y, projected.Z);
        }

        public static PlanarFace GetLargestPlanarFace(Solid solid, XYZ matchNormal)
        {
            if (solid == null || matchNormal == null)
                return null;

            PlanarFace largest = null;
            double maxArea = -1.0;

            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace pf && pf.FaceNormal.IsAlmostEqualTo(matchNormal) && pf.Area > maxArea)
                {
                    maxArea = pf.Area;
                    largest = pf;
                }
            }

            return largest;
        }

        public static bool SetXDimension(FamilyInstance inst, double valFt)
        {
            if (inst == null)
                return false;

            // 1. Exact fast lookup
            foreach (string name in XDimensionAliases)
            {
                Parameter p = inst.LookupParameter(name);
                if (TrySetDouble(p, valFt))
                    return true;
            }

            // 2. Case-insensitive + trimmed fallback scan (GEMINI.md Lesson #4)
            foreach (Parameter p in inst.Parameters)
            {
                string defName = p?.Definition?.Name;
                if (string.IsNullOrWhiteSpace(defName))
                    continue;
                string trimmed = defName.Trim();
                foreach (string alias in XDimensionAliases)
                {
                    if (string.Equals(trimmed, alias, StringComparison.OrdinalIgnoreCase) && TrySetDouble(p, valFt))
                        return true;
                }
            }

            return false;
        }

        public static bool SetParameterDoubleResilient(FamilyInstance inst, string paramName, double valFt)
        {
            if (inst == null || string.IsNullOrWhiteSpace(paramName))
                return false;

            string target = paramName.Trim();
            Parameter exact = inst.LookupParameter(target);
            if (TrySetDouble(exact, valFt))
                return true;

            foreach (Parameter p in inst.Parameters)
            {
                string defName = p?.Definition?.Name;
                if (!string.IsNullOrWhiteSpace(defName) &&
                    string.Equals(defName.Trim(), target, StringComparison.OrdinalIgnoreCase) &&
                    TrySetDouble(p, valFt))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TrySetDouble(Parameter p, double val)
        {
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double)
                return false;
            try
            {
                return p.Set(val);
            }
            catch
            {
                return false;
            }
        }
    }
}
