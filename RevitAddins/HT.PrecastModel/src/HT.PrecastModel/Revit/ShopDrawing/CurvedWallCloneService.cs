using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.AutoDim;

namespace HT.PrecastModel.Revit.ShopDrawing
{
    /// <summary>
    /// Dedicated Package 3 (Full Clone 3.0) engine for CURVED Precast Walls (DB.Arc).
    /// Activated ONLY when both template and target walls are curved, guaranteeing 100% zero regression
    /// on all straight-wall shop drawings.
    ///
    /// Implements Option 1 (Full Automation):
    /// - Elevation views (PLAN1 / REO): Runs base clone + 4 targeted curved-wall refinements
    ///   (dedup 0 mm stacked Bracing Props, restore angled Ferrule ZF top dim, exact Grout Tube 700 mm height,
    ///    and curved-edge red Dummy Joint FF vertical chain).
    /// - Horizontal top-down curved sections (SECTION A / SECTION B):
    ///   Synthesizes exact target-arc 2D construction lines (1 HIDDEN bounding box + tube/lifter crosshairs,
    ///   Run Length radial center lines), clones TextNotes &amp; callout leaders in polar/arc coordinates,
    ///   and generates ALL curved section dimensions:
    ///   * Angular overall (90 deg / target sweep)
    ///   * Radial inner &amp; outer (R 1775 / R 1925 via live Linear Dimension with Prefix = "R ")
    ///   * ArcLength overall &amp; chains (3024, 340|802|739|752|390, 323|820|739|752|390 via concentric
    ///     AngularDimension with exact mm ValueOverride L = R * theta + zero-width space)
    ///   * Wall thickness (150), Top horizontal projected chains (2722, 106|2510|106, Lifters, Tubes),
    ///     Left/Right vertical depth chains (670, 106|564, Lifters), per-tube internal depth chains
    ///     (109|561, 253|417, 290|380), and per-tube radial face offset (75).
    /// </summary>
    public static class CurvedWallCloneService
    {
        private const double TinyTickHalfLenFt = 0.005; // ~1.5 mm invisible snap tick

        private sealed class SilentDuplicateHandler : IDuplicateTypeNamesHandler
        {
            public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args)
                => DuplicateTypeAction.UseDestinationTypes;
        }

        private sealed class SectionAccessoryPt
        {
            public FamilyInstance Elem { get; set; }
            public string FamilyName { get; set; } = string.Empty;
            public string TypeName { get; set; } = string.Empty;
            public double U { get; set; }
            public double V { get; set; }
            public double Theta { get; set; }
            public double Radius { get; set; }
            public bool IsTube { get; set; }
            public bool IsLifter { get; set; }
            public bool IsFerrule { get; set; }
        }

        public static bool IsCurvedWall(Wall wall)
            => (wall?.Location as LocationCurve)?.Curve is Arc;

        public static ViewCloneCounts CloneCurvedViewPair(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            ShopDrawingRunOptions opts)
        {
            if (doc == null || srcView == null || dstView == null || srcWall == null || dstWall == null || opts == null)
                return new ViewCloneCounts();

            bool isTopDown = Math.Abs(dstView.ViewDirection.Z) > 0.85;
            if (!isTopDown)
            {
                // Elevation views (PLAN1 / REO): run proven base clone, then apply 4 curved-elevation refinements
                ViewCloneCounts counts = ShopDrawingCloneService.CloneSingleViewPair(
                    doc, srcView, dstView, srcWall, dstWall, opts);

                if (opts.CloneDimensions && !counts.RolledBack)
                {
                    int deltaDims = RefineCurvedElevationDims(doc, srcView, dstView, srcWall, dstWall);
                    counts.ClonedDims = Math.Max(0, counts.ClonedDims + deltaDims);
                }
                return counts;
            }

            // Top-down horizontal curved section (SECTION A / SECTION B)
            return CloneCurvedHorizontalSectionView(doc, srcView, dstView, srcWall, dstWall, opts);
        }

        // =========================================================================
        // PART A: CURVED ELEVATION REFINEMENTS (PLAN1)
        // =========================================================================

        private static int RefineCurvedElevationDims(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall)
        {
            int deltaCount = 0;
            XYZ vr = dstView.RightDirection;
            XYZ vu = dstView.UpDirection;
            XYZ vd = dstView.ViewDirection;
            double dPlane = dstView.Origin.DotProduct(vd);

            Box2DFt srcW2D = SheetTemplateAnalyzer.ProjectWallOntoView(srcWall, srcView);
            Box2DFt dstW2D = SheetTemplateAnalyzer.ProjectWallOntoView(dstWall, dstView);
            if (dstW2D.Width < 0.2 || dstW2D.Height < 0.2)
                return 0;

            GraphicsStyle invStyle = FindLineStyle(doc, "invisible");

            XYZ PtOnView(double u, double v) => vr.Multiply(u) + vu.Multiply(v) + vd.Multiply(dPlane);

            AssemblyInstance dstAsm = dstView.AssociatedAssemblyInstanceId != ElementId.InvalidElementId
                ? doc.GetElement(dstView.AssociatedAssemblyInstanceId) as AssemblyInstance
                : null;
            var dstMembers = new List<FamilyInstance>();
            if (dstAsm != null)
            {
                foreach (ElementId mid in dstAsm.GetMemberIds())
                {
                    if (doc.GetElement(mid) is FamilyInstance fi && fi.OwnerViewId == ElementId.InvalidElementId)
                        dstMembers.Add(fi);
                }
            }

            // Collect 2D G central panel in dstView if present
            FamilyInstance gCentral = new FilteredElementCollector(doc, dstView.Id)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>()
                .FirstOrDefault(fi => (fi.Symbol?.FamilyName ?? string.Empty).IndexOf("central", StringComparison.OrdinalIgnoreCase) >= 0);

            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    // --- FIX 1: Deduplicate 0 mm segments on horizontal Bracing Prop / stacked accessory dims ---
                    var dstDims = new FilteredElementCollector(doc, dstView.Id)
                        .OfCategory(BuiltInCategory.OST_Dimensions)
                        .WhereElementIsNotElementType()
                        .OfType<Dimension>()
                        .Where(d => !(d is SpotDimension) && d.NumberOfSegments >= 3 && d.Curve is Line)
                        .ToList();

                    foreach (Dimension d in dstDims)
                    {
                        Line ln = (Line)d.Curve;
                        if (Math.Abs(ln.Direction.Normalize().DotProduct(vr)) < 0.98) continue;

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

                        // Keep only unique references separated along U by >= 0.03 ft (~9 mm)
                        var refEntries = new List<(Reference r, double u)>();
                        for (int i = 0; i < d.References.Size; i++)
                        {
                            Reference r = d.References.get_Item(i);
                            double? uCoord = EstimateRefCoordOnElevation(doc, r, dstWall, dstW2D, vr, vu, isVert: false);
                            if (uCoord.HasValue)
                                refEntries.Add((r, uCoord.Value));
                        }

                        var dedup = CurvedWallShopMath.DeduplicateByCoord(refEntries, x => x.u, tolFt: 0.03);
                        if (dedup.Count >= 2 && dedup.Count < refEntries.Count)
                        {
                            double vDim = ln.Origin.DotProduct(vu);
                            DimensionType dt = d.DimensionType;
                            Line newLine = Line.CreateBound(PtOnView(dstW2D.MinU - 0.5, vDim), PtOnView(dstW2D.MaxU + 0.5, vDim));
                            var ra = new ReferenceArray();
                            foreach (var e in dedup) ra.Append(e.r);

                            Dimension rebuilt = TryCreateLinearDim(doc, dstView, newLine, ra, dt);
                            if (rebuilt != null)
                            {
                                doc.Delete(d.Id);
                                doc.Regenerate();
                            }
                        }
                    }

                    // --- FIX 2: Restore missing top angled-Ferrule horizontal dim (e.g. 255 | 2247 | 221 on FZ2096ZF) ---
                    var srcDims = new FilteredElementCollector(doc, srcView.Id)
                        .OfCategory(BuiltInCategory.OST_Dimensions)
                        .WhereElementIsNotElementType()
                        .OfType<Dimension>()
                        .Where(d => !(d is SpotDimension) && d.Curve is Line)
                        .ToList();

                    XYZ sVr = srcView.RightDirection, sVu = srcView.UpDirection;
                    foreach (Dimension sd in srcDims)
                    {
                        Line sln = (Line)sd.Curve;
                        if (Math.Abs(sln.Direction.Normalize().DotProduct(sVr)) < 0.98) continue;

                        // Check if sd references angled FZ2096ZF ferrules (typically 2 ferrules near top)
                        var srcZfRefs = new List<FamilyInstance>();
                        for (int i = 0; i < sd.References.Size; i++)
                        {
                            if (doc.GetElement(sd.References.get_Item(i).ElementId) is FamilyInstance fi)
                            {
                                string tn = AutoDimReferenceResolver.GetSymbolName(fi.Symbol);
                                if (tn.IndexOf("ZF", StringComparison.OrdinalIgnoreCase) >= 0)
                                    srcZfRefs.Add(fi);
                            }
                        }
                        if (srcZfRefs.Count < 2) continue;

                        double vOffFromTop = sln.Origin.DotProduct(sVu) - srcW2D.MaxV;
                        double targetV = dstW2D.MaxV + vOffFromTop;

                        // Check if dstView already has a horizontal dim near targetV
                        bool alreadyExists = new FilteredElementCollector(doc, dstView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>()
                            .Any(dd => dd.Curve is Line dln &&
                                       Math.Abs(dln.Direction.Normalize().DotProduct(vr)) >= 0.98 &&
                                       Math.Abs(dln.Origin.DotProduct(vu) - targetV) < 0.18);
                        if (alreadyExists) continue;

                        var dstZfs = dstMembers
                            .Where(fi => AutoDimReferenceResolver.GetSymbolName(fi.Symbol).IndexOf("ZF", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                         fi.Location is LocationPoint)
                            .Select(fi => (fi, u: ((LocationPoint)fi.Location).Point.DotProduct(vr), v: ((LocationPoint)fi.Location).Point.DotProduct(vu)))
                            .OrderBy(x => x.u)
                            .ToList();
                        dstZfs = CurvedWallShopMath.DeduplicateByCoord(dstZfs, x => x.u, tolFt: 0.05);

                        if (dstZfs.Count >= 2)
                        {
                            var ra = new ReferenceArray();
                            Reference leftTick = CreateInvisibleTick(doc, dstView, PtOnView(dstW2D.MinU, dstZfs[0].v), vu, invStyle);
                            Reference rightTick = CreateInvisibleTick(doc, dstView, PtOnView(dstW2D.MaxU, dstZfs[dstZfs.Count - 1].v), vu, invStyle);
                            if (leftTick != null) ra.Append(leftTick);
                            foreach (var zf in dstZfs)
                            {
                                Reference rTick = CreateInvisibleTick(doc, dstView, PtOnView(zf.u, zf.v), vu, invStyle);
                                if (rTick != null) ra.Append(rTick);
                            }
                            if (rightTick != null) ra.Append(rightTick);

                            Line dimLine = Line.CreateBound(PtOnView(dstW2D.MinU - 0.5, targetV), PtOnView(dstW2D.MaxU + 0.5, targetV));
                            Dimension nd = TryCreateLinearDim(doc, dstView, dimLine, ra, sd.DimensionType);
                            if (nd != null) deltaCount++;
                        }
                    }

                    // --- FIX 3: Fix tilted Grout Tube vertical dim (726 -> 700 mm using exact stableSuffix) ---
                    foreach (Dimension sd in srcDims)
                    {
                        Line sln = (Line)sd.Curve;
                        if (Math.Abs(sln.Direction.Normalize().DotProduct(sVu)) < 0.98 || sd.NumberOfSegments != 0 || !sd.Value.HasValue)
                            continue;

                        FamilyInstance srcGrout = null;
                        string srcGroutSuffix = string.Empty;
                        for (int i = 0; i < sd.References.Size; i++)
                        {
                            Reference r = sd.References.get_Item(i);
                            if (doc.GetElement(r.ElementId) is FamilyInstance fi &&
                                (fi.Symbol?.FamilyName ?? string.Empty).IndexOf("grout tube", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                srcGrout = fi;
                                string rep = SafeStableRep(doc, r);
                                int instIdx = rep.IndexOf(":INSTANCE:", StringComparison.Ordinal);
                                if (instIdx >= 0)
                                {
                                    string after = rep.Substring(instIdx + ":INSTANCE:".Length);
                                    string[] parts = after.Split(':');
                                    if (parts.Length >= 2)
                                        srcGroutSuffix = string.Join(":", parts.Skip(1));
                                }
                                break;
                            }
                        }
                        if (srcGrout == null || string.IsNullOrEmpty(srcGroutSuffix)) continue;

                        double srcValFt = sd.Value.Value;
                        double uOffFromRight = sln.Origin.DotProduct(sVr) - srcW2D.MaxU;
                        double targetU = dstW2D.MaxU + uOffFromRight;

                        // Match ONLY the Grout Tube vertical dim (bottom half of wall & referencing Grout Tube, never Void Tube 600!)
                        Dimension badDstDim = new FilteredElementCollector(doc, dstView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>()
                            .FirstOrDefault(dd =>
                            {
                                if (dd.NumberOfSegments != 0 || !dd.Value.HasValue || !(dd.Curve is Line dln))
                                    return false;
                                if (Math.Abs(dln.Direction.Normalize().DotProduct(vu)) < 0.98)
                                    return false;
                                if (Math.Abs(dln.Origin.DotProduct(vr) - targetU) >= 0.25)
                                    return false;
                                if (Math.Abs(dd.Value.Value - srcValFt) <= (10.0 / 304.8))
                                    return false;
                                bool refsGrout = false;
                                for (int ri = 0; ri < dd.References.Size; ri++)
                                {
                                    if (doc.GetElement(dd.References.get_Item(ri).ElementId) is FamilyInstance rfi &&
                                        (rfi.Symbol?.FamilyName ?? string.Empty).IndexOf("grout tube", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        refsGrout = true;
                                        break;
                                    }
                                }
                                return refsGrout;
                            });

                        if (badDstDim != null)
                        {
                            FamilyInstance dstGrout = dstMembers
                                .Where(fi => (fi.Symbol?.FamilyName ?? string.Empty).IndexOf("grout tube", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                             fi.Location is LocationPoint)
                                .OrderByDescending(fi => ((LocationPoint)fi.Location).Point.DotProduct(vr))
                                .FirstOrDefault();

                            if (dstGrout != null && dstGrout.Symbol != null)
                            {
                                Reference rTop = null;
                                try
                                {
                                    rTop = Reference.ParseFromStableRepresentation(
                                        doc, $"{dstGrout.UniqueId}:0:INSTANCE:{dstGrout.Symbol.UniqueId}:{srcGroutSuffix}");
                                }
                                catch { }

                                if (rTop != null)
                                {
                                    Reference rBot = FindWallHorizFaceOrEdgeRef(dstWall, dstView, dstW2D.MinV);
                                    if (rBot != null)
                                    {
                                        var ra = new ReferenceArray();
                                        ra.Append(rBot);
                                        ra.Append(rTop);
                                        Line dimLine = Line.CreateBound(PtOnView(targetU, dstW2D.MinV - 0.5), PtOnView(targetU, dstW2D.MaxV + 0.5));
                                        Dimension fixedDim = TryCreateLinearDim(doc, dstView, dimLine, ra, badDstDim.DimensionType);
                                        if (fixedDim != null && fixedDim.Value.HasValue &&
                                            Math.Abs(fixedDim.Value.Value - srcValFt) < (10.0 / 304.8))
                                        {
                                            doc.Delete(badDstDim.Id);
                                            doc.Regenerate();
                                        }
                                        else if (fixedDim != null)
                                        {
                                            doc.Delete(fixedDim.Id);
                                        }
                                    }
                                }
                            }
                        }
                    }

                    // --- FIX 4: Restore red DUMMY JOINT FF 3-segment vertical dim on curved wall (e.g. 1810 | 40 | 1330) ---
                    foreach (Dimension sd in srcDims)
                    {
                        Line sln = (Line)sd.Curve;
                        if (Math.Abs(sln.Direction.Normalize().DotProduct(sVu)) < 0.98 || sd.NumberOfSegments != 3)
                            continue;

                        // Check if middle segment is a narrow dummy joint (20..80 mm) and all refs are Wall
                        var segVals = new List<double>();
                        for (int i = 0; i < sd.NumberOfSegments; i++)
                            segVals.Add((sd.Segments.get_Item(i)?.Value ?? 0.0) * 304.8);
                        if (segVals.Count != 3 || segVals[1] < 20.0 || segVals[1] > 80.0) continue;

                        bool allWall = true;
                        for (int i = 0; i < sd.References.Size; i++)
                        {
                            if (!(doc.GetElement(sd.References.get_Item(i).ElementId) is Wall))
                            {
                                allWall = false;
                                break;
                            }
                        }
                        if (!allWall) continue;

                        double uOffFromRight = sln.Origin.DotProduct(sVr) - srcW2D.MaxU;
                        double targetU = dstW2D.MaxU + uOffFromRight;

                        // Find collapsed 1-segment dim at same targetU (e.g. 3180 red dim)
                        Dimension collapsed = new FilteredElementCollector(doc, dstView.Id)
                            .OfCategory(BuiltInCategory.OST_Dimensions)
                            .WhereElementIsNotElementType()
                            .OfType<Dimension>()
                            .FirstOrDefault(dd => dd.NumberOfSegments == 0 &&
                                                  dd.Curve is Line dln &&
                                                  Math.Abs(dln.Direction.Normalize().DotProduct(vu)) >= 0.98 &&
                                                  Math.Abs(dln.Origin.DotProduct(vr) - targetU) < 0.25);

                        if (collapsed == null) continue;

                        // Scan dstWall horizontal curved/straight edges for the ~40 mm dummy joint band
                        var (djLowV, djHighV) = FindCurvedWallDummyJointBandV(dstWall, dstView, dstW2D, segVals[1] / 304.8);
                        if (djLowV.HasValue && djHighV.HasValue)
                        {
                            Reference rBot = FindWallHorizFaceOrEdgeRef(dstWall, dstView, dstW2D.MinV)
                                ?? CreateInvisibleTick(doc, dstView, PtOnView(dstW2D.MaxU, dstW2D.MinV), vr, invStyle);
                            Reference rTop = FindWallHorizFaceOrEdgeRef(dstWall, dstView, dstW2D.MaxV)
                                ?? CreateInvisibleTick(doc, dstView, PtOnView(dstW2D.MaxU, dstW2D.MaxV), vr, invStyle);
                            Reference rDjLow = CreateInvisibleTick(doc, dstView, PtOnView(dstW2D.MaxU, djLowV.Value), vr, invStyle);
                            Reference rDjHigh = CreateInvisibleTick(doc, dstView, PtOnView(dstW2D.MaxU, djHighV.Value), vr, invStyle);

                            if (rBot != null && rTop != null && rDjLow != null && rDjHigh != null)
                            {
                                var ra = new ReferenceArray();
                                ra.Append(rBot);
                                ra.Append(rDjLow);
                                ra.Append(rDjHigh);
                                ra.Append(rTop);
                                Line dimLine = Line.CreateBound(PtOnView(targetU, dstW2D.MinV - 0.5), PtOnView(targetU, dstW2D.MaxV + 0.5));
                                Dimension rebuilt = TryCreateLinearDim(doc, dstView, dimLine, ra, sd.DimensionType);
                                if (rebuilt != null && rebuilt.NumberOfSegments == 3)
                                {
                                    doc.Delete(collapsed.Id);
                                    doc.Regenerate();
                                }
                                else if (rebuilt != null)
                                {
                                    doc.Delete(rebuilt.Id);
                                }
                            }
                        }
                    }

                    doc.Regenerate();
                    st.Commit();
                }
                catch
                {
                    if (st.HasStarted()) st.RollBack();
                }
            }

            return deltaCount;
        }

        private static (double? lowV, double? highV) FindCurvedWallDummyJointBandV(
            Wall wall,
            View view,
            Box2DFt wall2D,
            double expectedGapFt)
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
                                if (vm > wall2D.MinV + 0.3 && vm < wall2D.MaxV - 0.3)
                                    zVals.Add(vm);
                            }
                        }
                    }
                }
            }
            catch { }

            var distinct = CurvedWallShopMath.DeduplicateByCoord(zVals, z => z, tolFt: 0.008);
            // A chamfered 40 mm dummy joint typically has outer pair (low, high) spaced ~expectedGapFt
            // (with 2 inner chamfer edges ~12 mm inside). Pick the pair closest to expectedGapFt!
            double bestErr = double.MaxValue;
            double? bestLow = null, bestHigh = null;
            for (int i = 0; i < distinct.Count; i++)
            {
                for (int j = i + 1; j < distinct.Count; j++)
                {
                    double gap = distinct[j] - distinct[i];
                    double err = Math.Abs(gap - expectedGapFt);
                    if (err < 0.025 && err < bestErr) // within ~7.5 mm of template dummy joint width
                    {
                        bestErr = err;
                        bestLow = distinct[i];
                        bestHigh = distinct[j];
                    }
                }
            }
            return (bestLow, bestHigh);
        }

        private static Reference FindWallHorizFaceOrEdgeRef(Wall wall, View view, double targetV)
        {
            XYZ vu = view.UpDirection;
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { View = view, ComputeReferences = true });
                if (geom == null) return null;
                foreach (GeometryObject obj in geom)
                {
                    if (!(obj is Solid s) || s.Faces.Size == 0) continue;
                    foreach (Face f in s.Faces)
                    {
                        if (f is PlanarFace pf && pf.Reference != null &&
                            Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(vu)) - 1.0) < 0.01 &&
                            Math.Abs(pf.Origin.DotProduct(vu) - targetV) < 0.02)
                        {
                            return pf.Reference;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static double? EstimateRefCoordOnElevation(
            Document doc,
            Reference r,
            Wall wall,
            Box2DFt wall2D,
            XYZ vr,
            XYZ vu,
            bool isVert)
        {
            XYZ axis = isVert ? vu : vr;
            try
            {
                if (r.GlobalPoint != null) return r.GlobalPoint.DotProduct(axis);
            }
            catch { }

            Element el = doc.GetElement(r.ElementId);
            if (el == null) return null;
            if (el is FamilyInstance fi)
            {
                if (fi.Location is LocationPoint lp && lp.Point != null)
                    return lp.Point.DotProduct(axis);
                BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                if (bb != null) return ((bb.Min + bb.Max) * 0.5).DotProduct(axis);
            }
            else if (el is Wall)
            {
                try
                {
                    GeometryObject go = wall.GetGeometryObjectFromReference(r);
                    if (go is Edge e && e.AsCurve() != null)
                    {
                        Curve c = e.AsCurve();
                        return ((c.GetEndPoint(0) + c.GetEndPoint(1)) * 0.5).DotProduct(axis);
                    }
                    if (go is PlanarFace pf)
                        return pf.Origin.DotProduct(axis);
                }
                catch { }
            }
            return null;
        }

        // =========================================================================
        // PART B: CURVED TOP-DOWN HORIZONTAL SECTION ENGINE (SECTION A / SECTION B)
        // =========================================================================

        private static ViewCloneCounts CloneCurvedHorizontalSectionView(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            ShopDrawingRunOptions opts)
        {
            var counts = new ViewCloneCounts();

            CurvedWallArcMetrics srcM = ComputeWallArcMetricsInView(srcWall, srcView);
            CurvedWallArcMetrics dstM = ComputeWallArcMetricsInView(dstWall, dstView);
            if (srcM == null || dstM == null)
                return ShopDrawingCloneService.CloneSingleViewPair(doc, srcView, dstView, srcWall, dstWall, opts);

            using (var st = new SubTransaction(doc))
            {
                st.Start();
                try
                {
                    if (opts.CleanExistingAnnotations)
                    {
                        ShopDrawingCloneService.CleanTargetViewAnnotations(
                            doc, dstView,
                            cleanDims: opts.CloneDimensions,
                            cleanSpots: opts.CloneSpotElevations,
                            cleanTags: opts.CloneIndependentTags,
                            clean2D: opts.Clone2DDetailsAndGroups);
                        doc.Regenerate();
                    }

                    XYZ dstVr = dstView.RightDirection;
                    XYZ dstVu = dstView.UpDirection;
                    XYZ dstVd = dstView.ViewDirection;
                    double dstPlaneD = dstView.Origin.DotProduct(dstVd);

                    XYZ DstPt(double u, double v) => dstVr.Multiply(u) + dstVu.Multiply(v) + dstVd.Multiply(dstPlaneD);

                    // Resolve Line Styles & Dimension Types from source view
                    GraphicsStyle styleHidden = FindLineStyle(doc, "1 HIDDEN") ?? FindLineStyle(doc, "hidden");
                    GraphicsStyle styleRunLen = FindLineStyle(doc, "Run Length") ?? FindLineStyle(doc, "center") ?? styleHidden;
                    GraphicsStyle styleInv = FindLineStyle(doc, "invisible");

                    DimensionType linearDimType = null;
                    DimensionType angularDimType = null;
                    bool srcHasLifters = false;
                    bool srcHasFerruleArc = false;
                    bool srcHasWallThick150 = false;
                    bool srcHasRadial = false;
                    bool srcHasArcLength = false;
                    bool srcHasAngular = false;
                    bool srcHas75Offsets = false;

                    foreach (Dimension sd in new FilteredElementCollector(doc, srcView.Id)
                        .OfCategory(BuiltInCategory.OST_Dimensions)
                        .WhereElementIsNotElementType()
                        .OfType<Dimension>())
                    {
                        if (sd is SpotDimension) continue;
                        if (sd.DimensionShape == DimensionShape.Linear)
                        {
                            if (linearDimType == null) linearDimType = sd.DimensionType;
                            if (sd.NumberOfSegments == 0 && sd.Value.HasValue)
                            {
                                double mm = sd.Value.Value * 304.8;
                                if (Math.Abs(mm - srcM.WallThicknessFt * 304.8) < 15.0) srcHasWallThick150 = true;
                                if (Math.Abs(mm - 0.5 * srcM.WallThicknessFt * 304.8) < 15.0) srcHas75Offsets = true;
                            }
                            if (sd.NumberOfSegments == 3)
                            {
                                // Check for Lifter 3-segment chain (~688 | 1345 | 689)
                                double s0 = (sd.Segments.get_Item(0)?.Value ?? 0) * 304.8;
                                if (s0 > 250.0 && s0 < 1200.0) srcHasLifters = true;
                            }
                        }
                        else if (sd.DimensionShape == DimensionShape.Angular)
                        {
                            if (angularDimType == null) angularDimType = sd.DimensionType;
                            srcHasAngular = true;
                        }
                        else if (sd.DimensionShape == DimensionShape.Radial)
                        {
                            srcHasRadial = true;
                        }
                        else if (sd.DimensionShape == DimensionShape.ArcLength)
                        {
                            srcHasArcLength = true;
                            for (int i = 0; i < sd.References.Size; i++)
                            {
                                if (doc.GetElement(sd.References.get_Item(i).ElementId) is FamilyInstance fi &&
                                    (fi.Symbol?.FamilyName ?? string.Empty).IndexOf("ferrule", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    srcHasFerruleArc = true;
                                }
                            }
                        }
                    }

                    if (angularDimType == null)
                    {
                        angularDimType = new FilteredElementCollector(doc)
                            .OfClass(typeof(DimensionType))
                            .Cast<DimensionType>()
                            .FirstOrDefault(dt => dt.StyleType == DimensionStyleType.Angular);
                    }

                    // Determine if this section is upper (Section B: Void Tubes & Edge Lifters) or lower (Section A: Grout Tubes)
                    bool isUpperSection = IsUpperCutSection(srcView, dstView, srcWall, dstWall, srcHasLifters);

                    // Collect target section accessories (Tubes, Lifters, Ferrules)
                    List<SectionAccessoryPt> allAcc = CollectCurvedSectionAccessories(doc, dstView, dstWall, dstM, isUpperSection);
                    List<SectionAccessoryPt> tubes = CurvedWallShopMath.DeduplicateByCoord(
                        allAcc.Where(a => a.IsTube), a => a.Theta, tolFt: 0.02);
                    List<SectionAccessoryPt> lifters = CurvedWallShopMath.DeduplicateByCoord(
                        allAcc.Where(a => a.IsLifter), a => a.Theta, tolFt: 0.02);
                    List<SectionAccessoryPt> ferrules = CurvedWallShopMath.DeduplicateByCoord(
                        allAcc.Where(a => a.IsFerrule), a => a.Theta, tolFt: 0.02);

                    // ---- 1. CLONE TEXTNOTES & CALLOUT LEADERS FROM SOURCE SECTION ----
                    if (opts.Clone2DDetailsAndGroups)
                    {
                        counts.Cloned2D += CloneSectionTextNotesAndCalloutLeaders(
                            doc, srcView, dstView, srcM, dstM, tubes.Count, lifters.Count, isUpperSection);
                    }

                    // ---- 2. SYNTHESIZE EXACT TARGET CURVED-WALL 2D CONSTRUCTION LINES ----
                    double conv = dstM.ConvexSignV; // -1 when arc curves downward (standard HPCE)
                    DetailCurve topBoxLine = null;
                    DetailCurve botBoxLine = null;
                    DetailCurve leftBoxLine = null;
                    DetailCurve rightBoxLine = null;
                    DetailCurve leftEndRadialLine = null;
                    DetailCurve rightEndRadialLine = null;

                    var tubeVertTickRefs = new List<(SectionAccessoryPt pt, Reference r)>();
                    var tubeHorizTickRefs = new List<(SectionAccessoryPt pt, Reference r)>();
                    var tubeRadialLineRefs = new List<(SectionAccessoryPt pt, Reference r)>();
                    var tubeTangLineRefs = new List<(SectionAccessoryPt pt, DetailCurve dc)>();
                    var lifterVertTickRefs = new List<(SectionAccessoryPt pt, Reference r)>();
                    var lifterHorizTickRefs = new List<(SectionAccessoryPt pt, Reference r)>();
                    var ferruleRadialLineRefs = new List<(SectionAccessoryPt pt, Reference r)>();

                    if (opts.Clone2DDetailsAndGroups || opts.CloneDimensions)
                    {
                        // 2a. Bounding Box (4 lines, 1 HIDDEN)
                        topBoxLine = CreateDetailLineSafe(doc, dstView, DstPt(dstM.MinU, dstM.MaxV), DstPt(dstM.MaxU, dstM.MaxV), styleHidden);
                        botBoxLine = CreateDetailLineSafe(doc, dstView, DstPt(dstM.MinU, dstM.MinV), DstPt(dstM.MaxU, dstM.MinV), styleHidden);
                        leftBoxLine = CreateDetailLineSafe(doc, dstView, DstPt(dstM.MinU, dstM.MinV), DstPt(dstM.MinU, dstM.MaxV), styleHidden);
                        rightBoxLine = CreateDetailLineSafe(doc, dstView, DstPt(dstM.MaxU, dstM.MinV), DstPt(dstM.MaxU, dstM.MaxV), styleHidden);
                        counts.Cloned2D += 4;

                        // 2b. 2 Radial End Lines (Run Length) from ArcCenter -> Outer End Corners
                        leftEndRadialLine = CreateDetailLineSafe(
                            doc, dstView,
                            DstPt(dstM.CenterU, dstM.CenterV),
                            DstPt(dstM.OuterEndLeftU, dstM.OuterEndV),
                            styleRunLen);
                        rightEndRadialLine = CreateDetailLineSafe(
                            doc, dstView,
                            DstPt(dstM.CenterU, dstM.CenterV),
                            DstPt(dstM.OuterEndRightU, dstM.OuterEndV),
                            styleRunLen);
                        counts.Cloned2D += 2;

                        // 2c. Per-Tube Crosshairs (1 HIDDEN, 70 mm) + Invisible snap ticks
                        double crossHalf = 35.0 / 304.8; // 70 mm total length
                        foreach (SectionAccessoryPt t in tubes)
                        {
                            XYZ pCenter = DstPt(t.U, t.V);
                            XYZ radDir = new XYZ(
                                Math.Sin(t.Theta) * dstVr.X + conv * Math.Cos(t.Theta) * dstVu.X,
                                Math.Sin(t.Theta) * dstVr.Y + conv * Math.Cos(t.Theta) * dstVu.Y,
                                0.0).Normalize();
                            XYZ tangDir = dstVd.CrossProduct(radDir).Normalize();

                            DetailCurve dcRad = CreateDetailLineSafe(doc, dstView, pCenter - radDir.Multiply(crossHalf), pCenter + radDir.Multiply(crossHalf), styleHidden);
                            DetailCurve dcTang = CreateDetailLineSafe(doc, dstView, pCenter - tangDir.Multiply(crossHalf), pCenter + tangDir.Multiply(crossHalf), styleHidden);
                            counts.Cloned2D += 2;

                            if (dcTang != null) tubeTangLineRefs.Add((t, dcTang));
                            if (dcRad?.GeometryCurve?.Reference != null)
                                tubeRadialLineRefs.Add((t, dcRad.GeometryCurve.Reference));

                            Reference rVt = CreateInvisibleTick(doc, dstView, pCenter, dstVu, styleInv);
                            Reference rHt = CreateInvisibleTick(doc, dstView, pCenter, dstVr, styleInv);
                            if (rVt != null) tubeVertTickRefs.Add((t, rVt));
                            if (rHt != null) tubeHorizTickRefs.Add((t, rHt));
                        }

                        // 2d. Per-Lifter Crosshairs (1 HIDDEN, 136x75 mm) + Invisible snap ticks
                        double lifHalfT = 68.0 / 304.8;
                        double lifHalfR = 37.5 / 304.8;
                        foreach (SectionAccessoryPt lf in lifters)
                        {
                            XYZ pCenter = DstPt(lf.U, lf.V);
                            XYZ radDir = new XYZ(
                                Math.Sin(lf.Theta) * dstVr.X + conv * Math.Cos(lf.Theta) * dstVu.X,
                                Math.Sin(lf.Theta) * dstVr.Y + conv * Math.Cos(lf.Theta) * dstVu.Y,
                                0.0).Normalize();
                            XYZ tangDir = dstVd.CrossProduct(radDir).Normalize();

                            CreateDetailLineSafe(doc, dstView, pCenter - radDir.Multiply(lifHalfR), pCenter + radDir.Multiply(lifHalfR), styleHidden);
                            CreateDetailLineSafe(doc, dstView, pCenter - tangDir.Multiply(lifHalfT), pCenter + tangDir.Multiply(lifHalfT), styleHidden);
                            counts.Cloned2D += 2;

                            Reference rVt = CreateInvisibleTick(doc, dstView, pCenter, dstVu, styleInv);
                            Reference rHt = CreateInvisibleTick(doc, dstView, pCenter, dstVr, styleInv);
                            if (rVt != null) lifterVertTickRefs.Add((lf, rVt));
                            if (rHt != null) lifterHorizTickRefs.Add((lf, rHt));
                        }

                        // 2e. Ferrule radial snap lines (for inner/outer ArcLength on Section B)
                        foreach (SectionAccessoryPt fr in ferrules)
                        {
                            XYZ pCenter = DstPt(fr.U, fr.V);
                            XYZ radDir = new XYZ(
                                Math.Sin(fr.Theta) * dstVr.X + conv * Math.Cos(fr.Theta) * dstVu.X,
                                Math.Sin(fr.Theta) * dstVr.Y + conv * Math.Cos(fr.Theta) * dstVu.Y,
                                0.0).Normalize();
                            DetailCurve dcFr = CreateDetailLineSafe(doc, dstView, pCenter - radDir.Multiply(0.15), pCenter + radDir.Multiply(0.15), styleInv);
                            if (dcFr?.GeometryCurve?.Reference != null)
                                ferruleRadialLineRefs.Add((fr, dcFr.GeometryCurve.Reference));
                        }
                    }

                    doc.Regenerate();

                    // ---- 3. SYNTHESIZE COMPLETE CURVED SECTION DIMENSIONS ----
                    if (opts.CloneDimensions && linearDimType != null &&
                        topBoxLine != null && botBoxLine != null && leftBoxLine != null && rightBoxLine != null)
                    {
                        double sc = Math.Max(1, dstView.Scale);
                        double step = 0.019 * sc; // ~174 mm at 1:30 — compact tiers so 4 top dims clear the 90 deg angle at ArcCenter!
                        double topRefV = dstM.MaxV;
                        double botRefV = dstM.MinV;
                        double leftRefU = dstM.MinU;
                        double rightRefU = dstM.MaxU;

                        Reference refTop = topBoxLine.GeometryCurve.Reference;
                        Reference refBot = botBoxLine.GeometryCurve.Reference;
                        Reference refLeft = leftBoxLine.GeometryCurve.Reference;
                        Reference refRight = rightBoxLine.GeometryCurve.Reference;

                        // 3a. Angular Overall Dimension (e.g. 90 deg at Arc Center)
                        if (srcHasAngular && angularDimType != null && leftEndRadialLine != null && rightEndRadialLine != null)
                        {
                            double rAng = Math.Min(0.28 * dstM.InnerRadiusFt, 0.95 * step);
                            if (TryCreateAngularDim(doc, dstView, dstM, DstPt, rAng,
                                new List<Reference> { leftEndRadialLine.GeometryCurve.Reference, rightEndRadialLine.GeometryCurve.Reference },
                                angularDimType) != null)
                            {
                                counts.ClonedDims++;
                            }
                        }

                        // 3b. Radial Inner & Outer Dimensions (Option 1: Live Linear Dim + Prefix = "R ")
                        if (srcHasRadial)
                        {
                            double halfSweep = 0.5 * dstM.SweepAngleRad;
                            double thOuter = -0.30 * halfSweep; // clean left-of-center ray
                            double thInner = +0.22 * halfSweep; // clean right-of-center ray

                            if (TryCreateRadialLinearDim(doc, dstView, dstM, DstPt, dstVr, dstVu, dstVd, dstM.OuterRadiusFt, thOuter, linearDimType, styleInv))
                                counts.ClonedDims++;
                            if (TryCreateRadialLinearDim(doc, dstView, dstM, DstPt, dstVr, dstVu, dstVd, dstM.InnerRadiusFt, thInner, linearDimType, styleInv))
                                counts.ClonedDims++;
                        }

                        // 3c. ArcLength Overall & Chains (Option 1: Concentric AngularDimension + exact mm ValueOverride!)
                        if (srcHasArcLength && angularDimType != null && leftEndRadialLine != null && rightEndRadialLine != null)
                        {
                            Reference rLeftEnd = leftEndRadialLine.GeometryCurve.Reference;
                            Reference rRightEnd = rightEndRadialLine.GeometryCurve.Reference;

                            // Outer Arc Overall (3024)
                            double rArcOverall = dstM.OuterRadiusFt + 2.55 * step;
                            AngularDimension adAll = TryCreateAngularDim(
                                doc, dstView, dstM, DstPt, rArcOverall,
                                new List<Reference> { rLeftEnd, rRightEnd }, angularDimType);
                            if (adAll != null)
                            {
                                ApplyArcLengthOverrides(adAll, dstM.OuterRadiusFt);
                                counts.ClonedDims++;
                            }

                            // Outer Arc Tube Chain (340 | 802 | 739 | 752 | 390 on B; 323 | 820 | 739 | 752 | 390 on A)
                            if (tubeRadialLineRefs.Count >= 1)
                            {
                                double rArcTubes = dstM.OuterRadiusFt + 1.55 * step;
                                var arcRefs = new List<Reference> { rLeftEnd };
                                arcRefs.AddRange(tubeRadialLineRefs.Select(x => x.r));
                                arcRefs.Add(rRightEnd);
                                AngularDimension adTubes = TryCreateAngularDim(doc, dstView, dstM, DstPt, rArcTubes, arcRefs, angularDimType);
                                if (adTubes != null)
                                {
                                    ApplyArcLengthOverrides(adTubes, dstM.OuterRadiusFt);
                                    counts.ClonedDims++;
                                }
                            }

                            // Inner Arc Ferrule Chain (Section B: e.g. 218 | 2656 | 150)
                            if (srcHasFerruleArc && ferruleRadialLineRefs.Count >= 2)
                            {
                                double rArcFer = dstM.OuterRadiusFt + 0.65 * step;
                                var fRefs = new List<Reference>
                                {
                                    rLeftEnd,
                                    ferruleRadialLineRefs.First().r,
                                    ferruleRadialLineRefs.Last().r,
                                    rRightEnd
                                };
                                AngularDimension adFer = TryCreateAngularDim(doc, dstView, dstM, DstPt, rArcFer, fRefs, angularDimType);
                                if (adFer != null)
                                {
                                    ApplyArcLengthOverrides(adFer, dstM.OuterRadiusFt);
                                    counts.ClonedDims++;
                                }
                            }
                        }

                        // 3d. Wall Thickness Radial Dim (150 mm on right end face)
                        if (srcHasWallThick150)
                        {
                            double halfSweep = 0.5 * dstM.SweepAngleRad;
                            var (uInR, vInR) = CurvedWallShopMath.EvaluatePolarUV(dstM, dstM.InnerRadiusFt, halfSweep);
                            var (uOutR, vOutR) = CurvedWallShopMath.EvaluatePolarUV(dstM, dstM.OuterRadiusFt, halfSweep);
                            XYZ pInR = DstPt(uInR, vInR);
                            XYZ pOutR = DstPt(uOutR, vOutR);
                            XYZ endDir = (pOutR - pInR).Normalize();
                            XYZ endPerp = dstVd.CrossProduct(endDir).Normalize();
                            Reference rtIn = CreateInvisibleTick(doc, dstView, pInR, endPerp, styleInv);
                            Reference rtOut = CreateInvisibleTick(doc, dstView, pOutR, endPerp, styleInv);
                            if (rtIn != null && rtOut != null)
                            {
                                XYZ shift = endPerp.Multiply(0.75 * step);
                                var ra = new ReferenceArray();
                                ra.Append(rtIn);
                                ra.Append(rtOut);
                                if (TryCreateLinearDim(doc, dstView, Line.CreateBound(pInR + shift, pOutR + shift), ra, linearDimType) != null)
                                    counts.ClonedDims++;
                            }
                        }

                        // 3e. TOP HORIZONTAL PROJECTED CHAINS (above topBoxLine, tiered outward)
                        int topTier = 1;
                        // Tier 1: Tubes horizontal chain (290 | 718 | 706 | 665 | 343)
                        if (tubeVertTickRefs.Count >= 1)
                        {
                            double vH = topRefV + topTier * step;
                            var ra = new ReferenceArray();
                            ra.Append(refLeft);
                            foreach (var t in tubeVertTickRefs) ra.Append(t.r);
                            ra.Append(refRight);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(leftRefU - 0.5, vH), DstPt(rightRefU + 0.5, vH)), ra, linearDimType) != null)
                            {
                                counts.ClonedDims++;
                                topTier++;
                            }
                        }

                        // Tier 2: Lifters horizontal chain (Section B: 688 | 1345 | 689)
                        if (lifterVertTickRefs.Count >= 2)
                        {
                            double vH = topRefV + topTier * step;
                            var ra = new ReferenceArray();
                            ra.Append(refLeft);
                            foreach (var lf in lifterVertTickRefs) ra.Append(lf.r);
                            ra.Append(refRight);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(leftRefU - 0.5, vH), DstPt(rightRefU + 0.5, vH)), ra, linearDimType) != null)
                            {
                                counts.ClonedDims++;
                                topTier++;
                            }
                        }

                        // Tier 3: Outer-to-Inner end chord split (106 | 2510 | 106)
                        if (Math.Abs(dstM.InnerEndLeftU - dstM.OuterEndLeftU) > 0.02)
                        {
                            double vH = topRefV + topTier * step;
                            Reference rInL = CreateInvisibleTick(doc, dstView, DstPt(dstM.InnerEndLeftU, dstM.InnerEndV), dstVu, styleInv);
                            Reference rInR = CreateInvisibleTick(doc, dstView, DstPt(dstM.InnerEndRightU, dstM.InnerEndV), dstVu, styleInv);
                            if (rInL != null && rInR != null)
                            {
                                var ra = new ReferenceArray();
                                ra.Append(refLeft);
                                ra.Append(rInL);
                                ra.Append(rInR);
                                ra.Append(refRight);
                                if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(leftRefU - 0.5, vH), DstPt(rightRefU + 0.5, vH)), ra, linearDimType) != null)
                                {
                                    counts.ClonedDims++;
                                    topTier++;
                                }
                            }
                        }

                        // Tier 4: Overall horizontal width (2722)
                        {
                            double vH = topRefV + topTier * step;
                            var ra = new ReferenceArray();
                            ra.Append(refLeft);
                            ra.Append(refRight);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(leftRefU - 0.5, vH), DstPt(rightRefU + 0.5, vH)), ra, linearDimType) != null)
                                counts.ClonedDims++;
                        }

                        // 3f. LEFT & RIGHT VERTICAL DEPTH CHAINS (outside leftBoxLine / rightBoxLine)
                        Reference rOutEndV = CreateInvisibleTick(doc, dstView, DstPt(dstM.OuterEndLeftU, dstM.OuterEndV), dstVr, styleInv);
                        int leftTier = 1, rightTier = 1;

                        // Inner tier: End vertical split (106 | 564) on Left and Right
                        if (rOutEndV != null && Math.Abs(dstM.OuterEndV - dstM.MaxV) > 0.02 && Math.Abs(dstM.OuterEndV - dstM.MinV) > 0.02)
                        {
                            double uL = leftRefU - leftTier * step;
                            var raL = new ReferenceArray();
                            raL.Append(refBot); raL.Append(rOutEndV); raL.Append(refTop);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(uL, botRefV - 0.5), DstPt(uL, topRefV + 0.5)), raL, linearDimType) != null)
                            {
                                counts.ClonedDims++;
                                leftTier++;
                            }

                            double uR = rightRefU + rightTier * step;
                            var raR = new ReferenceArray();
                            raR.Append(refBot); raR.Append(rOutEndV); raR.Append(refTop);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(uR, botRefV - 0.5), DstPt(uR, topRefV + 0.5)), raR, linearDimType) != null)
                            {
                                counts.ClonedDims++;
                                rightTier++;
                            }
                        }

                        // Mid tier (Section B with Lifters): Left Lifter depth (203 | 467) & Right Lifter depth (201 | 469)
                        if (lifterHorizTickRefs.Count >= 2)
                        {
                            double uL = leftRefU - leftTier * step;
                            var raL = new ReferenceArray();
                            raL.Append(refBot); raL.Append(lifterHorizTickRefs.First().r); raL.Append(refTop);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(uL, botRefV - 0.5), DstPt(uL, topRefV + 0.5)), raL, linearDimType) != null)
                            {
                                counts.ClonedDims++;
                                leftTier++;
                            }

                            double uR = rightRefU + rightTier * step;
                            var raR = new ReferenceArray();
                            raR.Append(refBot); raR.Append(lifterHorizTickRefs.Last().r); raR.Append(refTop);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(uR, botRefV - 0.5), DstPt(uR, topRefV + 0.5)), raR, linearDimType) != null)
                            {
                                counts.ClonedDims++;
                                rightTier++;
                            }
                        }

                        // Outer tier: Overall depth (670) on Left & Right
                        {
                            double uL = leftRefU - leftTier * step;
                            var raL = new ReferenceArray();
                            raL.Append(refBot); raL.Append(refTop);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(uL, botRefV - 0.5), DstPt(uL, topRefV + 0.5)), raL, linearDimType) != null)
                                counts.ClonedDims++;

                            double uR = rightRefU + rightTier * step;
                            var raR = new ReferenceArray();
                            raR.Append(refBot); raR.Append(refTop);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(uR, botRefV - 0.5), DstPt(uR, topRefV + 0.5)), raR, linearDimType) != null)
                                counts.ClonedDims++;
                        }

                        // 3g. PER-TUBE INTERNAL VERTICAL DEPTH CHAINS (109 | 561, 253 | 417, 290 | 380)
                        foreach (var (t, rHt) in tubeHorizTickRefs)
                        {
                            double uCol = t.U + (t.Theta < 0 ? 0.18 : -0.18);
                            var ra = new ReferenceArray();
                            ra.Append(refBot);
                            ra.Append(rHt);
                            ra.Append(refTop);
                            if (TryCreateLinearDim(doc, dstView, Line.CreateBound(DstPt(uCol, botRefV - 0.2), DstPt(uCol, topRefV + 0.2)), ra, linearDimType) != null)
                                counts.ClonedDims++;
                        }

                        // 3h. PER-TUBE RADIAL OFFSET FROM OUTER ARC FACE (75 mm)
                        if (srcHas75Offsets)
                        {
                            foreach (var (t, dcTang) in tubeTangLineRefs)
                            {
                                var (uArc, vArc) = CurvedWallShopMath.EvaluatePolarUV(dstM, dstM.OuterRadiusFt, t.Theta);
                                XYZ pArc = DstPt(uArc, vArc);
                                XYZ pTube = DstPt(t.U, t.V);
                                if (pArc.DistanceTo(pTube) < 0.02) continue;

                                XYZ radDir = (pArc - pTube).Normalize();
                                XYZ tangDir = dstVd.CrossProduct(radDir).Normalize();
                                Reference rArcTick = CreateInvisibleTick(doc, dstView, pArc, tangDir, styleInv);
                                Reference rTubeTang = dcTang.GeometryCurve?.Reference;
                                if (rArcTick != null && rTubeTang != null)
                                {
                                    XYZ off = tangDir.Multiply(0.18);
                                    var ra = new ReferenceArray();
                                    ra.Append(rTubeTang);
                                    ra.Append(rArcTick);
                                    if (TryCreateLinearDim(doc, dstView, Line.CreateBound(pTube + off, pArc + off), ra, linearDimType) != null)
                                        counts.ClonedDims++;
                                }
                            }
                        }
                    }

                    doc.Regenerate();
                    st.Commit();
                }
                catch
                {
                    if (st.HasStarted()) st.RollBack();
                    counts.RolledBack = true;
                }
            }

            return counts;
        }

        // =========================================================================
        // HELPERS FOR CURVED SECTION CLONING
        // =========================================================================

        private static CurvedWallArcMetrics ComputeWallArcMetricsInView(Wall wall, View view)
        {
            if (!(wall?.Location is LocationCurve lc) || !(lc.Curve is Arc arc))
                return null;

            XYZ arcMid = arc.Evaluate(0.5, true);
            return CurvedWallShopMath.ComputeArcMetrics(
                SheetTemplateAnalyzer.ToVec3D(arc.Center),
                SheetTemplateAnalyzer.ToVec3D(arcMid),
                arc.Radius,
                wall.Width,
                arc.Length,
                SheetTemplateAnalyzer.ToVec3D(view.RightDirection),
                SheetTemplateAnalyzer.ToVec3D(view.UpDirection));
        }

        private static bool IsUpperCutSection(View srcView, View dstView, Wall srcWall, Wall dstWall, bool srcHasLifters)
        {
            if (srcHasLifters) return true;
            string nm = (srcView?.Name ?? string.Empty).ToUpperInvariant();
            if (nm.StartsWith("B ") || nm.StartsWith("B-")) return true;
            if (nm.StartsWith("A ") || nm.StartsWith("A-")) return false;

            BoundingBoxXYZ bb = dstWall?.get_BoundingBox(null);
            if (bb != null && dstView != null)
            {
                double midZ = 0.5 * (bb.Min.Z + bb.Max.Z);
                return dstView.Origin.Z >= midZ;
            }
            return false;
        }

        private static List<SectionAccessoryPt> CollectCurvedSectionAccessories(
            Document doc,
            View dstView,
            Wall dstWall,
            CurvedWallArcMetrics dstM,
            bool isUpperSection)
        {
            var list = new List<SectionAccessoryPt>();
            AssemblyInstance asm = dstView.AssociatedAssemblyInstanceId != ElementId.InvalidElementId
                ? doc.GetElement(dstView.AssociatedAssemblyInstanceId) as AssemblyInstance
                : null;
            if (asm == null) return list;

            BoundingBoxXYZ wbb = dstWall.get_BoundingBox(null);
            double minZ = wbb?.Min.Z ?? 0.0;
            double maxZ = wbb?.Max.Z ?? 10.0;
            double midZ = 0.5 * (minZ + maxZ);
            XYZ vr = dstView.RightDirection, vu = dstView.UpDirection;

            foreach (ElementId mid in asm.GetMemberIds())
            {
                if (!(doc.GetElement(mid) is FamilyInstance fi) || fi.OwnerViewId != ElementId.InvalidElementId)
                    continue;
                if (!(fi.Location is LocationPoint lp) || lp.Point == null) continue;

                string fam = fi.Symbol?.FamilyName ?? string.Empty;
                string typ = AutoDimReferenceResolver.GetSymbolName(fi.Symbol);
                string low = $"{fam} {typ}".ToLowerInvariant();
                if (low.Contains("void") && !low.Contains("tube")) continue;

                bool isVoidTube = low.Contains("void tube");
                bool isGroutTube = low.Contains("grout tube");
                bool isEdgeLifter = low.Contains("lifter") && !low.Contains("face lifter");
                bool isTopFerrule = low.Contains("ferrule") && !low.Contains("bracing") && !low.Contains("prop") &&
                                    (typ.IndexOf("ZF", StringComparison.OrdinalIgnoreCase) >= 0 || lp.Point.Z > midZ + 0.2 * (maxZ - minZ));

                bool keep = isUpperSection
                    ? (isVoidTube || isEdgeLifter || isTopFerrule)
                    : isGroutTube;
                if (!keep) continue;

                // On curved walls, tubes & edge lifters are face-hosted on the inner/outer cylindrical face,
                // so fi.Location.Point sits on the face (R_in/R_out) while the true tube/lifter axis is at wall centerline (R_mid)!
                XYZ refPt = lp.Point;
                double rawU = refPt.DotProduct(vr);
                double rawV = refPt.DotProduct(vu);
                double theta = CurvedWallShopMath.ComputeThetaFromMid(dstM, rawU, rawV);
                double rad = Math.Sqrt((rawU - dstM.CenterU) * (rawU - dstM.CenterU) + (rawV - dstM.CenterV) * (rawV - dstM.CenterV));

                double u = rawU;
                double v = rawV;
                if (isVoidTube || isGroutTube || isEdgeLifter)
                {
                    // Project center of tube / edge lifter onto wall mid-arc radius (75 mm from outer & inner face on 150 mm wall)
                    BoundingBoxXYZ fbb = fi.get_BoundingBox(null);
                    if (fbb != null)
                    {
                        XYZ midBb = (fbb.Min + fbb.Max) * 0.5;
                        double bbU = midBb.DotProduct(vr);
                        double bbV = midBb.DotProduct(vu);
                        double bbTheta = CurvedWallShopMath.ComputeThetaFromMid(dstM, bbU, bbV);
                        if (Math.Abs(bbTheta - theta) < 0.08)
                            theta = bbTheta;
                    }
                    var (uMid, vMid) = CurvedWallShopMath.EvaluatePolarUV(dstM, dstM.MidRadiusFt, theta);
                    u = uMid;
                    v = vMid;
                    rad = dstM.MidRadiusFt;
                }

                list.Add(new SectionAccessoryPt
                {
                    Elem = fi,
                    FamilyName = fam,
                    TypeName = typ,
                    U = u,
                    V = v,
                    Theta = theta,
                    Radius = rad,
                    IsTube = isVoidTube || isGroutTube,
                    IsLifter = isEdgeLifter,
                    IsFerrule = isTopFerrule
                });
            }

            return list;
        }

        private static int CloneSectionTextNotesAndCalloutLeaders(
            Document doc,
            View srcView,
            View dstView,
            CurvedWallArcMetrics srcM,
            CurvedWallArcMetrics dstM,
            int dstTubeCount,
            int dstLifterCount,
            bool isUpperSection)
        {
            int count = 0;
            XYZ sVr = srcView.RightDirection, sVu = srcView.UpDirection;
            XYZ dVr = dstView.RightDirection, dVu = dstView.UpDirection, dVd = dstView.ViewDirection;
            double dPlane = dstView.Origin.DotProduct(dVd);

            var copyOpts = new CopyPasteOptions();
            copyOpts.SetDuplicateTypeNamesHandler(new SilentDuplicateHandler());

            // 1. Clone TextNotes mapped cleanly from srcM bounding box -> dstM bounding box
            foreach (TextNote tn in new FilteredElementCollector(doc, srcView.Id)
                .OfClass(typeof(TextNote))
                .WhereElementIsNotElementType()
                .Cast<TextNote>())
            {
                if (tn.GroupId != ElementId.InvalidElementId) continue;
                try
                {
                    double uS = tn.Coord.DotProduct(sVr);
                    double vS = tn.Coord.DotProduct(sVu);
                    double uD = Map1DAnchored(uS, srcM.MinU, srcM.MaxU, dstM.MinU, dstM.MaxU);
                    double vD = Map1DAnchored(vS, srcM.MinV, srcM.MaxV, dstM.MinV, dstM.MaxV);

                    ICollection<ElementId> pasted = ElementTransformUtils.CopyElements(
                        srcView, new List<ElementId> { tn.Id }, dstView, Transform.Identity, copyOpts);
                    if (pasted == null || pasted.Count == 0) continue;

                    if (doc.GetElement(pasted.First()) is TextNote newTn)
                    {
                        // Lesson 17: CopyElements pastes TextNotes at World X instead of dstView.RightDirection -> rotate to match srcView!
                        try
                        {
                            XYZ srcBase = tn.BaseDirection;
                            XYZ dstBase = newTn.BaseDirection;
                            if (srcBase != null && dstBase != null)
                            {
                                double angSrc = Math.Atan2(srcBase.DotProduct(sVu), srcBase.DotProduct(sVr));
                                double angDst = Math.Atan2(dstBase.DotProduct(dVu), dstBase.DotProduct(dVr));
                                double dAng = ShopDrawingMath.ComputeAngleDeltaRad(angDst, angSrc);
                                if (Math.Abs(dAng) > 1e-4)
                                {
                                    // Rotate around the right-handed normal (dVr x dVu) so +angle rotates from dVr toward dVu!
                                    XYZ rotAxisDir = dVr.CrossProduct(dVu).Normalize();
                                    Line rotAxis = Line.CreateUnbound(newTn.Coord, rotAxisDir);
                                    ElementTransformUtils.RotateElement(doc, newTn.Id, rotAxis, dAng);
                                }
                            }
                        }
                        catch { }

                        XYZ cur = newTn.Coord;
                        XYZ target = dVr.Multiply(uD) + dVu.Multiply(vD) + dVd.Multiply(dPlane);
                        ElementTransformUtils.MoveElement(doc, newTn.Id, target - cur);

                        // Dynamic quantity update for 4/V50, 4/T50, 2/EL2
                        string rawTxt = newTn.Text ?? string.Empty;
                        var qKind = ShopDrawingMath.ClassifyQuantityCallout(rawTxt, out _, out _);
                        int dstQty = qKind == ShopDrawingMath.QuantityCalloutKind.Lifter ? dstLifterCount
                                   : (qKind == ShopDrawingMath.QuantityCalloutKind.VoidTube || qKind == ShopDrawingMath.QuantityCalloutKind.GroutTube) ? dstTubeCount
                                   : -1;
                        if (dstQty > 0 && ShopDrawingMath.TryUpdateQuantityCalloutText(rawTxt, dstQty, dstQty, out string upd, out _))
                        {
                            // Keep same count if unchanged, else rewrite prefix qty
                            if (!string.Equals(upd, rawTxt, StringComparison.Ordinal))
                                try { newTn.Text = upd; } catch { }
                        }
                        count++;
                    }
                }
                catch { }
            }

            // 2. Clone non-construction callout leaders (e.g. Red Fillet Joint leader & top-right Run Length underlines)
            foreach (CurveElement ce in new FilteredElementCollector(doc, srcView.Id)
                .OfClass(typeof(CurveElement))
                .WhereElementIsNotElementType()
                .Cast<CurveElement>())
            {
                if (!(ce is DetailCurve dc) || dc.GroupId != ElementId.InvalidElementId) continue;
                string lsName = dc.LineStyle?.Name ?? string.Empty;
                Curve crv = dc.GeometryCurve;
                if (crv == null || crv.Length < 0.05) continue;

                XYZ p0 = crv.GetEndPoint(0), p1 = crv.GetEndPoint(1);
                double uMid = 0.5 * (p0.DotProduct(sVr) + p1.DotProduct(sVr));
                double vMid = 0.5 * (p0.DotProduct(sVu) + p1.DotProduct(sVu));

                bool isRedLeader = lsName.IndexOf("red", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isExternalCalloutUnderline = lsName.IndexOf("Run Length", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                                  uMid > srcM.MaxU + 0.05;
                if (!isRedLeader && !isExternalCalloutUnderline) continue;

                try
                {
                    double u0D = Map1DAnchored(p0.DotProduct(sVr), srcM.MinU, srcM.MaxU, dstM.MinU, dstM.MaxU);
                    double v0D = Map1DAnchored(p0.DotProduct(sVu), srcM.MinV, srcM.MaxV, dstM.MinV, dstM.MaxV);
                    double u1D = Map1DAnchored(p1.DotProduct(sVr), srcM.MinU, srcM.MaxU, dstM.MinU, dstM.MaxU);
                    double v1D = Map1DAnchored(p1.DotProduct(sVu), srcM.MinV, srcM.MaxV, dstM.MinV, dstM.MaxV);
                    XYZ dp0 = dVr.Multiply(u0D) + dVu.Multiply(v0D) + dVd.Multiply(dPlane);
                    XYZ dp1 = dVr.Multiply(u1D) + dVu.Multiply(v1D) + dVd.Multiply(dPlane);
                    if (dp0.DistanceTo(dp1) > 0.01)
                    {
                        DetailCurve newDc = doc.Create.NewDetailCurve(dstView, Line.CreateBound(dp0, dp1));
                        if (newDc != null && dc.LineStyle != null)
                        {
                            try { newDc.LineStyle = dc.LineStyle; } catch { }
                        }
                        count++;
                    }
                }
                catch { }
            }

            return count;
        }

        private static double Map1DAnchored(double valS, double minS, double maxS, double minD, double maxD)
        {
            double spanS = Math.Max(0.1, maxS - minS);
            if (valS <= minS) return minD + (valS - minS);
            if (valS >= maxS) return maxD + (valS - maxS);
            double norm = (valS - minS) / spanS;
            return minD + norm * (maxD - minD);
        }

        private static bool TryCreateRadialLinearDim(
            Document doc,
            View dstView,
            CurvedWallArcMetrics dstM,
            Func<double, double, XYZ> dstPt,
            XYZ dstVr,
            XYZ dstVu,
            XYZ dstVd,
            double radiusFt,
            double thetaRad,
            DimensionType dimType,
            GraphicsStyle invStyle)
        {
            var (uArc, vArc) = CurvedWallShopMath.EvaluatePolarUV(dstM, radiusFt, thetaRad);
            XYZ pCenter = dstPt(dstM.CenterU, dstM.CenterV);
            XYZ pArc = dstPt(uArc, vArc);
            if (pCenter.DistanceTo(pArc) < 0.1) return false;

            XYZ rayDir = (pArc - pCenter).Normalize();
            XYZ perpDir = dstVd.CrossProduct(rayDir).Normalize();
            Reference rC = CreateInvisibleTick(doc, dstView, pCenter, perpDir, invStyle);
            Reference rA = CreateInvisibleTick(doc, dstView, pArc, perpDir, invStyle);
            if (rC == null || rA == null) return false;

            var ra = new ReferenceArray();
            ra.Append(rC);
            ra.Append(rA);
            Dimension nd = TryCreateLinearDim(doc, dstView, Line.CreateBound(pCenter, pArc), ra, dimType);
            if (nd != null)
            {
                try { nd.Prefix = "R "; } catch { }
                return true;
            }
            return false;
        }

        private static AngularDimension TryCreateAngularDim(
            Document doc,
            View dstView,
            CurvedWallArcMetrics dstM,
            Func<double, double, XYZ> dstPt,
            double arcRadiusFt,
            IList<Reference> refs,
            DimensionType angularDimType)
        {
            if (refs == null || refs.Count < 2 || angularDimType == null || arcRadiusFt < 0.05)
                return null;

            try
            {
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    double halfSweep = 0.5 * dstM.SweepAngleRad;
                    var (u0, v0) = CurvedWallShopMath.EvaluatePolarUV(dstM, arcRadiusFt, -0.7 * halfSweep);
                    var (uM, vM) = CurvedWallShopMath.EvaluatePolarUV(dstM, arcRadiusFt, 0.0);
                    var (u1, v1) = CurvedWallShopMath.EvaluatePolarUV(dstM, arcRadiusFt, +0.7 * halfSweep);

                    Arc dimArc = Arc.Create(dstPt(u0, v0), dstPt(u1, v1), dstPt(uM, vM));
                    AngularDimension ad = AngularDimension.Create(doc, dstView, dimArc, refs, angularDimType);
                    doc.Regenerate();
                    if (ad != null && ad.IsValidObject && doc.GetElement(ad.Id) != null)
                    {
                        st.Commit();
                        return ad;
                    }
                    st.RollBack();
                }
            }
            catch { }
            return null;
        }

        private static void ApplyArcLengthOverrides(AngularDimension ad, double arcRadiusFt)
        {
            if (ad == null || !ad.IsValidObject) return;
            try
            {
                if (ad.NumberOfSegments == 0)
                {
                    if (ad.Value.HasValue)
                        ad.ValueOverride = CurvedWallShopMath.FormatArcLengthOverrideMm(arcRadiusFt, ad.Value.Value);
                }
                else
                {
                    for (int i = 0; i < ad.NumberOfSegments; i++)
                    {
                        DimensionSegment seg = ad.Segments.get_Item(i);
                        if (seg != null && seg.Value.HasValue)
                            seg.ValueOverride = CurvedWallShopMath.FormatArcLengthOverrideMm(arcRadiusFt, seg.Value.Value);
                    }
                }
            }
            catch { }
        }

        private static DetailCurve CreateDetailLineSafe(Document doc, View view, XYZ p0, XYZ p1, GraphicsStyle style)
        {
            if (p0 == null || p1 == null || p0.DistanceTo(p1) < 0.003) return null;
            try
            {
                DetailCurve dc = doc.Create.NewDetailCurve(view, Line.CreateBound(p0, p1));
                if (dc != null && style != null)
                {
                    try { dc.LineStyle = style; } catch { }
                }
                return dc;
            }
            catch
            {
                return null;
            }
        }

        private static Reference CreateInvisibleTick(Document doc, View view, XYZ pt, XYZ dir, GraphicsStyle invStyle)
        {
            XYZ d = dir.Normalize();
            DetailCurve dc = CreateDetailLineSafe(doc, view, pt - d.Multiply(TinyTickHalfLenFt), pt + d.Multiply(TinyTickHalfLenFt), invStyle);
            return dc?.GeometryCurve?.Reference;
        }

        private static Dimension TryCreateLinearDim(Document doc, View view, Line line, ReferenceArray ra, DimensionType dt)
        {
            if (line == null || ra == null || ra.Size < 2) return null;
            try
            {
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    Dimension d = dt != null
                        ? doc.Create.NewDimension(view, line, ra, dt)
                        : doc.Create.NewDimension(view, line, ra);
                    doc.Regenerate();
                    if (d != null && d.IsValidObject && doc.GetElement(d.Id) != null)
                    {
                        st.Commit();
                        return d;
                    }
                    st.RollBack();
                }
            }
            catch { }
            return null;
        }

        private static GraphicsStyle FindLineStyle(Document doc, string nameContains)
        {
            try
            {
                Category cat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                if (cat == null) return null;
                GraphicsStyle exact = null, partial = null;
                foreach (Category sub in cat.SubCategories)
                {
                    string n = sub.Name ?? string.Empty;
                    if (string.Equals(n, nameContains, StringComparison.OrdinalIgnoreCase))
                        exact = sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                    else if (partial == null && n.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0)
                        partial = sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                }
                return exact ?? partial;
            }
            catch
            {
                return null;
            }
        }

        private static string SafeStableRep(Document doc, Reference r)
        {
            if (doc == null || r == null) return string.Empty;
            try { return r.ConvertToStableRepresentation(doc) ?? string.Empty; }
            catch { return string.Empty; }
        }
    }
}
