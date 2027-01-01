using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;

namespace HT.PrecastModel.Revit
{
    public sealed class PlacementRequest
    {
        public Element TargetWall { get; set; }
        public Element TargetRecess { get; set; }
        public PrecastSettings Settings { get; set; }
        public WallPreviewContext WallContext { get; set; }
        public SelectableWallFace SelectedHostFace { get; set; }
        public SelectableWallFace FerruleHostFace { get; set; }
        public SelectableWallFace RebateHostFace { get; set; }
        public bool SnapFerruleToRebate { get; set; } = true;

        public FamilySymbol GroutSymbol { get; set; }
        public FamilySymbol VoidSymbol { get; set; }
        public FamilySymbol TopLifterSymbol { get; set; }
        public FamilySymbol EdgeLifterSymbol { get; set; }
        public FamilySymbol FaceLifterSymbol { get; set; }
        public FamilySymbol FerruleSymbol { get; set; }
        public FamilySymbol BracingSymbol { get; set; }
    }

    public sealed class PlacementResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public int GroutCount { get; set; }
        public int VoidCount { get; set; }
        public int TopLifterCount { get; set; }
        public int EdgeLifterCount { get; set; }
        public int FaceLifterCount { get; set; }
        public int FerruleCount { get; set; }
        public int BracingCount { get; set; }

        public int TotalCount => GroutCount + VoidCount + TopLifterCount + EdgeLifterCount + FaceLifterCount + FerruleCount + BracingCount;

        public string BuildSummary()
        {
            var parts = new List<string>();
            if (GroutCount > 0) parts.Add($"Grout: {GroutCount}");
            if (VoidCount > 0) parts.Add($"Void: {VoidCount}");
            if (TopLifterCount > 0) parts.Add($"Top: {TopLifterCount}");
            if (EdgeLifterCount > 0) parts.Add($"Edge: {EdgeLifterCount}");
            if (FaceLifterCount > 0) parts.Add($"Face: {FaceLifterCount}");
            if (FerruleCount > 0) parts.Add($"Ferrule: {FerruleCount}");
            if (BracingCount > 0) parts.Add($"Bracing: {BracingCount}");
            return parts.Count > 0 ? "Placed — " + string.Join(", ", parts) : "No components placed.";
        }
    }

    /// <summary>
    /// Places all 6 precast component groups onto EITHER straight (PlanarFace) OR curved (CylindricalFace)
    /// walls using the exact host-face arc length L_host, local surface normal, local tangent, and
    /// optional automatic Rebate face snapping for Ferrules.
    /// </summary>
    public static class PrecastPlacementService
    {
        public static PlacementResult Execute(UIDocument uidoc, PlacementRequest req)
        {
            var result = new PlacementResult();
            if (uidoc?.Document == null || req?.TargetWall == null || req.Settings == null)
            {
                result.ErrorMessage = "Thiếu dữ liệu đầu vào để đặt cấu kiện.";
                return result;
            }

            Document doc = uidoc.Document;
            Element wallElem = req.TargetWall;
            if (!(wallElem.Location is LocationCurve locCurve) || locCurve.Curve == null)
            {
                result.ErrorMessage = "Đối tượng chọn không phải tường dạng đường (LocationCurve).";
                return result;
            }

            WallPreviewContext ctx = req.WallContext ?? new RevitMeshExtractor(doc).ExtractWallContext(wallElem, req.TargetRecess);
            SelectableWallFace activeFace = req.SelectedHostFace ?? ctx.FindDefaultFaceForMode(req.Settings.HostFace);
            if (activeFace?.FaceRef == null)
            {
                result.ErrorMessage = "Không tìm thấy mặt Face hợp lệ trên tường để đặt cấu kiện.";
                return result;
            }

            // Use the EXACT host face length (arc length on curved walls!) for all spacing calculations
            var effectiveMetrics = new WallMetrics
            {
                LengthMm = activeFace.HostLengthMm > 1.0 ? activeFace.HostLengthMm : ctx.Metrics.LengthMm,
                HeightMm = ctx.Metrics.HeightMm,
                WidthMm = ctx.Metrics.WidthMm,
                BottomZFt = ctx.Metrics.BottomZFt,
                TopZFt = ctx.Metrics.TopZFt,
                RecessZMm = ctx.Metrics.RecessZMm,
                HasRecess = ctx.Metrics.HasRecess
            };

            PlacementPlan plan = PrecastCalculator.ComputePlan(effectiveMetrics, req.Settings);

            double offsetGroutFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(req.Settings.GroutOffset, 0));
            double offsetVoidFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(req.Settings.VoidOffset, 0));
            double offsetTopFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(req.Settings.TopLifterOffset, 0));
            double offsetEdgeMm = PrecastSettings.ParseDoubleOrDefault(req.Settings.EdgeLifterOffset, 0);
            double offsetFerruleFt = PrecastCalculator.MmToFt(PrecastSettings.ParseDoubleOrDefault(req.Settings.FerruleOffset, 0));

            using (var t = new Transaction(doc, "Place Precast Details"))
            {
                t.Start();
                try
                {
                    XYZ p0 = ctx.P0;
                    XYZ dir = ctx.Dir;
                    double bottomZ = ctx.Metrics.BottomZFt;
                    double topZ = ctx.Metrics.TopZFt;
                    double halfWidthFt = ctx.Metrics.WidthFt / 2.0;

                    Reference refFace = activeFace.FaceRef;
                    bool isSideFace = activeFace.IsSideFace;

                    // Activate all needed FamilySymbols once before placement
                    bool activatedAny = false;
                    foreach (FamilySymbol fs in new[]
                    {
                        req.GroutSymbol, req.VoidSymbol, req.TopLifterSymbol,
                        req.EdgeLifterSymbol, req.FaceLifterSymbol, req.FerruleSymbol, req.BracingSymbol
                    })
                    {
                        if (fs != null && !fs.IsActive)
                        {
                            fs.Activate();
                            activatedAny = true;
                        }
                    }
                    if (activatedAny)
                        doc.Regenerate();

                    // Track placed instances for post-Regenerate BasisX alignment guard
                    // (fixes Revit API CylindricalFace singularity where refDir = +Z rotates 90 deg sideways!)
                    var placedForAlign = new List<(FamilyInstance inst, XYZ placePt, XYZ desiredDir)>();

                    // 1. Grout Tubes
                    if (plan.PlaceGrout && req.GroutSymbol != null && plan.GroutXMm.Count > 0)
                    {
                        foreach (double xMm in plan.GroutXMm)
                        {
                            var (placePt, _, tan) = activeFace.EvaluateAt(xMm, bottomZ + offsetGroutFt, p0, dir);
                            XYZ rdir = isSideFace ? XYZ.BasisZ : tan;
                            FamilyInstance inst = doc.Create.NewFamilyInstance(refFace, placePt, rdir, req.GroutSymbol);
                            GeometryHelper.SetXDimension(inst, halfWidthFt);
                            if (inst != null) placedForAlign.Add((inst, placePt, rdir));
                            result.GroutCount++;
                        }
                    }

                    // 2. Void Tubes
                    if (plan.PlaceVoid && req.VoidSymbol != null && plan.VoidXMm.Count > 0)
                    {
                        foreach (double xMm in plan.VoidXMm)
                        {
                            var (placePt, _, tan) = activeFace.EvaluateAt(xMm, topZ + offsetVoidFt, p0, dir);
                            XYZ rdir = isSideFace ? -XYZ.BasisZ : tan;
                            FamilyInstance inst = doc.Create.NewFamilyInstance(refFace, placePt, rdir, req.VoidSymbol);
                            GeometryHelper.SetXDimension(inst, halfWidthFt);
                            if (inst != null) placedForAlign.Add((inst, placePt, rdir));
                            result.VoidCount++;
                        }
                    }

                    // 3. Top Lifters
                    if (plan.PlaceTopLifter && req.TopLifterSymbol != null && plan.TopLifterXMm.Count > 0)
                    {
                        foreach (double xMm in plan.TopLifterXMm)
                        {
                            var (placePt, _, tan) = activeFace.EvaluateAt(xMm, topZ + offsetTopFt, p0, dir);
                            XYZ rdir = isSideFace ? -XYZ.BasisZ : tan;
                            FamilyInstance inst = doc.Create.NewFamilyInstance(refFace, placePt, rdir, req.TopLifterSymbol);
                            GeometryHelper.SetXDimension(inst, halfWidthFt);
                            if (inst != null) placedForAlign.Add((inst, placePt, rdir));
                            result.TopLifterCount++;
                        }
                    }

                    // 4. Edge Lifters (uses exact local tangent at P0 and P1 — works on 90° curved walls!)
                    if (plan.PlaceEdgeLifter && req.EdgeLifterSymbol != null && plan.EdgeLifterZMm.Count > 0)
                    {
                        bool placeLeft = plan.EdgePosition == EdgeLifterPosition.Left || plan.EdgePosition == EdgeLifterPosition.Both;
                        bool placeRight = plan.EdgePosition == EdgeLifterPosition.Right || plan.EdgePosition == EdgeLifterPosition.Both;

                        foreach (double zMm in plan.EdgeLifterZMm)
                        {
                            double targetZ = bottomZ + PrecastCalculator.MmToFt(zMm);
                            if (placeLeft)
                            {
                                var (placePt, _, tan) = activeFace.EvaluateAt(offsetEdgeMm, targetZ, p0, dir);
                                FamilyInstance inst = doc.Create.NewFamilyInstance(refFace, placePt, tan, req.EdgeLifterSymbol);
                                GeometryHelper.SetXDimension(inst, halfWidthFt);
                                if (inst != null) placedForAlign.Add((inst, placePt, tan));
                                result.EdgeLifterCount++;
                            }
                            if (placeRight)
                            {
                                double sRight = effectiveMetrics.LengthMm - offsetEdgeMm;
                                var (placePt, _, tan) = activeFace.EvaluateAt(sRight, targetZ, p0, dir);
                                XYZ rdir = isSideFace ? -tan : tan;
                                FamilyInstance inst = doc.Create.NewFamilyInstance(refFace, placePt, rdir, req.EdgeLifterSymbol);
                                GeometryHelper.SetXDimension(inst, halfWidthFt);
                                if (inst != null) placedForAlign.Add((inst, placePt, rdir));
                                result.EdgeLifterCount++;
                            }
                        }
                    }

                    // 5. Ferrules (placed directly from the chosen Ferrule Host Face's exact Length & Center Height!)
                    if (plan.PlaceFerrule && req.FerruleSymbol != null)
                    {
                        SelectableWallFace ferruleFace = req.FerruleHostFace
                            ?? (req.SnapFerruleToRebate && req.RebateHostFace?.FaceRef != null ? req.RebateHostFace : null)
                            ?? activeFace;

                        if (ferruleFace?.FaceRef != null)
                        {
                            double ferruleCenterZFt = ferruleFace.CenterZFt;
                            double ferruleSpanMm = ferruleFace.HostLengthMm > 1.0
                                ? ferruleFace.HostLengthMm
                                : effectiveMetrics.LengthMm;

                            double fStart = PrecastSettings.ParseDoubleOrDefault(req.Settings.FerruleStart, 0);
                            double fEnd = PrecastSettings.ParseDoubleOrDefault(req.Settings.FerruleEnd, 0);
                            double fSpacing = PrecastSettings.ParseDoubleOrDefault(req.Settings.FerruleSpacing, 0);
                            List<double> ferrulePts = PrecastCalculator.ComputeFerruleXPositions(ferruleSpanMm, fStart, fEnd, fSpacing);

                            foreach (double xMm in ferrulePts)
                            {
                                var (placePt, _, tan) = ferruleFace.EvaluateAt(xMm, ferruleCenterZFt + offsetFerruleFt, p0, dir);
                                XYZ rdir = ferruleFace.IsSideFace ? XYZ.BasisZ : tan;
                                FamilyInstance inst = doc.Create.NewFamilyInstance(ferruleFace.FaceRef, placePt, rdir, req.FerruleSymbol);
                                if (inst != null) placedForAlign.Add((inst, placePt, rdir));
                                result.FerruleCount++;
                            }
                        }
                    }

                    // 6. Bracings (works on BOTH straight PlanarFace AND curved CylindricalFace!)
                    if (plan.PlaceBracing && req.BracingSymbol != null && plan.BracingXMm.Count > 0)
                    {
                        SelectableWallFace bracingFace = isSideFace
                            ? activeFace
                            : ctx.FindDefaultFaceForMode(HostFaceMode.FrontInteriorFace);

                        if (bracingFace?.FaceRef != null)
                        {
                            double propHeightFt = PrecastCalculator.MmToFt(plan.BracingZMm);
                            double bracingZFt = bottomZ + propHeightFt;
                            string cleanParam = (req.Settings.PropParamName ?? string.Empty).Trim();

                            foreach (double xMm in plan.BracingXMm)
                            {
                                var (placePt, _, _) = bracingFace.EvaluateAt(xMm, bracingZFt, p0, dir);
                                FamilyInstance inst = doc.Create.NewFamilyInstance(bracingFace.FaceRef, placePt, XYZ.BasisZ, req.BracingSymbol);
                                if (inst != null && !string.IsNullOrEmpty(cleanParam))
                                    GeometryHelper.SetParameterDoubleResilient(inst, cleanParam, propHeightFt);
                                if (inst != null) placedForAlign.Add((inst, placePt, XYZ.BasisZ));
                                result.BracingCount++;
                            }
                        }
                    }

                    // 7. Face Lifters (2D grid X x Z on active side face — supports BOTH PlanarFace and CylindricalFace!)
                    if (plan.PlaceFaceLifter && req.FaceLifterSymbol != null &&
                        plan.FaceLifterXMm.Count > 0 && plan.FaceLifterZMm.Count > 0)
                    {
                        SelectableWallFace faceLifterFace = isSideFace
                            ? activeFace
                            : ctx.FindDefaultFaceForMode(HostFaceMode.FrontInteriorFace);

                        if (faceLifterFace?.FaceRef != null)
                        {
                            foreach (double zMm in plan.FaceLifterZMm)
                            {
                                double targetZ = bottomZ + PrecastCalculator.MmToFt(zMm);
                                foreach (double xMm in plan.FaceLifterXMm)
                                {
                                    var (placePt, nm, tan) = faceLifterFace.EvaluateAt(xMm, targetZ, p0, dir);
                                    // BasisY = BasisZ x BasisX = +Z upright on BOTH Front & Back faces!
                                    XYZ uprightDir = XYZ.BasisZ.CrossProduct(nm);
                                    XYZ rdir = uprightDir.GetLength() > 1e-6 ? uprightDir.Normalize() : tan;

                                    FamilyInstance inst = doc.Create.NewFamilyInstance(faceLifterFace.FaceRef, placePt, rdir, req.FaceLifterSymbol);
                                    if (inst != null) placedForAlign.Add((inst, placePt, rdir));
                                    result.FaceLifterCount++;
                                }
                            }
                        }
                    }

                    // Single Regenerate before reading transforms, then enforce exact BasisX alignment
                    // (fixes Revit CylindricalFace +Z 90-degree rotation quirk for Grout, Ferrule, Bracing)
                    if (placedForAlign.Count > 0)
                    {
                        doc.Regenerate();
                        foreach (var (inst, placePt, desiredDir) in placedForAlign)
                        {
                            AlignInstanceBasisX(doc, inst, placePt, desiredDir);
                        }
                    }

                    // GEMINI.md Lesson #7: Regenerate before Commit, RefreshActiveView after Commit
                    doc.Regenerate();
                    t.Commit();
                    uidoc.RefreshActiveView();

                    result.Success = true;
                    return result;
                }
                catch (Exception ex)
                {
                    if (t.GetStatus() == TransactionStatus.Started)
                        t.RollBack();
                    result.Success = false;
                    result.ErrorMessage = ex.Message;
                    return result;
                }
            }
        }

        private static void AlignInstanceBasisX(Document doc, FamilyInstance inst, XYZ placePt, XYZ desiredDir)
        {
            if (inst == null || placePt == null || desiredDir == null || desiredDir.GetLength() < 1e-6)
                return;

            try
            {
                Transform tr = inst.GetTotalTransform();
                if (tr == null) return;

                double angleRad = PreviewTransformMath.ComputeBasisXAlignmentAngleRad(
                    new Vec3(tr.BasisX.X, tr.BasisX.Y, tr.BasisX.Z),
                    new Vec3(tr.BasisZ.X, tr.BasisZ.Y, tr.BasisZ.Z),
                    new Vec3(desiredDir.X, desiredDir.Y, desiredDir.Z));

                if (Math.Abs(angleRad) > 1e-4)
                {
                    XYZ axisDir = tr.BasisZ.Normalize();
                    Line rotAxis = Line.CreateBound(placePt, placePt + axisDir);
                    ElementTransformUtils.RotateElement(doc, inst.Id, rotAxis, angleRad);
                }
            }
            catch
            {
                // Ignore if element cannot be rotated
            }
        }
    }
}
