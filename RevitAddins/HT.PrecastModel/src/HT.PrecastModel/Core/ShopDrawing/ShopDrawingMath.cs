using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace HT.PrecastModel.Core.ShopDrawing
{
    /// <summary>
    /// Pure C# geometric math for 3D Precast Wall-Frame view synthesis,
    /// CropBox synchronization, 9-Zone 2D anchoring, and N@S=L repeating spacing detection.
    /// Zero RevitAPI dependency (100% unit-testable on net8.0).
    /// </summary>
    public static class ShopDrawingMath
    {
        private static readonly Regex RepeatSpacingRegex = new Regex(
            @"^\s*(\d+)\s*@\s*(\d+)\s*=\s*(\d+)\s*$",
            RegexOptions.Compiled);

        /// <summary>
        /// Builds a right-handed orthonormal wall frame (Wx, Wy, Wz) from outward AS CAST face normal Wy.
        /// Wz = (0, 0, 1), Wy = horizontalized unit normal, Wx = normalize(Wz x Wy).
        /// </summary>
        public static WallFrame3D BuildWallFrame(
            Vec3D origin,
            Vec3D asCastOutwardNormal,
            double minWx, double maxWx,
            double minWy, double maxWy,
            double minWz, double maxWz)
        {
            Vec3D wz = new Vec3D(0, 0, 1);
            Vec3D wy = new Vec3D(asCastOutwardNormal.X, asCastOutwardNormal.Y, 0).Normalize();
            if (wy.Length < 1e-6)
                wy = new Vec3D(0, -1, 0);

            Vec3D wx = wz.Cross(wy).Normalize();
            if (wx.Length < 1e-6)
                wx = new Vec3D(1, 0, 0);

            return new WallFrame3D
            {
                Origin = origin,
                Wx = wx,
                Wy = wy,
                Wz = wz,
                MinWx = minWx,
                MaxWx = maxWx,
                MinWy = minWy,
                MaxWy = maxWy,
                MinWz = minWz,
                MaxWz = maxWz,
                LengthFt = Math.Max(0.0, maxWx - minWx),
                ThicknessFt = Math.Max(0.0, maxWy - minWy),
                HeightFt = Math.Max(0.0, maxWz - minWz)
            };
        }

        /// <summary>
        /// Projects a world-space unit vector into a wall's local (Wx, Wy, Wz) coordinates.
        /// </summary>
        public static Vec3D WorldDirToWallLocal(Vec3D worldDir, WallFrame3D frame)
        {
            Vec3D d = worldDir.Normalize();
            return new Vec3D(d.Dot(frame.Wx), d.Dot(frame.Wy), d.Dot(frame.Wz));
        }

        /// <summary>
        /// Reconstructs a world-space unit vector from wall-local (lx, ly, lz) coordinates in the target wall frame.
        /// </summary>
        public static Vec3D WallLocalDirToWorld(Vec3D localDir, WallFrame3D targetFrame)
        {
            Vec3D w = targetFrame.Wx * localDir.X
                    + targetFrame.Wy * localDir.Y
                    + targetFrame.Wz * localDir.Z;
            return w.Normalize();
        }

        /// <summary>
        /// Reconstructs target view's orthonormal (Right, Up, ViewDir) basis from template local vectors.
        /// Ensures strict right-handedness (Right x Up = ViewDir).
        /// </summary>
        public static (Vec3D right, Vec3D up, Vec3D viewDir) SynthesizeViewBasis(
            Vec3D localRight,
            Vec3D localUp,
            Vec3D localViewDir,
            WallFrame3D targetFrame)
        {
            Vec3D vd = WallLocalDirToWorld(localViewDir, targetFrame);
            Vec3D r = WallLocalDirToWorld(localRight, targetFrame);
            // Gram-Schmidt orthogonalization
            r = (r - vd * r.Dot(vd)).Normalize();
            Vec3D u = vd.Cross(r).Normalize();
            // Match intended Up direction polarity
            Vec3D rawU = WallLocalDirToWorld(localUp, targetFrame);
            if (u.Dot(rawU) < 0)
            {
                u = -u;
                r = u.Cross(vd).Normalize();
            }
            return (r, u, vd);
        }

        /// <summary>
        /// Computes target 2D CropBox bounds (minU, maxU, minV, maxV) in target view coordinates.
        /// Full-panel views preserve margins around target wall; local detail crops (e.g. Section B 1:10)
        /// preserve exact crop width/height anchored to the corresponding edge/zone.
        /// </summary>
        public static Box2DFt ComputeTargetCropBox(
            TemplateViewportInfo tmpl,
            Box2DFt targetWall2D)
        {
            if (tmpl == null || targetWall2D == null)
                return new Box2DFt();

            if (!tmpl.IsLocalDetailCrop)
            {
                return new Box2DFt
                {
                    MinU = targetWall2D.MinU - tmpl.CropMarginLeftFt,
                    MaxU = targetWall2D.MaxU + tmpl.CropMarginRightFt,
                    MinV = targetWall2D.MinV - tmpl.CropMarginBottomFt,
                    MaxV = targetWall2D.MaxV + tmpl.CropMarginTopFt
                };
            }

            // Local detail crop (e.g. Section B 1:10): preserve crop window size anchored to normalized edge
            double anchorU = targetWall2D.MinU + tmpl.DetailAnchorNormU * targetWall2D.Width;
            double anchorV = targetWall2D.MinV + tmpl.DetailAnchorNormV * targetWall2D.Height;
            double halfW = Math.Max(0.25, 0.5 * tmpl.CropWidthFt);
            double halfH = Math.Max(0.25, 0.5 * tmpl.CropHeightFt);

            return new Box2DFt
            {
                MinU = anchorU - halfW,
                MaxU = anchorU + halfW,
                MinV = anchorV - halfH,
                MaxV = anchorV + halfH
            };
        }

        /// <summary>
        /// 9-Zone Bounding Box Anchor translation for 2D detail clusters (GEMINI.md Lesson 17).
        /// Preserves exact margin from Left/Right/Top/Bottom edges for perimeter annotations,
        /// and scales proportionally for interior elements.
        /// </summary>
        public static (double targetCenterU, double targetCenterV) MapPoint9Zone(
            double srcU,
            double srcV,
            Box2DFt srcWall,
            Box2DFt dstWall,
            double edgeZoneRatio = 0.22)
        {
            double MapAxis(double x, double sMin, double sMax, double dMin, double dMax)
            {
                double sSpan = Math.Max(1e-6, sMax - sMin);
                double dSpan = Math.Max(1e-6, dMax - dMin);
                double norm = (x - sMin) / sSpan;

                if (norm <= edgeZoneRatio)
                {
                    // Anchor rigidly to Min edge (left or bottom)
                    return dMin + (x - sMin);
                }
                if (norm >= 1.0 - edgeZoneRatio)
                {
                    // Anchor rigidly to Max edge (right or top)
                    return dMax + (x - sMax);
                }
                // Interior proportional mapping
                return dMin + norm * dSpan;
            }

            double dstU = MapAxis(srcU, srcWall.MinU, srcWall.MaxU, dstWall.MinU, dstWall.MaxU);
            double dstV = MapAxis(srcV, srcWall.MinV, srcWall.MaxV, dstWall.MinV, dstWall.MaxV);
            return (dstU, dstV);
        }

        /// <summary>
        /// Derives the target view name by replacing the template assembly name with target assembly name.
        /// Example: ("PLAN - L1P010", "L1P010", "TL5-CP010") -> "PLAN - TL5-CP010".
        /// </summary>
        public static string BuildTargetViewName(string templateViewName, string templateAsmName, string targetAsmName)
        {
            if (string.IsNullOrWhiteSpace(templateViewName))
                return targetAsmName ?? "View";

            if (!string.IsNullOrWhiteSpace(templateAsmName) &&
                templateViewName.IndexOf(templateAsmName, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return Regex.Replace(
                    templateViewName,
                    Regex.Escape(templateAsmName),
                    targetAsmName ?? string.Empty,
                    RegexOptions.IgnoreCase);
            }

            int dashIdx = templateViewName.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx > 0)
                return templateViewName.Substring(0, dashIdx + 3) + (targetAsmName ?? string.Empty);

            return $"{templateViewName} - {targetAsmName}";
        }

        /// <summary>
        /// Classifies an Assembly view role from its local view direction &amp; name/crop ratio.
        /// Follows GEMINI.md Lesson 19: never rely solely on the word "PLAN" for view orientation!
        /// </summary>
        public static ViewRoleKind ClassifyViewRole(string viewName, Vec3D worldViewDir, bool isLocalDetailCrop)
        {
            string upper = (viewName ?? string.Empty).ToUpperInvariant();
            if (Math.Abs(worldViewDir.Z) > 0.85)
            {
                return isLocalDetailCrop ? ViewRoleKind.SectionTopDownDetail : ViewRoleKind.SectionTopDownFull;
            }
            if (upper.Contains("REO") || upper.Contains("REINFORCEMENT"))
                return ViewRoleKind.ReinforcementPlan;
            if (upper.Contains("PLAN") || upper.Contains("ELEV") || upper.Contains("FRONT"))
                return ViewRoleKind.PlanAsCast;
            return ViewRoleKind.Other;
        }

        /// <summary>
        /// Parses a repeating-spacing dimension override such as "17@400=6800" or "10@400= 4000".
        /// </summary>
        public static bool TryParseRepeatSpacing(string valueOverride, out int count, out int spacingMm, out int totalMm)
        {
            count = spacingMm = totalMm = 0;
            if (string.IsNullOrWhiteSpace(valueOverride)) return false;
            Match m = RepeatSpacingRegex.Match(valueOverride);
            if (!m.Success) return false;
            count = int.Parse(m.Groups[1].Value);
            spacingMm = int.Parse(m.Groups[2].Value);
            totalMm = int.Parse(m.Groups[3].Value);
            return count >= 2 && spacingMm > 0;
        }

        /// <summary>
        /// Formats a repeating spacing override for a target span with given nominal spacing.
        /// </summary>
        public static string FormatRepeatSpacing(int count, int spacingMm)
        {
            return $"{count}@{spacingMm}={count * spacingMm}";
        }

        /// <summary>
        /// Computes 2D rotation delta (radians) needed to align pasted 2D direction vector with expected target direction.
        /// Normalized to (-pi, pi].
        /// </summary>
        public static double ComputeAngleDeltaRad(double srcAngleRad, double dstAngleRad)
        {
            double delta = dstAngleRad - srcAngleRad;
            while (delta > Math.PI) delta -= 2.0 * Math.PI;
            while (delta <= -Math.PI) delta += 2.0 * Math.PI;
            return delta;
        }

        /// <summary>
        /// Normalizes a 2D drafting angle to (-pi/2, pi/2] per GEMINI.md Lesson 9.
        /// </summary>
        public static double NormalizeDraftingAngleRad(double angleRad)
        {
            while (angleRad > Math.PI * 0.5) angleRad -= Math.PI;
            while (angleRad <= -Math.PI * 0.5) angleRad += Math.PI;
            return angleRad;
        }
    }
}
