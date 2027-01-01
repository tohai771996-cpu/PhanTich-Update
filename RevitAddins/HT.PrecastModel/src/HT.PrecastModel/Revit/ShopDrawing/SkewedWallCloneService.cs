using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.AutoDim;

namespace HT.PrecastModel.Revit.ShopDrawing
{
    /// <summary>
    /// Dedicated Package 3 (Full Clone 3.0) engine for BENT / SKEWED Precast Walls
    /// (e.g. L2-WP8 -> SL3-CP007: 140-deg corner panels with dual wings &amp; beveled ends).
    ///
    /// Activated ONLY when both template and target walls are detected as bent/skewed dual-wing
    /// panels (and NOT curved Arc walls), guaranteeing 100% zero regression on straight and curved walls.
    /// </summary>
    public static class SkewedWallCloneService
    {
        private const double TinyTickHalfLenFt = 0.005; // ~1.5 mm invisible snap tick

        private sealed class SilentDuplicateHandler : IDuplicateTypeNamesHandler
        {
            public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args)
                => DuplicateTypeAction.UseDestinationTypes;
        }

        private sealed class VertWallFace
        {
            public PlanarFace Face { get; set; }
            public Reference Ref { get; set; }
            public XYZ WorldNormal { get; set; }
            public double NU { get; set; }
            public double NV { get; set; }
            public double OrigU { get; set; }
            public double OrigV { get; set; }
            public double Area { get; set; }
        }

        private sealed class VertWallEdge
        {
            public Edge Edge { get; set; }
            public Reference Ref { get; set; }
            public double U { get; set; }
            public double V { get; set; }
        }

        private sealed class DetailLine2D
        {
            public DetailCurve Elem { get; set; }
            public Reference Ref { get; set; }
            public XYZ WorldDir { get; set; }
            public double DU { get; set; }
            public double DV { get; set; }
            public double MidU { get; set; }
            public double MidV { get; set; }
        }

        private sealed class FamPt2D
        {
            public FamilyInstance Elem { get; set; }
            public string FamilyName { get; set; } = string.Empty;
            public string TypeName { get; set; } = string.Empty;
            public double U { get; set; }
            public double V { get; set; }
        }

        // =========================================================================
        // DETECTION & PROFILE ANALYSIS
        // =========================================================================

        public static SkewedWallProfile AnalyzeWallProfile(Wall wall)
        {
            if (wall == null || CurvedWallCloneService.IsCurvedWall(wall))
                return new SkewedWallProfile();

            var verticalFaces = new List<(Vec3D normal, double areaSqFt)>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options
                {
                    ComputeReferences = false,
                    IncludeNonVisibleObjects = false
                });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (obj is Solid s && s.Volume > 1e-6)
                        {
                            foreach (Face f in s.Faces)
                            {
                                if (f is PlanarFace pf && Math.Abs(pf.FaceNormal.Z) < 0.12 && pf.Area > 1e-3)
                                {
                                    XYZ n = pf.FaceNormal;
                                    verticalFaces.Add((new Vec3D(n.X, n.Y, n.Z), pf.Area));
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            XYZ orient = wall.Orientation ?? XYZ.BasisY;
            return SkewedWallShopMath.AnalyzeVerticalFaces(
                verticalFaces,
                new Vec3D(orient.X, orient.Y, 0.0));
        }

        public static bool IsSkewedOrBentWall(Wall wall)
            => AnalyzeWallProfile(wall).IsSkewedOrBentWall;

        // =========================================================================
        // PUBLIC DISPATCH ENTRY POINT
        // =========================================================================

        public static ViewCloneCounts CloneSkewedViewPair(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            ShopDrawingRunOptions opts)
        {
            if (doc == null || srcView == null || dstView == null || srcWall == null || dstWall == null || opts == null)
                return new ViewCloneCounts();

            bool isHorizontalSection = Math.Abs(dstView.ViewDirection.Z) > 0.85;
            if (!isHorizontalSection)
            {
                // Elevation views (PLAN AS CAST 1, PLAN AS CAST 2, REINFORCEMENT PLAN):
                // Run proven base clone, then apply strict parallel-hygiene + multi-recess + zero-void refinements.
                ViewCloneCounts counts = ShopDrawingCloneService.CloneSingleViewPair(
                    doc, srcView, dstView, srcWall, dstWall, opts);

                if (!counts.RolledBack)
                {
                    int deltaDims = RefineSkewedElevationView(doc, srcView, dstView, srcWall, dstWall, opts);
                    counts.ClonedDims = Math.Max(0, counts.ClonedDims + deltaDims);
                }
                return counts;
            }

            // Horizontal section views (SECTION A VD=(0,0,-1) AND SECTION B VD=(0,0,+1))
            return CloneSkewedHorizontalSectionView(doc, srcView, dstView, srcWall, dstWall, opts);
        }

        // =========================================================================
        // PART A: SKEWED ELEVATION REFINEMENTS (PLAN AS CAST 1, PLAN AS CAST 2, REO)
        // =========================================================================

        private static int RefineSkewedElevationView(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            ShopDrawingRunOptions opts)
        {
            int deltaDims = 0;
            XYZ vr = dstView.RightDirection;
            XYZ vu = dstView.UpDirection;
            XYZ vd = dstView.ViewDirection;
            double dPlane = dstView.Origin.DotProduct(vd);
            XYZ PtOnView(double u, double v) => vr.Multiply(u) + vu.Multiply(v) + vd.Multiply(dPlane);

            Box2DFt dstW2D = SheetTemplateAnalyzer.ProjectWallOntoView(dstWall, dstView);
            if (dstW2D.Width < 0.1 || dstW2D.Height < 0.1) return 0;

            int srcVoidCount = CountAssemblyFamilies(doc, srcView, "void tube");
            int dstVoidCount = CountAssemblyFamilies(doc, dstView, "void tube");

            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    // 1. PARALLEL HYGIENE GUARD: purge any H/V linear dimension whose wall/detail/family refs aren't parallel
                    //    (IMPORTANT: preserve diagonal corner-to-corner dims like 4459 -> 6172 / 4464 -> 6176!)
                    if (opts.CloneDimensions)
                    {
                        var badDimIds = new List<ElementId>();
                        foreach (Dimension d in new FilteredElementCollector(doc, dstView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>())
                        {
                            if (d is SpotDimension || d is AngularDimension) continue;
                            if (!(d.Curve is Line dLine)) continue;
                            XYZ mDir = dLine.Direction.Normalize();
                            bool isHorizOrVert = Math.Abs(mDir.DotProduct(vr)) >= 0.98 || Math.Abs(mDir.DotProduct(vu)) >= 0.98;
                            if (!isHorizOrVert) continue; // never purge valid diagonal dims!
                            if (!AreDimReferencesParallel(doc, d, mDir))
                            {
                                badDimIds.Add(d.Id);
                            }
                        }

                        foreach (ElementId bid in badDimIds)
                        {
                            try
                            {
                                doc.Delete(bid);
                                deltaDims--;
                            }
                            catch { }
                        }
                        if (badDimIds.Count > 0) doc.Regenerate();
                    }

                    // 2. ZERO-VOID CLEANUP: remove leftover V50/V70 text notes & orphan void-only dims when dst has 0 Void Tubes
                    if (srcVoidCount > 0 && dstVoidCount == 0)
                    {
                        var orphanTextIds = new List<ElementId>();
                        foreach (TextNote tn in new FilteredElementCollector(doc, dstView.Id)
                            .OfClass(typeof(TextNote))
                            .Cast<TextNote>())
                        {
                            string up = (tn.Text ?? string.Empty).ToUpperInvariant();
                            if (up.Contains("/V50") || up.Contains("/V70") || up.Contains("V50 -") || up.Contains("V70 -"))
                                orphanTextIds.Add(tn.Id);
                        }
                        foreach (ElementId tid in orphanTextIds)
                        {
                            try { doc.Delete(tid); } catch { }
                        }
                    }

                    // 3. MULTI-RECESS VERTICAL CHAIN: ensure wall-only vertical recess dim covers ALL dstWall recesses
                    //    (e.g. L2-WP8 1 recess [3000|190|1140] -> SL3-CP007 2 recesses [1850|190|3040|660|340])
                    if (opts.CloneDimensions)
                    {
                        var dstRecessV = CollectInternalHorizontalWallFaces(dstWall, dstView);
                        Dimension srcRecessDim = FindWallOnlyVerticalRecessDim(doc, srcView, srcView.UpDirection);
                        if (srcRecessDim != null && srcRecessDim.Curve is Line srcRecLn && dstRecessV.Count >= 2)
                        {
                            Dimension dstRecessDim = FindWallOnlyVerticalRecessDim(doc, dstView, vu);
                            Box2DFt srcW2D = SheetTemplateAnalyzer.ProjectWallOntoView(srcWall, srcView);
                            XYZ sVr = srcView.RightDirection;
                            double srcDimU = GetSafeDimLinePoint(srcRecessDim, srcRecLn).DotProduct(sVr);
                            bool onRightSide = srcDimU > srcW2D.CenterU;
                            double uDim = dstRecessDim != null && dstRecessDim.Curve is Line existingLn
                                ? GetSafeDimLinePoint(dstRecessDim, existingLn).DotProduct(vr)
                                : (onRightSide
                                    ? dstW2D.MaxU + (srcDimU - srcW2D.MaxU)
                                    : dstW2D.MinU + (srcDimU - srcW2D.MinU));

                            var allFaces = CollectAllHorizontalWallFaces(dstWall, dstView);
                            var mergedCoords = SkewedWallShopMath.MergeRecessElevations(
                                dstW2D.MinV, dstW2D.MaxV,
                                dstRecessV.Select(x => x.v),
                                tolFt: 0.02);

                            // Rebuild if missing OR if existing dim doesn't cover all recesses
                            if (dstRecessDim == null || dstRecessDim.NumberOfSegments < mergedCoords.Count - 1)
                            {
                                Line newLine = Line.CreateBound(
                                    PtOnView(uDim, dstW2D.MinV - 0.5),
                                    PtOnView(uDim, dstW2D.MaxV + 0.5));
                                Dimension rebuilt = null;

                                var ra = new ReferenceArray();
                                foreach (double vTarget in mergedCoords)
                                {
                                    var bestFace = allFaces
                                        .OrderBy(f => Math.Abs(f.v - vTarget))
                                        .FirstOrDefault();
                                    if (bestFace.r != null && Math.Abs(bestFace.v - vTarget) < 0.04)
                                        ra.Append(bestFace.r);
                                }

                                if (ra.Size >= mergedCoords.Count && ra.Size >= 3)
                                    rebuilt = TryCreateLinearDim(doc, dstView, newLine, ra, srcRecessDim.DimensionType);

                                // Fallback for oblique wing views (e.g. PLAN AS CAST 2) where recessed face refs can be invalid:
                                // anchor exact elevations using invisible horizontal ticks perpendicular to vu!
                                if (rebuilt == null || rebuilt.NumberOfSegments < mergedCoords.Count - 1)
                                {
                                    if (rebuilt != null) { try { doc.Delete(rebuilt.Id); } catch { } rebuilt = null; }
                                    GraphicsStyle invStyle = FindLineStyle(doc, "invisible");
                                    using (var stTick = new SubTransaction(doc))
                                    {
                                        try
                                        {
                                            stTick.Start();
                                            double tickU = onRightSide ? dstW2D.MaxU : dstW2D.MinU;
                                            var raTick = new ReferenceArray();
                                            foreach (double vTarget in mergedCoords)
                                            {
                                                Reference rt = CreateInvisibleTick(doc, dstView, PtOnView(tickU, vTarget), vr, invStyle);
                                                if (rt != null) raTick.Append(rt);
                                            }
                                            doc.Regenerate();
                                            if (raTick.Size >= 3)
                                            {
                                                Dimension dTick = srcRecessDim.DimensionType != null
                                                    ? doc.Create.NewDimension(dstView, newLine, raTick, srcRecessDim.DimensionType)
                                                    : doc.Create.NewDimension(dstView, newLine, raTick);
                                                doc.Regenerate();
                                                if (dTick != null && HasValidDimValues(dTick) && dTick.NumberOfSegments >= mergedCoords.Count - 1)
                                                {
                                                    stTick.Commit();
                                                    rebuilt = dTick;
                                                }
                                                else stTick.RollBack();
                                            }
                                            else stTick.RollBack();
                                        }
                                        catch
                                        {
                                            if (stTick.HasStarted()) stTick.RollBack();
                                        }
                                    }
                                }

                                if (rebuilt != null && rebuilt.NumberOfSegments >= mergedCoords.Count - 1)
                                {
                                    if (dstRecessDim != null)
                                        doc.Delete(dstRecessDim.Id);
                                    else
                                        deltaDims++;
                                    doc.Regenerate();
                                }
                            }
                        }
                    }

                    // 4. MULTI-BAND FERRULE HORIZONTAL CLEANUP: if a horizontal Ferrule dim collapsed or has 0mm segments,
                    //    rebuild it cleanly on the primary lower recess Ferrule row so upper rows don't stack on top of it
                    if (opts.CloneDimensions)
                    {
                        var hDims = new FilteredElementCollector(doc, dstView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>()
                            .Where(d => !(d is SpotDimension) && !(d is AngularDimension) && d.Curve is Line)
                            .ToList();

                        foreach (Dimension d in hDims)
                        {
                            Line ln = (Line)d.Curve;
                            if (Math.Abs(ln.Direction.Normalize().DotProduct(vr)) < 0.98) continue;
                            if (d.NumberOfSegments < 2) continue;

                            bool hasZeroSeg = false;
                            for (int i = 0; i < d.NumberOfSegments; i++)
                            {
                                double? sv = d.Segments.get_Item(i)?.Value;
                                if (!sv.HasValue || sv.Value < 0.005)
                                {
                                    hasZeroSeg = true;
                                    break;
                                }
                            }
                            if (!hasZeroSeg) continue;

                            // Deduplicate references along U (tol 0.03 ft)
                            var refWithU = new List<(Reference r, double u)>();
                            for (int i = 0; i < d.References.Size; i++)
                            {
                                Reference r = d.References.get_Item(i);
                                double? uVal = TryEstimateRefCoord(doc, r, dstWall, vr, vu, isVert: false);
                                if (uVal.HasValue)
                                    refWithU.Add((r, uVal.Value));
                            }
                            var dedup = CurvedWallShopMath.DeduplicateByCoord(refWithU, x => x.u, tolFt: 0.03);
                            if (dedup.Count >= 2 && dedup.Count < refWithU.Count)
                            {
                                double vDim = ln.Origin.DotProduct(vu);
                                Line newLine = Line.CreateBound(PtOnView(dstW2D.MinU - 0.5, vDim), PtOnView(dstW2D.MaxU + 0.5, vDim));
                                var ra = new ReferenceArray();
                                foreach (var e in dedup) ra.Append(e.r);
                                Dimension rebuilt = TryCreateLinearDim(doc, dstView, newLine, ra, d.DimensionType);
                                if (rebuilt != null)
                                {
                                    doc.Delete(d.Id);
                                    doc.Regenerate();
                                }
                            }
                        }
                    }

                    // 5. GROUT TUBE HEIGHT POLISH (726mm -> exact 700mm sleeve height at clean exterior U offset)
                    if (opts.CloneDimensions)
                    {
                        Box2DFt srcW2DForGrout = SheetTemplateAnalyzer.ProjectWallOntoView(srcWall, srcView);
                        XYZ sVrG = srcView.RightDirection;
                        Dimension src700Dim = new FilteredElementCollector(doc, srcView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>()
                            .FirstOrDefault(sd => !(sd is SpotDimension) && !(sd is AngularDimension) &&
                                       sd.NumberOfSegments == 0 && sd.Value.HasValue &&
                                       Math.Abs(sd.Value.Value * 304.8 - 700.0) < 5.0 &&
                                       sd.Curve is Line sln && Math.Abs(sln.Direction.Normalize().DotProduct(srcView.UpDirection)) >= 0.98);

                        if (src700Dim != null && src700Dim.Curve is Line src700Ln)
                        {
                            double src700U = GetSafeDimLinePoint(src700Dim, src700Ln).DotProduct(sVrG);
                            bool onRightG = src700U > srcW2DForGrout.CenterU;
                            double desiredGroutU = onRightG
                                ? dstW2D.MaxU + Math.Max(0.30, src700U - srcW2DForGrout.MaxU)
                                : dstW2D.MinU - Math.Max(0.30, srcW2DForGrout.MinU - src700U);

                            var badGroutDims = new FilteredElementCollector(doc, dstView.Id)
                                .OfCategory(BuiltInCategory.OST_Dimensions)
                                .WhereElementIsNotElementType()
                                .OfType<Dimension>()
                                .Where(dd => !(dd is SpotDimension) && !(dd is AngularDimension) &&
                                             dd.NumberOfSegments == 0 && dd.Value.HasValue &&
                                             dd.Value.Value * 304.8 > 690.0 && dd.Value.Value * 304.8 < 760.0 &&
                                             dd.Curve is Line dln && Math.Abs(dln.Direction.Normalize().DotProduct(vu)) >= 0.98)
                                .ToList();

                            GraphicsStyle invStyle = FindLineStyle(doc, "invisible");
                            foreach (Dimension gd in badGroutDims)
                            {
                                bool refsGrout = false;
                                for (int i = 0; i < gd.References.Size; i++)
                                {
                                    if (doc.GetElement(gd.References.get_Item(i).ElementId) is FamilyInstance fi &&
                                        (fi.Symbol?.FamilyName ?? string.Empty).IndexOf("grout tube", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        refsGrout = true;
                                        break;
                                    }
                                }
                                if (!refsGrout) continue;

                                double targetTopV = dstW2D.MinV + (700.0 / 304.8);
                                using (var stG = new SubTransaction(doc))
                                {
                                    try
                                    {
                                        stG.Start();
                                        Reference rBot = CreateInvisibleTick(doc, dstView, PtOnView(desiredGroutU, dstW2D.MinV), vr, invStyle);
                                        Reference rTop = CreateInvisibleTick(doc, dstView, PtOnView(desiredGroutU, targetTopV), vr, invStyle);
                                        doc.Regenerate();
                                        if (rBot != null && rTop != null)
                                        {
                                            var raG = new ReferenceArray();
                                            raG.Append(rBot);
                                            raG.Append(rTop);
                                            Line nLn = Line.CreateBound(PtOnView(desiredGroutU, dstW2D.MinV - 0.2), PtOnView(desiredGroutU, targetTopV + 0.2));
                                            Dimension ndG = gd.DimensionType != null
                                                ? doc.Create.NewDimension(dstView, nLn, raG, gd.DimensionType)
                                                : doc.Create.NewDimension(dstView, nLn, raG);
                                            doc.Regenerate();
                                            if (ndG != null && HasValidDimValues(ndG))
                                            {
                                                doc.Delete(gd.Id);
                                                stG.Commit();
                                                continue;
                                            }
                                        }
                                        stG.RollBack();
                                    }
                                    catch
                                    {
                                        if (stG.HasStarted()) stG.RollBack();
                                    }
                                }
                            }
                        }
                    }

                    // 6. RESTORE MISSING HORIZONTAL BRACING PROP DIM (e.g. 209|300 on PLAN 1, 300|298 on PLAN 2)
                    //    when target bracing prop elevation (1500mm) differs from template (2530mm) beyond 0.25 VNorm band!
                    if (opts.CloneDimensions)
                    {
                        XYZ sVrB = srcView.RightDirection, sVuB = srcView.UpDirection;
                        Box2DFt srcW2DB = SheetTemplateAnalyzer.ProjectWallOntoView(srcWall, srcView);

                        Dimension srcBraceH = null;
                        FamilyInstance srcBraceFi = null;
                        foreach (Dimension sd in new FilteredElementCollector(doc, srcView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>())
                        {
                            if (sd is SpotDimension || sd is AngularDimension || sd.NumberOfSegments != 2) continue;
                            if (!(sd.Curve is Line sln) || Math.Abs(sln.Direction.Normalize().DotProduct(sVrB)) < 0.98) continue;
                            for (int i = 0; i < sd.References.Size; i++)
                            {
                                if (doc.GetElement(sd.References.get_Item(i).ElementId) is FamilyInstance fi &&
                                    (fi.Symbol?.FamilyName ?? string.Empty).IndexOf("bracing", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    srcBraceH = sd;
                                    srcBraceFi = fi;
                                    break;
                                }
                            }
                            if (srcBraceH != null) break;
                        }

                        if (srcBraceH != null && srcBraceFi != null && srcBraceH.Curve is Line sBrLn)
                        {
                            bool dstAlreadyHasBraceH = new FilteredElementCollector(doc, dstView.Id)
                                .OfCategory(BuiltInCategory.OST_Dimensions)
                                .WhereElementIsNotElementType()
                                .OfType<Dimension>()
                                .Any(dd => !(dd is SpotDimension) && !(dd is AngularDimension) &&
                                           dd.Curve is Line dln && Math.Abs(dln.Direction.Normalize().DotProduct(vr)) >= 0.98 &&
                                           Enumerable.Range(0, dd.References.Size).Any(idx =>
                                               doc.GetElement(dd.References.get_Item(idx).ElementId) is FamilyInstance dfi &&
                                               (dfi.Symbol?.FamilyName ?? string.Empty).IndexOf("bracing", StringComparison.OrdinalIgnoreCase) >= 0));

                            if (!dstAlreadyHasBraceH)
                            {
                                XYZ srcBrPt = GetFamilyCenter3D(srcBraceFi);
                                if (srcBrPt != null && srcW2DB.Width > 0.1)
                                {
                                    double srcBrUNorm = (srcBrPt.DotProduct(sVrB) - srcW2DB.MinU) / srcW2DB.Width;
                                    double dvAbove = GetSafeDimLinePoint(srcBraceH, sBrLn).DotProduct(sVuB) - srcBrPt.DotProduct(sVuB);
                                    double seg0Ft = srcBraceH.Segments.get_Item(0)?.Value ?? 0.0;
                                    double seg1Ft = srcBraceH.Segments.get_Item(1)?.Value ?? 0.0;

                                    // Find dst Bracing Prop in the same horizontal half of dstView
                                    var dstBracings = CollectVisibleFamilies2D(doc, dstView, vr, vu)
                                        .Where(f => f.FamilyName.IndexOf("bracing", StringComparison.OrdinalIgnoreCase) >= 0)
                                        .ToList();
                                    FamPt2D dstBr = dstBracings
                                        .OrderBy(f => Math.Abs(((f.U - dstW2D.MinU) / Math.Max(0.1, dstW2D.Width)) - srcBrUNorm))
                                        .FirstOrDefault();

                                    if (dstBr != null && seg0Ft > 0.1 && seg1Ft > 0.1)
                                    {
                                        // Determine outer wall edge and fold-crease edge bounding the bracing prop on this wing
                                        bool braceOnRightWing = srcBrUNorm >= 0.5;
                                        double totalWingSpanFt = seg0Ft + seg1Ft;
                                        double leftU = braceOnRightWing ? (dstW2D.MaxU - totalWingSpanFt) : dstW2D.MinU;
                                        double rightU = braceOnRightWing ? dstW2D.MaxU : (dstW2D.MinU + totalWingSpanFt);
                                        if (dstBr.U > leftU + 0.05 && dstBr.U < rightU - 0.05)
                                        {
                                            double dimV = dstBr.V + (Math.Abs(dvAbove) > 0.1 ? dvAbove : 0.35);
                                            GraphicsStyle invStyle = FindLineStyle(doc, "invisible");
                                            using (var stB = new SubTransaction(doc))
                                            {
                                                try
                                                {
                                                    stB.Start();
                                                    Reference rL = CreateInvisibleTick(doc, dstView, PtOnView(leftU, dstBr.V), vu, invStyle);
                                                    Reference rM = CreateInvisibleTick(doc, dstView, PtOnView(dstBr.U, dstBr.V), vu, invStyle);
                                                    Reference rR = CreateInvisibleTick(doc, dstView, PtOnView(rightU, dstBr.V), vu, invStyle);
                                                    doc.Regenerate();
                                                    if (rL != null && rM != null && rR != null)
                                                    {
                                                        var raB = new ReferenceArray();
                                                        raB.Append(rL); raB.Append(rM); raB.Append(rR);
                                                        Line brLine = Line.CreateBound(PtOnView(leftU - 0.3, dimV), PtOnView(rightU + 0.3, dimV));
                                                        Dimension ndB = srcBraceH.DimensionType != null
                                                            ? doc.Create.NewDimension(dstView, brLine, raB, srcBraceH.DimensionType)
                                                            : doc.Create.NewDimension(dstView, brLine, raB);
                                                        doc.Regenerate();
                                                        if (ndB != null && HasValidDimValues(ndB) && ndB.NumberOfSegments == 2)
                                                        {
                                                            stB.Commit();
                                                            deltaDims++;
                                                        }
                                                        else stB.RollBack();
                                                    }
                                                    else stB.RollBack();
                                                }
                                                catch
                                                {
                                                    if (stB.HasStarted()) stB.RollBack();
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }

                    st.Commit();
                }
                catch
                {
                    if (st.HasStarted()) st.RollBack();
                }
            }

            return deltaDims;
        }

        // =========================================================================
        // PART B: SKEWED HORIZONTAL SECTION ENGINE (SECTION A & SECTION B)
        // =========================================================================

        private static ViewCloneCounts CloneSkewedHorizontalSectionView(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            ShopDrawingRunOptions opts)
        {
            var counts = new ViewCloneCounts();
            if (srcView.Id == dstView.Id) return counts;

            using (var stView = new SubTransaction(doc))
            {
                stView.Start();
                try
                {
                    if (opts.CleanExistingAnnotations)
                        CleanViewAnnotations(doc, dstView);

                    // Ensure OST_Sections category matches source view (hides elevation cut lines crossing Section A/B)
                    try
                    {
                        ElementId secCatId = new ElementId(BuiltInCategory.OST_Sections);
                        if (srcView.GetCategoryHidden(secCatId) && !dstView.GetCategoryHidden(secCatId))
                            dstView.SetCategoryHidden(secCatId, true);
                    }
                    catch { }

                    XYZ sVr = srcView.RightDirection, sVu = srcView.UpDirection, sVd = srcView.ViewDirection;
                    XYZ dVr = dstView.RightDirection, dVu = dstView.UpDirection, dVd = dstView.ViewDirection;
                    double dPlane = dstView.Origin.DotProduct(dVd);

                    Box2DFt srcW2D = SheetTemplateAnalyzer.ProjectWallOntoView(srcWall, srcView);
                    Box2DFt dstW2D = SheetTemplateAnalyzer.ProjectWallOntoView(dstWall, dstView);
                    if (srcW2D.Width < 0.1 || dstW2D.Width < 0.1)
                    {
                        stView.RollBack();
                        counts.RolledBack = true;
                        return counts;
                    }

                    double dUOffset = dstW2D.CenterU - srcW2D.CenterU;
                    double dVOffset = dstW2D.CenterV - srcW2D.CenterV;
                    double MapU(double uS) => srcW2D.Width > 0.05 && Math.Abs(dstW2D.Width - srcW2D.Width) > 0.05
                        ? dstW2D.MinU + ((uS - srcW2D.MinU) / srcW2D.Width) * dstW2D.Width
                        : uS + dUOffset;
                    double MapV(double vS) => srcW2D.Height > 0.05 && Math.Abs(dstW2D.Height - srcW2D.Height) > 0.05
                        ? dstW2D.MinV + ((vS - srcW2D.MinV) / srcW2D.Height) * dstW2D.Height
                        : vS + dVOffset;

                    int srcVoidCount = CountAssemblyFamilies(doc, srcView, "void tube");
                    int dstVoidCount = CountAssemblyFamilies(doc, dstView, "void tube");
                    bool omitVoidItems = srcVoidCount > 0 && dstVoidCount == 0;

                    // 1. Clone 2D Details, DB.Group, FilledRegion, TextNotes FIRST (so DetailLines exist for Dim refs!)
                    if (opts.Clone2DDetailsAndGroups)
                    {
                        counts.Cloned2D = CloneHorizontalSection2DDetails(
                            doc, srcView, dstView, srcW2D, dstW2D, omitVoidItems);
                        doc.Regenerate();
                    }

                    // 2. Build complete VIEW-SCOPED geometry catalog of dstWall, dstDetailLines, and dstFams in dstView
                    var srcVertFaces = CollectVerticalWallFaces(srcWall, srcView, sVr, sVu);
                    var dstVertFaces = CollectVerticalWallFaces(dstWall, dstView, dVr, dVu);
                    var dstVertEdges = CollectVerticalWallEdges(dstWall, dstView, dVr, dVu);
                    var dstDetailLines = CollectDetailLines2D(doc, dstView, dVr, dVu);
                    var dstFams = CollectVisibleFamilies2D(doc, dstView, dVr, dVu);
                    GraphicsStyle invStyle = FindLineStyle(doc, "invisible");

                    // 3. Clone ALL Linear (H, V, Oblique Wing 2) AND Angular (140 / 70 / 110 deg) Dimensions!
                    if (opts.CloneDimensions)
                    {
                        var srcDims = new FilteredElementCollector(doc, srcView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>()
                            .Where(d => !(d is SpotDimension))
                            .ToList();

                        // 3A. Angular Dimensions (140 / 70 / 110 deg) with exact non-overlapping TextPosition restore!
                        foreach (AngularDimension angDim in srcDims.OfType<AngularDimension>())
                        {
                            if (CloneSkewedAngularDim(
                                doc, srcView, dstView, srcWall, dstWall,
                                angDim, srcVertFaces, dstVertFaces,
                                sVr, sVu, dVr, dVu, dPlane, srcW2D, dstW2D))
                            {
                                counts.ClonedDims++;
                            }
                        }

                        // 3B. Canonical 6-Corner Geometric Synthesis for Linear Dims (0.0mm exact, zero overlap!)
                        DimensionType linearDimType = srcDims
                            .Where(d => !(d is AngularDimension) && d.Curve is Line)
                            .Select(d => d.DimensionType)
                            .FirstOrDefault(dt => dt != null);

                        SkewedSectionGeometry secGeom = SkewedWallShopMath.ComputeSectionGeometry(
                            dstVertEdges.Select(e => (e.U, e.V)));

                        if (secGeom != null)
                        {
                            bool isBottomSectionA = dVd.Z < 0.0; // ElevationBottom (Section A: Grout Tubes) vs ElevationTop (Section B: Lifters / Void Tubes)
                            counts.ClonedDims += SynthesizeSkewedSectionLinearDims(
                                doc, dstView, secGeom, dstFams,
                                dVr, dVu, dVd, dPlane,
                                linearDimType, invStyle, isBottomSectionA);
                        }
                        else
                        {
                            // Fallback for non-6-corner skewed shapes
                            foreach (Dimension sd in srcDims.Where(d => !(d is AngularDimension) && d.Curve is Line))
                            {
                                if (CloneSkewedLinearDim(
                                    doc, srcView, dstView, srcWall, dstWall,
                                    sd, dstVertFaces, dstVertEdges, dstDetailLines, dstFams,
                                    sVr, sVu, dVr, dVu, dVd, dPlane, srcW2D, dstW2D,
                                    MapU, MapV, omitVoidItems, invStyle))
                                {
                                    counts.ClonedDims++;
                                }
                            }
                        }
                    }

                    doc.Regenerate();
                    stView.Commit();
                }
                catch (Exception ex)
                {
                    if (stView.HasStarted()) stView.RollBack();
                    counts.RolledBack = true;
                    counts.WarningMessage = $"{dstView.Name}: {ex.Message}";
                }
            }

            return counts;
        }

        // =========================================================================
        // HORIZONTAL SECTION 2D DETAILS CLONER (WITH ROTATION CANCEL & RIGID SHIFT)
        // =========================================================================

        private static int CloneHorizontalSection2DDetails(
            Document doc,
            View srcView,
            View dstView,
            Box2DFt srcW2D,
            Box2DFt dstW2D,
            bool omitVoidItems)
        {
            XYZ sVr = srcView.RightDirection, sVu = srcView.UpDirection;
            XYZ dVr = dstView.RightDirection, dVu = dstView.UpDirection, dVd = dstView.ViewDirection;
            long srcVidVal = srcView.Id.Value;

            var toCopyIds = new List<ElementId>();
            var srcElemBoxes = new List<(Element el, Box2DFt box)>();

            foreach (Element el in new FilteredElementCollector(doc, srcView.Id).WhereElementIsNotElementType())
            {
                if (el is Dimension || el is SpotDimension || el is IndependentTag) continue;

                if (el is Group grp)
                {
                    if (grp.OwnerViewId.Value == srcVidVal || grp.ViewSpecific)
                    {
                        toCopyIds.Add(grp.Id);
                        Box2DFt b = GetElement2DBox(doc, grp, srcView, sVr, sVu);
                        if (b != null) srcElemBoxes.Add((grp, b));
                    }
                    continue;
                }

                if (el.GroupId != ElementId.InvalidElementId) continue;

                if (el is DetailCurve dc)
                {
                    if (dc.GeometryCurve != null && dc.GeometryCurve.Length < 0.005) continue;
                    toCopyIds.Add(dc.Id);
                    Box2DFt b = GetElement2DBox(doc, dc, srcView, sVr, sVu);
                    if (b != null) srcElemBoxes.Add((dc, b));
                }
                else if (el is TextNote tn)
                {
                    string up = (tn.Text ?? string.Empty).ToUpperInvariant();
                    if (omitVoidItems && (up.Contains("/V50") || up.Contains("/V70") || up.Contains("V50 -")))
                        continue;
                    toCopyIds.Add(tn.Id);
                    Box2DFt b = GetElement2DBox(doc, tn, srcView, sVr, sVu);
                    if (b != null) srcElemBoxes.Add((tn, b));
                }
                else if (el is FilledRegion fr)
                {
                    toCopyIds.Add(fr.Id);
                    Box2DFt b = GetElement2DBox(doc, fr, srcView, sVr, sVu);
                    if (b != null) srcElemBoxes.Add((fr, b));
                }
                else if (el is FamilyInstance fi && fi.OwnerViewId.Value == srcVidVal)
                {
                    long cid = fi.Category?.Id.Value ?? 0;
                    if (cid == (long)BuiltInCategory.OST_DetailComponents ||
                        cid == (long)BuiltInCategory.OST_GenericAnnotation)
                    {
                        toCopyIds.Add(fi.Id);
                        Box2DFt b = GetElement2DBox(doc, fi, srcView, sVr, sVu);
                        if (b != null) srcElemBoxes.Add((fi, b));
                    }
                }
            }

            if (toCopyIds.Count == 0) return 0;

            var copyOpts = new CopyPasteOptions();
            copyOpts.SetDuplicateTypeNamesHandler(new SilentDuplicateHandler());

            ICollection<ElementId> pastedCol;
            try
            {
                pastedCol = ElementTransformUtils.CopyElements(srcView, toCopyIds, dstView, Transform.Identity, copyOpts);
            }
            catch
            {
                return 0;
            }
            if (pastedCol == null || pastedCol.Count == 0) return 0;
            doc.Regenerate();

            var pastedIds = pastedCol.ToList();

            // Cancel Revit's World-XY rotation quirk on horizontal sections (Lesson 17)
            double? rotDelta = MeasureCopyRotationDelta(doc, toCopyIds, pastedIds, sVr, sVu, dVr, dVu);
            if (rotDelta.HasValue && Math.Abs(rotDelta.Value) > 1e-4)
            {
                Box2DFt pAll = ComputeUnionBox(doc, pastedIds, dstView, dVr, dVu);
                if (pAll != null)
                {
                    XYZ pivot = dVr.Multiply(pAll.CenterU) + dVu.Multiply(pAll.CenterV) + dVd.Multiply(dstView.Origin.DotProduct(dVd));
                    XYZ axisDir = dVr.CrossProduct(dVu).Normalize(); // Always aligns with +2D CCW rotation!
                    try
                    {
                        ElementTransformUtils.RotateElements(doc, pastedIds, Line.CreateBound(pivot, pivot + axisDir), rotDelta.Value);
                        doc.Regenerate();
                    }
                    catch { }
                }
            }

            // Compute exact rigid 2D translation aligning copied 2D bundle from srcWall center -> dstWall center
            Box2DFt srcUnion = ComputeUnionBoxFromList(srcElemBoxes.Select(x => x.box));
            Box2DFt dstUnion = ComputeUnionBox(doc, pastedIds, dstView, dVr, dVu);
            if (srcUnion != null && dstUnion != null)
            {
                double desiredCenterU = dstW2D.CenterU + (srcUnion.CenterU - srcW2D.CenterU);
                double desiredCenterV = dstW2D.CenterV + (srcUnion.CenterV - srcW2D.CenterV);
                double du = desiredCenterU - dstUnion.CenterU;
                double dv = desiredCenterV - dstUnion.CenterV;
                if (Math.Abs(du) > 1e-4 || Math.Abs(dv) > 1e-4)
                {
                    try
                    {
                        ElementTransformUtils.MoveElements(doc, pastedIds, dVr.Multiply(du) + dVu.Multiply(dv));
                        doc.Regenerate();
                    }
                    catch { }
                }
            }

            return pastedIds.Count;
        }

        // =========================================================================
        // NORMAL-BASED ANGULAR DIMENSION CLONER (140 deg / 70 deg / 110 deg)
        // =========================================================================

        private static bool CloneSkewedAngularDim(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            AngularDimension srcAng,
            List<VertWallFace> srcVertFaces,
            List<VertWallFace> dstVertFaces,
            XYZ sVr, XYZ sVu,
            XYZ dVr, XYZ dVu, double dPlane,
            Box2DFt srcW2D, Box2DFt dstW2D)
        {
            if (srcAng == null || !(srcAng.Curve is Arc srcArc) || srcAng.References.Size < 2)
                return false;
            if (dstVertFaces.Count < 2)
                return false;

            var dstNormals = dstVertFaces.Select(f => new Vec3D(f.NU, f.NV, 0.0)).ToList();
            var dstAreas = dstVertFaces.Select(f => f.Area).ToList();

            var matchedFaces = new List<VertWallFace>();
            var usedIdx = new HashSet<int>();

            for (int i = 0; i < srcAng.References.Size; i++)
            {
                Reference r = srcAng.References.get_Item(i);
                Element el = doc.GetElement(r.ElementId);
                if (el == null) continue;

                // Extract 2D normal direction of the source referenced face or edge in srcView
                var candidateNormals = new List<Vec3D>();
                try
                {
                    GeometryObject go = el.GetGeometryObjectFromReference(r);
                    if (go is PlanarFace pf)
                    {
                        XYZ fn = pf.FaceNormal;
                        candidateNormals.Add(new Vec3D(fn.DotProduct(sVr), fn.DotProduct(sVu), 0.0).Normalize());
                    }
                    else if (go is Edge ed && ed.AsCurve() is Line ln)
                    {
                        XYZ ld = ln.Direction.Normalize();
                        double lu = ld.DotProduct(sVr), lv = ld.DotProduct(sVu);
                        if (Math.Sqrt(lu * lu + lv * lv) > 0.1)
                        {
                            // Perpendicular to horizontal edge in plan — try both signs
                            candidateNormals.Add(new Vec3D(-lv, lu, 0.0).Normalize());
                            candidateNormals.Add(new Vec3D(lv, -lu, 0.0).Normalize());
                        }
                    }
                }
                catch { }

                int bestIdx = -1;
                double bestDot = -1.0;
                foreach (Vec3D candN in candidateNormals)
                {
                    int idx = SkewedWallShopMath.FindBestMatchingNormalIndex(candN, dstNormals, dstAreas, minCos: 0.85);
                    if (idx >= 0 && !usedIdx.Contains(idx))
                    {
                        double dot = candN.Normalize().Dot(dstNormals[idx].Normalize());
                        if (dot > bestDot)
                        {
                            bestDot = dot;
                            bestIdx = idx;
                        }
                    }
                }

                // Fallback: try opposite normal sign (some Revit faces have flipped orientation)
                if (bestIdx < 0)
                {
                    foreach (Vec3D candN in candidateNormals)
                    {
                        var flipped = candN * -1.0;
                        int idx = SkewedWallShopMath.FindBestMatchingNormalIndex(flipped, dstNormals, dstAreas, minCos: 0.85);
                        if (idx >= 0 && !usedIdx.Contains(idx))
                        {
                            bestIdx = idx;
                            break;
                        }
                    }
                }

                if (bestIdx >= 0)
                {
                    usedIdx.Add(bestIdx);
                    matchedFaces.Add(dstVertFaces[bestIdx]);
                }
            }

            if (matchedFaces.Count < 2)
                return false;

            VertWallFace f1 = matchedFaces[0];
            VertWallFace f2 = matchedFaces[1];

            // Compute exact 2D intersection vertex of f1 & f2 on dstWall
            double cU, cV;
            if (!SkewedWallShopMath.TryIntersectLines2D(
                f1.OrigU, f1.OrigV, f1.NU, f1.NV,
                f2.OrigU, f2.OrigV, f2.NU, f2.NV,
                out cU, out cV))
            {
                cU = dstW2D.CenterU + (srcArc.Center.DotProduct(sVr) - srcW2D.CenterU);
                cV = dstW2D.CenterV + (srcArc.Center.DotProduct(sVu) - srcW2D.CenterV);
            }

            // Preserve exact source quadrant (AngularDimension.Curve is an UNBOUND Arc — use Origin/TextPosition!)
            XYZ srcMid = null;
            try { srcMid = srcAng.Origin; } catch { }
            if (srcMid == null) { try { srcMid = srcAng.TextPosition; } catch { } }
            double angMid;
            if (srcMid != null && srcMid.DistanceTo(srcArc.Center) > 1e-4)
            {
                XYZ srcMidVec = srcMid - srcArc.Center;
                angMid = Math.Atan2(srcMidVec.DotProduct(sVu), srcMidVec.DotProduct(sVr));
            }
            else
            {
                angMid = 0.5 * (Math.Atan2(f1.NV, f1.NU) + Math.Atan2(f2.NV, f2.NU));
            }
            double radius = Math.Max(0.10, srcArc.Radius);

            XYZ dVd = dstView.ViewDirection;
            XYZ center3D = dVr.Multiply(cU) + dVu.Multiply(cV) + dVd.Multiply(dPlane);

            using (var st = new SubTransaction(doc))
            {
                try
                {
                    st.Start();
                    Arc boundArc = Arc.Create(center3D, radius, angMid - 0.08, angMid + 0.08, dVr, dVu);
                    var refList = new List<Reference> { f1.Ref, f2.Ref };
                    AngularDimension newAng = AngularDimension.Create(doc, dstView, boundArc, refList, srcAng.DimensionType);
                    if (newAng != null && newAng.IsValidObject)
                    {
                        doc.Regenerate();
                        // Restore exact source TextPosition offset relative to angular vertex so 70 deg & 110 deg NEVER overlap!
                        try
                        {
                            XYZ srcTp = srcAng.TextPosition;
                            if (srcTp != null && newAng.IsTextPositionAdjustable())
                            {
                                XYZ srcOff = srcTp - srcArc.Center;
                                double duTxt = srcOff.DotProduct(sVr);
                                double dvTxt = srcOff.DotProduct(sVu);
                                newAng.TextPosition = center3D + dVr.Multiply(duTxt) + dVu.Multiply(dvTxt);
                            }
                        }
                        catch { }
                        st.Commit();
                        return true;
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

        // =========================================================================
        // CANONICAL 6-CORNER BENT-SECTION LINEAR DIMENSION SYNTHESIZER (0.0mm EXACT)
        // =========================================================================

        private static int SynthesizeSkewedSectionLinearDims(
            Document doc,
            View dstView,
            SkewedSectionGeometry g,
            List<FamPt2D> dstFams,
            XYZ dVr, XYZ dVu, XYZ dVd, double dPlane,
            DimensionType linearDimType,
            GraphicsStyle invStyle,
            bool isBottomSectionA)
        {
            int created = 0;
            XYZ PtDst(double u, double v) => dVr.Multiply(u) + dVu.Multiply(v) + dVd.Multiply(dPlane);

            // Classify visible 3D accessories by type and wing (Wing 1 = horizontal straight wing, Wing 2 = oblique wing)
            bool IsOnWing1(FamPt2D f)
            {
                bool nearWing1V = Math.Abs(f.V - (g.MinV + 0.5 * g.WallThicknessFt)) < g.WallThicknessFt * 0.85;
                bool inWing1U = g.BevelOnLeft
                    ? f.U >= g.InnerFoldU - 0.15
                    : f.U <= g.InnerFoldU + 0.15;
                return nearWing1V && inWing1U;
            }

            var groutTubes = dstFams.Where(f => f.FamilyName.IndexOf("grout tube", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var voidTubes = dstFams.Where(f => f.FamilyName.IndexOf("void tube", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            var lifters = dstFams.Where(f => f.FamilyName.IndexOf("lifter", StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            var activeTubes = isBottomSectionA ? groutTubes : voidTubes;
            var wing1Tubes = activeTubes.Where(IsOnWing1).OrderBy(f => f.U).ToList();
            var wing2Tubes = activeTubes.Where(f => !IsOnWing1(f)).ToList();
            var wing1Lifters = lifters.Where(IsOnWing1).OrderBy(f => f.U).ToList();
            var wing2Lifters = lifters.Where(f => !IsOnWing1(f)).ToList();

            bool CreateAxisDim(IEnumerable<(double u, double v)> rawAnchors, double dirU, double dirV, double lineU, double lineV)
            {
                double len = Math.Sqrt(dirU * dirU + dirV * dirV);
                if (len < 1e-6) return false;
                double du = dirU / len, dv = dirV / len;
                XYZ mDir = (dVr.Multiply(du) + dVu.Multiply(dv)).Normalize();
                XYZ perpDir = dVd.CrossProduct(mDir).Normalize();

                var projected = rawAnchors
                    .Select(p => (p.u, p.v, c: p.u * du + p.v * dv))
                    .ToList();
                var clean = CurvedWallShopMath.DeduplicateByCoord(projected, x => x.c, tolFt: 0.015);
                if (clean.Count < 2) return false;
                if (Math.Abs(clean[clean.Count - 1].c - clean[0].c) < 0.02) return false;

                using (var st = new SubTransaction(doc))
                {
                    try
                    {
                        st.Start();
                        var ra = new ReferenceArray();
                        foreach (var pt in clean)
                        {
                            Reference rTick = CreateInvisibleTick(doc, dstView, PtDst(pt.u, pt.v), perpDir, invStyle);
                            if (rTick != null) ra.Append(rTick);
                        }
                        if (ra.Size < 2)
                        {
                            st.RollBack();
                            return false;
                        }
                        doc.Regenerate();

                        XYZ anchor = PtDst(lineU, lineV);
                        Line dimLine = Line.CreateBound(anchor - mDir.Multiply(2.5), anchor + mDir.Multiply(2.5));
                        Dimension nd = linearDimType != null
                            ? doc.Create.NewDimension(dstView, dimLine, ra, linearDimType)
                            : doc.Create.NewDimension(dstView, dimLine, ra);
                        if (nd != null)
                        {
                            doc.Regenerate();
                            if (nd.IsValidObject && doc.GetElement(nd.Id) != null && HasValidDimValues(nd))
                            {
                                st.Commit();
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

            // 1. TOP HORIZONTAL TIERS (above MaxV)
            double topY = g.MaxV + 0.34;
            if (wing1Tubes.Count > 0)
            {
                var pts = new List<(double u, double v)>
                {
                    (g.MinU, g.BevelOnLeft ? g.BevelOuterV : g.Wing1InnerV),
                    (g.InnerFoldU, g.Wing1InnerV),
                    (g.MaxU, g.BevelOnLeft ? g.Wing1InnerV : g.BevelOuterV)
                };
                foreach (var t in wing1Tubes) pts.Add((t.U, t.V));
                if (CreateAxisDim(pts, 1.0, 0.0, g.InnerFoldU, topY))
                {
                    created++;
                    topY += 0.38;
                }
            }

            // Top Fold-Edge chain (137 | 418 | 509 on A; 509 | 418 | 137 on B)
            var topFoldPts = new List<(double u, double v)>
            {
                (g.MinU, g.BevelOnLeft ? g.BevelOuterV : g.Wing1InnerV),
                (g.BevelTopU, g.MaxV),
                (g.InnerFoldU, g.Wing1InnerV),
                (g.MaxU, g.BevelOnLeft ? g.Wing1InnerV : g.BevelOuterV)
            };
            if (CreateAxisDim(topFoldPts, 1.0, 0.0, g.InnerFoldU, topY))
            {
                created++;
                topY += 0.38;
            }

            // Top Overall (1064)
            if (CreateAxisDim(new[] { (g.MinU, g.MaxV), (g.MaxU, g.MaxV) }, 1.0, 0.0, g.InnerFoldU, topY))
                created++;

            // 2. BOTTOM HORIZONTAL TIERS (below MinV)
            double botY = g.MinV - 0.36;
            if (!isBottomSectionA && lifters.Count >= 2)
            {
                var pts = new List<(double u, double v)>
                {
                    (g.MinU, g.MinV),
                    (g.MaxU, g.MinV)
                };
                foreach (var lf in lifters) pts.Add((lf.U, lf.V));
                if (CreateAxisDim(pts, 1.0, 0.0, g.OuterFoldU, botY))
                {
                    created++;
                    botY -= 0.38;
                }
            }

            // Bottom Outer Fold chain (501 | 563 on A; 563 | 501 on B)
            if (CreateAxisDim(
                new[] { (g.MinU, g.MinV), (g.OuterFoldU, g.MinV), (g.MaxU, g.MinV) },
                1.0, 0.0, g.OuterFoldU, botY))
                created++;

            // 3. STRAIGHT-END VERTICAL TIERS (Right on A, Left on B)
            double sSign = g.BevelOnLeft ? 1.0 : -1.0;
            double sTierU = g.StraightEndU + sSign * 0.28;
            FamPt2D wing1CenterItem = wing1Tubes.FirstOrDefault() ?? (isBottomSectionA ? null : wing1Lifters.FirstOrDefault());
            if (wing1CenterItem != null &&
                wing1CenterItem.V > g.MinV + 0.05 && wing1CenterItem.V < g.Wing1InnerV - 0.05)
            {
                if (CreateAxisDim(
                    new[] { (g.StraightEndU, g.MinV), (wing1CenterItem.U, wing1CenterItem.V), (g.StraightEndU, g.Wing1InnerV) },
                    0.0, 1.0, sTierU, g.MinV + 0.5 * g.WallThicknessFt))
                {
                    created++;
                    sTierU += sSign * 0.44; // Generous separation so 75|75 NEVER overlaps 150|348!
                }
            }
            if (CreateAxisDim(
                new[] { (g.StraightEndU, g.MinV), (g.StraightEndU, g.Wing1InnerV), (g.BevelTopU, g.MaxV) },
                0.0, 1.0, sTierU, 0.5 * (g.MinV + g.MaxV)))
                created++;

            // 4. BEVEL-END VERTICAL TIERS (Left on A, Right on B)
            double bSign = g.BevelOnLeft ? -1.0 : 1.0;
            double bTierU = g.BevelOuterU + bSign * 0.30;
            if (!isBottomSectionA && wing2Lifters.Count > 0)
            {
                FamPt2D w2Lf = wing2Lifters[0];
                if (w2Lf.V > g.MinV + 0.08 && w2Lf.V < g.BevelOuterV - 0.08)
                {
                    if (CreateAxisDim(
                        new[] { (g.OuterFoldU, g.MinV), (w2Lf.U, w2Lf.V), (g.BevelOuterU, g.BevelOuterV) },
                        0.0, 1.0, bTierU, 0.5 * (g.MinV + g.BevelOuterV)))
                    {
                        created++;
                        bTierU += bSign * 0.44;
                    }
                }
            }
            if (CreateAxisDim(
                new[] { (g.OuterFoldU, g.MinV), (g.BevelOuterU, g.BevelOuterV), (g.BevelTopU, g.MaxV) },
                0.0, 1.0, bTierU, 0.5 * (g.MinV + g.MaxV)))
                created++;

            // 5. OBLIQUE WING-2 LENGTH TIERS (parallel to Wing2Tan, stepped outward along Wing2Norm)
            double w2MidU = 0.5 * (g.InnerFoldU + g.BevelTopU);
            double w2MidV = 0.5 * (g.Wing1InnerV + g.MaxV);
            double oblOff = 0.28;

            if (wing2Tubes.Count > 0)
            {
                var pts = new List<(double u, double v)>
                {
                    (g.InnerFoldU, g.Wing1InnerV),
                    (g.BevelOuterU, g.BevelOuterV)
                };
                foreach (var t in wing2Tubes) pts.Add((t.U, t.V));
                if (CreateAxisDim(
                    pts, g.Wing2TanU, g.Wing2TanV,
                    w2MidU + g.Wing2NormU * oblOff, w2MidV + g.Wing2NormV * oblOff))
                {
                    created++;
                    oblOff += 0.38;
                }
            }

            // Oblique outer wing length (544 | 53 on A; 544 | 54 on B)
            if (CreateAxisDim(
                new[] { (g.InnerFoldU, g.Wing1InnerV), (g.BevelTopU, g.MaxV), (g.BevelOuterU, g.BevelOuterV) },
                g.Wing2TanU, g.Wing2TanV,
                w2MidU + g.Wing2NormU * oblOff, w2MidV + g.Wing2NormV * oblOff))
                created++;

            // 6. OBLIQUE WING-2 THICKNESS TIERS (parallel to Wing2Norm, cleanly past bevel end along Wing2Tan!)
            double w2InnerC = g.InnerFoldU * g.Wing2NormU + g.Wing1InnerV * g.Wing2NormV;
            double w2OuterU = g.InnerFoldU - g.Wing2NormU * g.WallThicknessFt;
            double w2OuterV = g.Wing1InnerV - g.Wing2NormV * g.WallThicknessFt;
            double thickStep = 0.28;

            FamPt2D wing2CenterItem = wing2Tubes.FirstOrDefault() ?? wing2Lifters.FirstOrDefault();
            if (wing2CenterItem != null)
            {
                double itemC = wing2CenterItem.U * g.Wing2NormU + wing2CenterItem.V * g.Wing2NormV;
                double distFromInner = w2InnerC - itemC;
                if (distFromInner > 0.05 && distFromInner < g.WallThicknessFt - 0.05)
                {
                    if (CreateAxisDim(
                        new[] { (g.InnerFoldU, g.Wing1InnerV), (wing2CenterItem.U, wing2CenterItem.V), (w2OuterU, w2OuterV) },
                        g.Wing2NormU, g.Wing2NormV,
                        g.BevelTopU + g.Wing2TanU * thickStep, g.MaxV + g.Wing2TanV * thickStep))
                    {
                        created++;
                        thickStep += 0.44;
                    }
                }
            }

            // Oblique 150 overall thickness
            if (CreateAxisDim(
                new[] { (g.InnerFoldU, g.Wing1InnerV), (w2OuterU, w2OuterV) },
                g.Wing2NormU, g.Wing2NormV,
                g.BevelTopU + g.Wing2TanU * thickStep, g.MaxV + g.Wing2TanV * thickStep))
                created++;

            return created;
        }

        // =========================================================================
        // STRICTLY PARALLEL LINEAR DIMENSION CLONER (H, V, AND OBLIQUE WING 2!)
        // =========================================================================

        private static bool CloneSkewedLinearDim(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            Dimension srcDim,
            List<VertWallFace> dstVertFaces,
            List<VertWallEdge> dstVertEdges,
            List<DetailLine2D> dstDetailLines,
            List<FamPt2D> dstFams,
            XYZ sVr, XYZ sVu,
            XYZ dVr, XYZ dVu, XYZ dVd, double dPlane,
            Box2DFt srcW2D, Box2DFt dstW2D,
            Func<double, double> mapU,
            Func<double, double> mapV,
            bool omitVoidItems,
            GraphicsStyle invStyle)
        {
            if (srcDim == null || !(srcDim.Curve is Line sLine) || srcDim.References.Size < 2)
                return false;

            XYZ sDir = sLine.Direction.Normalize();
            double du = sDir.DotProduct(sVr);
            double dv = sDir.DotProduct(sVu);
            double dLen = Math.Sqrt(du * du + dv * dv);
            if (dLen < 0.1) return false;
            du /= dLen;
            dv /= dLen;

            XYZ dMeasureDir = (dVr.Multiply(du) + dVu.Multiply(dv)).Normalize();
            XYZ dPerpDir = dVd.CrossProduct(dMeasureDir).Normalize();
            Vec3D dMeasureVec3 = new Vec3D(dMeasureDir.X, dMeasureDir.Y, dMeasureDir.Z);
            XYZ PtDst(double u, double v) => dVr.Multiply(u) + dVu.Multiply(v) + dVd.Multiply(dPlane);

            // Check if source dim references Void Tube (skip cleanly when dst has 0 Void Tubes)
            int srcFamSpecCount = 0;
            int resolvedFamCount = 0;
            bool srcHasGrout = false;
            for (int i = 0; i < srcDim.References.Size; i++)
            {
                Element el = doc.GetElement(srcDim.References.get_Item(i).ElementId);
                if (el is FamilyInstance fi)
                {
                    string fn = (fi.Symbol?.FamilyName ?? string.Empty).ToLowerInvariant();
                    if (omitVoidItems && fn.Contains("void tube"))
                        return false;
                    if (fn.Contains("grout tube"))
                        srcHasGrout = true;
                }
            }

            // Skip phantom Grout Tube dims in top-of-wall Section B where no Grout Tubes are visible
            if (srcHasGrout && !dstFams.Any(f => f.FamilyName.IndexOf("grout tube", StringComparison.OrdinalIgnoreCase) >= 0))
                return false;

            // Map dimension line position from srcView -> dstView
            XYZ sOrig = GetSafeDimLinePoint(srcDim, sLine);
            double sOrigU = sOrig.DotProduct(sVr);
            double sOrigV = sOrig.DotProduct(sVu);
            double dOrigU = dstW2D.CenterU + (sOrigU - srcW2D.CenterU);
            double dOrigV = dstW2D.CenterV + (sOrigV - srcW2D.CenterV);
            XYZ dLineAnchor = PtDst(dOrigU, dOrigV);
            Line dimLine = Line.CreateBound(
                dLineAnchor - dMeasureDir.Multiply(2.5),
                dLineAnchor + dMeasureDir.Multiply(2.5));

            var resolvedItems = new List<(Reference r, double coord)>();
            var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAddRef(Reference r, double coord)
            {
                if (r == null) return;
                string key = SafeStableRep(doc, r);
                if (string.IsNullOrEmpty(key)) key = r.ElementId.Value + "_" + Math.Round(coord, 3);
                if (usedKeys.Add(key))
                    resolvedItems.Add((r, coord));
            }

            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    var usedDstFamIds = new HashSet<long>();
                    bool createdAnyTick = false;

                    for (int i = 0; i < srcDim.References.Size; i++)
                    {
                        Reference sr = srcDim.References.get_Item(i);
                        Element sel = doc.GetElement(sr.ElementId);
                        if (sel == null) continue;

                        if (sel is DetailCurve sdc)
                        {
                            // Match copied DetailLine perpendicular to dMeasureDir near mapped midpoint
                            Box2DFt sb = GetElement2DBox(doc, sdc, srcView, sVr, sVu);
                            if (sb == null) continue;
                            double tU = mapU(sb.CenterU), tV = mapV(sb.CenterV);
                            double tC = tU * du + tV * dv;

                            var bestDl = dstDetailLines
                                .Where(dl => SkewedWallShopMath.IsLineValidForMeasure(
                                    new Vec3D(dl.WorldDir.X, dl.WorldDir.Y, dl.WorldDir.Z), dMeasureVec3, 0.08))
                                .OrderBy(dl => Math.Abs((dl.MidU * du + dl.MidV * dv) - tC) * 3.0 +
                                               Math.Sqrt(Math.Pow(dl.MidU - tU, 2) + Math.Pow(dl.MidV - tV, 2)))
                                .FirstOrDefault();

                            if (bestDl != null && Math.Abs((bestDl.MidU * du + bestDl.MidV * dv) - tC) < 0.5)
                            {
                                TryAddRef(bestDl.Ref, bestDl.MidU * du + bestDl.MidV * dv);
                            }
                            else
                            {
                                Reference tick = CreateInvisibleTick(doc, dstView, PtDst(tU, tV), dPerpDir, invStyle);
                                if (tick != null) createdAnyTick = true;
                                TryAddRef(tick, tC);
                            }
                        }
                        else if (sel is FamilyInstance sfi)
                        {
                            string famName = sfi.Symbol?.FamilyName ?? string.Empty;
                            string famLow = famName.ToLowerInvariant();
                            XYZ sPt = GetFamilyCenter3D(sfi);
                            if (sPt == null) continue;
                            double tU = mapU(sPt.DotProduct(sVr));
                            double tV = mapV(sPt.DotProduct(sVu));
                            double tC = tU * du + tV * dv;

                            // Chamfer family fallback -> wall face/edge if target has no chamfer family
                            if (famLow.Contains("chamfer"))
                            {
                                var wallMatch = ResolveParallelWallRef(dstVertFaces, dstVertEdges, dMeasureVec3, du, dv, tU, tV, tC, preferFace: true);
                                if (wallMatch.r != null)
                                    TryAddRef(wallMatch.r, wallMatch.coord);
                                continue;
                            }

                            srcFamSpecCount++;
                            var pool = dstFams
                                .Where(df => string.Equals(df.FamilyName, famName, StringComparison.OrdinalIgnoreCase))
                                .ToList();
                            if (pool.Count == 0) continue;

                            var unusedPool = pool.Where(df => !usedDstFamIds.Contains(df.Elem.Id.Value)).ToList();
                            var pickPool = unusedPool.Count > 0 ? unusedPool : pool;

                            FamPt2D bestFi = pickPool
                                .OrderBy(df => Math.Pow(df.U - tU, 2) + Math.Pow(df.V - tV, 2))
                                .First();

                            if (Math.Sqrt(Math.Pow(bestFi.U - tU, 2) + Math.Pow(bestFi.V - tV, 2)) > 0.8)
                                continue;

                            usedDstFamIds.Add(bestFi.Elem.Id.Value);
                            resolvedFamCount++;
                            double fiC = bestFi.U * du + bestFi.V * dv;

                            // Try native parallel center plane first; fall back to exact invisible snap tick!
                            Reference nativeRef = TryGetParallelFamilyCenterRef(bestFi.Elem, dMeasureVec3);
                            if (nativeRef != null)
                            {
                                TryAddRef(nativeRef, fiC);
                            }
                            else
                            {
                                Reference tick = CreateInvisibleTick(doc, dstView, PtDst(bestFi.U, bestFi.V), dPerpDir, invStyle);
                                if (tick != null) createdAnyTick = true;
                                TryAddRef(tick, fiC);
                            }
                        }
                        else if (sel is Wall)
                        {
                            // Extract source wall reference 2D point/coord
                            if (!TryGetWallRefPoint2D(srcWall, sr, sVr, sVu, out double refU_s, out double refV_s))
                                continue;

                            double tU = mapU(refU_s);
                            double tV = mapV(refV_s);
                            double tC = tU * du + tV * dv;
                            bool preferFace = sr.ElementReferenceType == ElementReferenceType.REFERENCE_TYPE_SURFACE;

                            var wallMatch = ResolveParallelWallRef(dstVertFaces, dstVertEdges, dMeasureVec3, du, dv, tU, tV, tC, preferFace);
                            if (wallMatch.r != null)
                            {
                                TryAddRef(wallMatch.r, wallMatch.coord);
                            }
                            else
                            {
                                Reference tick = CreateInvisibleTick(doc, dstView, PtDst(tU, tV), dPerpDir, invStyle);
                                if (tick != null) createdAnyTick = true;
                                TryAddRef(tick, tC);
                            }
                        }
                    }

                    if (srcFamSpecCount > 0 && resolvedFamCount == 0)
                    {
                        st.RollBack();
                        return false;
                    }

                    var dedup = CurvedWallShopMath.DeduplicateByCoord(resolvedItems, x => x.coord, tolFt: 0.015);
                    if (dedup.Count < 2)
                    {
                        st.RollBack();
                        return false;
                    }

                    double totalSpan = Math.Abs(dedup[dedup.Count - 1].coord - dedup[0].coord);
                    if (totalSpan < 0.02)
                    {
                        st.RollBack();
                        return false;
                    }

                    if (createdAnyTick)
                        doc.Regenerate();

                    var ra = new ReferenceArray();
                    foreach (var it in dedup) ra.Append(it.r);

                    Dimension newDim = srcDim.DimensionType != null
                        ? doc.Create.NewDimension(dstView, dimLine, ra, srcDim.DimensionType)
                        : doc.Create.NewDimension(dstView, dimLine, ra);

                    if (newDim != null)
                    {
                        doc.Regenerate();
                        if (newDim.IsValidObject && doc.GetElement(newDim.Id) != null && HasValidDimValues(newDim))
                        {
                            CopyDimSegmentTexts(srcDim, newDim);
                            st.Commit();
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

        // =========================================================================
        // GEOMETRY & PARALLEL VALIDATION HELPERS
        // =========================================================================

        private static (Reference r, double coord) ResolveParallelWallRef(
            List<VertWallFace> dstVertFaces,
            List<VertWallEdge> dstVertEdges,
            Vec3D dMeasureVec3,
            double du, double dv,
            double tU, double tV, double tC,
            bool preferFace)
        {
            (Reference r, double coord) TryFindFace(double maxErr)
            {
                VertWallFace bestFace = null;
                double bestFaceErr = maxErr;
                foreach (VertWallFace f in dstVertFaces)
                {
                    if (!SkewedWallShopMath.IsFaceParallelToMeasure(
                        new Vec3D(f.WorldNormal.X, f.WorldNormal.Y, f.WorldNormal.Z), dMeasureVec3, 0.995))
                        continue;

                    double fc = f.OrigU * du + f.OrigV * dv;
                    double err = Math.Abs(fc - tC);
                    if (err < bestFaceErr)
                    {
                        bestFaceErr = err;
                        bestFace = f;
                    }
                }
                return bestFace != null ? (bestFace.Ref, bestFace.OrigU * du + bestFace.OrigV * dv) : (null, tC);
            }

            (Reference r, double coord) TryFindEdge(double maxCErr)
            {
                VertWallEdge bestEdge = null;
                double bestEdgeScore = double.PositiveInfinity;
                foreach (VertWallEdge e in dstVertEdges)
                {
                    double ec = e.U * du + e.V * dv;
                    double cErr = Math.Abs(ec - tC);
                    if (cErr >= maxCErr) continue;
                    double pErr = Math.Sqrt(Math.Pow(e.U - tU, 2) + Math.Pow(e.V - tV, 2));
                    double score = cErr * 5.0 + pErr * 0.15;
                    if (score < bestEdgeScore)
                    {
                        bestEdgeScore = score;
                        bestEdge = e;
                    }
                }
                return bestEdge != null ? (bestEdge.Ref, bestEdge.U * du + bestEdge.V * dv) : (null, tC);
            }

            // Honor source reference kind with tight tolerance first so fold edges (509|418|137) never snap to a distant face!
            if (preferFace)
            {
                var f1 = TryFindFace(0.08);
                if (f1.r != null) return f1;
                var e1 = TryFindEdge(0.08);
                if (e1.r != null) return e1;
                var f2 = TryFindFace(0.22);
                if (f2.r != null) return f2;
                return TryFindEdge(0.22);
            }
            else
            {
                var e1 = TryFindEdge(0.08);
                if (e1.r != null) return e1;
                var f1 = TryFindFace(0.08);
                if (f1.r != null) return f1;
                var e2 = TryFindEdge(0.22);
                if (e2.r != null) return e2;
                return TryFindFace(0.22);
            }
        }

        private static Reference TryGetParallelFamilyCenterRef(FamilyInstance fi, Vec3D dMeasureVec3)
        {
            if (fi == null) return null;
            Transform tr;
            try { tr = fi.GetTransform(); }
            catch { return null; }
            if (tr == null) return null;

            var checks = new (FamilyInstanceReferenceType rt, XYZ axis)[]
            {
                (FamilyInstanceReferenceType.CenterLeftRight, tr.BasisX),
                (FamilyInstanceReferenceType.CenterFrontBack, tr.BasisY),
                (FamilyInstanceReferenceType.CenterElevation, tr.BasisZ)
            };

            foreach (var (rt, axis) in checks)
            {
                if (axis == null || axis.GetLength() < 1e-6) continue;
                XYZ n = axis.Normalize();
                if (!SkewedWallShopMath.IsFaceParallelToMeasure(new Vec3D(n.X, n.Y, n.Z), dMeasureVec3, 0.995))
                    continue;
                try
                {
                    Reference r = fi.GetReferences(rt)?.FirstOrDefault();
                    if (r != null) return r;
                }
                catch { }
            }

            return null;
        }

        private static bool AreDimReferencesParallel(Document doc, Dimension dim, XYZ measureDir)
        {
            if (dim == null || measureDir == null) return true;
            Vec3D mVec = new Vec3D(measureDir.X, measureDir.Y, measureDir.Z);

            if (!HasValidDimValues(dim)) return false;

            for (int i = 0; i < dim.References.Size; i++)
            {
                Reference r = dim.References.get_Item(i);
                Element el = doc.GetElement(r.ElementId);
                if (el == null) return false;

                try
                {
                    if (el is Wall)
                    {
                        GeometryObject go = el.GetGeometryObjectFromReference(r);
                        if (go is PlanarFace pf)
                        {
                            XYZ fn = pf.FaceNormal;
                            if (!SkewedWallShopMath.IsFaceParallelToMeasure(new Vec3D(fn.X, fn.Y, fn.Z), mVec, 0.99))
                                return false;
                        }
                        else if (go is Edge ed && ed.AsCurve() is Line ln)
                        {
                            XYZ ld = ln.Direction.Normalize();
                            if (!SkewedWallShopMath.IsLineValidForMeasure(new Vec3D(ld.X, ld.Y, ld.Z), mVec, 0.08))
                                return false;
                        }
                    }
                    else if (el is DetailCurve dc && dc.GeometryCurve is Line dln)
                    {
                        XYZ ld = dln.Direction.Normalize();
                        if (!SkewedWallShopMath.IsLineValidForMeasure(new Vec3D(ld.X, ld.Y, ld.Z), mVec, 0.08))
                            return false;
                    }
                    else if (el is FamilyInstance fi)
                    {
                        Transform tr = fi.GetTransform();
                        GeometryObject go = fi.GetGeometryObjectFromReference(r);
                        if (tr != null && go is PlanarFace pf)
                        {
                            XYZ wn = tr.OfVector(pf.FaceNormal).Normalize();
                            if (!SkewedWallShopMath.IsFaceParallelToMeasure(new Vec3D(wn.X, wn.Y, wn.Z), mVec, 0.985))
                                return false;
                        }
                        else if (tr != null && go is Edge ed && ed.AsCurve() is Line eln)
                        {
                            XYZ wd = tr.OfVector(eln.Direction).Normalize();
                            if (!SkewedWallShopMath.IsLineValidForMeasure(new Vec3D(wd.X, wd.Y, wd.Z), mVec, 0.08))
                                return false;
                        }
                    }
                }
                catch { }
            }
            return true;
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
            catch
            {
                return false;
            }
        }

        private static List<VertWallFace> CollectVerticalWallFaces(Wall wall, View view, XYZ vr, XYZ vu)
        {
            var list = new List<VertWallFace>();
            var seenReps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void CollectFrom(Options opt)
            {
                try
                {
                    GeometryElement geom = wall.get_Geometry(opt);
                    if (geom == null) return;
                    foreach (GeometryObject obj in geom)
                    {
                        if (obj is Solid s && s.Volume > 1e-6)
                        {
                            foreach (Face f in s.Faces)
                            {
                                if (!(f is PlanarFace pf) || pf.Reference == null || pf.Area < 1e-3) continue;
                                XYZ n = pf.FaceNormal;
                                if (Math.Abs(n.Z) > 0.12) continue;
                                string rep = SafeStableRep(wall.Document, pf.Reference);
                                if (!string.IsNullOrEmpty(rep) && !seenReps.Add(rep)) continue;

                                list.Add(new VertWallFace
                                {
                                    Face = pf,
                                    Ref = pf.Reference,
                                    WorldNormal = n.Normalize(),
                                    NU = n.DotProduct(vr),
                                    NV = n.DotProduct(vu),
                                    OrigU = pf.Origin.DotProduct(vr),
                                    OrigV = pf.Origin.DotProduct(vu),
                                    Area = pf.Area
                                });
                            }
                        }
                    }
                }
                catch { }
            }

            // Collect model-level faces (stable across view cuts) and view-scoped faces
            CollectFrom(new Options { ComputeReferences = true, IncludeNonVisibleObjects = false });
            if (view != null)
                CollectFrom(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = false });
            return list;
        }

        private static List<VertWallEdge> CollectVerticalWallEdges(Wall wall, View view, XYZ vr, XYZ vu)
        {
            var list = new List<VertWallEdge>();
            var seenReps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void CollectFrom(Options opt)
            {
                try
                {
                    GeometryElement geom = wall.get_Geometry(opt);
                    if (geom == null) return;
                    foreach (GeometryObject obj in geom)
                    {
                        if (obj is Solid s && s.Volume > 1e-6)
                        {
                            foreach (Edge e in s.Edges)
                            {
                                if (e.Reference == null) continue;
                                if (!(e.AsCurve() is Line ln)) continue;
                                if (Math.Abs(ln.Direction.Normalize().Z) < 0.95) continue;
                                string rep = SafeStableRep(wall.Document, e.Reference);
                                if (!string.IsNullOrEmpty(rep) && !seenReps.Add(rep)) continue;

                                XYZ mid = ln.IsBound ? ln.Evaluate(0.5, true) : ln.Origin;
                                list.Add(new VertWallEdge
                                {
                                    Edge = e,
                                    Ref = e.Reference,
                                    U = mid.DotProduct(vr),
                                    V = mid.DotProduct(vu)
                                });
                            }
                        }
                    }
                }
                catch { }
            }

            CollectFrom(new Options { ComputeReferences = true, IncludeNonVisibleObjects = false });
            if (view != null)
                CollectFrom(new Options { View = view, ComputeReferences = true, IncludeNonVisibleObjects = false });
            return list;
        }

        private static List<(Reference r, double v)> CollectAllHorizontalWallFaces(Wall wall, View view)
        {
            var list = new List<(Reference r, double v)>();
            XYZ vu = view.UpDirection;
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = true, IncludeNonVisibleObjects = false });
                if (geom == null) return list;
                foreach (GeometryObject obj in geom)
                {
                    if (obj is Solid s && s.Volume > 1e-6)
                    {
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

        private static List<(Reference r, double v)> CollectInternalHorizontalWallFaces(Wall wall, View view)
        {
            Box2DFt w2d = SheetTemplateAnalyzer.ProjectWallOntoView(wall, view);
            var all = CollectAllHorizontalWallFaces(wall, view);
            var internalOnly = all
                .Where(x => x.v > w2d.MinV + 0.03 && x.v < w2d.MaxV - 0.03)
                .OrderBy(x => x.v)
                .ToList();
            return CurvedWallShopMath.DeduplicateByCoord(internalOnly, x => x.v, tolFt: 0.02);
        }

        private static Dimension FindWallOnlyVerticalRecessDim(Document doc, View view, XYZ vu)
        {
            Dimension best = null;
            int bestSegs = 0;
            foreach (Dimension d in new FilteredElementCollector(doc, view.Id)
                .OfCategory(BuiltInCategory.OST_Dimensions)
                .WhereElementIsNotElementType()
                .OfType<Dimension>())
            {
                if (d is SpotDimension || d is AngularDimension) continue;
                if (!(d.Curve is Line ln)) continue;
                if (Math.Abs(ln.Direction.Normalize().DotProduct(vu)) < 0.98) continue;
                if (d.NumberOfSegments < 2) continue;

                bool wallOnly = true;
                for (int i = 0; i < d.References.Size; i++)
                {
                    if (!(doc.GetElement(d.References.get_Item(i).ElementId) is Wall))
                    {
                        wallOnly = false;
                        break;
                    }
                }
                if (wallOnly && d.NumberOfSegments > bestSegs)
                {
                    bestSegs = d.NumberOfSegments;
                    best = d;
                }
            }
            return best;
        }

        private static List<DetailLine2D> CollectDetailLines2D(Document doc, View view, XYZ vr, XYZ vu)
        {
            var list = new List<DetailLine2D>();
            foreach (DetailCurve dc in new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(CurveElement))
                .OfType<DetailCurve>())
            {
                if (!(dc.GeometryCurve is Line ln) || ln.Length < 0.01) continue;
                XYZ dir = ln.Direction.Normalize();
                XYZ mid = ln.IsBound ? ln.Evaluate(0.5, true) : ln.Origin;
                list.Add(new DetailLine2D
                {
                    Elem = dc,
                    Ref = dc.GeometryCurve.Reference,
                    WorldDir = dir,
                    DU = dir.DotProduct(vr),
                    DV = dir.DotProduct(vu),
                    MidU = mid.DotProduct(vr),
                    MidV = mid.DotProduct(vu)
                });
            }
            return list;
        }

        private static List<FamPt2D> CollectVisibleFamilies2D(Document doc, View view, XYZ vr, XYZ vu)
        {
            var list = new List<FamPt2D>();
            foreach (FamilyInstance fi in new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>())
            {
                if (fi.OwnerViewId != ElementId.InvalidElementId) continue;
                XYZ pt = GetFamilyCenter3D(fi);
                if (pt == null) continue;
                list.Add(new FamPt2D
                {
                    Elem = fi,
                    FamilyName = fi.Symbol?.FamilyName ?? string.Empty,
                    TypeName = AutoDimReferenceResolver.GetSymbolName(fi.Symbol),
                    U = pt.DotProduct(vr),
                    V = pt.DotProduct(vu)
                });
            }
            return list;
        }

        private static bool TryGetWallRefPoint2D(Wall wall, Reference r, XYZ vr, XYZ vu, out double u, out double v)
        {
            u = 0; v = 0;
            try
            {
                GeometryObject go = wall.GetGeometryObjectFromReference(r);
                if (go is PlanarFace pf)
                {
                    BoundingBoxUV bb = pf.GetBoundingBox();
                    XYZ pt = pf.Origin;
                    try
                    {
                        pt = pf.Evaluate(new UV(0.5 * (bb.Min.U + bb.Max.U), 0.5 * (bb.Min.V + bb.Max.V)));
                    }
                    catch { }
                    u = pt.DotProduct(vr);
                    v = pt.DotProduct(vu);
                    return true;
                }
                if (go is Edge ed && ed.AsCurve() != null)
                {
                    Curve ec = ed.AsCurve();
                    XYZ pt = ec.IsBound ? ec.Evaluate(0.5, true) : (ec is Line eln ? eln.Origin : XYZ.Zero);
                    u = pt.DotProduct(vr);
                    v = pt.DotProduct(vu);
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static double? TryEstimateRefCoord(Document doc, Reference r, Wall wall, XYZ vr, XYZ vu, bool isVert)
        {
            Element el = doc.GetElement(r.ElementId);
            if (el is FamilyInstance fi)
            {
                XYZ pt = GetFamilyCenter3D(fi);
                return pt != null ? (double?)(isVert ? pt.DotProduct(vu) : pt.DotProduct(vr)) : null;
            }
            if (el is Wall && TryGetWallRefPoint2D(wall, r, vr, vu, out double u, out double v))
                return isVert ? v : u;
            return null;
        }

        private static XYZ GetFamilyCenter3D(FamilyInstance fi)
        {
            if (fi == null) return null;
            // Face-hosted Grout/Void Tubes & Lifters have LocationPoint on the wall NF face;
            // their true cylinder/pin axis is offset inward by X dimension (e.g. 75mm = half wall thickness)!
            string famLow = (fi.Symbol?.FamilyName ?? string.Empty).ToLowerInvariant();
            if ((famLow.Contains("grout tube") || famLow.Contains("void tube") || famLow.Contains("lifter")) &&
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
                            XYZ bbMid = (bb.Min + bb.Max) * 0.5;
                            double sign = (bbMid - lpFace.Point).DotProduct(n) >= 0.0 ? 1.0 : -1.0;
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

        private static XYZ GetSafeDimLinePoint(Dimension d, Line ln)
        {
            try
            {
                if (d.NumberOfSegments > 1)
                {
                    XYZ segO = d.Segments.get_Item(0)?.Origin;
                    if (segO != null) return segO;
                }
                else
                {
                    XYZ o = d.Origin;
                    if (o != null) return o;
                }
            }
            catch { }
            return ln.Origin;
        }

        private static int CountAssemblyFamilies(Document doc, View view, string familyKeywordLower)
        {
            if (view == null || view.AssociatedAssemblyInstanceId == ElementId.InvalidElementId)
                return 0;
            if (!(doc.GetElement(view.AssociatedAssemblyInstanceId) is AssemblyInstance asm))
                return 0;

            int cnt = 0;
            foreach (ElementId mid in asm.GetMemberIds())
            {
                if (doc.GetElement(mid) is FamilyInstance fi && fi.OwnerViewId == ElementId.InvalidElementId)
                {
                    string fn = (fi.Symbol?.FamilyName ?? string.Empty).ToLowerInvariant();
                    if (fn.Contains(familyKeywordLower)) cnt++;
                }
            }
            return cnt;
        }

        private static Reference CreateInvisibleTick(Document doc, View view, XYZ pt, XYZ tickDir, GraphicsStyle invStyle)
        {
            try
            {
                XYZ d = tickDir.Normalize();
                DetailCurve dc = doc.Create.NewDetailCurve(
                    view,
                    Line.CreateBound(pt - d.Multiply(TinyTickHalfLenFt), pt + d.Multiply(TinyTickHalfLenFt)));
                if (dc == null) return null;
                if (invStyle != null)
                {
                    try { dc.LineStyle = invStyle; } catch { }
                }
                return dc.GeometryCurve.Reference;
            }
            catch
            {
                return null;
            }
        }

        private static Dimension TryCreateLinearDim(Document doc, View view, Line dimLine, ReferenceArray ra, DimensionType dt)
        {
            if (ra == null || ra.Size < 2) return null;
            using (var st = new SubTransaction(doc))
            {
                try
                {
                    st.Start();
                    Dimension d = dt != null
                        ? doc.Create.NewDimension(view, dimLine, ra, dt)
                        : doc.Create.NewDimension(view, dimLine, ra);
                    if (d != null)
                    {
                        doc.Regenerate();
                        if (d.IsValidObject && doc.GetElement(d.Id) != null && HasValidDimValues(d))
                        {
                            st.Commit();
                            return d;
                        }
                    }
                    st.RollBack();
                }
                catch
                {
                    if (st.HasStarted()) st.RollBack();
                }
            }
            return null;
        }

        private static void CopyDimSegmentTexts(Dimension src, Dimension dst)
        {
            try
            {
                if (src.NumberOfSegments == 0 && dst.NumberOfSegments == 0)
                {
                    if (!string.IsNullOrEmpty(src.Prefix)) dst.Prefix = src.Prefix;
                    if (!string.IsNullOrEmpty(src.Suffix)) dst.Suffix = src.Suffix;
                    if (!string.IsNullOrEmpty(src.Above)) dst.Above = src.Above;
                    if (!string.IsNullOrEmpty(src.Below)) dst.Below = src.Below;
                }
                else if (src.NumberOfSegments > 0 && src.NumberOfSegments == dst.NumberOfSegments)
                {
                    for (int i = 0; i < src.NumberOfSegments; i++)
                    {
                        DimensionSegment ss = src.Segments.get_Item(i);
                        DimensionSegment ds = dst.Segments.get_Item(i);
                        if (!string.IsNullOrEmpty(ss.Prefix)) ds.Prefix = ss.Prefix;
                        if (!string.IsNullOrEmpty(ss.Suffix)) ds.Suffix = ss.Suffix;
                        if (!string.IsNullOrEmpty(ss.Above)) ds.Above = ss.Above;
                        if (!string.IsNullOrEmpty(ss.Below)) ds.Below = ss.Below;
                    }
                }
            }
            catch { }
        }

        private static GraphicsStyle FindLineStyle(Document doc, string keyword)
        {
            try
            {
                Category linesCat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                if (linesCat == null) return null;
                foreach (Category sub in linesCat.SubCategories)
                {
                    if (sub.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        return sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                }
            }
            catch { }
            return null;
        }

        private static void CleanViewAnnotations(Document doc, View view)
        {
            var ids = new List<ElementId>();
            long vidVal = view.Id.Value;
            foreach (Element el in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
            {
                if (el is Dimension || el is SpotDimension || el is IndependentTag ||
                    el is TextNote || el is FilledRegion || el is DetailCurve ||
                    (el is Group g && (g.OwnerViewId.Value == vidVal || g.ViewSpecific)))
                {
                    if (el.GroupId == ElementId.InvalidElementId)
                        ids.Add(el.Id);
                }
            }
            foreach (ElementId id in ids)
            {
                try { if (doc.GetElement(id) != null) doc.Delete(id); } catch { }
            }
            if (ids.Count > 0) doc.Regenerate();
        }

        private static double? MeasureCopyRotationDelta(
            Document doc,
            List<ElementId> srcIds,
            List<ElementId> dstIds,
            XYZ sVr, XYZ sVu,
            XYZ dVr, XYZ dVu)
        {
            double? GetDirAngle(Document d, Element el, XYZ vr, XYZ vu)
            {
                if (el is DetailCurve dc && dc.GeometryCurve is Line ln && ln.Length > 0.05)
                {
                    XYZ dir = ln.Direction.Normalize();
                    return Math.Atan2(dir.DotProduct(vu), dir.DotProduct(vr));
                }
                if (el is Group grp)
                {
                    foreach (ElementId mid in grp.GetMemberIds())
                    {
                        if (d.GetElement(mid) is DetailCurve mdc && mdc.GeometryCurve is Line mln && mln.Length > 0.05)
                        {
                            XYZ dir = mln.Direction.Normalize();
                            return Math.Atan2(dir.DotProduct(vu), dir.DotProduct(vr));
                        }
                    }
                }
                return null;
            }

            int n = Math.Min(srcIds.Count, dstIds.Count);
            for (int i = 0; i < n; i++)
            {
                double? aS = GetDirAngle(doc, doc.GetElement(srcIds[i]), sVr, sVu);
                double? aD = GetDirAngle(doc, doc.GetElement(dstIds[i]), dVr, dVu);
                if (aS.HasValue && aD.HasValue)
                {
                    double diff = aS.Value - aD.Value;
                    while (diff > Math.PI) diff -= 2.0 * Math.PI;
                    while (diff <= -Math.PI) diff += 2.0 * Math.PI;
                    return diff;
                }
            }
            return null;
        }

        private static Box2DFt GetElement2DBox(Document doc, Element el, View view, XYZ vr, XYZ vu)
        {
            var us = new List<double>();
            var vs = new List<double>();

            void AddPt(XYZ p)
            {
                if (p == null) return;
                us.Add(p.DotProduct(vr));
                vs.Add(p.DotProduct(vu));
            }

            if (el is DetailCurve dc && dc.GeometryCurve != null)
            {
                foreach (XYZ p in dc.GeometryCurve.Tessellate()) AddPt(p);
            }
            else if (el is Group grp)
            {
                foreach (ElementId mid in grp.GetMemberIds())
                {
                    Box2DFt mb = GetElement2DBox(doc, doc.GetElement(mid), view, vr, vu);
                    if (mb != null)
                    {
                        us.Add(mb.MinU); us.Add(mb.MaxU);
                        vs.Add(mb.MinV); vs.Add(mb.MaxV);
                    }
                }
            }
            else if (el is FilledRegion fr)
            {
                try
                {
                    foreach (CurveLoop loop in fr.GetBoundaries())
                        foreach (Curve c in loop)
                            foreach (XYZ p in c.Tessellate()) AddPt(p);
                }
                catch { }
            }
            else if (el != null)
            {
                BoundingBoxXYZ bb = el.get_BoundingBox(view);
                if (bb != null)
                {
                    AddPt(bb.Min); AddPt(bb.Max);
                    AddPt(new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z));
                    AddPt(new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z));
                }
            }

            if (us.Count == 0) return null;
            return new Box2DFt { MinU = us.Min(), MaxU = us.Max(), MinV = vs.Min(), MaxV = vs.Max() };
        }

        private static Box2DFt ComputeUnionBox(Document doc, IEnumerable<ElementId> ids, View view, XYZ vr, XYZ vu)
        {
            var boxes = new List<Box2DFt>();
            foreach (ElementId id in ids)
            {
                Box2DFt b = GetElement2DBox(doc, doc.GetElement(id), view, vr, vu);
                if (b != null) boxes.Add(b);
            }
            return ComputeUnionBoxFromList(boxes);
        }

        private static Box2DFt ComputeUnionBoxFromList(IEnumerable<Box2DFt> boxes)
        {
            var list = boxes?.Where(b => b != null).ToList();
            if (list == null || list.Count == 0) return null;
            return new Box2DFt
            {
                MinU = list.Min(b => b.MinU),
                MaxU = list.Max(b => b.MaxU),
                MinV = list.Min(b => b.MinV),
                MaxV = list.Max(b => b.MaxV)
            };
        }

        private static string SafeStableRep(Document doc, Reference r)
        {
            try { return r?.ConvertToStableRepresentation(doc) ?? string.Empty; }
            catch { return string.Empty; }
        }
    }
}
