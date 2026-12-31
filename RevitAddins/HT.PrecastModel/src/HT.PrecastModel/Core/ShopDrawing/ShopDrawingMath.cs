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

        private static readonly Regex QtyCalloutRegex = new Regex(
            @"^\s*(\d+)(\s*/\s*[\s\S]*)$",
            RegexOptions.Compiled);

        public enum QuantityCalloutKind
        {
            Unknown = 0,
            VoidTube,
            GroutTube,
            FerruleG,
            BracingProp,
            Lifter,
            CastInPlate
        }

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
                double leftM = tmpl.Role == ViewRoleKind.SectionTopDownFull
                    ? ComputeAdjustedSectionCropMarginFt(tmpl.CropMarginLeftFt, tmpl.CalloutExtraLeftFt, 4.6)
                    : tmpl.CropMarginLeftFt;
                double rightM = tmpl.Role == ViewRoleKind.SectionTopDownFull
                    ? ComputeAdjustedSectionCropMarginFt(tmpl.CropMarginRightFt, tmpl.CalloutExtraRightFt, 3.5)
                    : tmpl.CropMarginRightFt;

                return new Box2DFt
                {
                    MinU = targetWall2D.MinU - leftM,
                    MaxU = targetWall2D.MaxU + rightM,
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

        /// <summary>
        /// Returns which local basis axis of a FamilyInstance is aligned with a dimension's
        /// measurement vector: 0 = BasisX (CenterLeftRight), 1 = BasisY (CenterFrontBack),
        /// 2 = BasisZ (CenterElevation), -1 = none aligned within tolerance.
        /// </summary>
        public static int ChooseAlignedLocalAxis(double absDotX, double absDotY, double absDotZ, double tol = 0.90)
        {
            if (absDotX >= tol && absDotX >= absDotY && absDotX >= absDotZ) return 0;
            if (absDotY >= tol && absDotY >= absDotX && absDotY >= absDotZ) return 1;
            if (absDotZ >= tol && absDotZ >= absDotX && absDotZ >= absDotY) return 2;
            return -1;
        }

        /// <summary>
        /// Detects whether a target FamilyInstance is rotated in-plane relative to the template
        /// FamilyInstance (e.g. HPCE_M20_Ferrule rotated 90 deg between L2P018 and L2P003/L2P010/L2P024).
        /// </summary>
        public static bool IsFamilyRotationMismatch(
            double srcAbsDotX,
            double srcAbsDotY,
            double dstAbsDotX,
            double dstAbsDotY,
            double tol = 0.25)
        {
            return Math.Abs(dstAbsDotX - srcAbsDotX) > tol || Math.Abs(dstAbsDotY - srcAbsDotY) > tol;
        }

        /// <summary>
        /// Edge side guard for non-expanding dimension references: when the template accessory sits near
        /// the Left/Right (or Bottom/Top) edge of the panel, the target candidate must reside on the same side.
        /// Prevents Left CP1 dim from jumping to Right CP1 on single-sided beveled panels (e.g. L2P024).
        /// </summary>
        public static bool PassesEdgeSideGuard(
            double specNormAlongAxis,
            double candNormAlongAxis,
            double edgeThreshold = 0.20,
            double maxDelta = 0.30)
        {
            if (specNormAlongAxis <= edgeThreshold || specNormAlongAxis >= 1.0 - edgeThreshold)
                return Math.Abs(candNormAlongAxis - specNormAlongAxis) <= maxDelta;
            return true;
        }

        /// <summary>
        /// Proximity guard for WALL_INTERNAL face matching so stepped-recess dims on the template
        /// do not latch onto unrelated bevel/chamfer edges at the opposite end of a uniform target wall.
        /// </summary>
        public static bool IsWithinWallInternalTolerance(double candCoord, double targetCoord, double wallSpan)
        {
            double maxTol = Math.Min(Math.Max(wallSpan * 0.20, 0.5), 1.5);
            return Math.Abs(candCoord - targetCoord) <= maxTol;
        }

        /// <summary>
        /// Classifies an HPCE quantity callout TextNote such as "11/V70 - CENTRAL", "16/F20G NF",
        /// "4/EL2", "2/F20Z PROP NF", or "4/CP1-NF\rNO RECESS".
        /// </summary>
        public static QuantityCalloutKind ClassifyQuantityCallout(string text, out int parsedQty, out string suffixPart)
        {
            parsedQty = 0;
            suffixPart = string.Empty;
            if (string.IsNullOrWhiteSpace(text))
                return QuantityCalloutKind.Unknown;

            Match m = QtyCalloutRegex.Match(text);
            if (!m.Success)
                return QuantityCalloutKind.Unknown;

            if (!int.TryParse(m.Groups[1].Value, out parsedQty) || parsedQty <= 0)
                return QuantityCalloutKind.Unknown;

            suffixPart = m.Groups[2].Value;
            string codeUpper = suffixPart.TrimStart().TrimStart('/').TrimStart().ToUpperInvariant();

            if (Regex.IsMatch(codeUpper, @"^V\d+")) return QuantityCalloutKind.VoidTube;
            if (Regex.IsMatch(codeUpper, @"^T\d+")) return QuantityCalloutKind.GroutTube;
            if (Regex.IsMatch(codeUpper, @"^F\d+G")) return QuantityCalloutKind.FerruleG;
            if (Regex.IsMatch(codeUpper, @"^F\d+Z") || codeUpper.Contains("PROP") || codeUpper.Contains("BRAC"))
                return QuantityCalloutKind.BracingProp;
            if (Regex.IsMatch(codeUpper, @"^EL\d+") || codeUpper.Contains("LIFTER"))
                return QuantityCalloutKind.Lifter;
            if (Regex.IsMatch(codeUpper, @"^C[I]?P\d+"))
                return QuantityCalloutKind.CastInPlate;

            return QuantityCalloutKind.Unknown;
        }

        /// <summary>
        /// Updates an HPCE quantity callout TextNote ONLY when its parsed number matches the template
        /// assembly's verified count (expectedSrcQty). When dstQty == 0 for an edge-local callout such
        /// as CastInPlate, sets shouldDelete = true so obsolete callouts are omitted cleanly.
        /// </summary>
        public static bool TryUpdateQuantityCalloutText(
            string text,
            int expectedSrcQty,
            int dstQty,
            out string updatedText,
            out bool shouldDelete)
        {
            updatedText = text;
            shouldDelete = false;
            if (expectedSrcQty <= 0) return false;

            QuantityCalloutKind kind = ClassifyQuantityCallout(text, out int parsedQty, out string suffixPart);
            if (kind == QuantityCalloutKind.Unknown) return false;
            if (parsedQty != expectedSrcQty) return false;

            if (dstQty <= 0)
            {
                shouldDelete = true;
                updatedText = string.Empty;
                return true;
            }

            if (dstQty == parsedQty)
                return false;

            updatedText = dstQty + suffixPart;
            return true;
        }

        /// <summary>
        /// Computes target U positions for a regular horizontal row of 2D rebar dots (e.g. HPCE_CD REBAR DOT
        /// in Section A) preserving source end covers and approximate bar spacing across shorter or longer walls.
        /// </summary>
        public static List<double> ComputeRebarDotRowPositions(
            IReadOnlyList<double> srcSortedUs,
            double srcMinU,
            double srcMaxU,
            double dstMinU,
            double dstMaxU)
        {
            var result = new List<double>();
            if (srcSortedUs == null || srcSortedUs.Count < 2)
                return result;

            var gaps = new List<double>();
            for (int i = 0; i < srcSortedUs.Count - 1; i++)
            {
                double g = srcSortedUs[i + 1] - srcSortedUs[i];
                if (g > 0.05) gaps.Add(g);
            }
            if (gaps.Count == 0) return result;
            gaps.Sort();
            double step = gaps[gaps.Count / 2]; // median spacing

            double leftCover = Math.Max(0.05, srcSortedUs[0] - srcMinU);
            double rightCover = Math.Max(0.05, srcMaxU - srcSortedUs[srcSortedUs.Count - 1]);

            double uStart = dstMinU + leftCover;
            double uEnd = dstMaxU - rightCover;
            if (uEnd <= uStart + 0.05)
            {
                result.Add(0.5 * (dstMinU + dstMaxU));
                return result;
            }

            double usable = uEnd - uStart;
            int count = Math.Max(2, (int)Math.Round(usable / step) + 1);
            double actualStep = usable / (count - 1);
            for (int i = 0; i < count; i++)
                result.Add(uStart + i * actualStep);

            return result;
        }

        /// <summary>
        /// Computes extra left/right CropBox margin for full Section A (Option 4A) when the template's
        /// section callout bubble on PLAN extends beyond its default CropBox extent so bubbles clear
        /// vertical dimensions without bloating the A3 sheet viewport.
        /// </summary>
        public static double ComputeAdjustedSectionCropMarginFt(
            double baseMarginFt,
            double extraCalloutFt,
            double maxAdditionalFt = 5.0)
        {
            if (extraCalloutFt <= 0.35)
                return baseMarginFt;
            return baseMarginFt + Math.Min(extraCalloutFt, maxAdditionalFt);
        }

        /// <summary>
        /// Converts bottom-up elevation ratio (0 = wall bottom B.O.P, 1 = wall top T.O.P)
        /// into Revit top-down CutPlaneNormAlongViewDir (ViewDirection = (0, 0, -1), where 0 = top, 1 = bottom).
        /// </summary>
        public static double CutNormFromBottomHeightRatio(double zRatioFromBottom)
        {
            double clamped = Math.Max(0.05, Math.Min(0.95, zRatioFromBottom));
            return 1.0 - clamped;
        }

        /// <summary>
        /// Converts Revit top-down CutPlaneNormAlongViewDir (0 = top, 1 = bottom)
        /// into intuitive bottom-up elevation ratio (0 = wall bottom B.O.P, 1 = wall top T.O.P).
        /// </summary>
        public static double BottomHeightRatioFromCutNorm(double cutNormAlongTopDownViewDir)
        {
            double clamped = Math.Max(0.05, Math.Min(0.95, cutNormAlongTopDownViewDir));
            return 1.0 - clamped;
        }

        /// <summary>
        /// Creates an effective copy of TemplateViewportInfo with Tab 1 Section &amp; Sheet layout overrides
        /// applied without mutating the shared template snapshot.
        /// </summary>
        public static TemplateViewportInfo ApplyViewportOverrides(
            TemplateViewportInfo src,
            SectionPlacementOverride secOv,
            ViewportSheetOverride vpOv)
        {
            if (src == null) return null;
            if (secOv == null && vpOv == null) return src;

            double dx = vpOv?.DeltaSheetXFt ?? 0.0;
            double dy = vpOv?.DeltaSheetYFt ?? 0.0;

            return new TemplateViewportInfo
            {
                ViewportId = src.ViewportId,
                ViewId = src.ViewId,
                ViewName = src.ViewName,
                NamePrefix = src.NamePrefix,
                Role = src.Role,
                Scale = src.Scale,
                ViewTemplateId = src.ViewTemplateId,
                ViewTemplateName = src.ViewTemplateName,
                ViewFamilyTypeId = src.ViewFamilyTypeId,
                ViewportTypeId = src.ViewportTypeId,
                ViewportTypeName = src.ViewportTypeName,
                DetailNumber = src.DetailNumber,
                TitleOnSheet = src.TitleOnSheet,
                BoxCenterX = src.BoxCenterX + dx,
                BoxCenterY = src.BoxCenterY + dy,
                OutlineMinX = src.OutlineMinX + dx,
                OutlineMaxX = src.OutlineMaxX + dx,
                OutlineMinY = src.OutlineMinY + dy,
                OutlineMaxY = src.OutlineMaxY + dy,
                LabelOffsetX = src.LabelOffsetX,
                LabelOffsetY = src.LabelOffsetY,
                LabelRelCenterX = src.LabelRelCenterX,
                LabelRelCenterY = src.LabelRelCenterY,
                LabelSheetX = src.LabelSheetX + dx,
                LabelSheetY = src.LabelSheetY + dy,
                LabelLineLength = src.LabelLineLength,
                CropBoxActive = src.CropBoxActive,
                CropBoxVisible = src.CropBoxVisible,
                AnnotationCropActive = src.AnnotationCropActive,
                SectionCoarserScale = src.SectionCoarserScale,
                LocalRight = src.LocalRight,
                LocalUp = src.LocalUp,
                LocalViewDir = src.LocalViewDir,
                CropMarginLeftFt = src.CropMarginLeftFt,
                CropMarginRightFt = src.CropMarginRightFt,
                CropMarginBottomFt = src.CropMarginBottomFt,
                CropMarginTopFt = src.CropMarginTopFt,
                CalloutExtraLeftFt = src.CalloutExtraLeftFt,
                CalloutExtraRightFt = src.CalloutExtraRightFt,
                DetailFramesCastInPlate = src.DetailFramesCastInPlate,
                CropWidthFt = (secOv?.DetailCropWidthFt.HasValue == true && secOv.DetailCropWidthFt.Value > 0.3)
                    ? secOv.DetailCropWidthFt.Value
                    : src.CropWidthFt,
                CropHeightFt = src.CropHeightFt,
                IsLocalDetailCrop = src.IsLocalDetailCrop,
                DetailAnchorNormU = secOv?.DetailAnchorNormU.HasValue == true
                    ? Math.Max(0.0, Math.Min(1.0, secOv.DetailAnchorNormU.Value))
                    : src.DetailAnchorNormU,
                DetailAnchorNormV = src.DetailAnchorNormV,
                CutPlaneNormAlongViewDir = secOv?.CutPlaneNormAlongViewDir.HasValue == true
                    ? Math.Max(0.05, Math.Min(0.95, secOv.CutPlaneNormAlongViewDir.Value))
                    : src.CutPlaneNormAlongViewDir,
                CutPlaneOffsetFt = src.CutPlaneOffsetFt,
                FarClipOffsetFt = src.FarClipOffsetFt,
                IsSelected = src.IsSelected
            };
        }

        /// <summary>
        /// Creates an effective copy of TemplateScheduleInfo shifted by Tab 1 A3 sheet drag delta.
        /// </summary>
        public static TemplateScheduleInfo ApplyScheduleOverride(
            TemplateScheduleInfo src,
            ScheduleSheetOverride scOv)
        {
            if (src == null) return null;
            if (scOv == null) return src;

            var copy = new TemplateScheduleInfo
            {
                SheetInstanceId = src.SheetInstanceId,
                ScheduleViewId = src.ScheduleViewId,
                ScheduleName = src.ScheduleName,
                TitleOnSheet = src.TitleOnSheet,
                HeaderTitle = src.HeaderTitle,
                CategoryIdValue = src.CategoryIdValue,
                IsMaterialTakeoff = src.IsMaterialTakeoff,
                IsAssemblySchedule = src.IsAssemblySchedule,
                ViewTemplateId = src.ViewTemplateId,
                ViewTemplateName = src.ViewTemplateName,
                PointX = src.PointX + scOv.DeltaSheetXFt,
                PointY = src.PointY + scOv.DeltaSheetYFt,
                ApproxWidthFt = src.ApproxWidthFt,
                ApproxHeightFt = src.ApproxHeightFt,
                IsSelected = src.IsSelected
            };
            copy.ColumnWidthsFt.AddRange(src.ColumnWidthsFt);
            return copy;
        }
    }
}
