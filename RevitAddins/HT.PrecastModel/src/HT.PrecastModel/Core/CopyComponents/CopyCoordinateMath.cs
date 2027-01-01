using System;
using System.Collections.Generic;
using System.Linq;

namespace HT.PrecastModel.Core.CopyComponents
{
    /// <summary>
    /// Pure 3D &amp; Curvilinear (Straight + Arc Wall) coordinate mapping &amp; Auto Re-Array planning engine.
    /// Shared identically by both Live 2D Preview and Revit 3D Execution.
    /// </summary>
    public static class CopyCoordinateMath
    {
        public const double FeetToMm = 304.8;
        public const double DupRadiusFt = 25.0 / FeetToMm; // 25 mm duplicate warning / skip radius
        public const double FaceFilterTolFt = 5.0 / FeetToMm; // 5 mm mid-plane tolerance
        public const double ReArrayRowTolFt = 25.0 / FeetToMm; // 25 mm vertical / depth tolerance for same row
        public const double ReArrayMinSpanDeltaFt = 80.0 / FeetToMm; // 80 mm length delta to trigger Auto Re-Array
        public const double ReArrayMinStepFt = 50.0 / FeetToMm; // 50 mm minimum step between array items
        public const double ReArrayMaxStepDeviation = 0.08; // 8% max spacing deviation for uniform array

        /// <summary>
        /// Lesson 11: Filter out VOID cutting families while keeping 'tube' accessories (e.g. Void Tube).
        /// </summary>
        public static bool IsVoidNameIgnored(string familyName, string typeName, string elementName)
        {
            string combined = $"{familyName ?? string.Empty} {typeName ?? string.Empty} {elementName ?? string.Empty}".ToLowerInvariant();
            return combined.Contains("void") && !combined.Contains("tube");
        }

        /// <summary>
        /// Classify a Precast component by Family/Type name for CAD symbol rendering and badges.
        /// </summary>
        public static CopyComponentKind ClassifyComponentKind(string familyName, string typeName)
        {
            string s = $"{familyName ?? string.Empty} {typeName ?? string.Empty}".ToLowerInvariant();
            if (s.Contains("brac") || s.Contains("prop"))
                return CopyComponentKind.Bracing;
            if (s.Contains("ferrule"))
                return CopyComponentKind.Ferrule;
            if (s.Contains("lifter") || s.Contains("swift") || s.Contains("clutch") || s.Contains("lifting"))
                return CopyComponentKind.Lifter;
            if (s.Contains("grout") || s.Contains("tube") || s.Contains("corrugat") || s.Contains("dowel") || s.Contains("duct"))
                return CopyComponentKind.GroutTube;
            if (s.Contains("plate") || s.Contains("cp1") || s.Contains("cp2") || s.Contains("cp3") || s.Contains("weld") || s.Contains("cast-in") || s.Contains("cast in"))
                return CopyComponentKind.CastInPlate;
            if (s.Contains("insert"))
                return CopyComponentKind.Ferrule;
            return CopyComponentKind.Other;
        }

        /// <summary>
        /// Check if a component at local depth coordinate vLocal passes the NearFace / FarFace filter.
        /// </summary>
        public static bool PassesFaceFilter(double vLocal, double minV, double maxV, TargetFaceFilter filter)
        {
            if (filter == TargetFaceFilter.All) return true;
            double midV = 0.5 * (minV + maxV);
            if (filter == TargetFaceFilter.NearFaceOnly)
                return vLocal >= midV - FaceFilterTolFt;
            if (filter == TargetFaceFilter.FarFaceOnly)
                return vLocal <= midV + FaceFilterTolFt;
            return true;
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
        /// Supports Smart 9-Zone (25% edge anchor), Center-Relative, Bottom-Left Origin, and Proportional modes.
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
            else if (mode == CoordinateMappingMode.Proportional)
            {
                double rel = spanS > 1e-6 ? (valS - minS) / spanS : 0.5;
                valD = minD + rel * spanD;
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
        /// Supports optional horizontal mirror (Left&lt;-&gt;Right along U while preserving NF/FF face normal).
        /// </summary>
        public static (Vec3 TargetPoint, Vec3 TargetHand, Vec3 TargetNormal) ComputeTargetPointAndVectors(
            Vec3 srcPoint,
            Vec3 srcHand,
            Vec3 srcNormal,
            CurvilinearFrameMetrics srcFrame,
            CurvilinearFrameMetrics dstFrame,
            CoordinateMappingMode mode = CoordinateMappingMode.NineZone,
            bool mirrorLeftRight = false)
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

            if (mirrorLeftRight)
            {
                uD = dstFrame.MinU + dstFrame.MaxU - uD;
                hu = -hu;
                nu = -nu;
            }

            var (ptD, euD, evD, ewD) = EvaluateAtUvw(dstFrame, uD, vD, wD);
            Vec3 handD = (euD * hu + evD * hv + ewD * hw).Normalize();
            Vec3 normalD = (euD * nu + evD * nv + ewD * nw).Normalize();
            return (ptD, handD, normalD);
        }

        /// <summary>
        /// Build the complete list of planned placements from Source components to a Target panel.
        /// Used identically by both 2D Live Preview and Revit 3D Execution so preview matches reality 1:1.
        /// </summary>
        public static PlannedPlacementResult BuildPlannedPlacements(
            CurvilinearFrameMetrics srcFrame,
            CurvilinearFrameMetrics dstFrame,
            IReadOnlyList<CopyPreviewComponent> sourceComponents,
            IReadOnlyList<CopyPreviewComponent> targetExistingComponents,
            CoordinateMappingMode mode,
            TargetFaceFilter faceFilter,
            bool enableAutoReArray,
            bool flip180,
            bool mirrorLeftRight,
            HashSet<long> selectedComponentIds = null)
        {
            var result = new PlannedPlacementResult();
            if (srcFrame == null || dstFrame == null || sourceComponents == null || sourceComponents.Count == 0)
                return result;

            CurvilinearFrameMetrics effDstFrame = flip180 ? FlipFrame180(dstFrame) : dstFrame;
            double dstMidV = 0.5 * (dstFrame.MinV + dstFrame.MaxV);

            // Step 1: Filter by selection and face filter (NF / FF)
            var activeSrc = new List<CopyPreviewComponent>();
            foreach (CopyPreviewComponent c in sourceComponents)
            {
                if (c == null) continue;
                if (selectedComponentIds != null && selectedComponentIds.Count > 0 && !selectedComponentIds.Contains(c.ElementId))
                    continue;
                if (!PassesFaceFilter(c.V, srcFrame.MinV, srcFrame.MaxV, faceFilter))
                {
                    result.FilteredOutByFaceCount++;
                    continue;
                }
                activeSrc.Add(c);
            }

            if (activeSrc.Count == 0)
                return result;

            // Step 2: Detect uniform horizontal arrays when Auto Re-Array is enabled and length changed > 80mm
            var handledIds = new HashSet<long>();
            bool canReArray = enableAutoReArray && Math.Abs(effDstFrame.SpanU - srcFrame.SpanU) > ReArrayMinSpanDeltaFt;

            if (canReArray)
            {
                var pointGroups = activeSrc
                    .Where(c => !c.IsCurveBased)
                    .GroupBy(GetSymbolGroupingKey);

                foreach (var symGroup in pointGroups)
                {
                    var items = symGroup.ToList();
                    if (items.Count < 3) continue;

                    // Cluster into horizontal rows sharing approximately the same V and W (±25mm)
                    var rows = new List<List<CopyPreviewComponent>>();
                    foreach (CopyPreviewComponent item in items)
                    {
                        List<CopyPreviewComponent> matchedRow = null;
                        foreach (var row in rows)
                        {
                            CopyPreviewComponent anchor = row[0];
                            if (Math.Abs(item.V - anchor.V) <= ReArrayRowTolFt &&
                                Math.Abs(item.W - anchor.W) <= ReArrayRowTolFt)
                            {
                                matchedRow = row;
                                break;
                            }
                        }
                        if (matchedRow == null)
                            rows.Add(new List<CopyPreviewComponent> { item });
                        else
                            matchedRow.Add(item);
                    }

                    foreach (var row in rows)
                    {
                        if (row.Count < 3) continue;
                        row.Sort((a, b) => a.U.CompareTo(b.U));

                        double uFirst = row[0].U;
                        double uLast = row[row.Count - 1].U;
                        double avgStep = (uLast - uFirst) / (row.Count - 1);
                        if (avgStep < ReArrayMinStepFt) continue;

                        bool isUniform = true;
                        for (int i = 0; i < row.Count - 1; i++)
                        {
                            double gap = row[i + 1].U - row[i].U;
                            if (Math.Abs(gap - avgStep) / avgStep > ReArrayMaxStepDeviation)
                            {
                                isUniform = false;
                                break;
                            }
                        }
                        if (!isUniform) continue;

                        double leftOff = uFirst - srcFrame.MinU;
                        double rightOff = srcFrame.MaxU - uLast;
                        double uStart = effDstFrame.MinU + leftOff;
                        double uEnd = effDstFrame.MaxU - rightOff;
                        double usable = uEnd - uStart;
                        if (usable < ReArrayMinStepFt) continue;

                        int newCount = Math.Max(2, (int)Math.Round(usable / avgStep) + 1);
                        CopyPreviewComponent template = row[0];
                        var (_, _, _, euS, evS, ewS) = ProjectToFrame(srcFrame, template.Point);

                        double hu = template.Hand.Dot(euS);
                        double hv = template.Hand.Dot(evS);
                        double hw = template.Hand.Dot(ewS);
                        Vec3 nS = template.Normal.Normalize();
                        double nu = nS.Dot(euS);
                        double nv = nS.Dot(evS);
                        double nw = nS.Dot(ewS);

                        if (mirrorLeftRight)
                        {
                            hu = -hu;
                            nu = -nu;
                        }

                        double avgV = row.Average(r => r.V);
                        double avgW = row.Average(r => r.W);
                        double vD = MapCoordinate1D(avgV, srcFrame.MinV, srcFrame.MaxV, effDstFrame.MinV, effDstFrame.MaxV, CoordinateMappingMode.NineZone, clamp: false);
                        double wD = MapCoordinate1D(avgW, srcFrame.MinW, srcFrame.MaxW, effDstFrame.MinW, effDstFrame.MaxW, mode, clamp: true);

                        for (int i = 0; i < newCount; i++)
                        {
                            double frac = newCount > 1 ? (double)i / (newCount - 1) : 0.5;
                            double uTarget = uStart + frac * usable;
                            if (mirrorLeftRight)
                                uTarget = effDstFrame.MinU + effDstFrame.MaxU - uTarget;

                            var (ptD, euD, evD, ewD) = EvaluateAtUvw(effDstFrame, uTarget, vD, wD);
                            Vec3 handD = (euD * hu + evD * hv + ewD * hw).Normalize();
                            Vec3 normalD = (euD * nu + evD * nv + ewD * nw).Normalize();
                            var (dispU, dispV, dispW, _, _, _) = ProjectToFrame(dstFrame, ptD);

                            var planned = new PlannedPlacementItem
                            {
                                SourceElementId = template.ElementId,
                                SymbolId = template.SymbolId,
                                FamilyName = template.FamilyName,
                                TypeName = template.TypeName,
                                Kind = template.Kind,
                                IsCurveBased = false,
                                IsReArrayGenerated = true,
                                TargetPoint = ptD,
                                TargetHand = handD,
                                TargetNormal = normalD,
                                TargetU = dispU,
                                TargetV = dispV,
                                TargetW = dispW,
                                WidthFt = template.WidthFt,
                                HeightFt = template.HeightFt,
                                IsNearFace = dispV >= dstMidV - FaceFilterTolFt
                            };
                            result.Items.Add(planned);
                        }

                        foreach (CopyPreviewComponent r in row)
                            handledIds.Add(r.ElementId);

                        int actualStepMm = newCount > 1
                            ? (int)Math.Round((usable / (newCount - 1)) * FeetToMm)
                            : (int)Math.Round(avgStep * FeetToMm);

                        result.ReArrayDeltas.Add(new AutoReArrayDelta
                        {
                            Label = string.IsNullOrWhiteSpace(template.TypeName) ? template.FamilyName : template.TypeName,
                            Kind = template.Kind,
                            SourceCount = row.Count,
                            TargetCount = newCount,
                            SpacingMm = actualStepMm
                        });
                    }
                }
            }

            // Step 3: Map remaining components 1-to-1
            foreach (CopyPreviewComponent c in activeSrc)
            {
                if (handledIds.Contains(c.ElementId))
                    continue;

                if (c.IsCurveBased)
                {
                    var (p0D, handD, normD) = ComputeTargetPointAndVectors(
                        c.StartPoint, c.Hand, c.Normal, srcFrame, effDstFrame, mode, mirrorLeftRight);
                    var (p1D, _, _) = ComputeTargetPointAndVectors(
                        c.EndPoint, c.Hand, c.Normal, srcFrame, effDstFrame, mode, mirrorLeftRight);
                    Vec3 midD = (p0D + p1D) * 0.5;
                    var (u0, v0, w0, _, _, _) = ProjectToFrame(dstFrame, p0D);
                    var (u1, _, w1, _, _, _) = ProjectToFrame(dstFrame, p1D);

                    result.Items.Add(new PlannedPlacementItem
                    {
                        SourceElementId = c.ElementId,
                        SymbolId = c.SymbolId,
                        FamilyName = c.FamilyName,
                        TypeName = c.TypeName,
                        Kind = c.Kind,
                        IsCurveBased = true,
                        IsReArrayGenerated = false,
                        TargetPoint = midD,
                        TargetStartPoint = p0D,
                        TargetEndPoint = p1D,
                        TargetHand = handD,
                        TargetNormal = normD,
                        TargetU = u0,
                        TargetV = v0,
                        TargetW = w0,
                        TargetU2 = u1,
                        TargetW2 = w1,
                        WidthFt = c.WidthFt,
                        HeightFt = c.HeightFt,
                        IsNearFace = v0 >= dstMidV - FaceFilterTolFt
                    });
                }
                else
                {
                    var (ptD, handD, normD) = ComputeTargetPointAndVectors(
                        c.Point, c.Hand, c.Normal, srcFrame, effDstFrame, mode, mirrorLeftRight);
                    var (dispU, dispV, dispW, _, _, _) = ProjectToFrame(dstFrame, ptD);

                    result.Items.Add(new PlannedPlacementItem
                    {
                        SourceElementId = c.ElementId,
                        SymbolId = c.SymbolId,
                        FamilyName = c.FamilyName,
                        TypeName = c.TypeName,
                        Kind = c.Kind,
                        IsCurveBased = false,
                        IsReArrayGenerated = false,
                        TargetPoint = ptD,
                        TargetHand = handD,
                        TargetNormal = normD,
                        TargetU = dispU,
                        TargetV = dispV,
                        TargetW = dispW,
                        WidthFt = c.WidthFt,
                        HeightFt = c.HeightFt,
                        IsNearFace = dispV >= dstMidV - FaceFilterTolFt
                    });
                }
            }

            // Step 4: Flag duplicate warnings (< 25mm to an existing component of the same symbol on target)
            if (targetExistingComponents != null && targetExistingComponents.Count > 0)
            {
                foreach (PlannedPlacementItem item in result.Items)
                {
                    string itemKey = GetSymbolGroupingKey(item.SymbolId, item.FamilyName, item.TypeName);
                    foreach (CopyPreviewComponent ex in targetExistingComponents)
                    {
                        if (ex == null) continue;
                        if (!string.Equals(itemKey, GetSymbolGroupingKey(ex), StringComparison.OrdinalIgnoreCase))
                            continue;

                        double dist = item.TargetPoint.DistanceTo(ex.Point);
                        if (dist <= DupRadiusFt)
                        {
                            item.IsDuplicateWarning = true;
                            result.DuplicateWarningCount++;
                            break;
                        }
                    }
                }
            }

            return result;
        }

        private static string GetSymbolGroupingKey(CopyPreviewComponent c)
            => GetSymbolGroupingKey(c.SymbolId, c.FamilyName, c.TypeName);

        private static string GetSymbolGroupingKey(long symbolId, string familyName, string typeName)
        {
            if (symbolId > 0) return $"ID:{symbolId}";
            return $"{familyName ?? string.Empty}||{typeName ?? string.Empty}";
        }
    }
}
