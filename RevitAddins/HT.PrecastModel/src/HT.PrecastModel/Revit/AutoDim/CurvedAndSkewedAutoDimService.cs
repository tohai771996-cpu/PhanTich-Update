using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AutoDim;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.ShopDrawing;

namespace HT.PrecastModel.Revit.AutoDim
{
    /// <summary>
    /// Isolated Auto Dim Pro engine for CURVED Walls (DB.Arc) and BENT / SKEWED Dual-Wing Walls
    /// (e.g. L2-WP2 / SL3-CP002 and L2-WP8 / SL3-CP007).
    ///
    /// Consumed by:
    /// - Shop Drawing Pro Package 2 (Tab 2: SheetAndAutoDim) across ALL PLAN views AND Section A/B views.
    /// - Standalone Auto Dim Pro button when the active view contains a Curved or Skewed/Bent wall.
    ///
    /// 100% isolated from straight-wall AutoDimExecutionService logic (zero regression on straight walls).
    /// </summary>
    public static class CurvedAndSkewedAutoDimService
    {
        private const double MmToFeet = AutoDimLayoutEngine.MmToFeet;
        private const double TinyTickHalfLenFt = 0.005;

        private sealed class MemberPt2D
        {
            public FamilyInstance Elem { get; set; }
            public string FamilyName { get; set; } = string.Empty;
            public string TypeName { get; set; } = string.Empty;
            public AutoDimFamilyCategory Category { get; set; }
            public bool IsFaceLifter { get; set; }
            public double U { get; set; }
            public double V { get; set; }
            public double RawZ { get; set; }
        }

        public static bool IsCurvedOrSkewedWall(Wall wall)
            => wall != null && (CurvedWallCloneService.IsCurvedWall(wall) || SkewedWallCloneService.IsSkewedOrBentWall(wall));

        /// <summary>
        /// Package 2 (Tab 2) sheet-level entry point: automatically dimensions ALL PlanAsCast elevation views
        /// (both PLAN AS CAST 1 and PLAN AS CAST 2 on dual-wing skewed panels) AND horizontal sections
        /// (SECTION A / SECTION B) on the target Assembly Sheet.
        /// </summary>
        public static int ExecuteForSheet(
            UIDocument uidoc,
            IEnumerable<SynthesizedViewPair> viewPairs,
            Wall targetWall,
            AutoDimRunRequest baseReq)
        {
            if (uidoc?.Document == null || viewPairs == null || targetWall == null || baseReq == null)
                return 0;

            int totalCreated = 0;
            foreach (SynthesizedViewPair pair in viewPairs)
            {
                View v = pair?.TargetView;
                if (v == null || !v.IsValidObject || v.IsTemplate) continue;

                // Skip Reinforcement Plan (rebar mesh views don't receive cast-in AutoDim chains)
                ViewRoleKind role = pair.TemplateInfo?.Role ?? ViewRoleKind.Other;
                if (role == ViewRoleKind.ReinforcementPlan) continue;

                var viewReq = new AutoDimRunRequest
                {
                    Settings = baseReq.Settings,
                    TargetViewId = v.Id.Value,
                    CheckedFamilies = baseReq.CheckedFamilies,
                    SelectedDimTypeId = baseReq.SelectedDimTypeId,
                    OverallDimTypeId = baseReq.OverallDimTypeId,
                    RedDimTypeId = baseReq.RedDimTypeId,
                    SelectedSpotTopId = baseReq.SelectedSpotTopId,
                    SelectedSpotBottomId = baseReq.SelectedSpotBottomId
                };

                AutoDimRunResult r = ExecuteForView(uidoc, v, targetWall, viewReq);
                totalCreated += r.CreatedElementIds.Count;
            }
            return totalCreated;
        }

        /// <summary>
        /// Single-view entry point (used both by Package 2 per-view loop and standalone Auto Dim Pro).
        /// Automatically detects Elevation vs Horizontal Section and Curved vs Skewed/Bent wall.
        /// </summary>
        public static AutoDimRunResult ExecuteForView(
            UIDocument uidoc,
            View activeView,
            Wall targetWall,
            AutoDimRunRequest req)
        {
            var res = new AutoDimRunResult();
            if (uidoc?.Document == null || activeView == null || targetWall == null || req?.Settings == null)
            {
                res.Message = "Missing Revit document, view, wall, or settings.";
                return res;
            }

            Document doc = uidoc.Document;
            bool isCurved = CurvedWallCloneService.IsCurvedWall(targetWall);
            bool isSkewed = !isCurved && SkewedWallCloneService.IsSkewedOrBentWall(targetWall);
            if (!isCurved && !isSkewed)
            {
                res.Message = "Wall is neither Curved nor Skewed/Bent.";
                return res;
            }

            ResolveStyles(doc, req, out DimensionType selDimType, out DimensionType overallDimType, out DimensionType redDimType,
                out DimensionType angularDimType, out Element spotTypeTop, out Element spotTypeBot, out GraphicsStyle invStyle);

            bool isHorizontalSection = Math.Abs(activeView.ViewDirection.Z) > 0.85;

            Transaction ownTx = null;
            SubTransaction subTx = null;
            if (doc.IsModifiable)
            {
                subTx = new SubTransaction(doc);
                subTx.Start();
            }
            else
            {
                ownTx = new Transaction(doc, isCurved ? "Auto Dim Pro (Curved Wall)" : "Auto Dim Pro (Skewed Wall)");
                FailureHandlingOptions fho = ownTx.GetFailureHandlingOptions();
                fho.SetFailuresPreprocessor(new SilentFailuresPreprocessor());
                fho.SetClearAfterRollback(true);
                ownTx.SetFailureHandlingOptions(fho);
                ownTx.Start();
            }

            try
            {
                if (isHorizontalSection)
                {
                    if (isCurved)
                    {
                        RunCurvedHorizontalSectionAutoDim(
                            doc, activeView, targetWall, req, selDimType, overallDimType, angularDimType, invStyle, res);
                    }
                    else
                    {
                        RunSkewedHorizontalSectionAutoDim(
                            doc, activeView, targetWall, req, selDimType, overallDimType, angularDimType, invStyle, res);
                    }
                }
                else
                {
                    RunElevationAutoDim(
                        doc, activeView, targetWall, req, isCurved, isSkewed,
                        selDimType, overallDimType, redDimType, spotTypeTop, spotTypeBot, invStyle, res);
                }

                doc.Regenerate();
                if (subTx != null) subTx.Commit();
                else ownTx?.Commit();
            }
            catch (Exception ex)
            {
                if (subTx != null && subTx.HasStarted()) subTx.RollBack();
                if (ownTx != null && ownTx.GetStatus() == TransactionStatus.Started) ownTx.RollBack();
                res.Success = false;
                res.Message = "Error: " + ex.Message;
                return res;
            }
            finally
            {
                subTx?.Dispose();
                ownTx?.Dispose();
            }

            try { uidoc.RefreshActiveView(); } catch { }

            res.Success = res.CreatedElementIds.Count > 0;
            string kindTag = isCurved ? "Curved" : "Skewed/Bent";
            res.Message = res.CreatedElementIds.Count > 0
                ? $"SUCCESS ({kindTag}): Created {res.CreatedElementIds.Count} dimension/spot elements in '{activeView.Name}'."
                : $"No dimensions created in '{activeView.Name}'.";
            return res;
        }

        // =========================================================================
        // PART 1: ELEVATION AUTO DIM (CURVED PLAN + SKEWED PLAN 1 & PLAN 2)
        // =========================================================================

        private static void RunElevationAutoDim(
            Document doc,
            View view,
            Wall wall,
            AutoDimRunRequest req,
            bool isCurved,
            bool isSkewed,
            DimensionType selDimType,
            DimensionType overallDimType,
            DimensionType redDimType,
            Element spotTypeTop,
            Element spotTypeBot,
            GraphicsStyle invStyle,
            AutoDimRunResult res)
        {
            XYZ vr = view.RightDirection;
            XYZ vu = view.UpDirection;
            XYZ vd = view.ViewDirection;
            double dPlane = view.Origin.DotProduct(vd);
            XYZ Pt(double u, double v) => vr.Multiply(u) + vu.Multiply(v) + vd.Multiply(dPlane);

            Box2DFt w2d = SheetTemplateAnalyzer.ProjectWallOntoView(wall, view);
            if (w2d == null || w2d.Width < 0.2 || w2d.Height < 0.2) return;

            AutoDimSettings cfg = req.Settings;
            double topOffFt = cfg.TopOffsetMm * MmToFeet;
            double botOffFt = cfg.BottomOffsetMm * MmToFeet;
            double leftOffFt = cfg.LeftOffsetMm * MmToFeet;
            double layerSpFt = Math.Max(50.0, cfg.LayerSpacingMm) * MmToFeet;

            // Collect all checked assembly/visible 3D accessories projected onto (vr, vu)
            List<MemberPt2D> members = CollectElevationMembers(doc, view, wall, req.CheckedFamilies, vr, vu);

            // Extract interior vertical fold-crease lines (Skewed/Bent dual-wing panels: 137|418|509, 54|544|487)
            var foldCreasesU = isSkewed ? CollectVerticalFoldCreasesU(wall, view, w2d, vr, vu) : new List<double>();
            // Extract interior horizontal recess elevations (multi-recess: 1850|190|3040|660|340)
            var recessVs = cfg.IncludeRecesses ? CollectInternalHorizontalFaceVs(wall, view, w2d, vu) : new List<double>();

            // Helper: creates a strictly parallel linear dim anchored via invisible snap ticks (0 non-parallel errors!)
            bool CreateTickDim(IEnumerable<double> coords, bool isVert, double linePos, DimensionType dt, double minGapFt = 0.025)
            {
                var clean = CurvedWallShopMath.DeduplicateByCoord(coords, c => c, minGapFt);
                if (clean.Count < 2) return false;
                if (Math.Abs(clean[clean.Count - 1] - clean[0]) < 0.02) return false;

                XYZ tickDir = isVert ? vr : vu;
                XYZ mDir = isVert ? vu : vr;

                using (var st = new SubTransaction(doc))
                {
                    try
                    {
                        st.Start();
                        var ra = new ReferenceArray();
                        var tickIds = new List<long>();
                        foreach (double c in clean)
                        {
                            XYZ p = isVert ? Pt(linePos, c) : Pt(c, linePos);
                            DetailCurve dc = CreateInvisibleTickCurve(doc, view, p, tickDir, invStyle);
                            if (dc != null)
                            {
                                ra.Append(dc.GeometryCurve.Reference);
                                tickIds.Add(dc.Id.Value);
                            }
                        }
                        if (ra.Size < 2) { st.RollBack(); return false; }
                        doc.Regenerate();

                        Line dimLine = isVert
                            ? Line.CreateBound(Pt(linePos, clean[0] - 0.5), Pt(linePos, clean[clean.Count - 1] + 0.5))
                            : Line.CreateBound(Pt(clean[0] - 0.5, linePos), Pt(clean[clean.Count - 1] + 0.5, linePos));
                        Dimension nd = dt != null
                            ? doc.Create.NewDimension(view, dimLine, ra, dt)
                            : doc.Create.NewDimension(view, dimLine, ra);
                        if (nd != null)
                        {
                            doc.Regenerate();
                            if (nd.IsValidObject && doc.GetElement(nd.Id) != null && HasValidDimValues(nd))
                            {
                                st.Commit();
                                res.CreatedElementIds.Add(nd.Id.Value);
                                return true;
                            }
                        }
                        st.RollBack();
                    }
                    catch
                    {
                        if (st.HasStarted()) st.RollBack();
                    }
                }
                return false;
            }

            // Categorize members cleanly
            var voidTubes = members.Where(m => m.Category == AutoDimFamilyCategory.VoidTube).OrderBy(m => m.U).ToList();
            var groutTubes = members.Where(m => m.Category == AutoDimFamilyCategory.GroutTube).OrderBy(m => m.U).ToList();
            var bracings = members.Where(m => m.Category == AutoDimFamilyCategory.BracingFerrule).OrderBy(m => m.U).ToList();
            var ferrules = members.Where(m => m.Category == AutoDimFamilyCategory.StandardFerrule).OrderBy(m => m.V).ToList();
            var faceLifters = members.Where(m => m.IsFaceLifter).OrderBy(m => m.U).ToList();
            var nonFaceLifters = members.Where(m => m.Category == AutoDimFamilyCategory.Lifter && !m.IsFaceLifter).ToList();
            var topLifters = nonFaceLifters.Where(m => (w2d.MaxV - m.V) < 550.0 * MmToFeet).OrderBy(m => m.U).ToList();
            var sideLifters = nonFaceLifters.Where(m => (w2d.MaxV - m.V) >= 550.0 * MmToFeet).OrderBy(m => m.V).ToList();

            // === 1. TOP HORIZONTAL TIERS ===
            double curTopV = w2d.MaxV + topOffFt;

            // 1a. Void Tubes (top chain)
            if (voidTubes.Count > 0)
            {
                var pts = new List<double> { w2d.MinU, w2d.MaxU };
                pts.AddRange(voidTubes.Select(t => t.U));
                if (CreateTickDim(pts, isVert: false, curTopV, selDimType))
                    curTopV += layerSpFt;
            }

            // 1b. Top Lifters
            if (topLifters.Count > 0)
            {
                var pts = new List<double> { w2d.MinU, w2d.MaxU };
                pts.AddRange(topLifters.Select(l => l.U));
                if (CreateTickDim(pts, isVert: false, curTopV, selDimType))
                    curTopV += layerSpFt;
            }

            // 1c. Skewed/Bent Fold-Crease horizontal geometry chain (e.g. 137|418|509 on PLAN 1, 54|544|487 on PLAN 2)
            if (isSkewed && foldCreasesU.Count > 0)
            {
                var pts = new List<double> { w2d.MinU, w2d.MaxU };
                pts.AddRange(foldCreasesU);
                if (CreateTickDim(pts, isVert: false, curTopV, selDimType))
                    curTopV += layerSpFt;
            }

            // 1d. Overall Width
            if (cfg.IncludeOverall)
            {
                CreateTickDim(new[] { w2d.MinU, w2d.MaxU }, isVert: false, curTopV, overallDimType);
            }

            // === 2. BOTTOM HORIZONTAL TIERS (GROUT TUBES) ===
            double curBotV = w2d.MinV - botOffFt;
            if (groutTubes.Count > 0)
            {
                var pts = new List<double> { w2d.MinU, w2d.MaxU };
                pts.AddRange(groutTubes.Select(t => t.U));
                if (CreateTickDim(pts, isVert: false, curBotV, selDimType))
                    curBotV -= layerSpFt;
            }

            // === 3. IN-WALL HORIZONTAL TIERS (BRACING, FERRULES PER ROW, FACE LIFTERS) ===
            if (bracings.Count > 0)
            {
                double avgBrV = bracings.Average(b => b.V);
                var pts = new List<double> { w2d.MinU, w2d.MaxU };
                pts.AddRange(bracings.Select(b => b.U));
                CreateTickDim(pts, isVert: false, avgBrV - 320.0 * MmToFeet, selDimType);
            }

            if (ferrules.Count > 0)
            {
                double bandTolFt = 150.0 * MmToFeet;
                var rows = new List<List<MemberPt2D>>();
                foreach (var f in ferrules)
                {
                    if (rows.Count == 0 || Math.Abs(f.V - rows[rows.Count - 1][0].V) > bandTolFt)
                        rows.Add(new List<MemberPt2D> { f });
                    else
                        rows[rows.Count - 1].Add(f);
                }

                double dimOffFt = rows.Count > 1 ? 260.0 * MmToFeet : 420.0 * MmToFeet;
                foreach (var row in rows)
                {
                    double avgV = row.Average(x => x.V);
                    double dimV = (avgV + dimOffFt < w2d.MaxV - 0.25) ? (avgV + dimOffFt) : (avgV - dimOffFt);
                    var pts = new List<double> { w2d.MinU, w2d.MaxU };
                    pts.AddRange(row.Select(x => x.U));
                    CreateTickDim(pts, isVert: false, dimV, selDimType);
                }
            }

            if (faceLifters.Count > 0)
            {
                double lowFlV = faceLifters.Min(f => f.V);
                var pts = new List<double> { w2d.MinU, w2d.MaxU };
                pts.AddRange(faceLifters.Select(f => f.U));
                CreateTickDim(pts, isVert: false, lowFlV - 300.0 * MmToFeet, selDimType);
            }

            // === 4. LEFT VERTICAL TIERS ===
            double curLeftU = w2d.MinU - leftOffFt;

            // 4a. Grout Tube (exact 700mm sleeve or nominal height) & Void Tube height
            if (groutTubes.Count > 0)
            {
                double gH = EstimateTubeHeightFt(groutTubes[0].Elem, 700.0 / 304.8);
                CreateTickDim(new[] { w2d.MinV, w2d.MinV + gH }, isVert: true, curLeftU, selDimType);
            }
            if (voidTubes.Count > 0)
            {
                double vH = EstimateTubeHeightFt(voidTubes[0].Elem, 600.0 / 304.8);
                CreateTickDim(new[] { w2d.MaxV - vH, w2d.MaxV }, isVert: true, curLeftU, selDimType);
            }
            if (groutTubes.Count > 0 || voidTubes.Count > 0)
                curLeftU -= layerSpFt;

            // 4b. Face Lifter vertical rows (e.g. L2-WP2 / SL3-CP002 887 | 1400 | 893)
            if (faceLifters.Count > 0)
            {
                var pts = new List<double> { w2d.MinV, w2d.MaxV };
                pts.AddRange(faceLifters.Select(f => f.V));
                if (CreateTickDim(pts, isVert: true, curLeftU, selDimType))
                    curLeftU -= layerSpFt;
            }

            // 4c. Left Edge Lifters
            double midU = w2d.CenterU;
            var leftSideL = sideLifters.Where(l => l.U < midU).ToList();
            if (leftSideL.Count > 0)
            {
                var pts = new List<double> { w2d.MinV, w2d.MaxV };
                pts.AddRange(leftSideL.Select(l => l.V));
                if (CreateTickDim(pts, isVert: true, curLeftU, selDimType))
                    curLeftU -= layerSpFt;
            }

            // 4d. Multi-Recess Vertical Chain (e.g. SL3-CP007 1850 | 190 | 3040 | 660 | 340)
            if (recessVs.Count >= 2)
            {
                var merged = SkewedWallShopMath.MergeRecessElevations(w2d.MinV, w2d.MaxV, recessVs, tolFt: 0.02);
                if (merged.Count >= 3 && CreateTickDim(merged, isVert: true, curLeftU, selDimType))
                    curLeftU -= layerSpFt;
            }

            // 4e. Bracing Prop Height
            if (bracings.Count > 0)
            {
                double bV = bracings[0].V;
                if (bV > w2d.MinV + 0.1 && CreateTickDim(new[] { w2d.MinV, bV }, isVert: true, curLeftU, selDimType))
                    curLeftU -= layerSpFt;
            }

            // 4f. Overall Height
            if (cfg.IncludeOverall)
            {
                if (CreateTickDim(new[] { w2d.MinV, w2d.MaxV }, isVert: true, curLeftU, overallDimType))
                    curLeftU -= layerSpFt;
            }

            // === 5. RIGHT VERTICAL TIERS ===
            double curRightU = w2d.MaxU + leftOffFt;

            // 5a. Right Edge Lifters (e.g. SL3-CP007 1712 | 2600 | 1768)
            var rightSideL = sideLifters.Where(l => l.U >= midU).ToList();
            if (rightSideL.Count > 0)
            {
                var pts = new List<double> { w2d.MinV, w2d.MaxV };
                pts.AddRange(rightSideL.Select(l => l.V));
                if (CreateTickDim(pts, isVert: true, curRightU, selDimType))
                    curRightU += layerSpFt;
            }

            // 5b. Curved Wall Horizontal Dummy Joint (Red Dim on Right outer lane)
            if (isCurved && cfg.IncludeDummyJoints)
            {
                var (djLow, djHigh) = FindCurvedDummyJointBandV(wall, view, w2d);
                if (djLow.HasValue && djHigh.HasValue)
                {
                    if (CreateTickDim(new[] { w2d.MinV, djLow.Value, djHigh.Value, w2d.MaxV }, isVert: true, curRightU, redDimType, minGapFt: 0.015))
                        curRightU += layerSpFt;
                }
            }

            // 5c. Outside-Recess Ferrules (e.g. top ZF ferrule 200mm below T.O.P)
            if (ferrules.Count > 0)
            {
                var zfFers = ferrules.Where(f => f.TypeName.IndexOf("ZF", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (zfFers.Count > 0)
                {
                    double zfV = zfFers[0].V;
                    bool nearTop = Math.Abs(w2d.MaxV - zfV) <= Math.Abs(zfV - w2d.MinV);
                    CreateTickDim(nearTop ? new[] { zfV, w2d.MaxV } : new[] { w2d.MinV, zfV }, isVert: true, curRightU, selDimType);
                }
            }

            // === 6. SPOT ELEVATIONS (T.O.P & B.O.P) ===
            if ((cfg.SpotElevTop && spotTypeTop != null) || (cfg.SpotElevBottom && spotTypeBot != null))
            {
                double bendU = curLeftU - layerSpFt;
                double endU = bendU - 0.5 * layerSpFt;
                var horizFaces = CollectHorizontalWallFaceRefs(wall, vu);

                if (cfg.SpotElevTop && spotTypeTop != null)
                {
                    var topFace = horizFaces.OrderByDescending(f => f.v).FirstOrDefault();
                    if (topFace.r != null)
                    {
                        try
                        {
                            XYZ pt = Pt(w2d.MinU, w2d.MaxV);
                            SpotDimension s = doc.Create.NewSpotElevation(view, topFace.r, pt, Pt(bendU, w2d.MaxV), Pt(endU, w2d.MaxV), pt, true);
                            if (s != null) { s.ChangeTypeId(spotTypeTop.Id); res.CreatedElementIds.Add(s.Id.Value); }
                        }
                        catch { }
                    }
                }

                if (cfg.SpotElevBottom && spotTypeBot != null)
                {
                    var botFace = horizFaces.OrderBy(f => f.v).FirstOrDefault();
                    if (botFace.r != null)
                    {
                        try
                        {
                            XYZ pt = Pt(w2d.MinU, w2d.MinV);
                            SpotDimension s = doc.Create.NewSpotElevation(view, botFace.r, pt, Pt(bendU, w2d.MinV), Pt(endU, w2d.MinV), pt, true);
                            if (s != null) { s.ChangeTypeId(spotTypeBot.Id); res.CreatedElementIds.Add(s.Id.Value); }
                        }
                        catch { }
                    }
                }
            }

            // === 7. DIAGONAL DIMENSION (BL -> TR) ===
            if (cfg.IncludeDiagonal)
            {
                XYZ ptBl = Pt(w2d.MinU, w2d.MinV);
                XYZ ptTr = Pt(w2d.MaxU, w2d.MaxV);
                if (ptBl.DistanceTo(ptTr) > 0.1)
                {
                    using (var stDiag = new SubTransaction(doc))
                    {
                        try
                        {
                            stDiag.Start();
                            XYZ diagDir = (ptTr - ptBl).Normalize();
                            XYZ perp = vd.CrossProduct(diagDir).Normalize();
                            DetailCurve dt1 = CreateInvisibleTickCurve(doc, view, ptBl, perp, invStyle);
                            DetailCurve dt2 = CreateInvisibleTickCurve(doc, view, ptTr, perp, invStyle);
                            doc.Regenerate();
                            if (dt1 != null && dt2 != null)
                            {
                                var raD = new ReferenceArray();
                                raD.Append(dt1.GeometryCurve.GetEndPointReference(0));
                                raD.Append(dt2.GeometryCurve.GetEndPointReference(0));
                                Dimension dDiag = doc.Create.NewDimension(view, Line.CreateBound(ptBl, ptTr), raD, selDimType ?? overallDimType);
                                doc.Regenerate();
                                if (dDiag != null && HasValidDimValues(dDiag))
                                {
                                    stDiag.Commit();
                                    res.CreatedElementIds.Add(dDiag.Id.Value);
                                }
                                else stDiag.RollBack();
                            }
                            else stDiag.RollBack();
                        }
                        catch
                        {
                            if (stDiag.HasStarted()) stDiag.RollBack();
                        }
                    }
                }
            }
        }

        // =========================================================================
        // PART 2: CURVED HORIZONTAL SECTION AUTO DIM (SECTION A / SECTION B)
        // =========================================================================

        private static void RunCurvedHorizontalSectionAutoDim(
            Document doc,
            View view,
            Wall wall,
            AutoDimRunRequest req,
            DimensionType linearDimType,
            DimensionType overallDimType,
            DimensionType angularDimType,
            GraphicsStyle invStyle,
            AutoDimRunResult res)
        {
            if (!(wall.Location is LocationCurve lc) || !(lc.Curve is Arc arc)) return;

            XYZ vr = view.RightDirection;
            XYZ vu = view.UpDirection;
            XYZ vd = view.ViewDirection;
            double dPlane = view.Origin.DotProduct(vd);
            XYZ Pt(double u, double v) => vr.Multiply(u) + vu.Multiply(v) + vd.Multiply(dPlane);

            XYZ arcMid = arc.Evaluate(0.5, true);
            CurvedWallArcMetrics m = CurvedWallShopMath.ComputeArcMetrics(
                new Vec3D(arc.Center.X, arc.Center.Y, arc.Center.Z),
                new Vec3D(arcMid.X, arcMid.Y, arcMid.Z),
                arc.Radius,
                wall.Width,
                arc.Length,
                new Vec3D(vr.X, vr.Y, vr.Z),
                new Vec3D(vu.X, vu.Y, vu.Z));
            if (m == null) return;

            double halfSweep = 0.5 * m.SweepAngleRad;
            double outSign = m.ConvexSignV; // points from center through convex apex

            // Collect visible tubes/lifters projected onto mid-arc
            List<MemberPt2D> secFams = CollectSectionMembers(doc, view, vr, vu);
            var tubes = secFams.Where(f => f.Category == AutoDimFamilyCategory.GroutTube || f.Category == AutoDimFamilyCategory.VoidTube).ToList();
            var lifters = secFams.Where(f => f.Category == AutoDimFamilyCategory.Lifter && !f.IsFaceLifter).ToList();

            bool CreateLinearBetweenPts(IEnumerable<(double u, double v)> rawPts, double dirU, double dirV, double lineU, double lineV, DimensionType dt, string prefix = null)
            {
                double len = Math.Sqrt(dirU * dirU + dirV * dirV);
                if (len < 1e-6) return false;
                double du = dirU / len, dv = dirV / len;
                XYZ mDir = (vr.Multiply(du) + vu.Multiply(dv)).Normalize();
                XYZ perp = vd.CrossProduct(mDir).Normalize();

                var clean = CurvedWallShopMath.DeduplicateByCoord(
                    rawPts.Select(p => (p.u, p.v, c: p.u * du + p.v * dv)), x => x.c, 0.02);
                if (clean.Count < 2 || Math.Abs(clean[clean.Count - 1].c - clean[0].c) < 0.02) return false;

                using (var st = new SubTransaction(doc))
                {
                    try
                    {
                        st.Start();
                        var ra = new ReferenceArray();
                        foreach (var pt in clean)
                        {
                            DetailCurve dc = CreateInvisibleTickCurve(doc, view, Pt(pt.u, pt.v), perp, invStyle);
                            if (dc != null) ra.Append(dc.GeometryCurve.Reference);
                        }
                        if (ra.Size < 2) { st.RollBack(); return false; }
                        doc.Regenerate();

                        XYZ anc = Pt(lineU, lineV);
                        Line dl = Line.CreateBound(anc - mDir.Multiply(2.5), anc + mDir.Multiply(2.5));
                        Dimension nd = dt != null
                            ? doc.Create.NewDimension(view, dl, ra, dt)
                            : doc.Create.NewDimension(view, dl, ra);
                        if (nd != null)
                        {
                            doc.Regenerate();
                            if (nd.IsValidObject && doc.GetElement(nd.Id) != null && HasValidDimValues(nd))
                            {
                                if (!string.IsNullOrEmpty(prefix) && nd.NumberOfSegments == 0)
                                {
                                    try { nd.Prefix = prefix; } catch { }
                                }
                                st.Commit();
                                res.CreatedElementIds.Add(nd.Id.Value);
                                return true;
                            }
                        }
                        st.RollBack();
                    }
                    catch { if (st.HasStarted()) st.RollBack(); }
                }
                return false;
            }

            // Helper: concentric AngularDimension (optionally overridden with exact mm ArcLength L = R * theta)
            void CreateConcentricArcDim(List<double> thetas, double arcRadiusFt, bool applyArcLengthOverride)
            {
                if (angularDimType == null || thetas == null || thetas.Count < 2 || arcRadiusFt < 0.1) return;
                var sorted = CurvedWallShopMath.DeduplicateByCoord(thetas, t => t, 0.015);
                if (sorted.Count < 2) return;

                using (var st = new SubTransaction(doc))
                {
                    try
                    {
                        st.Start();
                        var refs = new List<Reference>();
                        foreach (double th in sorted)
                        {
                            var (u0, v0) = CurvedWallShopMath.EvaluatePolarUV(m, Math.Max(0.05, m.InnerRadiusFt * 0.25), th);
                            var (u1, v1) = CurvedWallShopMath.EvaluatePolarUV(m, m.OuterRadiusFt + 0.35, th);
                            DetailCurve radLine = doc.Create.NewDetailCurve(view, Line.CreateBound(Pt(u0, v0), Pt(u1, v1)));
                            if (radLine != null)
                            {
                                if (invStyle != null) { try { radLine.LineStyle = invStyle; } catch { } }
                                refs.Add(radLine.GeometryCurve.Reference);
                            }
                        }
                        if (refs.Count < 2) { st.RollBack(); return; }
                        doc.Regenerate();

                        var (au0, av0) = CurvedWallShopMath.EvaluatePolarUV(m, arcRadiusFt, -0.7 * halfSweep);
                        var (auM, avM) = CurvedWallShopMath.EvaluatePolarUV(m, arcRadiusFt, 0.0);
                        var (au1, av1) = CurvedWallShopMath.EvaluatePolarUV(m, arcRadiusFt, +0.7 * halfSweep);
                        Arc dimArc = Arc.Create(Pt(au0, av0), Pt(au1, av1), Pt(auM, avM));

                        AngularDimension ad = AngularDimension.Create(doc, view, dimArc, refs, angularDimType);
                        if (ad != null)
                        {
                            doc.Regenerate();
                            if (ad.IsValidObject && doc.GetElement(ad.Id) != null)
                            {
                                if (applyArcLengthOverride)
                                {
                                    if (ad.NumberOfSegments == 0 && ad.Value.HasValue)
                                        ad.ValueOverride = CurvedWallShopMath.FormatArcLengthOverrideMm(m.OuterRadiusFt, ad.Value.Value);
                                    else
                                    {
                                        for (int i = 0; i < ad.NumberOfSegments; i++)
                                        {
                                            DimensionSegment seg = ad.Segments.get_Item(i);
                                            if (seg != null && seg.Value.HasValue)
                                                seg.ValueOverride = CurvedWallShopMath.FormatArcLengthOverrideMm(m.OuterRadiusFt, seg.Value.Value);
                                        }
                                    }
                                }
                                st.Commit();
                                res.CreatedElementIds.Add(ad.Id.Value);
                                return;
                            }
                        }
                        st.RollBack();
                    }
                    catch { if (st.HasStarted()) st.RollBack(); }
                }
            }

            // 1. Overall Sweep Angle (e.g. 90 deg)
            CreateConcentricArcDim(new List<double> { -halfSweep, +halfSweep }, Math.Max(0.4, m.InnerRadiusFt * 0.45), applyArcLengthOverride: false);

            // 2. Inner & Outer Radii (R 1775 & R 1925) along slightly offset radial lines
            var (inU, inV) = CurvedWallShopMath.EvaluatePolarUV(m, m.InnerRadiusFt, -0.25 * halfSweep);
            CreateLinearBetweenPts(new[] { (m.CenterU, m.CenterV), (inU, inV) },
                inU - m.CenterU, inV - m.CenterV, 0.5 * (m.CenterU + inU), 0.5 * (m.CenterV + inV), linearDimType, prefix: "R ");

            var (outU, outV) = CurvedWallShopMath.EvaluatePolarUV(m, m.OuterRadiusFt, +0.25 * halfSweep);
            CreateLinearBetweenPts(new[] { (m.CenterU, m.CenterV), (outU, outV) },
                outU - m.CenterU, outV - m.CenterV, 0.5 * (m.CenterU + outU), 0.5 * (m.CenterV + outV), linearDimType, prefix: "R ");

            // 3. Outer ArcLength Chain (Tubes/Lifters) & Outer ArcLength Overall
            double arcTierR = m.OuterRadiusFt + 0.55;
            var arcItems = tubes.Count > 0 ? tubes : lifters;
            if (arcItems.Count > 0)
            {
                var ths = new List<double> { -halfSweep, +halfSweep };
                foreach (var it in arcItems)
                    ths.Add(CurvedWallShopMath.ComputeThetaFromMid(m, it.U, it.V));
                CreateConcentricArcDim(ths, arcTierR, applyArcLengthOverride: true);
                arcTierR += 0.45;
            }
            CreateConcentricArcDim(new List<double> { -halfSweep, +halfSweep }, arcTierR, applyArcLengthOverride: true);

            // 4. Projected Top Horizontal Width & Tubes/Lifters
            double topY = m.MaxV + 0.42;
            if (arcItems.Count > 0)
            {
                var pts = new List<(double, double)> { (m.MinU, m.OuterEndV), (m.MaxU, m.OuterEndV) };
                pts.AddRange(arcItems.Select(x => (x.U, x.V)));
                if (CreateLinearBetweenPts(pts, 1, 0, m.CenterU, topY, linearDimType))
                    topY += 0.40;
            }
            CreateLinearBetweenPts(new[] { (m.MinU, m.MaxV), (m.MaxU, m.MaxV) }, 1, 0, m.CenterU, topY, overallDimType ?? linearDimType);

            // 5. Left Overall Depth & Right Wall Thickness (150)
            CreateLinearBetweenPts(new[] { (m.MinU, m.MinV), (m.MinU, m.MaxV) }, 0, 1, m.MinU - 0.55, 0.5 * (m.MinV + m.MaxV), linearDimType);
            CreateLinearBetweenPts(
                new[] { (m.CenterU, m.InnerApexV), (m.CenterU, m.OuterApexV) },
                0, outSign, m.MaxU + 0.55, 0.5 * (m.InnerApexV + m.OuterApexV), linearDimType);
        }

        // =========================================================================
        // PART 3: SKEWED / BENT HORIZONTAL SECTION AUTO DIM (SECTION A / SECTION B)
        // =========================================================================

        private static void RunSkewedHorizontalSectionAutoDim(
            Document doc,
            View view,
            Wall wall,
            AutoDimRunRequest req,
            DimensionType linearDimType,
            DimensionType overallDimType,
            DimensionType angularDimType,
            GraphicsStyle invStyle,
            AutoDimRunResult res)
        {
            XYZ vr = view.RightDirection;
            XYZ vu = view.UpDirection;
            XYZ vd = view.ViewDirection;
            double dPlane = view.Origin.DotProduct(vd);
            XYZ Pt(double u, double v) => vr.Multiply(u) + vu.Multiply(v) + vd.Multiply(dPlane);

            var edgePts = CollectVerticalWallEdgePtsUV(wall, view, vr, vu);
            SkewedSectionGeometry g = SkewedWallShopMath.ComputeSectionGeometry(edgePts);
            if (g == null) return;

            bool isBottomSectionA = vd.Z < 0.0;
            List<MemberPt2D> secFams = CollectSectionMembers(doc, view, vr, vu);

            bool IsOnWing1(MemberPt2D f)
            {
                bool nearV = Math.Abs(f.V - (g.MinV + 0.5 * g.WallThicknessFt)) < g.WallThicknessFt * 0.85;
                bool inU = g.BevelOnLeft ? f.U >= g.InnerFoldU - 0.15 : f.U <= g.InnerFoldU + 0.15;
                return nearV && inU;
            }

            var groutTubes = secFams.Where(f => f.Category == AutoDimFamilyCategory.GroutTube).ToList();
            var voidTubes = secFams.Where(f => f.Category == AutoDimFamilyCategory.VoidTube).ToList();
            var lifters = secFams.Where(f => f.Category == AutoDimFamilyCategory.Lifter && !f.IsFaceLifter).ToList();

            var activeTubes = isBottomSectionA ? groutTubes : voidTubes;
            var wing1Tubes = activeTubes.Where(IsOnWing1).OrderBy(f => f.U).ToList();
            var wing2Tubes = activeTubes.Where(f => !IsOnWing1(f)).ToList();
            var wing1Lifters = lifters.Where(IsOnWing1).OrderBy(f => f.U).ToList();
            var wing2Lifters = lifters.Where(f => !IsOnWing1(f)).ToList();

            bool CreateAxisDim(IEnumerable<(double u, double v)> rawAnchors, double dirU, double dirV, double lineU, double lineV, DimensionType dt)
            {
                double len = Math.Sqrt(dirU * dirU + dirV * dirV);
                if (len < 1e-6) return false;
                double du = dirU / len, dv = dirV / len;
                XYZ mDir = (vr.Multiply(du) + vu.Multiply(dv)).Normalize();
                XYZ perp = vd.CrossProduct(mDir).Normalize();

                var clean = CurvedWallShopMath.DeduplicateByCoord(
                    rawAnchors.Select(p => (p.u, p.v, c: p.u * du + p.v * dv)), x => x.c, 0.015);
                if (clean.Count < 2 || Math.Abs(clean[clean.Count - 1].c - clean[0].c) < 0.02) return false;

                using (var st = new SubTransaction(doc))
                {
                    try
                    {
                        st.Start();
                        var ra = new ReferenceArray();
                        foreach (var pt in clean)
                        {
                            DetailCurve dc = CreateInvisibleTickCurve(doc, view, Pt(pt.u, pt.v), perp, invStyle);
                            if (dc != null) ra.Append(dc.GeometryCurve.Reference);
                        }
                        if (ra.Size < 2) { st.RollBack(); return false; }
                        doc.Regenerate();

                        XYZ anc = Pt(lineU, lineV);
                        Line dl = Line.CreateBound(anc - mDir.Multiply(2.5), anc + mDir.Multiply(2.5));
                        Dimension nd = dt != null
                            ? doc.Create.NewDimension(view, dl, ra, dt)
                            : doc.Create.NewDimension(view, dl, ra);
                        if (nd != null)
                        {
                            doc.Regenerate();
                            if (nd.IsValidObject && doc.GetElement(nd.Id) != null && HasValidDimValues(nd))
                            {
                                st.Commit();
                                res.CreatedElementIds.Add(nd.Id.Value);
                                return true;
                            }
                        }
                        st.RollBack();
                    }
                    catch { if (st.HasStarted()) st.RollBack(); }
                }
                return false;
            }

            // 1. Top Horizontal Tiers
            double topY = g.MaxV + 0.34;
            if (wing1Tubes.Count > 0)
            {
                var pts = new List<(double, double)>
                {
                    (g.MinU, g.BevelOnLeft ? g.BevelOuterV : g.Wing1InnerV),
                    (g.InnerFoldU, g.Wing1InnerV),
                    (g.MaxU, g.BevelOnLeft ? g.Wing1InnerV : g.BevelOuterV)
                };
                pts.AddRange(wing1Tubes.Select(t => (t.U, t.V)));
                if (CreateAxisDim(pts, 1, 0, g.InnerFoldU, topY, linearDimType)) topY += 0.38;
            }
            if (CreateAxisDim(
                new[] { (g.MinU, g.MaxV), (g.BevelTopU, g.MaxV), (g.InnerFoldU, g.Wing1InnerV), (g.MaxU, g.MaxV) },
                1, 0, g.InnerFoldU, topY, linearDimType)) topY += 0.38;
            CreateAxisDim(new[] { (g.MinU, g.MaxV), (g.MaxU, g.MaxV) }, 1, 0, g.InnerFoldU, topY, overallDimType ?? linearDimType);

            // 2. Bottom Horizontal Tiers
            double botY = g.MinV - 0.36;
            if (!isBottomSectionA && lifters.Count >= 2)
            {
                var pts = new List<(double, double)> { (g.MinU, g.MinV), (g.MaxU, g.MinV) };
                pts.AddRange(lifters.Select(l => (l.U, l.V)));
                if (CreateAxisDim(pts, 1, 0, g.OuterFoldU, botY, linearDimType)) botY -= 0.38;
            }
            CreateAxisDim(new[] { (g.MinU, g.MinV), (g.OuterFoldU, g.MinV), (g.MaxU, g.MinV) }, 1, 0, g.OuterFoldU, botY, linearDimType);

            // 3. Straight-End Side Vertical Tiers
            double sSign = g.BevelOnLeft ? 1.0 : -1.0;
            double sU = g.StraightEndU + sSign * 0.28;
            MemberPt2D w1Item = wing1Tubes.FirstOrDefault() ?? (isBottomSectionA ? null : wing1Lifters.FirstOrDefault());
            if (w1Item != null && w1Item.V > g.MinV + 0.05 && w1Item.V < g.Wing1InnerV - 0.05)
            {
                if (CreateAxisDim(new[] { (g.StraightEndU, g.MinV), (w1Item.U, w1Item.V), (g.StraightEndU, g.Wing1InnerV) }, 0, 1, sU, g.MinV + 0.5 * g.WallThicknessFt, linearDimType))
                    sU += sSign * 0.44;
            }
            CreateAxisDim(new[] { (g.StraightEndU, g.MinV), (g.StraightEndU, g.Wing1InnerV), (g.BevelTopU, g.MaxV) }, 0, 1, sU, 0.5 * (g.MinV + g.MaxV), linearDimType);

            // 4. Bevel-End Side Vertical Tiers
            double bSign = g.BevelOnLeft ? -1.0 : 1.0;
            double bU = g.BevelOuterU + bSign * 0.30;
            if (!isBottomSectionA && wing2Lifters.Count > 0)
            {
                var lf = wing2Lifters[0];
                if (lf.V > g.MinV + 0.08 && lf.V < g.BevelOuterV - 0.08)
                {
                    if (CreateAxisDim(new[] { (g.OuterFoldU, g.MinV), (lf.U, lf.V), (g.BevelOuterU, g.BevelOuterV) }, 0, 1, bU, 0.5 * (g.MinV + g.BevelOuterV), linearDimType))
                        bU += bSign * 0.44;
                }
            }
            CreateAxisDim(new[] { (g.OuterFoldU, g.MinV), (g.BevelOuterU, g.BevelOuterV), (g.BevelTopU, g.MaxV) }, 0, 1, bU, 0.5 * (g.MinV + g.MaxV), linearDimType);

            // 5. Oblique Wing-2 Length Tiers
            double w2MidU = 0.5 * (g.InnerFoldU + g.BevelTopU);
            double w2MidV = 0.5 * (g.Wing1InnerV + g.MaxV);
            double oblOff = 0.28;
            if (wing2Tubes.Count > 0)
            {
                var pts = new List<(double, double)> { (g.InnerFoldU, g.Wing1InnerV), (g.BevelOuterU, g.BevelOuterV) };
                pts.AddRange(wing2Tubes.Select(t => (t.U, t.V)));
                if (CreateAxisDim(pts, g.Wing2TanU, g.Wing2TanV, w2MidU + g.Wing2NormU * oblOff, w2MidV + g.Wing2NormV * oblOff, linearDimType))
                    oblOff += 0.38;
            }
            CreateAxisDim(
                new[] { (g.InnerFoldU, g.Wing1InnerV), (g.BevelTopU, g.MaxV), (g.BevelOuterU, g.BevelOuterV) },
                g.Wing2TanU, g.Wing2TanV, w2MidU + g.Wing2NormU * oblOff, w2MidV + g.Wing2NormV * oblOff, linearDimType);

            // 6. Oblique Wing-2 Thickness Tiers
            double w2InnerC = g.InnerFoldU * g.Wing2NormU + g.Wing1InnerV * g.Wing2NormV;
            double w2OuterU = g.InnerFoldU - g.Wing2NormU * g.WallThicknessFt;
            double w2OuterV = g.Wing1InnerV - g.Wing2NormV * g.WallThicknessFt;
            double thickStep = 0.28;
            MemberPt2D w2Item = wing2Tubes.FirstOrDefault() ?? wing2Lifters.FirstOrDefault();
            if (w2Item != null)
            {
                double distFromInner = w2InnerC - (w2Item.U * g.Wing2NormU + w2Item.V * g.Wing2NormV);
                if (distFromInner > 0.05 && distFromInner < g.WallThicknessFt - 0.05)
                {
                    if (CreateAxisDim(
                        new[] { (g.InnerFoldU, g.Wing1InnerV), (w2Item.U, w2Item.V), (w2OuterU, w2OuterV) },
                        g.Wing2NormU, g.Wing2NormV, g.BevelTopU + g.Wing2TanU * thickStep, g.MaxV + g.Wing2TanV * thickStep, linearDimType))
                        thickStep += 0.44;
                }
            }
            CreateAxisDim(
                new[] { (g.InnerFoldU, g.Wing1InnerV), (w2OuterU, w2OuterV) },
                g.Wing2NormU, g.Wing2NormV, g.BevelTopU + g.Wing2TanU * thickStep, g.MaxV + g.Wing2TanV * thickStep, linearDimType);

            // 7. Inner Bend Angular Dimension (e.g. 140 deg) between Wing 1 inner face & Wing 2 inner face
            if (angularDimType != null)
                TryCreateBendAngularDim(doc, view, wall, g, vr, vu, vd, dPlane, angularDimType, res);
        }

        private static void TryCreateBendAngularDim(
            Document doc,
            View view,
            Wall wall,
            SkewedSectionGeometry g,
            XYZ vr, XYZ vu, XYZ vd, double dPlane,
            DimensionType angularDimType,
            AutoDimRunResult res)
        {
            var faces = new List<(Reference r, double nu, double nv, double area)>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = true, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (!(obj is Solid s) || s.Volume <= 1e-6) continue;
                        foreach (Face f in s.Faces)
                        {
                            if (f is PlanarFace pf && pf.Reference != null && Math.Abs(pf.FaceNormal.Z) < 0.12 && pf.Area > 1e-2)
                                faces.Add((pf.Reference, pf.FaceNormal.DotProduct(vr), pf.FaceNormal.DotProduct(vu), pf.Area));
                        }
                    }
                }
            }
            catch { }

            // Inner Wing 1 face has normal ≈ (0, +1); Inner Wing 2 face has normal ≈ (Wing2NormU, Wing2NormV)
            var fW1 = faces.Where(f => f.nv > 0.95).OrderByDescending(f => f.area).FirstOrDefault();
            var fW2 = faces.Where(f => (f.nu * g.Wing2NormU + f.nv * g.Wing2NormV) > 0.92).OrderByDescending(f => f.area).FirstOrDefault();
            if (fW1.r == null || fW2.r == null) return;

            double angMid = Math.Atan2(1.0 + g.Wing2NormV, g.Wing2NormU);
            XYZ center = vr.Multiply(g.InnerFoldU) + vu.Multiply(g.Wing1InnerV) + vd.Multiply(dPlane);
            using (var st = new SubTransaction(doc))
            {
                try
                {
                    st.Start();
                    Arc arc = Arc.Create(center, 0.24, angMid - 0.08, angMid + 0.08, vr, vu);
                    AngularDimension ad = AngularDimension.Create(doc, view, arc, new List<Reference> { fW1.r, fW2.r }, angularDimType);
                    if (ad != null)
                    {
                        doc.Regenerate();
                        if (ad.IsValidObject && doc.GetElement(ad.Id) != null)
                        {
                            st.Commit();
                            res.CreatedElementIds.Add(ad.Id.Value);
                            return;
                        }
                    }
                    st.RollBack();
                }
                catch { if (st.HasStarted()) st.RollBack(); }
            }
        }

        // =========================================================================
        // SHARED GEOMETRY & MEMBER HELPERS
        // =========================================================================

        private static List<MemberPt2D> CollectElevationMembers(
            Document doc,
            View view,
            Wall wall,
            HashSet<string> checkedFamilies,
            XYZ vr, XYZ vu)
        {
            var result = new List<MemberPt2D>();
            var rawElems = new List<FamilyInstance>();

            if (view.AssociatedAssemblyInstanceId != ElementId.InvalidElementId &&
                doc.GetElement(view.AssociatedAssemblyInstanceId) is AssemblyInstance asm)
            {
                foreach (ElementId mid in asm.GetMemberIds())
                {
                    if (doc.GetElement(mid) is FamilyInstance fi && fi.OwnerViewId == ElementId.InvalidElementId)
                        rawElems.Add(fi);
                }
            }
            else
            {
                foreach (FamilyInstance fi in new FilteredElementCollector(doc, view.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                {
                    if (fi.OwnerViewId == ElementId.InvalidElementId)
                        rawElems.Add(fi);
                }
            }

            foreach (FamilyInstance fi in rawElems)
            {
                string fname = fi.Symbol?.FamilyName ?? string.Empty;
                if (AutoDimLayoutEngine.IsExcludedVoidFamily(fname)) continue;
                if (checkedFamilies != null && !checkedFamilies.Contains(fname)) continue;

                XYZ pt = GetAccurateFamilyCenter3D(fi);
                if (pt == null) continue;

                string tname = AutoDimReferenceResolver.GetSymbolName(fi.Symbol);
                AutoDimFamilyCategory cat = AutoDimLayoutEngine.ClassifyFamily(fname);
                bool isFace = fname.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 &&
                              fname.IndexOf("lifter", StringComparison.OrdinalIgnoreCase) >= 0;

                result.Add(new MemberPt2D
                {
                    Elem = fi,
                    FamilyName = fname,
                    TypeName = tname,
                    Category = cat,
                    IsFaceLifter = isFace,
                    U = pt.DotProduct(vr),
                    V = pt.DotProduct(vu),
                    RawZ = pt.Z
                });
            }

            return result;
        }

        private static List<MemberPt2D> CollectSectionMembers(Document doc, View view, XYZ vr, XYZ vu)
        {
            var result = new List<MemberPt2D>();
            foreach (FamilyInstance fi in new FilteredElementCollector(doc, view.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if (fi.OwnerViewId != ElementId.InvalidElementId) continue;
                string fname = fi.Symbol?.FamilyName ?? string.Empty;
                if (AutoDimLayoutEngine.IsExcludedVoidFamily(fname)) continue;

                XYZ pt = GetAccurateFamilyCenter3D(fi);
                if (pt == null) continue;

                result.Add(new MemberPt2D
                {
                    Elem = fi,
                    FamilyName = fname,
                    TypeName = AutoDimReferenceResolver.GetSymbolName(fi.Symbol),
                    Category = AutoDimLayoutEngine.ClassifyFamily(fname),
                    IsFaceLifter = fname.IndexOf("face", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                   fname.IndexOf("lifter", StringComparison.OrdinalIgnoreCase) >= 0,
                    U = pt.DotProduct(vr),
                    V = pt.DotProduct(vu),
                    RawZ = pt.Z
                });
            }
            return result;
        }

        private static XYZ GetAccurateFamilyCenter3D(FamilyInstance fi)
        {
            if (fi == null) return null;
            string famLow = (fi.Symbol?.FamilyName ?? string.Empty).ToLowerInvariant();
            if ((famLow.Contains("grout tube") || famLow.Contains("void tube") || famLow.Contains("lifter")) &&
                !famLow.Contains("face") &&
                fi.Location is LocationPoint lpFace && lpFace.Point != null)
            {
                try
                {
                    Transform tr = fi.GetTransform();
                    double xDimFt = 0.0;
                    foreach (Parameter p in fi.Parameters)
                    {
                        if (p.StorageType != StorageType.Double || !p.HasValue) continue;
                        string pn = (p.Definition?.Name ?? string.Empty).Trim().ToLowerInvariant();
                        if (pn == "x dimension" || pn == "x dimenstion" || pn == "x_dimension" || pn == "x dim")
                        {
                            double val = p.AsDouble();
                            if (val > 0.05 && val < 2.0) { xDimFt = val; break; }
                        }
                    }
                    if (xDimFt > 0.05 && tr?.BasisZ != null && tr.BasisZ.GetLength() > 0.5)
                    {
                        XYZ n = tr.BasisZ.Normalize();
                        BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                        if (bb != null)
                        {
                            double sign = ((bb.Min + bb.Max) * 0.5 - lpFace.Point).DotProduct(n) >= 0.0 ? 1.0 : -1.0;
                            return lpFace.Point + n.Multiply(sign * xDimFt);
                        }
                        return lpFace.Point - n.Multiply(xDimFt);
                    }
                }
                catch { }
            }
            if (fi.Location is LocationPoint lp && lp.Point != null) return lp.Point;
            BoundingBoxXYZ bbFb = fi.get_BoundingBox(null);
            return bbFb != null ? (bbFb.Min + bbFb.Max) * 0.5 : null;
        }

        private static List<double> CollectVerticalFoldCreasesU(Wall wall, View view, Box2DFt w2d, XYZ vr, XYZ vu)
        {
            var raw = new List<double>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = false, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (!(obj is Solid s) || s.Volume <= 1e-6) continue;
                        foreach (Edge e in s.Edges)
                        {
                            if (!(e.AsCurve() is Line ln) || Math.Abs(ln.Direction.Normalize().DotProduct(vu)) < 0.95) continue;
                            if (ln.Length < 0.35 * w2d.Height) continue;
                            double u = ln.GetEndPoint(0).DotProduct(vr);
                            if (u > w2d.MinU + 0.08 && u < w2d.MaxU - 0.08)
                                raw.Add(u);
                        }
                    }
                }
            }
            catch { }
            return CurvedWallShopMath.DeduplicateByCoord(raw, x => x, tolFt: 0.05);
        }

        private static List<double> CollectInternalHorizontalFaceVs(Wall wall, View view, Box2DFt w2d, XYZ vu)
        {
            var raw = new List<double>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = false, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (!(obj is Solid s) || s.Volume <= 1e-6) continue;
                        foreach (Face f in s.Faces)
                        {
                            if (f is PlanarFace pf && Math.Abs(pf.FaceNormal.DotProduct(vu)) >= 0.98)
                            {
                                double v = pf.Origin.DotProduct(vu);
                                if (v > w2d.MinV + 0.05 && v < w2d.MaxV - 0.05)
                                    raw.Add(v);
                            }
                        }
                    }
                }
            }
            catch { }
            return CurvedWallShopMath.DeduplicateByCoord(raw, x => x, tolFt: 0.03);
        }

        private static List<(Reference r, double v)> CollectHorizontalWallFaceRefs(Wall wall, XYZ vu)
        {
            var list = new List<(Reference r, double v)>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = true, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (!(obj is Solid s) || s.Volume <= 1e-6) continue;
                        foreach (Face f in s.Faces)
                        {
                            if (f is PlanarFace pf && pf.Reference != null && Math.Abs(pf.FaceNormal.DotProduct(vu)) >= 0.98)
                                list.Add((pf.Reference, pf.Origin.DotProduct(vu)));
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        private static List<(double u, double v)> CollectVerticalWallEdgePtsUV(Wall wall, View view, XYZ vr, XYZ vu)
        {
            var pts = new List<(double u, double v)>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = false, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (!(obj is Solid s) || s.Volume <= 1e-6) continue;
                        foreach (Edge e in s.Edges)
                        {
                            if (!(e.AsCurve() is Line ln) || Math.Abs(ln.Direction.Normalize().Z) < 0.95) continue;
                            XYZ mid = ln.IsBound ? ln.Evaluate(0.5, true) : ln.Origin;
                            pts.Add((mid.DotProduct(vr), mid.DotProduct(vu)));
                        }
                    }
                }
            }
            catch { }
            return pts;
        }

        private static (double? lowV, double? highV) FindCurvedDummyJointBandV(Wall wall, View view, Box2DFt w2d)
        {
            XYZ vu = view.UpDirection;
            var zVals = new List<double>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { View = view, ComputeReferences = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (!(obj is Solid s) || s.Volume <= 1e-6) continue;
                        foreach (Edge e in s.Edges)
                        {
                            Curve c = e.AsCurve();
                            if (c == null) continue;
                            double v0 = c.GetEndPoint(0).DotProduct(vu);
                            double v1 = c.GetEndPoint(1).DotProduct(vu);
                            if (Math.Abs(v0 - v1) < 0.005)
                            {
                                double vm = 0.5 * (v0 + v1);
                                if (vm > w2d.MinV + 0.3 && vm < w2d.MaxV - 0.3)
                                    zVals.Add(vm);
                            }
                        }
                    }
                }
            }
            catch { }

            var distinct = CurvedWallShopMath.DeduplicateByCoord(zVals, v => v, 0.015);
            for (int i = 0; i + 1 < distinct.Count; i++)
            {
                double gapMm = (distinct[i + 1] - distinct[i]) * 304.8;
                if (gapMm >= 20.0 && gapMm <= 80.0)
                    return (distinct[i], distinct[i + 1]);
            }
            return (null, null);
        }

        private static double EstimateTubeHeightFt(FamilyInstance tube, double fallbackFt)
        {
            if (tube == null) return fallbackFt;
            string combined = $"{tube.Symbol?.FamilyName ?? string.Empty} {AutoDimReferenceResolver.GetSymbolName(tube.Symbol)}";
            var m = System.Text.RegularExpressions.Regex.Match(combined, @"(\d{3,4})\s*L\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success && double.TryParse(m.Groups[1].Value, out double mm) && mm >= 300.0 && mm <= 1800.0)
                return mm / 304.8;
            return fallbackFt;
        }

        private static void ResolveStyles(
            Document doc,
            AutoDimRunRequest req,
            out DimensionType selDimType,
            out DimensionType overallDimType,
            out DimensionType redDimType,
            out DimensionType angularDimType,
            out Element spotTypeTop,
            out Element spotTypeBot,
            out GraphicsStyle invStyle)
        {
            var allDimTypes = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().ToList();
            var linearTypes = allDimTypes.Where(dt => dt.StyleType == DimensionStyleType.Linear).ToList();

            selDimType = req.SelectedDimTypeId.HasValue
                ? doc.GetElement(new ElementId(req.SelectedDimTypeId.Value)) as DimensionType
                : null;
            selDimType = selDimType ?? linearTypes.FirstOrDefault();

            overallDimType = req.OverallDimTypeId.HasValue
                ? doc.GetElement(new ElementId(req.OverallDimTypeId.Value)) as DimensionType
                : null;
            overallDimType = overallDimType ?? selDimType;

            redDimType = req.RedDimTypeId.HasValue
                ? doc.GetElement(new ElementId(req.RedDimTypeId.Value)) as DimensionType
                : null;
            redDimType = redDimType
                ?? linearTypes.FirstOrDefault(dt => AutoDimReferenceResolver.GetSymbolName(dt).IndexOf("RED", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? selDimType;

            angularDimType = allDimTypes
                .Where(dt => dt.StyleType == DimensionStyleType.Angular)
                .OrderByDescending(dt => AutoDimReferenceResolver.GetSymbolName(dt).IndexOf("ARIAL NARROW", StringComparison.OrdinalIgnoreCase) >= 0)
                .FirstOrDefault();

            spotTypeTop = req.SelectedSpotTopId.HasValue ? doc.GetElement(new ElementId(req.SelectedSpotTopId.Value)) : null;
            spotTypeBot = req.SelectedSpotBottomId.HasValue ? doc.GetElement(new ElementId(req.SelectedSpotBottomId.Value)) : null;

            invStyle = null;
            try
            {
                Category cat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                if (cat != null)
                {
                    foreach (Category sub in cat.SubCategories)
                    {
                        if (sub.Name.IndexOf("invisible", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            invStyle = sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        private static DetailCurve CreateInvisibleTickCurve(Document doc, View view, XYZ pt, XYZ tickDir, GraphicsStyle invStyle)
        {
            try
            {
                XYZ d = tickDir.Normalize();
                DetailCurve dc = doc.Create.NewDetailCurve(
                    view,
                    Line.CreateBound(pt - d.Multiply(TinyTickHalfLenFt), pt + d.Multiply(TinyTickHalfLenFt)));
                if (dc != null && invStyle != null)
                {
                    try { dc.LineStyle = invStyle; } catch { }
                }
                return dc;
            }
            catch { return null; }
        }

        private static bool HasValidDimValues(Dimension d)
        {
            if (d == null || !d.IsValidObject) return false;
            try
            {
                if (d.NumberOfSegments > 0)
                {
                    for (int i = 0; i < d.NumberOfSegments; i++)
                    {
                        double? sv = d.Segments.get_Item(i)?.Value;
                        if (!sv.HasValue || sv.Value < 1e-4) return false;
                    }
                    return true;
                }
                return d.Value.HasValue && d.Value.Value >= 1e-4;
            }
            catch { return false; }
        }
    }
}
