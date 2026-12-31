using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.AutoDim;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.AutoDim;

namespace HT.PrecastModel.Revit.ShopDrawing
{
    public sealed class ViewCloneCounts
    {
        public int Cloned2D { get; set; }
        public int ClonedDims { get; set; }
        public int ClonedTags { get; set; }
        public int ClonedSpots { get; set; }
        public bool RolledBack { get; set; }
        public string WarningMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// Tab 3 Engine (Package C — Full Clone 3.0 C# Native):
    /// Full 1:1 C# port of Clone Shop Drawing 3.0 rules combined with C# improvements:
    /// - Engine 1: Universal Dimension Blueprint (H/V/DIAG + 3D corner + InvisibleCurve fallback / ANGULAR / Angled /
    ///             DETAIL_CURVE / FILLED_REGION, StableRepresentation suffix, strictly orthogonal u_faces/v_faces,
    ///             :CUT_EDGE filter, multi-suffix per accessory, strict band filtering, expand_full_band,
    ///             N@S=L repeat collapse, full Prefix/Suffix/Above/Below/ValueOverride/TextPosition restore,
    ///             and minRequiredSegments candidate retry).
    /// - Engine 2: Spot Elevations (v_off_top/bot, multi-candidate v_faces/horiz_edges, text fields & leader bends).
    /// - Engine 3: Independent Tags (margin_zone_u/v, LeaderElbow, TagHeadPosition).
    /// - Engine 4: 2D Details &amp; DB.Group (per-solo &amp; per-cluster CopyElements immune to index shuffling,
    ///             solo TextNote/Group/FilledRegion/FamilyInstance, v_step_anchors, diag_helper_dc exclusion,
    ///             horizontal-section rotation cancel, G central panel at 3D solid centroid).
    /// - Engine 6: Clean Existing + per-view SubTransaction Smart Rollback safety.
    /// </summary>
    public static class ShopDrawingCloneService
    {
        private sealed class SilentDuplicateHandler : IDuplicateTypeNamesHandler
        {
            public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args)
                => DuplicateTypeAction.UseDestinationTypes;
        }

        // =========================================================================
        // INTERNAL CONTEXT & BLUEPRINT DATA STRUCTURES
        // =========================================================================

        private sealed class RepEntry
        {
            public double U { get; set; }
            public double V { get; set; }
            public Reference Ref { get; set; }
            public string Kind { get; set; }
        }

        private sealed class WallFaceEntry
        {
            public PlanarFace Face { get; set; }
            public Reference Ref { get; set; }
            public double Coord { get; set; }
            public XYZ Origin { get; set; }
            public string Suffix { get; set; }
        }

        private sealed class WallEdgeEntry
        {
            public Curve Curve { get; set; }
            public Reference Ref { get; set; }
            public double Coord { get; set; }
            public XYZ MidPt { get; set; }
            public double DotFront { get; set; }
            public string Suffix { get; set; }
        }

        private sealed class WallBoundsInfo
        {
            public Reference LeftRef { get; set; }
            public Reference RightRef { get; set; }
            public Reference BottomRef { get; set; }
            public Reference TopRef { get; set; }
            public double MinU { get; set; }
            public double MaxU { get; set; }
            public double MinV { get; set; }
            public double MaxV { get; set; }
            public XYZ FrontPt { get; set; }
            public List<WallEdgeEntry> VertEdges { get; } = new List<WallEdgeEntry>();
            public List<WallEdgeEntry> HorizEdges { get; } = new List<WallEdgeEntry>();
            public List<WallFaceEntry> UFaces { get; } = new List<WallFaceEntry>();
            public List<WallFaceEntry> VFaces { get; } = new List<WallFaceEntry>();
            public List<(PlanarFace face, Reference r, XYZ normal, XYZ origin)> PlanarFaces { get; } = new List<(PlanarFace, Reference, XYZ, XYZ)>();
            public Dictionary<string, RepEntry> RepMap { get; } = new Dictionary<string, RepEntry>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class Fam2DInfo
        {
            public FamilyInstance Elem { get; set; }
            public long Id { get; set; }
            public string FamilyName { get; set; }
            public string TypeName { get; set; }
            public XYZ Pt3D { get; set; }
            public double U { get; set; }
            public double V { get; set; }
            public double UMin { get; set; }
            public double UMax { get; set; }
            public double VMin { get; set; }
            public double VMax { get; set; }
            public double UNorm { get; set; }
            public double VNorm { get; set; }
        }

        private sealed class ViewPanelContext
        {
            public View View { get; set; }
            public AssemblyInstance Assembly { get; set; }
            public Wall Wall { get; set; }
            public long WallId { get; set; } = -1;
            public WallBoundsInfo WallBounds { get; set; }
            public double MinU { get; set; }
            public double MaxU { get; set; }
            public double MinV { get; set; }
            public double MaxV { get; set; }
            public double SpanU => Math.Max(0.1, MaxU - MinU);
            public double SpanV => Math.Max(0.1, MaxV - MinV);
            public XYZ FrontPt { get; set; }
            public List<Fam2DInfo> FamInfos { get; } = new List<Fam2DInfo>();
            public Dictionary<long, Fam2DInfo> FamById { get; } = new Dictionary<long, Fam2DInfo>();
            public Dictionary<string, List<Fam2DInfo>> FamByName { get; } = new Dictionary<string, List<Fam2DInfo>>(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class DimSegInfo
        {
            public double MidCoord { get; set; }
            public string Prefix { get; set; } = string.Empty;
            public string Suffix { get; set; } = string.Empty;
            public string Above { get; set; } = string.Empty;
            public string Below { get; set; } = string.Empty;
            public string Override { get; set; } = string.Empty;
            public double DuTxt { get; set; }
            public double DvTxt { get; set; }
            public bool HasShift { get; set; }
        }

        private sealed class DimRefSpec
        {
            public string Kind { get; set; } // "WALL", "FAMILY", "DETAIL_CURVE"
            public string Role { get; set; } // "WALL_MIN", "WALL_MAX", "WALL_INTERNAL"
            public double NormCoord { get; set; }
            public double Coord1D { get; set; }
            public string StableSuffix { get; set; } = string.Empty;
            public string FamilyName { get; set; } = string.Empty;
            public string TypeName { get; set; } = string.Empty;
            public long ElemId { get; set; }
            public double UNorm { get; set; }
            public double VNorm { get; set; }
            public string SubRole { get; set; } = "CENTER";
            public List<(string subRole, string suffix)> Suffixes { get; } = new List<(string, string)>();
            public int SrcBandCount { get; set; }
            public bool ExpandFullBand { get; set; }
            public double SrcAbsDotX { get; set; } = -1.0;
            public double SrcAbsDotY { get; set; } = -1.0;
        }

        private sealed class DimArcInfo
        {
            public double UCenterNorm { get; set; }
            public double VCenterNorm { get; set; }
            public double Radius { get; set; }
            public double AngMid { get; set; }
        }

        private sealed class DimBlueprint
        {
            public DimensionType DimType { get; set; }
            public string AxisMode { get; set; } // "H", "V", "DIAG", "ANGULAR"
            public string Zone { get; set; }     // "TOP", "BOTTOM", "INTERNAL_H", "LEFT", "RIGHT", "INTERNAL_V", "DIAG"
            public double PerpOffset { get; set; }
            public double NormPerp { get; set; }
            public double DuRaw { get; set; }
            public double DvRaw { get; set; }
            public double ULineNorm { get; set; }
            public double VLineNorm { get; set; }
            public DimArcInfo ArcInfo { get; set; }
            public List<(double uNorm, double vNorm)> DiagCornerPts { get; } = new List<(double, double)>();
            public List<DimRefSpec> RefSpecs { get; } = new List<DimRefSpec>();
            public List<DimSegInfo> SegInfos { get; } = new List<DimSegInfo>();
            public int SourceSegCount { get; set; }
            public double SourceSingleValueFt { get; set; }
        }

        private sealed class SpotBlueprint
        {
            public SpotDimensionType SpotType { get; set; }
            public double UNorm { get; set; }
            public double VNorm { get; set; }
            public double VOffTop { get; set; }
            public double VOffBot { get; set; }
            public bool IsTop { get; set; }
            public bool IsLeft { get; set; }
            public double DuHead { get; set; }
            public double DvHead { get; set; }
            public double DuEnd { get; set; }
            public double DvEnd { get; set; }
            public double DuBend { get; set; }
            public double DvBend { get; set; }
            public bool HasLeader { get; set; }
            public string Prefix { get; set; }
            public string Suffix { get; set; }
            public string Above { get; set; }
            public string Below { get; set; }
        }

        private sealed class TagBlueprint
        {
            public ElementId TagTypeId { get; set; }
            public bool IsWall { get; set; }
            public string FamilyName { get; set; } = string.Empty;
            public string TypeName { get; set; } = string.Empty;
            public double UNorm { get; set; }
            public double VNorm { get; set; }
            public double DuFromEl { get; set; }
            public double DvFromEl { get; set; }
            public string MarginZoneU { get; set; } = "IN";
            public double MarginOffU { get; set; }
            public string MarginZoneV { get; set; } = "IN";
            public double MarginOffV { get; set; }
            public bool HasLeader { get; set; }
            public LeaderEndCondition EndCond { get; set; }
            public TagOrientation Orient { get; set; }
            public bool HasElbow { get; set; }
            public double DuElbow { get; set; }
            public double DvElbow { get; set; }
        }

        // =========================================================================
        // PUBLIC ENTRY POINT (PER-VIEW SUBTRANSACTION WITH SMART ROLLBACK)
        // =========================================================================

        public static ViewCloneCounts CloneSingleViewPair(
            Document doc,
            View srcView,
            View dstView,
            Wall srcWall,
            Wall dstWall,
            ShopDrawingRunOptions opts)
        {
            var counts = new ViewCloneCounts();
            if (doc == null || srcView == null || dstView == null || opts == null)
                return counts;
            if (srcView.Id == dstView.Id)
                return counts;

            ViewPanelContext ctxSrc = BuildViewPanelContext(doc, srcView, srcWall);
            ViewPanelContext ctxDst = BuildViewPanelContext(doc, dstView, dstWall);
            if (ctxSrc == null || ctxDst == null)
                return counts;

            using (var stView = new SubTransaction(doc))
            {
                stView.Start();
                try
                {
                    if (opts.CleanExistingAnnotations)
                    {
                        CleanTargetViewAnnotations(
                            doc, dstView,
                            cleanDims: opts.CloneDimensions,
                            cleanSpots: opts.CloneSpotElevations,
                            cleanTags: opts.CloneIndependentTags,
                            clean2D: opts.Clone2DDetailsAndGroups);
                        doc.Regenerate();
                    }

                    // 1. Clone 2D Details & DB.Groups FIRST so view-specific 2D families
                    //    (G central panel, HPCE_Chamfer 12x3, DetailCurves in LIGS TYPE B) exist before dims & tags!
                    if (opts.Clone2DDetailsAndGroups)
                    {
                        counts.Cloned2D = Clone2DElementsWith9ZoneAnchor(doc, srcView, ctxSrc, dstView, ctxDst, out string warn2D);
                        if (!string.IsNullOrEmpty(warn2D))
                            counts.WarningMessage = warn2D;
                        doc.Regenerate();
                        ctxDst = BuildViewPanelContext(doc, dstView, dstWall) ?? ctxDst;
                    }

                    // 2. Clone Dimensions (Engine 1 Universal Blueprint)
                    int srcDimBpCount = 0;
                    if (opts.CloneDimensions)
                    {
                        List<DimBlueprint> dimBps = ExtractDimensionBlueprints(doc, srcView, ctxSrc);
                        srcDimBpCount = dimBps.Count;
                        counts.ClonedDims = RecreateDimensionsFromBlueprint(doc, dstView, ctxDst, dimBps);
                    }

                    // 3. Clone Spot Elevations (Engine 2)
                    if (opts.CloneSpotElevations)
                    {
                        List<SpotBlueprint> spotBps = ExtractSpotElevationBlueprints(doc, srcView, ctxSrc);
                        counts.ClonedSpots = RecreateSpotElevations(doc, dstView, ctxDst, spotBps);
                    }

                    // 4. Clone Independent Tags (Engine 3)
                    if (opts.CloneIndependentTags)
                    {
                        List<TagBlueprint> tagBps = ExtractTagBlueprints(doc, srcView, ctxSrc);
                        counts.ClonedTags = RecreateTagsFromBlueprint(doc, dstView, ctxDst, tagBps);
                    }

                    // Smart Rollback Guard (Clone 3.0 Engine 6): if CleanExisting wiped annotations
                    // and zero new elements could be recreated while source had dims -> roll back to protect old drawing!
                    int totalCreated = counts.Cloned2D + counts.ClonedDims + counts.ClonedSpots + counts.ClonedTags;
                    if (opts.CleanExistingAnnotations && totalCreated == 0 && srcDimBpCount > 0)
                    {
                        stView.RollBack();
                        counts.RolledBack = true;
                        return counts;
                    }

                    doc.Regenerate();
                    stView.Commit();
                }
                catch
                {
                    if (stView.HasStarted())
                        stView.RollBack();
                    counts.RolledBack = true;
                }
            }

            return counts;
        }

        // =========================================================================
        // ENGINE 6: CLEAN TARGET VIEW ANNOTATIONS
        // =========================================================================

        public static void CleanTargetViewAnnotations(
            Document doc,
            View viewDst,
            bool cleanDims = true,
            bool cleanSpots = true,
            bool cleanTags = true,
            bool clean2D = true)
        {
            if (doc == null || viewDst == null) return;
            var idsToDelete = new HashSet<ElementId>();
            long vidVal = viewDst.Id.Value;

            if (cleanDims || cleanSpots)
            {
                foreach (Element d in new FilteredElementCollector(doc, viewDst.Id)
                    .OfCategory(BuiltInCategory.OST_Dimensions)
                    .WhereElementIsNotElementType())
                {
                    if (d.GroupId != ElementId.InvalidElementId) continue;
                    if (d is SpotDimension)
                    {
                        if (cleanSpots) idsToDelete.Add(d.Id);
                    }
                    else if (cleanDims)
                    {
                        idsToDelete.Add(d.Id);
                    }
                }
            }

            if (cleanSpots)
            {
                foreach (Element sp in new FilteredElementCollector(doc, viewDst.Id)
                    .OfCategory(BuiltInCategory.OST_SpotElevations)
                    .WhereElementIsNotElementType())
                {
                    if (sp.GroupId == ElementId.InvalidElementId)
                        idsToDelete.Add(sp.Id);
                }
            }

            if (cleanTags)
            {
                foreach (Element t in new FilteredElementCollector(doc, viewDst.Id)
                    .OfClass(typeof(IndependentTag))
                    .WhereElementIsNotElementType())
                {
                    idsToDelete.Add(t.Id);
                }
            }

            if (clean2D)
            {
                foreach (Element el in new FilteredElementCollector(doc, viewDst.Id).WhereElementIsNotElementType())
                {
                    if (el is Group g)
                    {
                        if (g.OwnerViewId.Value == vidVal || g.ViewSpecific)
                            idsToDelete.Add(g.Id);
                        continue;
                    }
                    if (el.GroupId != ElementId.InvalidElementId) continue;

                    if (el is TextNote || el is DetailCurve || el is FilledRegion)
                    {
                        idsToDelete.Add(el.Id);
                    }
                    else if (el is FamilyInstance fi && fi.OwnerViewId.Value == vidVal)
                    {
                        long cid = fi.Category?.Id.Value ?? 0;
                        if (cid == (long)BuiltInCategory.OST_DetailComponents ||
                            cid == (long)BuiltInCategory.OST_GenericAnnotation)
                        {
                            idsToDelete.Add(fi.Id);
                        }
                    }
                }
            }

            if (idsToDelete.Count > 0)
            {
                using (var st = new SubTransaction(doc))
                {
                    try
                    {
                        st.Start();
                        doc.Delete(idsToDelete.ToList());
                        st.Commit();
                    }
                    catch
                    {
                        if (st.HasStarted()) st.RollBack();
                    }
                }
            }
        }

        // =========================================================================
        // CONTEXT & WALL BOUNDARY BUILDER (CLONE 3.0 3-PASS + STRICT ORTHOGONAL FACES)
        // =========================================================================

        private static bool IsExcludedVoidElement(Element elem)
        {
            if (elem == null) return false;
            string fam = (elem is FamilyInstance fi) ? (fi.Symbol?.FamilyName ?? string.Empty) : string.Empty;
            string typ = (elem is FamilyInstance fi2) ? AutoDimReferenceResolver.GetSymbolName(fi2.Symbol) : string.Empty;
            string combined = $"{fam} {typ} {elem.Name ?? string.Empty}".ToLowerInvariant();
            if (!combined.Contains("void")) return false;
            // GEMINI.md Lesson 11: keep "void tube" (grout/void tube accessories are real!)
            return !combined.Contains("tube");
        }

        private static WallBoundsInfo ExtractWallBoundaryInfo(Document doc, Wall wall, View view)
        {
            if (wall == null || view == null) return null;
            XYZ viewDir = view.ViewDirection;
            XYZ viewRight = view.RightDirection;
            XYZ viewUp = view.UpDirection;

            BoundingBoxXYZ wbb = wall.get_BoundingBox(view) ?? wall.get_BoundingBox(null);
            XYZ wMid = wbb != null ? (wbb.Min + wbb.Max) * 0.5 : XYZ.Zero;

            var info = new WallBoundsInfo();
            string uidPrefix = wall.UniqueId + ":";

            var passes = new (View vArg, bool incNonVis)[]
            {
                (view, false),
                (view, true),
                (null, true)
            };

            foreach (var (vArg, incNonVis) in passes)
            {
                GeometryElement geom = null;
                try
                {
                    var opt = new Options
                    {
                        ComputeReferences = true,
                        IncludeNonVisibleObjects = incNonVis
                    };
                    if (vArg != null) opt.View = vArg;
                    geom = wall.get_Geometry(opt);
                }
                catch { }
                if (geom == null) continue;

                foreach (GeometryObject obj in geom)
                {
                    if (!(obj is Solid solid) || solid.Faces.Size == 0) continue;

                    foreach (Face f in solid.Faces)
                    {
                        if (!(f is PlanarFace pf) || pf.Reference == null) continue;
                        XYZ n = pf.FaceNormal;
                        XYZ orig = pf.Origin;
                        double uF = orig.DotProduct(viewRight);
                        double vF = orig.DotProduct(viewUp);
                        string repStr = SafeStableRep(doc, pf.Reference);
                        string suf = repStr.Contains(uidPrefix)
                            ? repStr.Substring(repStr.IndexOf(uidPrefix, StringComparison.Ordinal) + uidPrefix.Length)
                            : repStr;

                        if (!string.IsNullOrEmpty(suf) && !info.RepMap.ContainsKey(suf))
                        {
                            info.RepMap[suf] = new RepEntry { U = uF, V = vF, Ref = pf.Reference, Kind = "FACE" };
                            info.PlanarFaces.Add((pf, pf.Reference, n, orig));

                            // Strictly orthogonal faces only (dot >= 0.9999, < 0.8 deg) to exclude tilted chamfer/bevel faces!
                            if (Math.Abs(Math.Abs(n.DotProduct(viewRight)) - 1.0) < 1e-4)
                            {
                                info.UFaces.Add(new WallFaceEntry { Face = pf, Ref = pf.Reference, Coord = uF, Origin = orig, Suffix = suf });
                            }
                            else if (Math.Abs(Math.Abs(n.DotProduct(viewUp)) - 1.0) < 1e-4)
                            {
                                info.VFaces.Add(new WallFaceEntry { Face = pf, Ref = pf.Reference, Coord = vF, Origin = orig, Suffix = suf });
                            }
                        }
                    }

                    foreach (Edge e in solid.Edges)
                    {
                        Reference eref = e.Reference;
                        if (eref == null) continue;
                        Curve c = e.AsCurve();
                        if (c == null) continue;
                        XYZ p0 = c.GetEndPoint(0), p1 = c.GetEndPoint(1);
                        if (p0.DistanceTo(p1) < 1e-4) continue;
                        XYZ vec = (p1 - p0).Normalize();
                        XYZ midPt = (p0 + p1) * 0.5;
                        double uE = midPt.DotProduct(viewRight);
                        double vE = midPt.DotProduct(viewUp);
                        double dotFront = (midPt - wMid).DotProduct(viewDir);

                        string repStr = SafeStableRep(doc, eref);
                        string suf = repStr.Contains(uidPrefix)
                            ? repStr.Substring(repStr.IndexOf(uidPrefix, StringComparison.Ordinal) + uidPrefix.Length)
                            : repStr;

                        if (!string.IsNullOrEmpty(suf) && !info.RepMap.ContainsKey(suf))
                        {
                            info.RepMap[suf] = new RepEntry { U = uE, V = vE, Ref = eref, Kind = "EDGE" };
                        }

                        // Collect primary view edges only (pass 1) and exclude synthetic :CUT_EDGE references!
                        if (vArg != null && !incNonVis && suf.IndexOf("CUT_EDGE", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            if (Math.Abs(Math.Abs(vec.DotProduct(viewUp)) - 1.0) < 0.03 ||
                                Math.Abs(Math.Abs(vec.DotProduct(viewDir)) - 1.0) < 0.03)
                            {
                                info.VertEdges.Add(new WallEdgeEntry { Curve = c, Ref = eref, Coord = uE, MidPt = midPt, DotFront = dotFront, Suffix = suf });
                            }
                            if (Math.Abs(Math.Abs(vec.DotProduct(viewRight)) - 1.0) < 0.03 ||
                                Math.Abs(Math.Abs(vec.DotProduct(viewDir)) - 1.0) < 0.03)
                            {
                                info.HorizEdges.Add(new WallEdgeEntry { Curve = c, Ref = eref, Coord = vE, MidPt = midPt, DotFront = dotFront, Suffix = suf });
                            }
                        }
                    }
                }
            }

            info.VertEdges.Sort((a, b) =>
            {
                int cmp = Math.Round(a.Coord, 3).CompareTo(Math.Round(b.Coord, 3));
                return cmp != 0 ? cmp : b.DotFront.CompareTo(a.DotFront);
            });
            info.HorizEdges.Sort((a, b) =>
            {
                int cmp = Math.Round(a.Coord, 3).CompareTo(Math.Round(b.Coord, 3));
                return cmp != 0 ? cmp : b.DotFront.CompareTo(a.DotFront);
            });
            info.UFaces.Sort((a, b) => a.Coord.CompareTo(b.Coord));
            info.VFaces.Sort((a, b) => a.Coord.CompareTo(b.Coord));

            if (info.VertEdges.Count == 0 || info.HorizEdges.Count == 0)
            {
                if (info.UFaces.Count == 0 || info.VFaces.Count == 0)
                    return null;

                info.LeftRef = info.UFaces[0].Ref;
                info.RightRef = info.UFaces[info.UFaces.Count - 1].Ref;
                info.MinU = info.UFaces[0].Coord;
                info.MaxU = info.UFaces[info.UFaces.Count - 1].Coord;
                info.BottomRef = info.VFaces[0].Ref;
                info.TopRef = info.VFaces[info.VFaces.Count - 1].Ref;
                info.MinV = info.VFaces[0].Coord;
                info.MaxV = info.VFaces[info.VFaces.Count - 1].Coord;
                info.FrontPt = info.UFaces[0].Origin;
                return info;
            }

            info.MinU = info.VertEdges[0].Coord;
            info.MaxU = info.VertEdges[info.VertEdges.Count - 1].Coord;
            info.MinV = info.HorizEdges[0].Coord;
            info.MaxV = info.HorizEdges[info.HorizEdges.Count - 1].Coord;

            // Prefer outer PlanarFace (:SURFACE) over view-specific edge when aligned within 0.02 ft
            info.LeftRef = (info.UFaces.Count > 0 && Math.Abs(info.UFaces[0].Coord - info.MinU) <= 0.02)
                ? info.UFaces[0].Ref : info.VertEdges[0].Ref;
            info.RightRef = (info.UFaces.Count > 0 && Math.Abs(info.UFaces[info.UFaces.Count - 1].Coord - info.MaxU) <= 0.02)
                ? info.UFaces[info.UFaces.Count - 1].Ref : info.VertEdges[info.VertEdges.Count - 1].Ref;
            info.BottomRef = (info.VFaces.Count > 0 && Math.Abs(info.VFaces[0].Coord - info.MinV) <= 0.02)
                ? info.VFaces[0].Ref : info.HorizEdges[0].Ref;
            info.TopRef = (info.VFaces.Count > 0 && Math.Abs(info.VFaces[info.VFaces.Count - 1].Coord - info.MaxV) <= 0.02)
                ? info.VFaces[info.VFaces.Count - 1].Ref : info.HorizEdges[info.HorizEdges.Count - 1].Ref;
            info.FrontPt = info.VertEdges[0].MidPt;
            return info;
        }

        private static Fam2DInfo ExtractFam2DInfo(FamilyInstance fi, View view)
        {
            XYZ vr = view.RightDirection, vu = view.UpDirection;
            XYZ pt = null;
            if (fi.Location is LocationPoint lp && lp.Point != null)
                pt = lp.Point;
            else if (fi.Location is LocationCurve lc && lc.Curve != null)
                pt = (lc.Curve.GetEndPoint(0) + lc.Curve.GetEndPoint(1)) * 0.5;

            double uMin, uMax, vMin, vMax;
            BoundingBoxXYZ bb = fi.get_BoundingBox(view) ?? fi.get_BoundingBox(null);
            if (bb != null)
            {
                XYZ[] corners =
                {
                    new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z),
                    new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z),
                    new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z),
                    new XYZ(bb.Min.X, bb.Max.Y, bb.Max.Z), new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z)
                };
                uMin = corners.Min(c => c.DotProduct(vr));
                uMax = corners.Max(c => c.DotProduct(vr));
                vMin = corners.Min(c => c.DotProduct(vu));
                vMax = corners.Max(c => c.DotProduct(vu));
                if (pt == null) pt = (bb.Min + bb.Max) * 0.5;
            }
            else
            {
                if (pt == null) pt = XYZ.Zero;
                double uc = pt.DotProduct(vr), vc = pt.DotProduct(vu);
                uMin = uc - 0.1; uMax = uc + 0.1;
                vMin = vc - 0.1; vMax = vc + 0.1;
            }

            return new Fam2DInfo
            {
                Elem = fi,
                Id = fi.Id.Value,
                FamilyName = fi.Symbol?.FamilyName ?? fi.Name ?? string.Empty,
                TypeName = AutoDimReferenceResolver.GetSymbolName(fi.Symbol),
                Pt3D = pt,
                U = pt.DotProduct(vr),
                V = pt.DotProduct(vu),
                UMin = uMin,
                UMax = uMax,
                VMin = vMin,
                VMax = vMax
            };
        }

        private static ViewPanelContext BuildViewPanelContext(Document doc, View view, Wall explicitWall = null)
        {
            if (doc == null || view == null) return null;

            AssemblyInstance asm = view.AssociatedAssemblyInstanceId != ElementId.InvalidElementId
                ? doc.GetElement(view.AssociatedAssemblyInstanceId) as AssemblyInstance
                : null;
            HashSet<long> memberIds = asm != null
                ? new HashSet<long>(asm.GetMemberIds().Select(id => id.Value))
                : null;

            Wall hostWall = explicitWall;
            if (hostWall == null)
            {
                var wallsInView = new FilteredElementCollector(doc, view.Id)
                    .OfCategory(BuiltInCategory.OST_Walls)
                    .WhereElementIsNotElementType()
                    .OfType<Wall>()
                    .ToList();
                if (memberIds != null)
                {
                    var asmWalls = wallsInView.Where(w => memberIds.Contains(w.Id.Value)).ToList();
                    if (asmWalls.Count > 0) wallsInView = asmWalls;
                }
                hostWall = wallsInView.FirstOrDefault() ?? (asm != null ? SheetTemplateAnalyzer.FindMainWall(doc, asm) : null);
            }
            if (hostWall == null) return null;

            WallBoundsInfo wb = ExtractWallBoundaryInfo(doc, hostWall, view);
            XYZ vr = view.RightDirection, vu = view.UpDirection;

            double minU, maxU, minV, maxV;
            XYZ frontPt;
            if (wb != null)
            {
                minU = wb.MinU; maxU = wb.MaxU;
                minV = wb.MinV; maxV = wb.MaxV;
                frontPt = wb.FrontPt;
            }
            else
            {
                Box2DFt w2d = SheetTemplateAnalyzer.ProjectWallOntoView(hostWall, view);
                minU = w2d.MinU; maxU = w2d.MaxU;
                minV = w2d.MinV; maxV = w2d.MaxV;
                BoundingBoxXYZ bb = hostWall.get_BoundingBox(view) ?? hostWall.get_BoundingBox(null);
                frontPt = bb != null ? (bb.Min + bb.Max) * 0.5 : view.Origin;
            }

            var ctx = new ViewPanelContext
            {
                View = view,
                Assembly = asm,
                Wall = hostWall,
                WallId = hostWall.Id.Value,
                WallBounds = wb,
                MinU = minU,
                MaxU = maxU,
                MinV = minV,
                MaxV = maxV,
                FrontPt = frontPt
            };

            long vidVal = view.Id.Value;
            foreach (FamilyInstance fi in new FilteredElementCollector(doc, view.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
            {
                if (fi.OwnerViewId != ElementId.InvalidElementId)
                {
                    if (fi.OwnerViewId.Value != vidVal) continue;
                }
                else
                {
                    if (memberIds != null && !memberIds.Contains(fi.Id.Value)) continue;
                    if (IsExcludedVoidElement(fi)) continue;
                }

                Fam2DInfo info = ExtractFam2DInfo(fi, view);
                info.UNorm = (info.U - ctx.MinU) / ctx.SpanU;
                info.VNorm = (info.V - ctx.MinV) / ctx.SpanV;
                ctx.FamInfos.Add(info);
                ctx.FamById[info.Id] = info;

                if (!ctx.FamByName.TryGetValue(info.FamilyName, out var list))
                {
                    list = new List<Fam2DInfo>();
                    ctx.FamByName[info.FamilyName] = list;
                }
                list.Add(info);
            }

            foreach (var list in ctx.FamByName.Values)
            {
                list.Sort((a, b) =>
                {
                    int cmp = Math.Round(a.U, 2).CompareTo(Math.Round(b.U, 2));
                    return cmp != 0 ? cmp : Math.Round(a.V, 2).CompareTo(Math.Round(b.V, 2));
                });
            }

            return ctx;
        }

        // =========================================================================
        // ENGINE 4: 2D DETAILS & DB.GROUP CLONER (9-ZONE + v_step_anchors + SOLO TEXTNOTE)
        // =========================================================================

        private static int CountAssemblyQtyForCallout(
            ViewPanelContext ctx,
            ShopDrawingMath.QuantityCalloutKind kind,
            double textUNorm)
        {
            if (ctx == null || ctx.FamInfos == null) return 0;
            bool isLeftEdge = textUNorm <= 0.35;
            bool isRightEdge = textUNorm >= 0.65;

            int count = 0;
            int gfFerruleCount = 0;
            int totalFerruleCount = 0;

            foreach (Fam2DInfo f in ctx.FamInfos)
            {
                if (f.Elem != null && f.Elem.OwnerViewId != ElementId.InvalidElementId)
                    continue; // skip 2D view-specific families

                string famLow = (f.FamilyName ?? string.Empty).ToLowerInvariant();
                string typeLow = (f.TypeName ?? string.Empty).ToLowerInvariant();

                switch (kind)
                {
                    case ShopDrawingMath.QuantityCalloutKind.VoidTube:
                        if (famLow.Contains("void tube")) count++;
                        break;
                    case ShopDrawingMath.QuantityCalloutKind.GroutTube:
                        if (famLow.Contains("grout tube")) count++;
                        break;
                    case ShopDrawingMath.QuantityCalloutKind.FerruleG:
                        if (famLow.Contains("ferrule") && !famLow.Contains("bracing") && !famLow.Contains("prop"))
                        {
                            totalFerruleCount++;
                            if (typeLow.Contains("gf") || (!typeLow.Contains("zf") && Math.Abs(f.VNorm - 0.58) <= 0.15))
                                gfFerruleCount++;
                        }
                        break;
                    case ShopDrawingMath.QuantityCalloutKind.BracingProp:
                        if (famLow.Contains("bracing") || famLow.Contains("prop")) count++;
                        break;
                    case ShopDrawingMath.QuantityCalloutKind.Lifter:
                        if (famLow.Contains("lifter")) count++;
                        break;
                    case ShopDrawingMath.QuantityCalloutKind.CastInPlate:
                        if (famLow.Contains("cast in plate") || famLow.Contains("cp1") || famLow.Contains("cip"))
                        {
                            if (isLeftEdge)
                            {
                                if (f.UNorm <= 0.35) count++;
                            }
                            else if (isRightEdge)
                            {
                                if (f.UNorm >= 0.65) count++;
                            }
                            else
                            {
                                count++;
                            }
                        }
                        break;
                }
            }

            if (kind == ShopDrawingMath.QuantityCalloutKind.FerruleG)
                return gfFerruleCount > 0 ? gfFerruleCount : totalFerruleCount;

            return count;
        }

        private static bool IsMissingCastInPlateOnDetailEdge(
            Document doc,
            View srcView,
            ViewPanelContext ctxSrc,
            ViewPanelContext ctxDst,
            out string sideLabel)
        {
            sideLabel = string.Empty;
            if (srcView == null || ctxSrc == null || ctxDst == null) return false;
            if (Math.Abs(srcView.ViewDirection.Z) <= 0.85 || !srcView.CropBoxActive) return false;

            Box2DFt srcCrop = SheetTemplateAnalyzer.GetViewCropBox2D(srcView);
            if (srcCrop == null || ctxSrc.SpanU <= 0.5 || srcCrop.Width >= 0.70 * ctxSrc.SpanU)
                return false;

            double anchorNormU = (srcCrop.CenterU - ctxSrc.MinU) / ctxSrc.SpanU;
            if (anchorNormU > 0.35 && anchorNormU < 0.65) return false;

            sideLabel = anchorNormU <= 0.35 ? "mép trái" : "mép phải";

            // Count CP1s in the source and target assemblies near that edge (even if hidden by cut plane)
            int CountEdgeCp1InAsm(ViewPanelContext ctx, bool leftSide)
            {
                if (ctx.Assembly == null) return 0;
                XYZ vr = ctx.View.RightDirection;
                int cnt = 0;
                foreach (ElementId mid in ctx.Assembly.GetMemberIds())
                {
                    if (!(doc.GetElement(mid) is FamilyInstance fi)) continue;
                    string famLow = (fi.Symbol?.FamilyName ?? string.Empty).ToLowerInvariant();
                    if (!famLow.Contains("cast in plate") && !famLow.Contains("cp1") && !famLow.Contains("cip"))
                        continue;
                    XYZ pt = (fi.Location as LocationPoint)?.Point;
                    if (pt == null)
                    {
                        BoundingBoxXYZ fbb = fi.get_BoundingBox(null);
                        if (fbb != null) pt = (fbb.Min + fbb.Max) * 0.5;
                    }
                    if (pt == null) continue;
                    double uN = (pt.DotProduct(vr) - ctx.MinU) / ctx.SpanU;
                    if (leftSide ? (uN <= 0.35) : (uN >= 0.65)) cnt++;
                }
                return cnt;
            }

            bool isLeft = anchorNormU <= 0.35;
            int srcCp1 = CountEdgeCp1InAsm(ctxSrc, isLeft);
            int dstCp1 = CountEdgeCp1InAsm(ctxDst, isLeft);
            return srcCp1 > 0 && dstCp1 == 0;
        }

        private static int Clone2DElementsWith9ZoneAnchor(
            Document doc,
            View srcView,
            ViewPanelContext ctxSrc,
            View dstView,
            ViewPanelContext ctxDst,
            out string warningMessage)
        {
            warningMessage = string.Empty;
            var srcWall2D = new Box2DFt { MinU = ctxSrc.MinU, MaxU = ctxSrc.MaxU, MinV = ctxSrc.MinV, MaxV = ctxSrc.MaxV };
            var dstWall2D = new Box2DFt { MinU = ctxDst.MinU, MaxU = ctxDst.MaxU, MinV = ctxDst.MinV, MaxV = ctxDst.MaxV };

            bool isTopDownDst = Math.Abs(dstView.ViewDirection.Z) > 0.85;
            Box2DFt srcCrop2D = srcView.CropBoxActive ? SheetTemplateAnalyzer.GetViewCropBox2D(srcView) : null;
            bool isFullSectionA = isTopDownDst && (srcCrop2D == null || srcCrop2D.Width >= 0.70 * ctxSrc.SpanU);

            // Option B1: detect local detail Section B targeting an edge with 0 CP1 on target panel (e.g. L2P024 bevel)
            bool omitCp1DetailNotes = IsMissingCastInPlateOnDetailEdge(doc, srcView, ctxSrc, ctxDst, out string emptySideLabel);
            if (omitCp1DetailNotes)
                warningMessage = $"{dstView.Name}: {emptySideLabel} không có CP1 (đã bỏ nhãn/dim CP1)";

            // Identify microscopic 2D corner helper DetailCurves referenced by diagonal dims in srcView
            var diagHelperDcIds = new HashSet<long>();
            try
            {
                XYZ sVr = srcView.RightDirection, sVu = srcView.UpDirection;
                foreach (Dimension dEl in new FilteredElementCollector(doc, srcView.Id)
                    .OfCategory(BuiltInCategory.OST_Dimensions)
                    .WhereElementIsNotElementType()
                    .OfType<Dimension>())
                {
                    if (dEl is SpotDimension || dEl is AngularDimension) continue;
                    if (!(dEl.Curve is Line dLine)) continue;
                    XYZ dv = dLine.Direction;
                    if (Math.Abs(dv.DotProduct(sVr)) < 0.998 && Math.Abs(dv.DotProduct(sVu)) < 0.998)
                    {
                        foreach (Reference rItem in dEl.References)
                        {
                            if (doc.GetElement(rItem.ElementId) is DetailCurve)
                                diagHelperDcIds.Add(rItem.ElementId.Value);
                        }
                    }
                }
            }
            catch { }

            var soloSources = new List<(Element el, Box2DFt srcBox, bool isCg, string updatedText)>();
            var freeCurveSources = new List<(Element el, Box2DFt srcBox)>();
            var fullSpanHorizCurves = new List<(DetailCurve dc, double leftCover, double rightCover, double vSrc)>();
            var fullSpanFilledRegions = new List<(FilledRegion fr, Box2DFt srcBox, double leftCover, double rightCover)>();
            var deletedTextNoteBoxes = new List<Box2DFt>();
            var keptTextNoteBoxes = new List<Box2DFt>();
            var rebarDotCandidates = new List<(FamilyInstance fi, Box2DFt srcBox)>();
            long srcVidVal = srcView.Id.Value;
            XYZ srcVr = srcView.RightDirection;

            foreach (Element el in new FilteredElementCollector(doc, srcView.Id).WhereElementIsNotElementType())
            {
                if (el is Dimension || el is SpotDimension || el is IndependentTag)
                    continue;

                // Preserve DB.Group intact; skip child elements that belong to a Group (Lesson 17)
                if (el is Group grp)
                {
                    if (grp.OwnerViewId.Value == srcVidVal || grp.ViewSpecific)
                    {
                        Box2DFt b = ComputeView2DBox(doc, grp, srcView);
                        if (b != null) soloSources.Add((grp, b, false, null));
                    }
                    continue;
                }

                if (el.GroupId != ElementId.InvalidElementId)
                    continue;

                if (el is DetailCurve dc)
                {
                    if (diagHelperDcIds.Contains(dc.Id.Value)) continue;
                    // Lowered from 0.05 ft (15.2mm) -> 0.006 ft (1.8mm) so 8mm rebar hooks on Section A/B are preserved!
                    if (dc.GeometryCurve != null && dc.GeometryCurve.Length < 0.006) continue;
                    Box2DFt b = ComputeView2DBox(doc, dc, srcView);
                    if (b == null) continue;

                    // Full-span horizontal rebar line in Section A (>= 85% wall span): resize endpoints to target wall span!
                    if (isFullSectionA && dc.GeometryCurve is Line ln &&
                        Math.Abs(ln.Direction.Normalize().DotProduct(srcVr)) >= 0.99 &&
                        b.Width >= 0.85 * ctxSrc.SpanU)
                    {
                        double leftCov = b.MinU - ctxSrc.MinU;
                        double rightCov = ctxSrc.MaxU - b.MaxU;
                        fullSpanHorizCurves.Add((dc, leftCov, rightCov, b.CenterV));
                        continue;
                    }

                    freeCurveSources.Add((dc, b));
                }
                else if (el is TextNote tn)
                {
                    // Clone 3.0 rule: keep TextNote as solo anchor (never dragged by touching DetailCurves)
                    Box2DFt b = ComputeView2DBox(doc, tn, srcView);
                    if (b == null) continue;

                    string rawTxt = tn.Text ?? string.Empty;
                    string trimUp = rawTxt.Trim().ToUpperInvariant();

                    // Option B1: omit standalone "CP1" detail label on empty-CP1 beveled edge (e.g. B - L2P024)
                    if (omitCp1DetailNotes && (trimUp == "CP1" || trimUp.StartsWith("CP1 ") || trimUp.StartsWith("CP1-") || trimUp.Contains("CIP1")))
                    {
                        deletedTextNoteBoxes.Add(b);
                        continue;
                    }

                    // Dynamic <Qty>/<Code> callout update (Bug #5: 11/V70, 11/T70, 16/F20G, 4/EL2, 4/CP1-NF)
                    string updatedText = null;
                    double textUNorm = (b.CenterU - ctxSrc.MinU) / ctxSrc.SpanU;
                    var qKind = ShopDrawingMath.ClassifyQuantityCallout(rawTxt, out _, out _);
                    if (qKind != ShopDrawingMath.QuantityCalloutKind.Unknown)
                    {
                        int srcQty = CountAssemblyQtyForCallout(ctxSrc, qKind, textUNorm);
                        int dstQty = CountAssemblyQtyForCallout(ctxDst, qKind, textUNorm);
                        if (ShopDrawingMath.TryUpdateQuantityCalloutText(rawTxt, srcQty, dstQty, out string newTxt, out bool shouldDelete))
                        {
                            if (shouldDelete)
                            {
                                deletedTextNoteBoxes.Add(b);
                                continue; // e.g. Left "4/CP1-NF" when L2P024 has 0 Left CP1
                            }
                            updatedText = newTxt;
                        }
                    }

                    keptTextNoteBoxes.Add(b);
                    soloSources.Add((tn, b, false, updatedText));
                }
                else if (el is FilledRegion fr)
                {
                    Box2DFt b = ComputeView2DBox(doc, fr, srcView);
                    if (b != null)
                    {
                        // Full-width horizontal recess hatch strip (>= 85% wall span, aspect > 3:1): resize to target wall span!
                        bool isFullWidthStrip = false;
                        try
                        {
                            if (!isTopDownDst && Math.Abs(ctxDst.SpanU - ctxSrc.SpanU) > 0.15 &&
                                b.Width >= 0.85 * ctxSrc.SpanU && b.Height > 0.02 && b.Width > b.Height * 3.0)
                            {
                                var loops = fr.GetBoundaries();
                                if (loops != null && loops.Count == 1)
                                    isFullWidthStrip = true;
                            }
                        }
                        catch { }

                        if (isFullWidthStrip)
                            fullSpanFilledRegions.Add((fr, b, b.MinU - ctxSrc.MinU, ctxSrc.MaxU - b.MaxU));
                        else
                            soloSources.Add((fr, b, false, null));
                    }
                }
                else if (el is FamilyInstance fi && fi.OwnerViewId.Value == srcVidVal)
                {
                    long cid = fi.Category?.Id.Value ?? 0;
                    if (cid == (long)BuiltInCategory.OST_DetailComponents ||
                        cid == (long)BuiltInCategory.OST_GenericAnnotation)
                    {
                        Box2DFt b = ComputeView2DBox(doc, fi, srcView);
                        if (b != null)
                        {
                            string combined = $"{fi.Symbol?.FamilyName ?? string.Empty} {AutoDimReferenceResolver.GetSymbolName(fi.Symbol)}".ToLowerInvariant();
                            bool isCg = combined.Contains("g central") || combined.Contains("central panel");
                            if (isFullSectionA && Math.Abs(ctxDst.SpanU - ctxSrc.SpanU) > 0.25 && combined.Contains("rebar dot"))
                            {
                                rebarDotCandidates.Add((fi, b));
                            }
                            else
                            {
                                soloSources.Add((fi, b, isCg, null));
                            }
                        }
                    }
                }
            }

            // Group rebar dot rows in full Section A: rows with >= 8 dots get dynamically re-arrayed to target wall length;
            // sparse corner dots (e.g. D12 with 2 per row) fall back to soloSources 9-zone anchoring.
            var rebarDotRows = new List<(FamilyInstance templateFi, double vSrc, List<double> srcUs)>();
            if (rebarDotCandidates.Count > 0)
            {
                var bySym = rebarDotCandidates.GroupBy(x => x.fi.GetTypeId().Value);
                foreach (var symGrp in bySym)
                {
                    var items = symGrp.OrderBy(x => x.srcBox.CenterV).ToList();
                    var vClusters = new List<List<(FamilyInstance fi, Box2DFt srcBox)>>();
                    foreach (var it in items)
                    {
                        if (vClusters.Count == 0 || Math.Abs(it.srcBox.CenterV - vClusters[vClusters.Count - 1][0].srcBox.CenterV) > 0.06)
                            vClusters.Add(new List<(FamilyInstance, Box2DFt)> { it });
                        else
                            vClusters[vClusters.Count - 1].Add(it);
                    }

                    foreach (var row in vClusters)
                    {
                        if (row.Count >= 8)
                        {
                            var sortedRow = row.OrderBy(x => x.srcBox.CenterU).ToList();
                            double avgV = sortedRow.Average(x => x.srcBox.CenterV);
                            rebarDotRows.Add((sortedRow[0].fi, avgV, sortedRow.Select(x => x.srcBox.CenterU).ToList()));
                        }
                        else
                        {
                            foreach (var it in row)
                                soloSources.Add((it.fi, it.srcBox, false, null));
                        }
                    }
                }
            }

            if (soloSources.Count == 0 && freeCurveSources.Count == 0 && fullSpanHorizCurves.Count == 0 &&
                fullSpanFilledRegions.Count == 0 && rebarDotRows.Count == 0)
                return 0;

            // Build internal wall step/corbel vertical face anchors (e.g. column corbels matching v_faces suffixes)
            var vStepAnchors = new List<(double vs, double vd)>
            {
                (ctxSrc.MinV, ctxDst.MinV),
                (ctxSrc.MaxV, ctxDst.MaxV)
            };
            if (ctxSrc.WallBounds != null && ctxDst.WallBounds != null &&
                ctxSrc.WallBounds.VFaces.Count > 0 && ctxDst.WallBounds.VFaces.Count > 0)
            {
                var dstVBySuf = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (var fD in ctxDst.WallBounds.VFaces)
                {
                    if (!string.IsNullOrEmpty(fD.Suffix) && !dstVBySuf.ContainsKey(fD.Suffix))
                        dstVBySuf[fD.Suffix] = fD.Coord;
                }
                foreach (var fS in ctxSrc.WallBounds.VFaces)
                {
                    if (!string.IsNullOrEmpty(fS.Suffix) && dstVBySuf.TryGetValue(fS.Suffix, out double vdVal))
                    {
                        if (fS.Coord > ctxSrc.MinV + 0.05 && fS.Coord < ctxSrc.MaxV - 0.05)
                            vStepAnchors.Add((fS.Coord, vdVal));
                    }
                }
            }

            // Cluster touching standalone DetailCurves BEFORE copying (immune to CopyElements order shuffling!)
            const double touchTol = 0.15;
            var clusters = new List<(List<Element> elems, Box2DFt srcBox)>();
            var visited = new bool[freeCurveSources.Count];
            for (int i = 0; i < freeCurveSources.Count; i++)
            {
                if (visited[i]) continue;
                var idxs = new List<int> { i };
                visited[i] = true;
                int head = 0;
                while (head < idxs.Count)
                {
                    Box2DFt cur = freeCurveSources[idxs[head++]].srcBox;
                    for (int j = 0; j < freeCurveSources.Count; j++)
                    {
                        if (visited[j]) continue;
                        Box2DFt oth = freeCurveSources[j].srcBox;
                        if (cur.MinU - touchTol <= oth.MaxU && cur.MaxU + touchTol >= oth.MinU &&
                            cur.MinV - touchTol <= oth.MaxV && cur.MaxV + touchTol >= oth.MinV)
                        {
                            visited[j] = true;
                            idxs.Add(j);
                        }
                    }
                }

                clusters.Add((
                    idxs.Select(k => freeCurveSources[k].el).ToList(),
                    new Box2DFt
                    {
                        MinU = idxs.Min(k => freeCurveSources[k].srcBox.MinU),
                        MaxU = idxs.Max(k => freeCurveSources[k].srcBox.MaxU),
                        MinV = idxs.Min(k => freeCurveSources[k].srcBox.MinV),
                        MaxV = idxs.Max(k => freeCurveSources[k].srcBox.MaxV)
                    }));
            }

            var copyOpts = new CopyPasteOptions();
            copyOpts.SetDuplicateTypeNamesHandler(new SilentDuplicateHandler());

            double? measuredRotDelta = null;

            XYZ dstVr = dstView.RightDirection;
            XYZ dstVu = dstView.UpDirection;
            XYZ dstVd = dstView.ViewDirection;
            XYZ dstCentroid = ComputeSolidCentroid(ctxDst.Wall);

            double srcCenterU = 0.5 * (ctxSrc.MinU + ctxSrc.MaxU);
            double srcCenterV = 0.5 * (ctxSrc.MinV + ctxSrc.MaxV);
            double dstCenterU = 0.5 * (ctxDst.MinU + ctxDst.MaxU);
            double dstCenterV = 0.5 * (ctxDst.MinV + ctxDst.MaxV);

            double MapV(double vS)
            {
                if (vStepAnchors.Count > 2)
                {
                    var bestStep = vStepAnchors.OrderBy(p => Math.Abs(vS - p.vs)).First();
                    return bestStep.vd + (vS - bestStep.vs);
                }
                if (vS >= ctxSrc.MaxV - ctxSrc.SpanV * 0.25)
                    return ctxDst.MaxV + (vS - ctxSrc.MaxV);
                if (vS <= ctxSrc.MinV + ctxSrc.SpanV * 0.25)
                    return ctxDst.MinV + (vS - ctxSrc.MinV);
                return dstCenterV + (vS - srcCenterV);
            }

            int totalPasted = 0;

            void CopyRotateAndPlace(List<Element> srcGroupElems, Box2DFt srcBox, bool isCg, string updatedText)
            {
                var ids = srcGroupElems.Select(e => e.Id).ToList();
                ICollection<ElementId> pastedCol;
                try
                {
                    pastedCol = ElementTransformUtils.CopyElements(srcView, ids, dstView, Transform.Identity, copyOpts);
                }
                catch
                {
                    return;
                }
                if (pastedCol == null || pastedCol.Count == 0) return;
                var pastedIds = pastedCol.ToList();
                totalPasted += pastedIds.Count;

                // Apply dynamic quantity update to copied TextNote if applicable
                if (updatedText != null)
                {
                    foreach (ElementId pid in pastedIds)
                    {
                        if (doc.GetElement(pid) is TextNote pastedTn)
                        {
                            try { pastedTn.Text = updatedText; } catch { }
                        }
                    }
                }

                // Cancel in-plane paste rotation on horizontal sections (A, B)
                if (isTopDownDst)
                {
                    if (!measuredRotDelta.HasValue)
                        measuredRotDelta = MeasureUnitRotationDelta(doc, srcView, dstView, srcGroupElems, pastedIds);

                    if (measuredRotDelta.HasValue && Math.Abs(measuredRotDelta.Value) > 1e-4)
                    {
                        try
                        {
                            Line axis = Line.CreateUnbound(dstView.Origin, dstView.ViewDirection);
                            ElementTransformUtils.RotateElements(doc, pastedIds, axis, measuredRotDelta.Value);
                        }
                        catch { }
                    }
                }

                Box2DFt dstBox = ComputeUnionView2DBox(doc, pastedIds, dstView);
                if (dstBox == null) return;

                double tgtU, tgtV;
                if (isCg && dstCentroid != null)
                {
                    tgtU = dstCentroid.DotProduct(dstVr);
                    tgtV = dstCentroid.DotProduct(dstVu);
                }
                else
                {
                    double uS = srcBox.CenterU;
                    double vS = srcBox.CenterV;

                    // Horizontal 9-zone anchor (25% edge zone per Clone 3.0)
                    if (uS <= ctxSrc.MinU + ctxSrc.SpanU * 0.25)
                        tgtU = ctxDst.MinU + (uS - ctxSrc.MinU);
                    else if (uS >= ctxSrc.MaxU - ctxSrc.SpanU * 0.25)
                        tgtU = ctxDst.MaxU + (uS - ctxSrc.MaxU);
                    else
                        tgtU = dstCenterU + (uS - srcCenterU);

                    tgtV = MapV(vS);
                }

                double du = tgtU - dstBox.CenterU;
                double dv = tgtV - dstBox.CenterV;
                if (Math.Sqrt(du * du + dv * dv) > 0.005)
                {
                    try
                    {
                        ElementTransformUtils.MoveElements(doc, pastedIds, dstVr.Multiply(du) + dstVu.Multiply(dv));
                    }
                    catch { }
                }
            }

            foreach (var solo in soloSources)
                CopyRotateAndPlace(new List<Element> { solo.el }, solo.srcBox, solo.isCg, solo.updatedText);

            double BoxDist2D(Box2DFt a, Box2DFt b)
            {
                double dx = Math.Max(0.0, Math.Max(a.MinU - b.MaxU, b.MinU - a.MaxU));
                double dy = Math.Max(0.0, Math.Max(a.MinV - b.MaxV, b.MinV - a.MaxV));
                return Math.Sqrt(dx * dx + dy * dy);
            }

            foreach (var cl in clusters)
            {
                // Skip orphan leader DetailCurve cluster attached to a deleted TextNote (e.g. Left 4/CP1-NF on L2P024)
                if (deletedTextNoteBoxes.Count > 0)
                {
                    bool outsideWall = cl.srcBox.MaxV >= ctxSrc.MaxV - 0.15 || cl.srcBox.MinV <= ctxSrc.MinV + 0.15 ||
                                       cl.srcBox.MaxU <= ctxSrc.MinU + 0.15 || cl.srcBox.MinU >= ctxSrc.MaxU - 0.15;
                    if (outsideWall)
                    {
                        double minDelDist = deletedTextNoteBoxes.Min(db => BoxDist2D(cl.srcBox, db));
                        double minKeepDist = keptTextNoteBoxes.Count > 0
                            ? keptTextNoteBoxes.Min(kb => BoxDist2D(cl.srcBox, kb))
                            : double.MaxValue;
                        if (minDelDist <= 1.2 && minDelDist < minKeepDist)
                            continue;
                    }
                }
                CopyRotateAndPlace(cl.elems, cl.srcBox, isCg: false, updatedText: null);
            }

            // Recreate full-width horizontal FilledRegion strips (e.g. 20mm Recess hatch) resized to target wall span
            double dstPlaneD = dstView.Origin.DotProduct(dstVd);
            foreach (var (srcFr, srcBoxFr, leftCov, rightCov) in fullSpanFilledRegions)
            {
                double uStart = ctxDst.MinU + leftCov;
                double uEnd = ctxDst.MaxU - rightCov;
                double vBot = MapV(srcBoxFr.MinV);
                double vTop = MapV(srcBoxFr.MaxV);
                bool createdFr = false;
                if (uEnd > uStart + 0.05 && vTop > vBot + 0.01)
                {
                    try
                    {
                        XYZ p0 = dstVr.Multiply(uStart) + dstVu.Multiply(vBot) + dstVd.Multiply(dstPlaneD);
                        XYZ p1 = dstVr.Multiply(uEnd) + dstVu.Multiply(vBot) + dstVd.Multiply(dstPlaneD);
                        XYZ p2 = dstVr.Multiply(uEnd) + dstVu.Multiply(vTop) + dstVd.Multiply(dstPlaneD);
                        XYZ p3 = dstVr.Multiply(uStart) + dstVu.Multiply(vTop) + dstVd.Multiply(dstPlaneD);
                        var loop = new CurveLoop();
                        loop.Append(Line.CreateBound(p0, p1));
                        loop.Append(Line.CreateBound(p1, p2));
                        loop.Append(Line.CreateBound(p2, p3));
                        loop.Append(Line.CreateBound(p3, p0));
                        FilledRegion newFr = FilledRegion.Create(doc, srcFr.GetTypeId(), dstView.Id, new List<CurveLoop> { loop });
                        if (newFr != null)
                        {
                            totalPasted++;
                            createdFr = true;
                        }
                    }
                    catch { }
                }
                if (!createdFr)
                    CopyRotateAndPlace(new List<Element> { srcFr }, srcBoxFr, isCg: false, updatedText: null);
            }

            // Recreate full-span horizontal rebar DetailCurves sized accurately to target wall [MinU+leftCov .. MaxU-rightCov]
            foreach (var (srcDc, leftCov, rightCov, vSrc) in fullSpanHorizCurves)
            {
                double uStart = ctxDst.MinU + leftCov;
                double uEnd = ctxDst.MaxU - rightCov;
                if (uEnd <= uStart + 0.05) continue;
                double vDst = MapV(vSrc);
                XYZ p0 = dstVr.Multiply(uStart) + dstVu.Multiply(vDst) + dstVd.Multiply(dstPlaneD);
                XYZ p1 = dstVr.Multiply(uEnd) + dstVu.Multiply(vDst) + dstVd.Multiply(dstPlaneD);
                try
                {
                    DetailCurve newDc = doc.Create.NewDetailCurve(dstView, Line.CreateBound(p0, p1));
                    if (newDc != null)
                    {
                        try { if (srcDc.LineStyle != null) newDc.LineStyle = srcDc.LineStyle; } catch { }
                        totalPasted++;
                    }
                }
                catch { }
            }

            // Re-array horizontal rows of 2D rebar dots (HPCE_CD REBAR DOT) to fit target wall length without overhang/gap
            foreach (var (tmplFi, vSrc, srcUs) in rebarDotRows)
            {
                List<double> targetUs = ShopDrawingMath.ComputeRebarDotRowPositions(
                    srcUs, ctxSrc.MinU, ctxSrc.MaxU, ctxDst.MinU, ctxDst.MaxU);
                if (targetUs.Count == 0) continue;

                ICollection<ElementId> baseCol;
                try
                {
                    baseCol = ElementTransformUtils.CopyElements(srcView, new List<ElementId> { tmplFi.Id }, dstView, Transform.Identity, copyOpts);
                }
                catch { continue; }
                if (baseCol == null || baseCol.Count == 0) continue;
                var baseIds = baseCol.ToList();
                ElementId baseId = baseIds[0];

                if (isTopDownDst)
                {
                    if (!measuredRotDelta.HasValue)
                        measuredRotDelta = MeasureUnitRotationDelta(doc, srcView, dstView, new List<Element> { tmplFi }, baseIds);
                    if (measuredRotDelta.HasValue && Math.Abs(measuredRotDelta.Value) > 1e-4)
                    {
                        try
                        {
                            Line axis = Line.CreateUnbound(dstView.Origin, dstView.ViewDirection);
                            ElementTransformUtils.RotateElements(doc, baseIds, axis, measuredRotDelta.Value);
                        }
                        catch { }
                    }
                }

                Box2DFt baseBox = ComputeView2DBox(doc, doc.GetElement(baseId), dstView);
                if (baseBox == null) continue;

                double vDst = MapV(vSrc);
                double du0 = targetUs[0] - baseBox.CenterU;
                double dv0 = vDst - baseBox.CenterV;
                try
                {
                    ElementTransformUtils.MoveElement(doc, baseId, dstVr.Multiply(du0) + dstVu.Multiply(dv0));
                    totalPasted++;
                }
                catch { continue; }

                for (int k = 1; k < targetUs.Count; k++)
                {
                    double stepU = targetUs[k] - targetUs[0];
                    if (Math.Abs(stepU) < 1e-4) continue;
                    try
                    {
                        ICollection<ElementId> dup = ElementTransformUtils.CopyElement(doc, baseId, dstVr.Multiply(stepU));
                        if (dup != null) totalPasted += dup.Count;
                    }
                    catch { }
                }
            }

            return totalPasted;
        }

        // =========================================================================
        // ENGINE 1: UNIVERSAL DIMENSION BLUEPRINT EXTRACTOR & RECREATOR (CLONE 3.0)
        // =========================================================================

        private static List<DimBlueprint> ExtractDimensionBlueprints(Document doc, View viewSrc, ViewPanelContext ctxSrc)
        {
            var blueprints = new List<DimBlueprint>();
            XYZ vr = viewSrc.RightDirection, vu = viewSrc.UpDirection;

            var dims = new FilteredElementCollector(doc, viewSrc.Id)
                .OfCategory(BuiltInCategory.OST_Dimensions)
                .WhereElementIsNotElementType()
                .OfType<Dimension>()
                .Where(d => !(d is SpotDimension) && d.GroupId == ElementId.InvalidElementId)
                .ToList();

            string wallUidPrefix = ctxSrc.Wall != null ? ctxSrc.Wall.UniqueId + ":" : string.Empty;

            foreach (Dimension dim in dims)
            {
                try
                {
                    Curve curve = dim.Curve;
                    if (!(curve is Line) && !(curve is Arc)) continue;
                    ReferenceArray refs = dim.References;
                    if (refs == null || refs.Size < 2) continue;

                    string axisMode;
                    double duRaw = 1.0, dvRaw = 0.0;
                    DimArcInfo arcInfo = null;

                    if (curve is Arc arc)
                    {
                        axisMode = "ANGULAR";
                        XYZ cPt = arc.Center;
                        XYZ origPt = SafeDimLinePoint(dim) ?? cPt;
                        double angMid = Math.Atan2((origPt - cPt).DotProduct(vu), (origPt - cPt).DotProduct(vr));
                        arcInfo = new DimArcInfo
                        {
                            UCenterNorm = (cPt.DotProduct(vr) - ctxSrc.MinU) / ctxSrc.SpanU,
                            VCenterNorm = (cPt.DotProduct(vu) - ctxSrc.MinV) / ctxSrc.SpanV,
                            Radius = arc.Radius,
                            AngMid = angMid
                        };
                    }
                    else
                    {
                        XYZ ldir = ((Line)curve).Direction.Normalize();
                        duRaw = ldir.DotProduct(vr);
                        dvRaw = ldir.DotProduct(vu);
                        double du = Math.Abs(duRaw), dv = Math.Abs(dvRaw);
                        if (du >= 0.998) axisMode = "H";
                        else if (dv >= 0.998) axisMode = "V";
                        else axisMode = "DIAG";
                    }

                    XYZ origin = SafeDimLinePoint(dim);
                    if (origin == null) continue;
                    double uLine = origin.DotProduct(vr);
                    double vLine = origin.DotProduct(vu);

                    string zone;
                    double perpOffset = 0.0, normPerp = 0.5;
                    if (axisMode == "H")
                    {
                        if (vLine >= ctxSrc.MaxV - 0.02)
                        {
                            zone = "TOP"; perpOffset = vLine - ctxSrc.MaxV; normPerp = 1.0;
                        }
                        else if (vLine <= ctxSrc.MinV + 0.02)
                        {
                            zone = "BOTTOM"; perpOffset = vLine - ctxSrc.MinV; normPerp = 0.0;
                        }
                        else
                        {
                            zone = "INTERNAL_H"; perpOffset = vLine - ctxSrc.MinV; normPerp = (vLine - ctxSrc.MinV) / ctxSrc.SpanV;
                        }
                    }
                    else if (axisMode == "V")
                    {
                        if (uLine <= ctxSrc.MinU + 0.02)
                        {
                            zone = "LEFT"; perpOffset = uLine - ctxSrc.MinU; normPerp = 0.0;
                        }
                        else if (uLine >= ctxSrc.MaxU - 0.02)
                        {
                            zone = "RIGHT"; perpOffset = uLine - ctxSrc.MaxU; normPerp = 1.0;
                        }
                        else
                        {
                            zone = "INTERNAL_V"; perpOffset = uLine - ctxSrc.MinU; normPerp = (uLine - ctxSrc.MinU) / ctxSrc.SpanU;
                        }
                    }
                    else
                    {
                        zone = "DIAG";
                    }

                    // 1. Inspect segments to get valid 1D endpoints (filters ghost CUT_EDGE segments) & text/offsets
                    XYZ measureVec = axisMode == "V" ? vu : vr;
                    double minC = axisMode == "V" ? ctxSrc.MinV : ctxSrc.MinU;
                    double maxC = axisMode == "V" ? ctxSrc.MaxV : ctxSrc.MaxU;
                    double spanC = Math.Max(0.1, maxC - minC);
                    double tolSpan = Math.Max(spanC * 0.5, 5.0);

                    int segCount = dim.NumberOfSegments;
                    var validSegPts = new List<double>();
                    var segInfos = new List<DimSegInfo>();
                    double sourceSingleValFt = 0.0;

                    if (segCount == 0)
                    {
                        double? dVal = null;
                        try { dVal = dim.Value; } catch { }
                        if (dVal.HasValue && dVal.Value > 0.0)
                            sourceSingleValFt = dVal.Value;
                        XYZ dOrig = SafeDimOriginSingle(dim) ?? origin;
                        double mid1D = dOrig.DotProduct(measureVec);
                        if (dVal.HasValue && dVal.Value > 0.003)
                        {
                            validSegPts.Add(mid1D - 0.5 * dVal.Value);
                            validSegPts.Add(mid1D + 0.5 * dVal.Value);
                        }

                        double duTxt = 0, dvTxt = 0;
                        bool hasShift = false;
                        try
                        {
                            XYZ tpos = dim.TextPosition;
                            if (tpos != null)
                            {
                                duTxt = tpos.DotProduct(vr) - dOrig.DotProduct(vr);
                                dvTxt = tpos.DotProduct(vu) - dOrig.DotProduct(vu);
                                hasShift = Math.Abs(duTxt) > 0.03 || Math.Abs(dvTxt) > 0.03;
                            }
                        }
                        catch { }

                        segInfos.Add(new DimSegInfo
                        {
                            MidCoord = mid1D,
                            Prefix = SafeStr(() => dim.Prefix),
                            Suffix = SafeStr(() => dim.Suffix),
                            Above = SafeStr(() => dim.Above),
                            Below = SafeStr(() => dim.Below),
                            Override = SafeStr(() => dim.ValueOverride),
                            DuTxt = duTxt,
                            DvTxt = dvTxt,
                            HasShift = hasShift
                        });
                    }
                    else
                    {
                        for (int sIdx = 0; sIdx < segCount; sIdx++)
                        {
                            DimensionSegment seg = dim.Segments.get_Item(sIdx);
                            if (seg == null) continue;
                            XYZ segOrig = null;
                            double? segVal = null;
                            try { segOrig = seg.Origin; } catch { }
                            try { segVal = seg.Value; } catch { }
                            if (segOrig == null || !segVal.HasValue) continue;
                            if (segVal.Value < 0.003) continue;

                            double midC = segOrig.DotProduct(measureVec);
                            double ptA = midC - 0.5 * segVal.Value;
                            double ptB = midC + 0.5 * segVal.Value;

                            if ((axisMode == "H" || axisMode == "V") &&
                                (ptA < minC - tolSpan || ptB > maxC + tolSpan))
                                continue;

                            validSegPts.Add(ptA);
                            validSegPts.Add(ptB);

                            double duTxt = 0, dvTxt = 0;
                            bool hasShift = false;
                            try
                            {
                                XYZ tpos = seg.TextPosition;
                                if (tpos != null)
                                {
                                    duTxt = tpos.DotProduct(vr) - segOrig.DotProduct(vr);
                                    dvTxt = tpos.DotProduct(vu) - segOrig.DotProduct(vu);
                                    hasShift = Math.Abs(duTxt) > 0.03 || Math.Abs(dvTxt) > 0.03;
                                }
                            }
                            catch { }

                            segInfos.Add(new DimSegInfo
                            {
                                MidCoord = midC,
                                Prefix = SafeStr(() => seg.Prefix),
                                Suffix = SafeStr(() => seg.Suffix),
                                Above = SafeStr(() => seg.Above),
                                Below = SafeStr(() => seg.Below),
                                Override = SafeStr(() => seg.ValueOverride),
                                DuTxt = duTxt,
                                DvTxt = dvTxt,
                                HasShift = hasShift
                            });
                        }
                    }

                    segInfos.Sort((a, b) => a.MidCoord.CompareTo(b.MidCoord));

                    var uniqueSegPts = new List<double>();
                    foreach (double pv in validSegPts.OrderBy(x => x))
                    {
                        if (uniqueSegPts.Count == 0 || Math.Abs(pv - uniqueSegPts[uniqueSegPts.Count - 1]) > 0.01)
                            uniqueSegPts.Add(pv);
                    }

                    // 2. Two-pass reference extraction
                    var rawRefs = new List<(Reference r, Element el, long eid, string rep, double? coord1D, bool isKnown)>();
                    var knownCoords = new List<double>();

                    for (int i = 0; i < refs.Size; i++)
                    {
                        Reference r = refs.get_Item(i);
                        Element el = doc.GetElement(r.ElementId);
                        if (el == null) continue;
                        string rep = SafeStableRep(doc, r);
                        var (c1D, known) = GetRef1DCoordinate(doc, r, el, viewSrc, ctxSrc, axisMode == "DIAG" ? "H" : axisMode);
                        if (known && c1D.HasValue) knownCoords.Add(c1D.Value);
                        rawRefs.Add((r, el, el.Id.Value, rep, c1D, known));
                    }

                    var bp = new DimBlueprint
                    {
                        DimType = dim.DimensionType,
                        AxisMode = axisMode,
                        Zone = zone,
                        PerpOffset = perpOffset,
                        NormPerp = normPerp,
                        DuRaw = duRaw,
                        DvRaw = dvRaw,
                        ULineNorm = (uLine - ctxSrc.MinU) / ctxSrc.SpanU,
                        VLineNorm = (vLine - ctxSrc.MinV) / ctxSrc.SpanV,
                        ArcInfo = arcInfo,
                        SourceSegCount = segCount > 0 ? segInfos.Count : 1,
                        SourceSingleValueFt = sourceSingleValFt
                    };
                    bp.SegInfos.AddRange(segInfos);

                    var famSpecsByElemId = new Dictionary<long, DimRefSpec>();

                    foreach (var (r, el, eid, rep, coord1D, isKnown) in rawRefs)
                    {
                        if (el is DetailCurve dc)
                        {
                            XYZ midDc = null;
                            try
                            {
                                if (dc.GeometryCurve != null && dc.GeometryCurve.IsBound)
                                    midDc = (dc.GeometryCurve.GetEndPoint(0) + dc.GeometryCurve.GetEndPoint(1)) * 0.5;
                            }
                            catch { }
                            if (midDc == null)
                            {
                                BoundingBoxXYZ bbDc = dc.get_BoundingBox(viewSrc);
                                if (bbDc != null) midDc = (bbDc.Min + bbDc.Max) * 0.5;
                            }
                            if (midDc != null)
                            {
                                double uAbs = midDc.DotProduct(vr), vAbs = midDc.DotProduct(vu);
                                double uN = (uAbs - ctxSrc.MinU) / ctxSrc.SpanU;
                                double vN = (vAbs - ctxSrc.MinV) / ctxSrc.SpanV;
                                bp.DiagCornerPts.Add((uN, vN));
                                if (axisMode == "H" || axisMode == "V")
                                {
                                    bp.RefSpecs.Add(new DimRefSpec
                                    {
                                        Kind = "DETAIL_CURVE",
                                        UNorm = uN,
                                        VNorm = vN,
                                        Coord1D = (isKnown && coord1D.HasValue) ? coord1D.Value : (axisMode == "H" ? uAbs : vAbs)
                                    });
                                }
                            }
                            continue;
                        }

                        if (eid == ctxSrc.WallId || el is Wall)
                        {
                            string wallSuf = (!string.IsNullOrEmpty(wallUidPrefix) && rep.Contains(wallUidPrefix))
                                ? rep.Substring(rep.IndexOf(wallUidPrefix, StringComparison.Ordinal) + wallUidPrefix.Length)
                                : rep;

                            double cVal;
                            if (!isKnown || !coord1D.HasValue)
                            {
                                // Unresolved Wall :CUT_EDGE can ONLY represent an uncovered outer wall boundary
                                var bPts = new[] { minC, maxC }
                                    .Where(bPt => uniqueSegPts.Any(sp => Math.Abs(bPt - sp) <= 0.12) &&
                                                  knownCoords.All(kc => Math.Abs(bPt - kc) > 0.12))
                                    .ToList();
                                if (bPts.Count > 0)
                                {
                                    cVal = bPts[0];
                                    knownCoords.Add(cVal);
                                }
                                else
                                {
                                    continue; // Ghost CUT_EDGE -> discard
                                }
                            }
                            else
                            {
                                cVal = coord1D.Value;
                            }

                            string role = Math.Abs(cVal - minC) <= 0.015 ? "WALL_MIN"
                                        : (Math.Abs(cVal - maxC) <= 0.015 ? "WALL_MAX" : "WALL_INTERNAL");
                            bp.RefSpecs.Add(new DimRefSpec
                            {
                                Kind = "WALL",
                                Role = role,
                                NormCoord = (cVal - minC) / spanC,
                                Coord1D = cVal,
                                StableSuffix = wallSuf
                            });
                        }
                        else if (el is FilledRegion fr)
                        {
                            double? frCoord = null;
                            try
                            {
                                var frPts = new List<double>();
                                foreach (CurveLoop loop in fr.GetBoundaries())
                                {
                                    foreach (Curve bc in loop)
                                    {
                                        double c0 = bc.GetEndPoint(0).DotProduct(measureVec);
                                        double c1 = bc.GetEndPoint(1).DotProduct(measureVec);
                                        if (Math.Abs(c0 - c1) < 0.005)
                                            frPts.Add(0.5 * (c0 + c1));
                                    }
                                }
                                if (frPts.Count > 0 && uniqueSegPts.Count > 0)
                                {
                                    var uncovered = uniqueSegPts.Where(sp => knownCoords.All(kc => Math.Abs(sp - kc) > 0.015)).ToList();
                                    var searchPts = uncovered.Count > 0 ? uncovered : uniqueSegPts;
                                    frCoord = frPts.OrderBy(fp => searchPts.Min(sp => Math.Abs(fp - sp))).First();
                                    knownCoords.Add(frCoord.Value);
                                }
                            }
                            catch { }

                            if (frCoord.HasValue && frCoord.Value >= minC - 0.02 && frCoord.Value <= maxC + 0.02)
                            {
                                string role = Math.Abs(frCoord.Value - minC) <= 0.015 ? "WALL_MIN"
                                            : (Math.Abs(frCoord.Value - maxC) <= 0.015 ? "WALL_MAX" : "WALL_INTERNAL");
                                bp.RefSpecs.Add(new DimRefSpec
                                {
                                    Kind = "WALL",
                                    Role = role,
                                    NormCoord = (frCoord.Value - minC) / spanC,
                                    Coord1D = frCoord.Value
                                });
                            }
                        }
                        else if (el is FamilyInstance fi)
                        {
                            if (!ctxSrc.FamById.TryGetValue(eid, out Fam2DInfo finfo))
                                finfo = ExtractFam2DInfo(fi, viewSrc);

                            string stableSuffix = string.Empty;
                            int instIdx = rep.IndexOf(":INSTANCE:", StringComparison.Ordinal);
                            if (instIdx >= 0)
                            {
                                string afterInst = rep.Substring(instIdx + ":INSTANCE:".Length);
                                string[] parts = afterInst.Split(':');
                                if (parts.Length >= 2)
                                    stableSuffix = string.Join(":", parts.Skip(1));
                            }

                            string subRole = "CENTER";
                            if (axisMode == "H" && coord1D.HasValue)
                            {
                                double wEl = finfo.UMax - finfo.UMin;
                                if (wEl > 0.08)
                                {
                                    if (Math.Abs(coord1D.Value - finfo.UMin) < wEl * 0.3) subRole = "LEFT";
                                    else if (Math.Abs(coord1D.Value - finfo.UMax) < wEl * 0.3) subRole = "RIGHT";
                                }
                            }
                            else if (axisMode == "V" && coord1D.HasValue)
                            {
                                double hEl = finfo.VMax - finfo.VMin;
                                if (hEl > 0.08)
                                {
                                    if (Math.Abs(coord1D.Value - finfo.VMin) < hEl * 0.3) subRole = "BOTTOM";
                                    else if (Math.Abs(coord1D.Value - finfo.VMax) < hEl * 0.3) subRole = "TOP";
                                }
                            }

                            if (famSpecsByElemId.TryGetValue(eid, out DimRefSpec existingSpec))
                            {
                                if (!existingSpec.Suffixes.Any(x => x.subRole == subRole && x.suffix == stableSuffix))
                                    existingSpec.Suffixes.Add((subRole, stableSuffix));
                            }
                            else
                            {
                                double srcDotX = -1.0, srcDotY = -1.0;
                                try
                                {
                                    Transform trSrc = fi.GetTransform();
                                    if (trSrc != null)
                                    {
                                        srcDotX = Math.Abs(trSrc.BasisX.Normalize().DotProduct(measureVec));
                                        srcDotY = Math.Abs(trSrc.BasisY.Normalize().DotProduct(measureVec));
                                    }
                                }
                                catch { }

                                var newSpec = new DimRefSpec
                                {
                                    Kind = "FAMILY",
                                    FamilyName = finfo.FamilyName,
                                    TypeName = finfo.TypeName,
                                    ElemId = eid,
                                    UNorm = (finfo.U - ctxSrc.MinU) / ctxSrc.SpanU,
                                    VNorm = (finfo.V - ctxSrc.MinV) / ctxSrc.SpanV,
                                    SubRole = subRole,
                                    StableSuffix = stableSuffix,
                                    Coord1D = coord1D ?? 0.0,
                                    SrcAbsDotX = srcDotX,
                                    SrcAbsDotY = srcDotY
                                };
                                newSpec.Suffixes.Add((subRole, stableSuffix));
                                famSpecsByElemId[eid] = newSpec;
                                bp.RefSpecs.Add(newSpec);
                            }
                        }
                    }

                    // Determine per-family counts & full-band expansion flag (supports multi-suffix plates like CP1!)
                    var famCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    foreach (var sp in famSpecsByElemId.Values)
                        famCounts[sp.FamilyName] = famCounts.TryGetValue(sp.FamilyName, out int c) ? c + 1 : 1;

                    foreach (var sp in famSpecsByElemId.Values)
                    {
                        var allSrcFams = ctxSrc.FamByName.TryGetValue(sp.FamilyName, out var fl) ? fl : new List<Fam2DInfo>();
                        var srcBand = axisMode == "H"
                            ? allSrcFams.Where(f => Math.Abs(f.VNorm - sp.VNorm) <= 0.25).ToList()
                            : allSrcFams.Where(f => Math.Abs(f.UNorm - sp.UNorm) <= 0.25).ToList();
                        if (srcBand.Count == 0) srcBand = allSrcFams;

                        int cntInDim = famCounts.TryGetValue(sp.FamilyName, out int ci) ? ci : 1;
                        sp.SrcBandCount = srcBand.Count;
                        sp.ExpandFullBand = cntInDim >= 2 && cntInDim >= srcBand.Count;
                    }

                    // Fallback for Corner-to-Corner Diagonal dims snapped directly to Wall edges/vertices
                    if (axisMode == "DIAG" && bp.DiagCornerPts.Count < 2 && rawRefs.Count == 2 &&
                        rawRefs.All(x => x.el is Wall))
                    {
                        if (duRaw * dvRaw >= 0.0)
                        {
                            bp.DiagCornerPts.Add((0.0, 0.0));
                            bp.DiagCornerPts.Add((1.0, 1.0));
                        }
                        else
                        {
                            bp.DiagCornerPts.Add((0.0, 1.0));
                            bp.DiagCornerPts.Add((1.0, 0.0));
                        }
                    }

                    blueprints.Add(bp);
                }
                catch { }
            }

            return blueprints;
        }

        private static int RecreateDimensionsFromBlueprint(
            Document doc,
            View viewDst,
            ViewPanelContext ctxDst,
            List<DimBlueprint> blueprints)
        {
            if (blueprints == null || blueprints.Count == 0) return 0;

            XYZ vr = viewDst.RightDirection, vu = viewDst.UpDirection, vd = viewDst.ViewDirection;
            XYZ frontPt = ctxDst.FrontPt;
            double baseU0 = frontPt.DotProduct(vr);
            double baseV0 = frontPt.DotProduct(vu);
            GraphicsStyle invStyle = GetInvisibleLineStyle(doc);

            // Pre-collect 2D DetailCurves in viewDst (including inside DB.Groups) for DETAIL_CURVE dims
            var dstDetailCurves = new List<(Reference r, double uNorm, double vNorm, double du, double dv)>();
            try
            {
                foreach (CurveElement ce in new FilteredElementCollector(doc, viewDst.Id)
                    .OfClass(typeof(CurveElement))
                    .WhereElementIsNotElementType()
                    .Cast<CurveElement>())
                {
                    if (!(ce is DetailCurve dc)) continue;
                    Curve gc = dc.GeometryCurve;
                    if (gc == null || !gc.IsBound || gc.Length < 0.01 || gc.Reference == null) continue;
                    XYZ p0 = gc.GetEndPoint(0), p1 = gc.GetEndPoint(1);
                    XYZ mid = (p0 + p1) * 0.5;
                    XYZ cDir = (p1 - p0).Normalize();
                    dstDetailCurves.Add((
                        gc.Reference,
                        (mid.DotProduct(vr) - ctxDst.MinU) / ctxDst.SpanU,
                        (mid.DotProduct(vu) - ctxDst.MinV) / ctxDst.SpanV,
                        Math.Abs(cDir.DotProduct(vr)),
                        Math.Abs(cDir.DotProduct(vu))));
                }
            }
            catch { }

            int createdCount = 0;

            foreach (DimBlueprint bp in blueprints)
            {
                // ---- Special Case 1: Diagonal Dimension (3D Corner Endpoint -> Fallback Invisible DetailCurve) ----
                if (bp.AxisMode == "DIAG" && bp.DiagCornerPts.Count >= 2)
                {
                    double u1 = ctxDst.MinU + bp.DiagCornerPts[0].uNorm * ctxDst.SpanU;
                    double v1 = ctxDst.MinV + bp.DiagCornerPts[0].vNorm * ctxDst.SpanV;
                    double u2 = ctxDst.MinU + bp.DiagCornerPts[1].uNorm * ctxDst.SpanU;
                    double v2 = ctxDst.MinV + bp.DiagCornerPts[1].vNorm * ctxDst.SpanV;
                    XYZ p1 = frontPt + vr.Multiply(u1 - baseU0) + vu.Multiply(v1 - baseV0);
                    XYZ p2 = frontPt + vr.Multiply(u2 - baseU0) + vu.Multiply(v2 - baseV0);

                    if (p1.DistanceTo(p2) > 0.1)
                    {
                        bool diagDone = false;
                        if (ctxDst.Wall != null)
                        {
                            var (ep1, u1w, v1w) = ResolveWallCornerEndpointRef(ctxDst.Wall, viewDst, u1, v1);
                            var (ep2, u2w, v2w) = ResolveWallCornerEndpointRef(ctxDst.Wall, viewDst, u2, v2);
                            if (ep1 != null && ep2 != null)
                            {
                                using (var stW = new SubTransaction(doc))
                                {
                                    try
                                    {
                                        stW.Start();
                                        double d0Plane = viewDst.Origin.DotProduct(vd);
                                        XYZ p1Pl = vr.Multiply(u1w) + vu.Multiply(v1w) + vd.Multiply(d0Plane);
                                        XYZ p2Pl = vr.Multiply(u2w) + vu.Multiply(v2w) + vd.Multiply(d0Plane);
                                        var raW = new ReferenceArray();
                                        raW.Append(ep1);
                                        raW.Append(ep2);
                                        Line dlW = Line.CreateBound(p1Pl, p2Pl);
                                        Dimension ndW = bp.DimType != null
                                            ? doc.Create.NewDimension(viewDst, dlW, raW, bp.DimType)
                                            : doc.Create.NewDimension(viewDst, dlW, raW);
                                        if (ndW != null)
                                        {
                                            doc.Regenerate();
                                            if (ndW.IsValidObject && doc.GetElement(ndW.Id) != null)
                                            {
                                                ApplyDimTextsAndOffsets(ndW, bp.SegInfos, vr, vu, dlW.Direction);
                                                stW.Commit();
                                                createdCount++;
                                                diagDone = true;
                                            }
                                            else stW.RollBack();
                                        }
                                        else stW.RollBack();
                                    }
                                    catch
                                    {
                                        if (stW.HasStarted()) stW.RollBack();
                                    }
                                }
                            }
                        }

                        // Fallback: microscopic Invisible DetailCurves (0.004 ft) when corner has curved/void cutout
                        if (!diagDone)
                        {
                            using (var stF = new SubTransaction(doc))
                            {
                                try
                                {
                                    stF.Start();
                                    XYZ diagDir = (p2 - p1).Normalize();
                                    XYZ perpDir = vd.CrossProduct(diagDir).Normalize();
                                    const double tinyLen = 0.004;
                                    DetailCurve dt1 = doc.Create.NewDetailCurve(viewDst, Line.CreateBound(p1 - perpDir.Multiply(tinyLen), p1 + perpDir.Multiply(tinyLen)));
                                    DetailCurve dt2 = doc.Create.NewDetailCurve(viewDst, Line.CreateBound(p2 - perpDir.Multiply(tinyLen), p2 + perpDir.Multiply(tinyLen)));
                                    if (invStyle != null)
                                    {
                                        try { dt1.LineStyle = invStyle; dt2.LineStyle = invStyle; } catch { }
                                    }
                                    doc.Regenerate();
                                    var raF = new ReferenceArray();
                                    raF.Append(dt1.GeometryCurve.GetEndPointReference(0));
                                    raF.Append(dt2.GeometryCurve.GetEndPointReference(0));
                                    Line dlF = Line.CreateBound(p1, p2);
                                    Dimension ndF = bp.DimType != null
                                        ? doc.Create.NewDimension(viewDst, dlF, raF, bp.DimType)
                                        : doc.Create.NewDimension(viewDst, dlF, raF);
                                    if (ndF != null && ndF.IsValidObject)
                                    {
                                        ApplyDimTextsAndOffsets(ndF, bp.SegInfos, vr, vu, dlF.Direction);
                                        stF.Commit();
                                        createdCount++;
                                    }
                                    else stF.RollBack();
                                }
                                catch
                                {
                                    if (stF.HasStarted()) stF.RollBack();
                                }
                            }
                        }
                    }
                    continue;
                }

                // ---- Resolve References for H / V / ANGULAR / Angled Dims ----
                var refItems = new List<(Reference r, double coord, bool isWall, FamilyInstance srcTargetFi)>();
                var addedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                void AppendRef(Reference r, double coord, bool isWall, FamilyInstance fi = null)
                {
                    if (r == null) return;
                    string k = SafeStableRep(doc, r);
                    if (string.IsNullOrEmpty(k)) k = r.ElementId.Value.ToString();
                    if (addedKeys.Add(k))
                        refItems.Add((r, coord, isWall, fi));
                }

                var expandedBandsDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var usedTargetFamIds = new HashSet<long>();
                bool hadFamilySpecs = bp.RefSpecs.Any(s => s.Kind == "FAMILY");
                int resolvedFamilyCount = 0;
                bool hadInternalWallSpec = bp.RefSpecs.Any(s => s.Kind == "WALL" && s.Role == "WALL_INTERNAL");
                int resolvedInternalWallCount = 0;

                foreach (DimRefSpec spec in bp.RefSpecs)
                {
                    if (spec.Kind == "WALL")
                    {
                        Reference rw = ResolveWallRef(ctxDst, spec.Role, spec.NormCoord, bp.AxisMode, spec.StableSuffix);
                        if (rw != null && spec.Role == "WALL_INTERNAL")
                            resolvedInternalWallCount++;
                        double wc = spec.Role == "WALL_MIN"
                            ? (bp.AxisMode == "V" ? ctxDst.MinV : ctxDst.MinU)
                            : (spec.Role == "WALL_MAX"
                                ? (bp.AxisMode == "V" ? ctxDst.MaxV : ctxDst.MaxU)
                                : ((bp.AxisMode == "V" ? ctxDst.MinV : ctxDst.MinU) + spec.NormCoord * (bp.AxisMode == "V" ? ctxDst.SpanV : ctxDst.SpanU)));
                        AppendRef(rw, wc, isWall: true);
                    }
                    else if (spec.Kind == "DETAIL_CURVE")
                    {
                        if (dstDetailCurves.Count > 0)
                        {
                            if (bp.AxisMode == "H")
                            {
                                var cands = dstDetailCurves.Where(dc => dc.dv >= 0.85).ToList();
                                if (cands.Count > 0)
                                {
                                    var best = cands.OrderBy(dc => Math.Abs(dc.uNorm - spec.UNorm) * 3.0 + Math.Abs(dc.vNorm - spec.VNorm)).First();
                                    AppendRef(best.r, ctxDst.MinU + best.uNorm * ctxDst.SpanU, isWall: false);
                                }
                            }
                            else if (bp.AxisMode == "V")
                            {
                                var cands = dstDetailCurves.Where(dc => dc.du >= 0.85).ToList();
                                if (cands.Count > 0)
                                {
                                    var best = cands.OrderBy(dc => Math.Abs(dc.vNorm - spec.VNorm) * 3.0 + Math.Abs(dc.uNorm - spec.UNorm)).First();
                                    AppendRef(best.r, ctxDst.MinV + best.vNorm * ctxDst.SpanV, isWall: false);
                                }
                            }
                        }
                    }
                    else if (spec.Kind == "FAMILY")
                    {
                        var targetFams = ctxDst.FamByName.TryGetValue(spec.FamilyName, out var tfl) ? tfl : null;
                        if (targetFams == null || targetFams.Count == 0)
                        {
                            // Fallback for 2D line family (e.g. HPCE_Chamfer 12x3) at wall boundary
                            if (bp.AxisMode == "V" && (spec.VNorm >= 0.92 || spec.VNorm <= 0.08))
                            {
                                string fbRole = spec.VNorm >= 0.92 ? "WALL_MAX" : "WALL_MIN";
                                Reference rFb = ResolveWallRef(ctxDst, fbRole, spec.VNorm, "V");
                                if (rFb != null)
                                {
                                    resolvedFamilyCount++;
                                    AppendRef(rFb, fbRole == "WALL_MAX" ? ctxDst.MaxV : ctxDst.MinV, isWall: true);
                                }
                            }
                            continue;
                        }

                        List<Fam2DInfo> bandFams;
                        if (bp.AxisMode == "H")
                        {
                            // Prefer tighter vertical band (0.15) first so upper ZF ferrules don't mix into recess GF band
                            bandFams = targetFams.Where(tf => Math.Abs(tf.VNorm - spec.VNorm) <= 0.15).ToList();
                            if (bandFams.Count == 0)
                                bandFams = targetFams.Where(tf => Math.Abs(tf.VNorm - spec.VNorm) <= 0.25).ToList();
                        }
                        else if (bp.AxisMode == "V")
                        {
                            bandFams = targetFams.Where(tf => Math.Abs(tf.UNorm - spec.UNorm) <= 0.25).ToList();
                        }
                        else
                        {
                            bandFams = targetFams.ToList();
                        }

                        // Narrow to matching TypeName when available in this band (e.g. FZ2096GF vs FZ2096ZF)
                        if (!string.IsNullOrEmpty(spec.TypeName) && bandFams.Count > 1)
                        {
                            var sameType = bandFams.Where(tf => string.Equals(tf.TypeName, spec.TypeName, StringComparison.OrdinalIgnoreCase)).ToList();
                            if (sameType.Count > 0)
                                bandFams = sameType;
                        }

                        // Strict band filtering: never fall back to a perpendicular/distant band!
                        if (bandFams.Count == 0) continue;

                        bool shouldExpand = spec.ExpandFullBand;
                        string axMode = bp.AxisMode == "DIAG" ? "H" : bp.AxisMode;

                        if (shouldExpand)
                        {
                            string bandKey = $"{spec.FamilyName}|{(bp.AxisMode == "V" ? Math.Round(spec.UNorm, 1) : Math.Round(spec.VNorm, 1))}";
                            if (!expandedBandsDone.Add(bandKey)) continue;

                            var orderedBand = bp.AxisMode == "V"
                                ? bandFams.OrderBy(tf => tf.V).ToList()
                                : bandFams.OrderBy(tf => tf.U).ToList();

                            foreach (Fam2DInfo tf in orderedBand)
                            {
                                usedTargetFamIds.Add(tf.Id);
                                foreach (var (subRoleI, suffixI) in spec.Suffixes)
                                {
                                    Reference rf = ResolveFamilyInstanceRef(
                                        doc, tf.Elem, viewDst, subRoleI, suffixI, axMode,
                                        ctxDst.MinV, ctxDst.MaxV, spec.SrcAbsDotX, spec.SrcAbsDotY);
                                    if (rf != null)
                                    {
                                        resolvedFamilyCount++;
                                        AppendRef(rf, bp.AxisMode == "V" ? tf.V : tf.U, isWall: false, fi: tf.Elem);
                                    }
                                }
                            }
                        }
                        else
                        {
                            // Edge side guard: prevent Left-edge CP1 from matching Right-edge CP1 on single-sided panels!
                            var sideFiltered = bp.AxisMode == "H"
                                ? bandFams.Where(tf => ShopDrawingMath.PassesEdgeSideGuard(spec.UNorm, tf.UNorm)).ToList()
                                : (bp.AxisMode == "V"
                                    ? bandFams.Where(tf => ShopDrawingMath.PassesEdgeSideGuard(spec.VNorm, tf.VNorm)).ToList()
                                    : bandFams);
                            if (sideFiltered.Count == 0) continue;

                            // Avoid collapsing two distinct specs onto the exact same target FamilyInstance
                            var unused = sideFiltered.Where(tf => !usedTargetFamIds.Contains(tf.Id)).ToList();
                            var pickPool = unused.Count > 0 ? unused : sideFiltered;

                            Fam2DInfo bestTf = pickPool
                                .OrderBy(tf => Math.Abs(tf.UNorm - spec.UNorm) + Math.Abs(tf.VNorm - spec.VNorm))
                                .First();
                            usedTargetFamIds.Add(bestTf.Id);

                            foreach (var (subRoleI, suffixI) in spec.Suffixes)
                            {
                                Reference rf = ResolveFamilyInstanceRef(
                                    doc, bestTf.Elem, viewDst, subRoleI, suffixI, axMode,
                                    ctxDst.MinV, ctxDst.MaxV, spec.SrcAbsDotX, spec.SrcAbsDotY);
                                if (rf != null)
                                {
                                    resolvedFamilyCount++;
                                    AppendRef(rf, bp.AxisMode == "V" ? bestTf.V : bestTf.U, isWall: false, fi: bestTf.Elem);
                                }
                            }
                        }
                    }
                }

                if (hadFamilySpecs && resolvedFamilyCount == 0) continue;
                // Skip stepped-recess wall-internal dims when target wall has no matching internal step!
                if (hadInternalWallSpec && resolvedInternalWallCount == 0 && !hadFamilySpecs) continue;
                if (refItems.Count < 2) continue;

                // ---- Special Case 2: Angular Dimension (DB.Arc) ----
                if (bp.AxisMode == "ANGULAR" && bp.ArcInfo != null)
                {
                    double uC = ctxDst.MinU + bp.ArcInfo.UCenterNorm * ctxDst.SpanU;
                    double vC = ctxDst.MinV + bp.ArcInfo.VCenterNorm * ctxDst.SpanV;
                    XYZ center3D = frontPt + vr.Multiply(uC - baseU0) + vu.Multiply(vC - baseV0);
                    double rad = Math.Max(0.1, bp.ArcInfo.Radius);
                    double angMid = bp.ArcInfo.AngMid;

                    using (var stAng = new SubTransaction(doc))
                    {
                        try
                        {
                            stAng.Start();
                            var refList = refItems.Select(x => x.r).ToList();
                            Arc boundArc = Arc.Create(center3D, rad, angMid - 0.08, angMid + 0.08, vr, vu);
                            AngularDimension newAng = AngularDimension.Create(doc, viewDst, boundArc, refList, bp.DimType);
                            if (newAng != null && newAng.IsValidObject)
                            {
                                ApplyDimTextsAndOffsets(newAng, bp.SegInfos, vr, vu, vr);
                                stAng.Commit();
                                createdCount++;
                            }
                            else stAng.RollBack();
                        }
                        catch
                        {
                            if (stAng.HasStarted()) stAng.RollBack();
                        }
                    }
                    continue;
                }

                // ---- Repeating spacing N@S=L collapse (if template used N@S=L override!) ----
                string repeatOverrideText = null;
                int repeatSegIndex = -1;
                int repeatSpacingMm = 0;
                foreach (var si in bp.SegInfos)
                {
                    if (ShopDrawingMath.TryParseRepeatSpacing(si.Override, out _, out int spMm, out _))
                    {
                        repeatSpacingMm = spMm;
                        break;
                    }
                }
                if (repeatSpacingMm > 0 && refItems.Count >= 4 && (bp.AxisMode == "H" || bp.AxisMode == "V"))
                {
                    var ordered = refItems.OrderBy(x => x.coord).ToList();
                    var dedup = new List<(Reference r, double coord, bool isWall, FamilyInstance fi)>();
                    foreach (var it in ordered)
                    {
                        if (dedup.Count == 0 || Math.Abs(it.coord - dedup[dedup.Count - 1].coord) >= 0.008)
                            dedup.Add(it);
                    }
                    double spFt = repeatSpacingMm / 304.8;
                    int bestStart = -1, bestEnd = -1, bestCnt = 0;
                    int i = 0;
                    while (i < dedup.Count - 1)
                    {
                        int j = i;
                        while (j + 1 < dedup.Count && Math.Abs((dedup[j + 1].coord - dedup[j].coord) - spFt) < 0.015)
                            j++;
                        int runCnt = j - i;
                        if (runCnt >= 2 && runCnt > bestCnt)
                        {
                            bestCnt = runCnt;
                            bestStart = i;
                            bestEnd = j;
                        }
                        i = Math.Max(i + 1, j);
                    }
                    if (bestCnt >= 2)
                    {
                        var kept = new List<(Reference r, double coord, bool isWall, FamilyInstance fi)>();
                        for (int k = 0; k < dedup.Count; k++)
                        {
                            if (k > bestStart && k < bestEnd) continue;
                            kept.Add(dedup[k]);
                        }
                        refItems = kept;
                        repeatOverrideText = ShopDrawingMath.FormatRepeatSpacing(bestCnt, repeatSpacingMm);
                        repeatSegIndex = bestStart;
                    }
                }

                // ---- Build Dimension Line ----
                Line dimLine;
                XYZ measureVec;
                if (bp.AxisMode == "H")
                {
                    double tgtV = bp.Zone == "TOP" ? (ctxDst.MaxV + bp.PerpOffset)
                                : (bp.Zone == "BOTTOM" ? (ctxDst.MinV + bp.PerpOffset)
                                : (ctxDst.MinV + bp.NormPerp * ctxDst.SpanV));
                    XYZ p1 = frontPt + vr.Multiply(ctxDst.MinU - baseU0 - 1.0) + vu.Multiply(tgtV - baseV0);
                    XYZ p2 = frontPt + vr.Multiply(ctxDst.MaxU - baseU0 + 1.0) + vu.Multiply(tgtV - baseV0);
                    dimLine = Line.CreateBound(p1, p2);
                    measureVec = vr;
                }
                else if (bp.AxisMode == "V")
                {
                    double tgtU = bp.Zone == "LEFT" ? (ctxDst.MinU + bp.PerpOffset)
                                : (bp.Zone == "RIGHT" ? (ctxDst.MaxU + bp.PerpOffset)
                                : (ctxDst.MinU + bp.NormPerp * ctxDst.SpanU));
                    XYZ p1 = frontPt + vr.Multiply(tgtU - baseU0) + vu.Multiply(ctxDst.MinV - baseV0 - 1.0);
                    XYZ p2 = frontPt + vr.Multiply(tgtU - baseU0) + vu.Multiply(ctxDst.MaxV - baseV0 + 1.0);
                    dimLine = Line.CreateBound(p1, p2);
                    measureVec = vu;
                }
                else
                {
                    // Angled linear dimension (e.g. chamfer/miter 266mm on Section A)
                    double uC = ctxDst.MinU + bp.ULineNorm * ctxDst.SpanU;
                    double vC = ctxDst.MinV + bp.VLineNorm * ctxDst.SpanV;
                    XYZ dir3D = (vr.Multiply(bp.DuRaw) + vu.Multiply(bp.DvRaw)).Normalize();
                    XYZ ptC = frontPt + vr.Multiply(uC - baseU0) + vu.Multiply(vC - baseV0);
                    dimLine = Line.CreateBound(ptC - dir3D, ptC + dir3D);
                    measureVec = dir3D;
                }

                // Expected segment count & non-zero guard
                int minReqSegs = (bp.SourceSegCount == 2 && refItems.Count == 3) ? 2 : 1;
                double minSingleValFt = (bp.SourceSegCount == 1 && bp.SourceSingleValueFt > 0.02) ? 0.005 : 0.0;

                var ra = new ReferenceArray();
                foreach (var it in refItems) ra.Append(it.r);

                Dimension nd = TryCreateDimInSubTx(doc, viewDst, dimLine, ra, bp.DimType, minReqSegs, minSingleValFt);

                // Candidate retry for 3-ref 2-segment dims OR zero-value flipped-family single-segment dims (e.g. Void Tube 700)
                if (nd == null && ((minReqSegs == 2 && refItems.Count == 3) || (minSingleValFt > 0.0 && refItems.Count == 2)))
                {
                    int famIdx = refItems.FindIndex(x => !x.isWall && x.srcTargetFi != null);
                    if (famIdx >= 0)
                    {
                        FamilyInstance targetFi = refItems[famIdx].srcTargetFi;
                        foreach (Reference altRef in GetAllAlternativeFamilyRefs(targetFi, viewDst, bp.AxisMode))
                        {
                            var altRa = new ReferenceArray();
                            for (int k = 0; k < refItems.Count; k++)
                                altRa.Append(k == famIdx ? altRef : refItems[k].r);
                            nd = TryCreateDimInSubTx(doc, viewDst, dimLine, altRa, bp.DimType, minReqSegs, minSingleValFt);
                            if (nd != null) break;
                        }
                    }
                }

                if (nd != null)
                {
                    ApplyDimTextsAndOffsets(nd, bp.SegInfos, vr, vu, measureVec, repeatOverrideText, repeatSegIndex);
                    createdCount++;
                }
            }

            return createdCount;
        }

        private static IEnumerable<Reference> GetAllAlternativeFamilyRefs(FamilyInstance fi, View view, string axisMode)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var types = new[]
            {
                FamilyInstanceReferenceType.CenterLeftRight,
                FamilyInstanceReferenceType.CenterFrontBack,
                FamilyInstanceReferenceType.CenterElevation,
                FamilyInstanceReferenceType.WeakReference,
                FamilyInstanceReferenceType.StrongReference
            };
            foreach (var rt in types)
            {
                IList<Reference> rs = null;
                try { rs = fi.GetReferences(rt); } catch { }
                if (rs == null) continue;
                foreach (Reference r in rs)
                {
                    if (r == null) continue;
                    string s = SafeStableRep(fi.Document, r);
                    if (seen.Add(s)) yield return r;
                }
            }
            Reference geomR = axisMode == "V"
                ? AutoDimReferenceResolver.GetHorizontalReference(fi, view, preferTop: false)
                : AutoDimReferenceResolver.GetVerticalReference(fi, view);
            if (geomR != null) yield return geomR;
        }

        private static void ApplyDimTextsAndOffsets(
            Dimension newDim,
            List<DimSegInfo> segInfos,
            XYZ vr,
            XYZ vu,
            XYZ measureVec,
            string repeatOverrideText = null,
            int repeatSegIndex = -1)
        {
            if (newDim == null || segInfos == null || segInfos.Count == 0) return;
            if (measureVec == null) measureVec = vr;

            int segSize = newDim.NumberOfSegments;
            if (segSize == 0)
            {
                DimSegInfo info = segInfos[0];
                try
                {
                    if (!string.IsNullOrEmpty(info.Prefix)) newDim.Prefix = info.Prefix;
                    if (!string.IsNullOrEmpty(info.Suffix)) newDim.Suffix = info.Suffix;
                    if (!string.IsNullOrEmpty(info.Above)) newDim.Above = info.Above;
                    if (!string.IsNullOrEmpty(info.Below)) newDim.Below = info.Below;
                    if (!string.IsNullOrEmpty(info.Override) && !ShopDrawingMath.TryParseRepeatSpacing(info.Override, out _, out _, out _))
                        newDim.ValueOverride = info.Override;
                    if (info.HasShift && newDim.IsTextPositionAdjustable())
                    {
                        XYZ curTp = newDim.TextPosition;
                        if (curTp != null)
                            newDim.TextPosition = curTp + vr.Multiply(info.DuTxt) + vu.Multiply(info.DvTxt);
                    }
                }
                catch { }
                return;
            }

            // Sort destination segments ascending along measureVec so order matches segInfos
            var dstSegs = new List<(double mC, DimensionSegment seg)>();
            for (int i = 0; i < segSize; i++)
            {
                DimensionSegment seg = newDim.Segments.get_Item(i);
                XYZ sOrig = null;
                try { sOrig = seg.Origin; } catch { }
                if (sOrig == null) { try { sOrig = seg.TextPosition; } catch { } }
                dstSegs.Add((sOrig != null ? sOrig.DotProduct(measureVec) : i, seg));
            }
            dstSegs.Sort((a, b) => a.mC.CompareTo(b.mC));

            int nDst = dstSegs.Count, nSrc = segInfos.Count;
            for (int i = 0; i < nDst; i++)
            {
                DimensionSegment seg = dstSegs[i].seg;
                DimSegInfo info = null;
                if (nDst == nSrc) info = segInfos[i];
                else if (i == 0) info = segInfos[0];
                else if (i == nDst - 1) info = segInfos[nSrc - 1];
                else if (nSrc > 2) info = segInfos[Math.Min(i, nSrc - 2)];

                try
                {
                    if (info != null)
                    {
                        if (!string.IsNullOrEmpty(info.Prefix)) seg.Prefix = info.Prefix;
                        if (!string.IsNullOrEmpty(info.Suffix)) seg.Suffix = info.Suffix;
                        if (!string.IsNullOrEmpty(info.Above)) seg.Above = info.Above;
                        if (!string.IsNullOrEmpty(info.Below)) seg.Below = info.Below;

                        if (i == repeatSegIndex && !string.IsNullOrEmpty(repeatOverrideText))
                            seg.ValueOverride = repeatOverrideText;
                        else if (!string.IsNullOrEmpty(info.Override) && !ShopDrawingMath.TryParseRepeatSpacing(info.Override, out _, out _, out _))
                            seg.ValueOverride = info.Override;

                        if (info.HasShift && seg.IsTextPositionAdjustable())
                        {
                            XYZ sOrig = null;
                            try { sOrig = seg.Origin; } catch { }
                            if (sOrig == null) { try { sOrig = seg.TextPosition; } catch { } }
                            if (sOrig != null)
                                seg.TextPosition = sOrig + vr.Multiply(info.DuTxt) + vu.Multiply(info.DvTxt);
                        }
                    }
                    else if (i == repeatSegIndex && !string.IsNullOrEmpty(repeatOverrideText))
                    {
                        seg.ValueOverride = repeatOverrideText;
                    }
                }
                catch { }
            }
        }

        // =========================================================================
        // REFERENCE RESOLVERS (CLONE 3.0 STABLE SUFFIX + EXTREME GEOM + WALL FACES)
        // =========================================================================

        private static Reference ResolveWallRef(
            ViewPanelContext ctxDst,
            string role,
            double normCoord,
            string axisMode,
            string stableSuffix = "")
        {
            WallBoundsInfo wb = ctxDst?.WallBounds;
            if (wb == null) return null;

            if (axisMode == "DIAG" || axisMode == "ANGULAR")
            {
                if (!string.IsNullOrEmpty(stableSuffix) && wb.RepMap.TryGetValue(stableSuffix, out RepEntry re))
                    return re.Ref;
                return null;
            }

            bool preferSurfaceOnly = !string.IsNullOrEmpty(stableSuffix) &&
                stableSuffix.EndsWith(":SURFACE", StringComparison.OrdinalIgnoreCase);

            if (axisMode == "H")
            {
                if (role == "WALL_MIN") return wb.LeftRef;
                if (role == "WALL_MAX") return wb.RightRef;

                double targetU = ctxDst.MinU + normCoord * ctxDst.SpanU;
                var cands = new List<(double pos, int prio, Reference r)>();
                foreach (var f in wb.UFaces)
                    if (f.Coord > ctxDst.MinU + 0.005 && f.Coord < ctxDst.MaxU - 0.005 &&
                        ShopDrawingMath.IsWithinWallInternalTolerance(f.Coord, targetU, ctxDst.SpanU))
                        cands.Add((f.Coord, 0, f.Ref));
                if (!preferSurfaceOnly || cands.Count == 0)
                {
                    foreach (var e in wb.VertEdges)
                        if (e.Coord > ctxDst.MinU + 0.005 && e.Coord < ctxDst.MaxU - 0.005 &&
                            !preferSurfaceOnly &&
                            ShopDrawingMath.IsWithinWallInternalTolerance(e.Coord, targetU, ctxDst.SpanU))
                            cands.Add((e.Coord, 1, e.Ref));
                }
                return cands.Count > 0
                    ? cands.OrderBy(c => Math.Round(Math.Abs(c.pos - targetU), 2)).ThenBy(c => c.prio).First().r
                    : null;
            }
            else
            {
                if (role == "WALL_MIN") return wb.BottomRef;
                if (role == "WALL_MAX") return wb.TopRef;

                double targetV = ctxDst.MinV + normCoord * ctxDst.SpanV;
                var cands = new List<(double pos, int prio, Reference r)>();
                foreach (var f in wb.VFaces)
                    if (f.Coord > ctxDst.MinV + 0.005 && f.Coord < ctxDst.MaxV - 0.005 &&
                        ShopDrawingMath.IsWithinWallInternalTolerance(f.Coord, targetV, ctxDst.SpanV))
                        cands.Add((f.Coord, 0, f.Ref));
                if (!preferSurfaceOnly || cands.Count == 0)
                {
                    foreach (var e in wb.HorizEdges)
                        if (e.Coord > ctxDst.MinV + 0.005 && e.Coord < ctxDst.MaxV - 0.005 &&
                            !preferSurfaceOnly &&
                            ShopDrawingMath.IsWithinWallInternalTolerance(e.Coord, targetV, ctxDst.SpanV))
                            cands.Add((e.Coord, 1, e.Ref));
                }
                return cands.Count > 0
                    ? cands.OrderBy(c => Math.Round(Math.Abs(c.pos - targetV), 2)).ThenBy(c => c.prio).First().r
                    : null;
            }
        }

        private static bool IsRefAlignedForMeasure(
            Document doc,
            FamilyInstance instance,
            Reference r,
            XYZ measureVec,
            double dstAbsDotX,
            double dstAbsDotY,
            double dstAbsDotZ)
        {
            if (r == null || instance == null || measureVec == null) return false;
            string rep = SafeStableRep(doc, r);

            // Check named center reference planes against actual instance Transform axes
            bool MatchesRefType(FamilyInstanceReferenceType rt)
            {
                try
                {
                    var rs = instance.GetReferences(rt);
                    return rs != null && rs.Any(x => string.Equals(SafeStableRep(doc, x), rep, StringComparison.OrdinalIgnoreCase));
                }
                catch { return false; }
            }

            if (MatchesRefType(FamilyInstanceReferenceType.CenterLeftRight)) return dstAbsDotX >= 0.90;
            if (MatchesRefType(FamilyInstanceReferenceType.CenterFrontBack)) return dstAbsDotY >= 0.90;
            if (MatchesRefType(FamilyInstanceReferenceType.CenterElevation)) return dstAbsDotZ >= 0.90;

            // Inspect underlying geometry orientation transformed into world space
            try
            {
                Transform tr = instance.GetTransform();
                GeometryObject go = instance.GetGeometryObjectFromReference(r);
                if (go is PlanarFace pf && tr != null)
                {
                    XYZ worldN = tr.OfVector(pf.FaceNormal).Normalize();
                    return Math.Abs(worldN.DotProduct(measureVec)) >= 0.90;
                }
                if (go is Line ln && tr != null)
                {
                    XYZ worldDir = tr.OfVector(ln.Direction).Normalize();
                    return Math.Abs(worldDir.DotProduct(measureVec)) <= 0.10;
                }
                if (go is Edge ed && ed.AsCurve() is Line eln && tr != null)
                {
                    XYZ worldDir = tr.OfVector(eln.Direction).Normalize();
                    return Math.Abs(worldDir.DotProduct(measureVec)) <= 0.10;
                }
            }
            catch { }

            return true;
        }

        private static Reference ResolveFamilyInstanceRef(
            Document doc,
            FamilyInstance instance,
            View view,
            string subRole,
            string stableSuffix,
            string axisMode,
            double wallMinV,
            double wallMaxV,
            double srcAbsDotX = -1.0,
            double srcAbsDotY = -1.0)
        {
            if (instance == null) return null;
            string fnameLow = (instance.Symbol?.FamilyName ?? string.Empty).ToLowerInvariant();
            XYZ measureVec = axisMode == "V" ? view.UpDirection : view.RightDirection;

            double dstAbsDotX = 0.0, dstAbsDotY = 0.0, dstAbsDotZ = 0.0;
            bool hasTransform = false;
            try
            {
                Transform tr = instance.GetTransform();
                if (tr != null)
                {
                    dstAbsDotX = Math.Abs(tr.BasisX.Normalize().DotProduct(measureVec));
                    dstAbsDotY = Math.Abs(tr.BasisY.Normalize().DotProduct(measureVec));
                    dstAbsDotZ = Math.Abs(tr.BasisZ.Normalize().DotProduct(measureVec));
                    hasTransform = true;
                }
            }
            catch { }

            bool rotMismatch = hasTransform && srcAbsDotX >= 0.0 && srcAbsDotY >= 0.0 &&
                ShopDrawingMath.IsFamilyRotationMismatch(srcAbsDotX, srcAbsDotY, dstAbsDotX, dstAbsDotY);

            // 1. Grout Tube / Void Tube vertical height extreme face FIRST on elevation/PLAN views ONLY
            //    (on top-down Section A, axisMode == "V" measures wall thickness to tube CENTER, e.g. [100, 100]!)
            bool isElevationView = Math.Abs(view.ViewDirection.Z) < 0.85;
            if (isElevationView && axisMode == "V" && (fnameLow.Contains("grout tube") || fnameLow.Contains("void tube")))
            {
                bool preferTop = fnameLow.Contains("grout") || (subRole == "TOP" && !fnameLow.Contains("void tube"));
                Reference r = GetInstanceExtremeGeomRef(doc, instance, view, "V", preferTop, fnameLow.Contains("grout"), wallMinV);
                if (r != null) return r;
            }

            // 2. Exact StableRepresentation suffix match ONLY when orientation matches & ref aligns with measureVec!
            if (!rotMismatch &&
                !string.IsNullOrEmpty(stableSuffix) &&
                stableSuffix.IndexOf("CUT_EDGE", StringComparison.OrdinalIgnoreCase) < 0 &&
                instance.Symbol != null)
            {
                string instRep = $"{instance.UniqueId}:0:INSTANCE:{instance.Symbol.UniqueId}:{stableSuffix}";
                try
                {
                    Reference r = Reference.ParseFromStableRepresentation(doc, instRep);
                    if (r != null && (!hasTransform || IsRefAlignedForMeasure(doc, instance, r, measureVec, dstAbsDotX, dstAbsDotY, dstAbsDotZ)))
                        return r;
                }
                catch { }
            }

            // 3. Explicit edge sub-roles (LEFT/RIGHT/TOP/BOTTOM) — use World/View extreme face when rotated
            if ((subRole == "LEFT" || subRole == "RIGHT") && axisMode == "H")
            {
                if (!rotMismatch)
                {
                    var rt = subRole == "LEFT" ? FamilyInstanceReferenceType.Left : FamilyInstanceReferenceType.Right;
                    Reference r = instance.GetReferences(rt)?.FirstOrDefault();
                    if (r != null) return r;
                }
                Reference rGeom = GetInstanceExtremeGeomRef(doc, instance, view, "H", subRole == "RIGHT", false, wallMinV);
                if (rGeom != null) return rGeom;
            }
            if ((subRole == "TOP" || subRole == "BOTTOM") && axisMode == "V")
            {
                if (!rotMismatch)
                {
                    var rt = subRole == "TOP" ? FamilyInstanceReferenceType.Top : FamilyInstanceReferenceType.Bottom;
                    Reference r = instance.GetReferences(rt)?.FirstOrDefault();
                    if (r != null) return r;
                }
                Reference rGeom = GetInstanceExtremeGeomRef(doc, instance, view, "V", subRole == "TOP", false, wallMinV);
                if (rGeom != null) return rGeom;
            }

            // 4. Transform-aware center/strong/weak references (immune to 90-deg Ferrule rotation!)
            int alignedAxis = hasTransform ? ShopDrawingMath.ChooseAlignedLocalAxis(dstAbsDotX, dstAbsDotY, dstAbsDotZ) : -1;
            FamilyInstanceReferenceType[] prefTypes;
            if (alignedAxis == 0)
                prefTypes = new[] { FamilyInstanceReferenceType.CenterLeftRight, FamilyInstanceReferenceType.StrongReference, FamilyInstanceReferenceType.WeakReference };
            else if (alignedAxis == 1)
                prefTypes = new[] { FamilyInstanceReferenceType.CenterFrontBack, FamilyInstanceReferenceType.StrongReference, FamilyInstanceReferenceType.WeakReference };
            else if (alignedAxis == 2)
                prefTypes = new[] { FamilyInstanceReferenceType.CenterElevation, FamilyInstanceReferenceType.StrongReference, FamilyInstanceReferenceType.WeakReference };
            else
                prefTypes = axisMode == "H"
                    ? new[] { FamilyInstanceReferenceType.CenterLeftRight, FamilyInstanceReferenceType.CenterFrontBack, FamilyInstanceReferenceType.WeakReference, FamilyInstanceReferenceType.StrongReference }
                    : new[] { FamilyInstanceReferenceType.CenterElevation, FamilyInstanceReferenceType.CenterFrontBack, FamilyInstanceReferenceType.CenterLeftRight, FamilyInstanceReferenceType.WeakReference, FamilyInstanceReferenceType.StrongReference };

            foreach (var rt in prefTypes)
            {
                try
                {
                    Reference r = instance.GetReferences(rt)?.FirstOrDefault();
                    if (r != null && (!hasTransform || IsRefAlignedForMeasure(doc, instance, r, measureVec, dstAbsDotX, dstAbsDotY, dstAbsDotZ)))
                        return r;
                }
                catch { }
            }

            // 5. Fallback extreme geometry in view coordinates (guaranteed perpendicular to measureVec!)
            Reference rViewGeom = GetInstanceExtremeGeomRef(doc, instance, view, axisMode, null, false, wallMinV);
            if (rViewGeom != null) return rViewGeom;

            // 6. Last-resort indexed surface reps (orientation-checked)
            if (instance.Symbol != null)
            {
                foreach (int idxSurf in new[] { 4, 1, 2, 3, 5, 6 })
                {
                    try
                    {
                        string repTry = $"{instance.UniqueId}:0:INSTANCE:{instance.Symbol.UniqueId}:{idxSurf}:SURFACE";
                        Reference r = Reference.ParseFromStableRepresentation(doc, repTry);
                        if (r != null && (!hasTransform || IsRefAlignedForMeasure(doc, instance, r, measureVec, dstAbsDotX, dstAbsDotY, dstAbsDotZ)))
                            return r;
                    }
                    catch { }
                }
            }

            return null;
        }

        private static Reference GetInstanceExtremeGeomRef(
            Document doc,
            FamilyInstance instance,
            View view,
            string axis,
            bool? preferMax,
            bool isGrout,
            double wallMinV)
        {
            XYZ measureVec = axis == "H" ? view.RightDirection : view.UpDirection;
            GeometryElement geom = null;
            try
            {
                geom = instance.get_Geometry(new Options
                {
                    View = view,
                    ComputeReferences = true,
                    IncludeNonVisibleObjects = true
                });
            }
            catch { }
            if (geom == null) return null;

            XYZ locPt = (instance.Location as LocationPoint)?.Point ?? XYZ.Zero;
            double locCoord = locPt.DotProduct(measureVec);
            var candidates = new List<(double coord, Reference r, double area)>();

            foreach (GeometryObject g in geom)
            {
                if (!(g is GeometryInstance gi)) continue;
                GeometryElement instGeom = null;
                try { instGeom = gi.GetInstanceGeometry(); } catch { }
                if (instGeom == null) continue;

                foreach (GeometryObject obj in instGeom)
                {
                    if (obj is Line ln && ln.Reference != null && Math.Abs(ln.Direction.DotProduct(measureVec)) < 0.05)
                    {
                        candidates.Add((ln.GetEndPoint(0).DotProduct(measureVec), ln.Reference, 0.0));
                    }
                    else if (obj is Solid s && s.Faces.Size > 0)
                    {
                        foreach (Face f in s.Faces)
                        {
                            if (f is PlanarFace pf && pf.Reference != null &&
                                Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(measureVec)) - 1.0) < 0.05)
                            {
                                candidates.Add((pf.Origin.DotProduct(measureVec), pf.Reference, pf.Area));
                            }
                        }
                    }
                }
            }

            if (candidates.Count == 0) return null;
            candidates.Sort((a, b) => a.coord.CompareTo(b.coord));

            Reference chosen;
            if (isGrout && candidates.Count >= 2)
            {
                var sleeve = candidates.Take(candidates.Count - 1).Where(c => c.coord > wallMinV + 0.25).ToList();
                chosen = sleeve.Count > 0
                    ? sleeve.OrderByDescending(c => c.area).First().r
                    : candidates[candidates.Count - 1].r;
            }
            else if (preferMax == true) chosen = candidates[candidates.Count - 1].r;
            else if (preferMax == false) chosen = candidates[0].r;
            else chosen = candidates.OrderBy(c => Math.Abs(c.coord - locCoord)).First().r;

            string rep = SafeStableRep(doc, chosen);
            if (!string.IsNullOrEmpty(rep) && rep.IndexOf(":INSTANCE:", StringComparison.Ordinal) < 0)
            {
                try
                {
                    return Reference.ParseFromStableRepresentation(doc, $"{instance.UniqueId}:0:INSTANCE:{rep}") ?? chosen;
                }
                catch { }
            }
            return chosen;
        }

        private static (double? coord, bool isKnown) GetRef1DCoordinate(
            Document doc,
            Reference r,
            Element el,
            View view,
            ViewPanelContext ctx,
            string axisMode)
        {
            XYZ measureVec = axisMode == "H" ? view.RightDirection : view.UpDirection;
            try
            {
                if (r.GlobalPoint != null)
                    return (r.GlobalPoint.DotProduct(measureVec), true);
            }
            catch { }

            string rep = SafeStableRep(doc, r);

            if (el.Id.Value == ctx.WallId && ctx.WallBounds != null)
            {
                WallBoundsInfo wb = ctx.WallBounds;
                string uidPrefix = ctx.Wall != null ? ctx.Wall.UniqueId + ":" : string.Empty;
                string suf = (!string.IsNullOrEmpty(uidPrefix) && rep.Contains(uidPrefix))
                    ? rep.Substring(rep.IndexOf(uidPrefix, StringComparison.Ordinal) + uidPrefix.Length)
                    : rep;

                if (wb.RepMap.TryGetValue(suf, out RepEntry entry))
                    return (axisMode == "H" ? entry.U : entry.V, true);

                var edges = axisMode == "H" ? wb.VertEdges : wb.HorizEdges;
                foreach (var e in edges)
                {
                    if (SafeStableRep(doc, e.Ref) == rep)
                        return (e.Coord, true);
                }
                foreach (var pf in wb.PlanarFaces)
                {
                    if (SafeStableRep(doc, pf.r) == rep)
                        return (pf.origin.DotProduct(measureVec), true);
                }
                return (null, false);
            }

            if (ctx.FamById.TryGetValue(el.Id.Value, out Fam2DInfo finfo))
                return (axisMode == "H" ? finfo.U : finfo.V, true);

            BoundingBoxXYZ bb = el.get_BoundingBox(view);
            if (bb != null)
                return (((bb.Min + bb.Max) * 0.5).DotProduct(measureVec), true);

            return (0.0, false);
        }

        private static (Reference epRef, double uPt, double vPt) ResolveWallCornerEndpointRef(
            Wall wall,
            View view,
            double uTarget,
            double vTarget,
            double tol = 0.25)
        {
            if (wall == null || view == null) return (null, uTarget, vTarget);
            XYZ vr = view.RightDirection, vu = view.UpDirection, vd = view.ViewDirection;
            var candidates = new List<(double dist, double negD, Reference r, double u, double v)>();

            void ScanGeom(GeometryElement gElem)
            {
                if (gElem == null) return;
                foreach (GeometryObject g in gElem)
                {
                    if (g is Solid s && s.Volume > 1e-6)
                    {
                        foreach (Edge edge in s.Edges)
                        {
                            Curve crv = edge.AsCurve();
                            if (crv == null) continue;
                            for (int idx = 0; idx < 2; idx++)
                            {
                                try
                                {
                                    Reference epRef = edge.GetEndPointReference(idx);
                                    if (epRef == null) continue;
                                    XYZ pt = crv.GetEndPoint(idx);
                                    double uP = pt.DotProduct(vr), vP = pt.DotProduct(vu);
                                    double d2 = Math.Sqrt((uP - uTarget) * (uP - uTarget) + (vP - vTarget) * (vP - vTarget));
                                    if (d2 <= tol)
                                        candidates.Add((Math.Round(d2, 4), -pt.DotProduct(vd), epRef, uP, vP));
                                }
                                catch { }
                            }
                        }
                    }
                    else if (g is GeometryInstance gi)
                    {
                        try { ScanGeom(gi.GetInstanceGeometry()); } catch { }
                    }
                }
            }

            foreach (var (vArg, incNonVis) in new (View, bool)[] { (view, false), (view, true), (null, false) })
            {
                try
                {
                    var opt = new Options { ComputeReferences = true, IncludeNonVisibleObjects = incNonVis };
                    if (vArg != null) opt.View = vArg;
                    ScanGeom(wall.get_Geometry(opt));
                }
                catch { }
                if (candidates.Count > 0) break;
            }

            if (candidates.Count == 0) return (null, uTarget, vTarget);
            candidates.Sort((a, b) =>
            {
                int cmp = a.dist.CompareTo(b.dist);
                return cmp != 0 ? cmp : a.negD.CompareTo(b.negD);
            });
            var best = candidates[0];
            return (best.r, best.u, best.v);
        }

        // =========================================================================
        // ENGINE 2: SPOT ELEVATIONS (CLONE 3.0 MULTI-CANDIDATE + TEXT FIELDS)
        // =========================================================================

        private static List<SpotBlueprint> ExtractSpotElevationBlueprints(Document doc, View viewSrc, ViewPanelContext ctxSrc)
        {
            var list = new List<SpotBlueprint>();
            XYZ vr = viewSrc.RightDirection, vu = viewSrc.UpDirection;

            foreach (SpotDimension sp in new FilteredElementCollector(doc, viewSrc.Id)
                .OfCategory(BuiltInCategory.OST_SpotElevations)
                .WhereElementIsNotElementType()
                .OfType<SpotDimension>())
            {
                try
                {
                    XYZ orig = SafeDimLinePoint(sp);
                    if (orig == null) continue;
                    double uO = orig.DotProduct(vr), vO = orig.DotProduct(vu);

                    double duHead = -1.5, dvHead = 0.0;
                    try
                    {
                        if (sp.TextPosition != null)
                        {
                            duHead = sp.TextPosition.DotProduct(vr) - uO;
                            dvHead = sp.TextPosition.DotProduct(vu) - vO;
                        }
                    }
                    catch { }

                    double duEnd = duHead, dvEnd = dvHead;
                    try
                    {
                        if (sp.LeaderEndPosition != null)
                        {
                            duEnd = sp.LeaderEndPosition.DotProduct(vr) - uO;
                            dvEnd = sp.LeaderEndPosition.DotProduct(vu) - vO;
                        }
                    }
                    catch { }

                    double duBend = duEnd * 0.6, dvBend = dvEnd;
                    try
                    {
                        if (sp.LeaderShoulderPosition != null)
                        {
                            duBend = sp.LeaderShoulderPosition.DotProduct(vr) - uO;
                            dvBend = sp.LeaderShoulderPosition.DotProduct(vu) - vO;
                        }
                    }
                    catch { }

                    list.Add(new SpotBlueprint
                    {
                        SpotType = sp.SpotDimensionType,
                        UNorm = Math.Max(0.0, Math.Min(1.0, (uO - ctxSrc.MinU) / ctxSrc.SpanU)),
                        VNorm = Math.Max(0.0, Math.Min(1.0, (vO - ctxSrc.MinV) / ctxSrc.SpanV)),
                        VOffTop = vO - ctxSrc.MaxV,
                        VOffBot = vO - ctxSrc.MinV,
                        IsTop = Math.Abs(vO - ctxSrc.MaxV) <= Math.Abs(vO - ctxSrc.MinV),
                        IsLeft = Math.Abs(uO - ctxSrc.MinU) <= Math.Abs(uO - ctxSrc.MaxU),
                        DuHead = duHead,
                        DvHead = dvHead,
                        DuEnd = duEnd,
                        DvEnd = dvEnd,
                        DuBend = duBend,
                        DvBend = dvBend,
                        HasLeader = sp.LeaderHasShoulder,
                        Prefix = SafeStr(() => sp.Prefix),
                        Suffix = SafeStr(() => sp.Suffix),
                        Above = SafeStr(() => sp.Above),
                        Below = SafeStr(() => sp.Below)
                    });
                }
                catch { }
            }

            return list;
        }

        private static int RecreateSpotElevations(Document doc, View viewDst, ViewPanelContext ctxDst, List<SpotBlueprint> spotBps)
        {
            WallBoundsInfo wb = ctxDst?.WallBounds;
            if (wb == null || spotBps == null || spotBps.Count == 0) return 0;

            XYZ vr = viewDst.RightDirection, vu = viewDst.UpDirection;
            XYZ frontPt = ctxDst.FrontPt;
            double baseU0 = frontPt.DotProduct(vr), baseV0 = frontPt.DotProduct(vu);

            int count = 0;
            foreach (SpotBlueprint sbp in spotBps)
            {
                double targetU = ctxDst.MinU + sbp.UNorm * ctxDst.SpanU;
                double targetV = sbp.IsTop ? (ctxDst.MaxV + sbp.VOffTop) : (ctxDst.MinV + sbp.VOffBot);

                var cands = new List<(double dv, int prio, double uDist, double vC, Reference r)>();
                foreach (var f in wb.VFaces)
                    cands.Add((Math.Abs(f.Coord - targetV), 0, 0.0, f.Coord, f.Ref));

                foreach (var e in wb.HorizEdges)
                {
                    double uDist = 0.0;
                    try
                    {
                        double u0 = e.Curve.GetEndPoint(0).DotProduct(vr);
                        double u1 = e.Curve.GetEndPoint(1).DotProduct(vr);
                        double uMinE = Math.Min(u0, u1), uMaxE = Math.Max(u0, u1);
                        if (targetU < uMinE) uDist = uMinE - targetU;
                        else if (targetU > uMaxE) uDist = targetU - uMaxE;
                    }
                    catch { }
                    cands.Add((Math.Abs(e.Coord - targetV), 1, uDist, e.Coord, e.Ref));
                }

                Reference fbRef = sbp.IsTop ? wb.TopRef : wb.BottomRef;
                double fbV = sbp.IsTop ? ctxDst.MaxV : ctxDst.MinV;
                if (fbRef != null)
                    cands.Add((Math.Abs(fbV - targetV) + 0.001, 2, 0.0, fbV, fbRef));

                cands.Sort((a, b) =>
                {
                    int c1 = Math.Round(a.dv, 3).CompareTo(Math.Round(b.dv, 3));
                    if (c1 != 0) return c1;
                    int c2 = a.prio.CompareTo(b.prio);
                    return c2 != 0 ? c2 : Math.Round(a.uDist, 3).CompareTo(Math.Round(b.uDist, 3));
                });

                double[] uTries =
                {
                    targetU,
                    sbp.IsLeft ? ctxDst.MinU : ctxDst.MaxU,
                    sbp.IsLeft ? ctxDst.MinU + 0.02 : ctxDst.MaxU - 0.02,
                    0.5 * (ctxDst.MinU + ctxDst.MaxU)
                };

                bool created = false;
                foreach (var cand in cands.Take(8))
                {
                    if (cand.r == null) continue;
                    foreach (double uTry in uTries)
                    {
                        XYZ origPt = frontPt + vr.Multiply(uTry - baseU0) + vu.Multiply(cand.vC - baseV0);
                        XYZ bendPt = origPt + vr.Multiply(sbp.DuBend) + vu.Multiply(sbp.DvBend);
                        XYZ endPt = origPt + vr.Multiply(sbp.DuEnd) + vu.Multiply(sbp.DvEnd);

                        using (var st = new SubTransaction(doc))
                        {
                            try
                            {
                                st.Start();
                                SpotDimension nsp = doc.Create.NewSpotElevation(viewDst, cand.r, origPt, bendPt, endPt, origPt, sbp.HasLeader);
                                if (nsp != null && nsp.IsValidObject)
                                {
                                    if (sbp.SpotType != null)
                                    {
                                        try { nsp.SpotDimensionType = sbp.SpotType; } catch { }
                                    }
                                    try { if (!string.IsNullOrEmpty(sbp.Prefix)) nsp.Prefix = sbp.Prefix; } catch { }
                                    try { if (!string.IsNullOrEmpty(sbp.Suffix)) nsp.Suffix = sbp.Suffix; } catch { }
                                    try { if (!string.IsNullOrEmpty(sbp.Above)) nsp.Above = sbp.Above; } catch { }
                                    try { if (!string.IsNullOrEmpty(sbp.Below)) nsp.Below = sbp.Below; } catch { }
                                    st.Commit();
                                    count++;
                                    created = true;
                                    break;
                                }
                                st.RollBack();
                            }
                            catch
                            {
                                if (st.HasStarted()) st.RollBack();
                            }
                        }
                    }
                    if (created) break;
                }
            }

            return count;
        }

        // =========================================================================
        // ENGINE 3: INDEPENDENT TAGS (CLONE 3.0 MARGIN ZONES + LEADER ELBOW)
        // =========================================================================

        private static List<TagBlueprint> ExtractTagBlueprints(Document doc, View viewSrc, ViewPanelContext ctxSrc)
        {
            var list = new List<TagBlueprint>();
            XYZ vr = viewSrc.RightDirection, vu = viewSrc.UpDirection;

            foreach (IndependentTag tag in new FilteredElementCollector(doc, viewSrc.Id)
                .OfClass(typeof(IndependentTag))
                .WhereElementIsNotElementType()
                .Cast<IndependentTag>())
            {
                try
                {
                    ElementId hostId = tag.GetTaggedLocalElementIds()?.FirstOrDefault();
                    if (hostId == null || hostId == ElementId.InvalidElementId) continue;
                    Element el = doc.GetElement(hostId);
                    if (el == null) continue;

                    bool isWall = el.Id.Value == ctxSrc.WallId || el is Wall;
                    Fam2DInfo finfo = null;
                    if (!isWall)
                    {
                        if (!ctxSrc.FamById.TryGetValue(el.Id.Value, out finfo))
                        {
                            if (el is FamilyInstance fi)
                            {
                                finfo = ExtractFam2DInfo(fi, viewSrc);
                                finfo.UNorm = (finfo.U - ctxSrc.MinU) / ctxSrc.SpanU;
                                finfo.VNorm = (finfo.V - ctxSrc.MinV) / ctxSrc.SpanV;
                            }
                            else continue;
                        }
                    }

                    double elU = isWall ? 0.5 * (ctxSrc.MinU + ctxSrc.MaxU) : finfo.U;
                    double elV = isWall ? 0.5 * (ctxSrc.MinV + ctxSrc.MaxV) : finfo.V;

                    XYZ headPt = tag.TagHeadPosition;
                    if (headPt == null) continue;
                    double headU = headPt.DotProduct(vr), headV = headPt.DotProduct(vu);

                    string mzU = "IN"; double moU = 0.0;
                    if (headU < ctxSrc.MinU) { mzU = "LEFT"; moU = headU - ctxSrc.MinU; }
                    else if (headU > ctxSrc.MaxU) { mzU = "RIGHT"; moU = headU - ctxSrc.MaxU; }

                    string mzV = "IN"; double moV = 0.0;
                    if (headV > ctxSrc.MaxV) { mzV = "TOP"; moV = headV - ctxSrc.MaxV; }
                    else if (headV < ctxSrc.MinV) { mzV = "BOTTOM"; moV = headV - ctxSrc.MinV; }

                    bool hasElbow = false;
                    double duElbow = 0.0, dvElbow = 0.0;
                    if (tag.HasLeader)
                    {
                        try
                        {
                            IList<Reference> trefs = tag.GetTaggedReferences();
                            if (trefs != null && trefs.Count > 0 && tag.HasLeaderElbow(trefs[0]))
                            {
                                XYZ eb = tag.GetLeaderElbow(trefs[0]);
                                if (eb != null)
                                {
                                    duElbow = eb.DotProduct(vr) - elU;
                                    dvElbow = eb.DotProduct(vu) - elV;
                                    hasElbow = true;
                                }
                            }
                        }
                        catch { }
                    }

                    list.Add(new TagBlueprint
                    {
                        TagTypeId = tag.GetTypeId(),
                        IsWall = isWall,
                        FamilyName = isWall ? string.Empty : finfo.FamilyName,
                        TypeName = isWall ? string.Empty : finfo.TypeName,
                        UNorm = isWall ? 0.5 : finfo.UNorm,
                        VNorm = isWall ? 0.5 : finfo.VNorm,
                        DuFromEl = headU - elU,
                        DvFromEl = headV - elV,
                        MarginZoneU = mzU,
                        MarginOffU = moU,
                        MarginZoneV = mzV,
                        MarginOffV = moV,
                        HasLeader = tag.HasLeader,
                        EndCond = tag.LeaderEndCondition,
                        Orient = tag.TagOrientation,
                        HasElbow = hasElbow,
                        DuElbow = duElbow,
                        DvElbow = dvElbow
                    });
                }
                catch { }
            }

            return list;
        }

        private static int RecreateTagsFromBlueprint(Document doc, View viewDst, ViewPanelContext ctxDst, List<TagBlueprint> tagBps)
        {
            if (tagBps == null || tagBps.Count == 0) return 0;
            XYZ vr = viewDst.RightDirection, vu = viewDst.UpDirection;
            XYZ frontPt = ctxDst.FrontPt;
            double baseU0 = frontPt.DotProduct(vr), baseV0 = frontPt.DotProduct(vu);

            int count = 0;
            foreach (TagBlueprint tbp in tagBps)
            {
                Element targetEl;
                double elU, elV;
                if (tbp.IsWall)
                {
                    targetEl = ctxDst.Wall;
                    if (targetEl == null) continue;
                    elU = 0.5 * (ctxDst.MinU + ctxDst.MaxU);
                    elV = 0.5 * (ctxDst.MinV + ctxDst.MaxV);
                }
                else
                {
                    if (!ctxDst.FamByName.TryGetValue(tbp.FamilyName, out var cands) || cands.Count == 0)
                        continue;
                    Fam2DInfo bestF = cands
                        .OrderBy(f => Math.Abs(f.UNorm - tbp.UNorm) + Math.Abs(f.VNorm - tbp.VNorm))
                        .First();
                    targetEl = bestF.Elem;
                    elU = bestF.U;
                    elV = bestF.V;
                }

                double headU = tbp.MarginZoneU == "LEFT" ? (ctxDst.MinU + tbp.MarginOffU)
                             : (tbp.MarginZoneU == "RIGHT" ? (ctxDst.MaxU + tbp.MarginOffU)
                             : (elU + tbp.DuFromEl));
                double headV = tbp.MarginZoneV == "TOP" ? (ctxDst.MaxV + tbp.MarginOffV)
                             : (tbp.MarginZoneV == "BOTTOM" ? (ctxDst.MinV + tbp.MarginOffV)
                             : (elV + tbp.DvFromEl));

                XYZ headPt = frontPt + vr.Multiply(headU - baseU0) + vu.Multiply(headV - baseV0);

                using (var st = new SubTransaction(doc))
                {
                    try
                    {
                        st.Start();
                        IndependentTag nt = IndependentTag.Create(
                            doc, tbp.TagTypeId, viewDst.Id, new Reference(targetEl),
                            tbp.HasLeader, tbp.Orient, headPt);
                        if (nt != null && nt.IsValidObject)
                        {
                            try { if (tbp.HasLeader) nt.LeaderEndCondition = tbp.EndCond; } catch { }
                            try { nt.TagHeadPosition = headPt; } catch { }
                            if (tbp.HasLeader && tbp.HasElbow)
                            {
                                XYZ elbowPt = frontPt + vr.Multiply(elU + tbp.DuElbow - baseU0) + vu.Multiply(elV + tbp.DvElbow - baseV0);
                                try
                                {
                                    IList<Reference> trefs = nt.GetTaggedReferences();
                                    if (trefs != null && trefs.Count > 0)
                                        nt.SetLeaderElbow(trefs[0], elbowPt);
                                }
                                catch { }
                            }
                            st.Commit();
                            count++;
                        }
                        else st.RollBack();
                    }
                    catch
                    {
                        if (st.HasStarted()) st.RollBack();
                    }
                }
            }

            return count;
        }

        // =========================================================================
        // SHARED GEOMETRY & REVIT API HELPERS
        // =========================================================================

        private static double? MeasureUnitRotationDelta(
            Document doc,
            View srcView,
            View dstView,
            List<Element> srcElems,
            List<ElementId> pastedIds)
        {
            double? ExtractDirAngle(Element el, View v)
            {
                if (el == null) return null;
                XYZ vr = v.RightDirection, vu = v.UpDirection;
                if (el is DetailCurve dc && dc.GeometryCurve != null && dc.GeometryCurve.Length >= 0.02)
                {
                    XYZ d = (dc.GeometryCurve.GetEndPoint(1) - dc.GeometryCurve.GetEndPoint(0)).Normalize();
                    return Math.Atan2(d.DotProduct(vu), d.DotProduct(vr));
                }
                if (el is Group g)
                {
                    foreach (ElementId mid in g.GetMemberIds())
                    {
                        double? a = ExtractDirAngle(doc.GetElement(mid), v);
                        if (a.HasValue) return a;
                    }
                }
                if (el is FamilyInstance fi)
                {
                    if (fi.Location is LocationCurve lc && lc.Curve is Line l && l.Length >= 0.02)
                    {
                        XYZ d = (l.GetEndPoint(1) - l.GetEndPoint(0)).Normalize();
                        return Math.Atan2(d.DotProduct(vu), d.DotProduct(vr));
                    }
                    XYZ ho = fi.HandOrientation;
                    if (ho != null && (Math.Abs(ho.DotProduct(vr)) + Math.Abs(ho.DotProduct(vu))) > 0.1)
                        return Math.Atan2(ho.DotProduct(vu), ho.DotProduct(vr));
                }
                if (el is FilledRegion fr)
                {
                    var loops = fr.GetBoundaries();
                    if (loops != null && loops.Count > 0)
                    {
                        foreach (Curve c in loops[0])
                        {
                            if (c.Length >= 0.01)
                            {
                                XYZ d = (c.GetEndPoint(1) - c.GetEndPoint(0)).Normalize();
                                return Math.Atan2(d.DotProduct(vu), d.DotProduct(vr));
                            }
                        }
                    }
                }
                return null;
            }

            foreach (Element sEl in srcElems)
            {
                double? aSrc = ExtractDirAngle(sEl, srcView);
                if (!aSrc.HasValue) continue;
                foreach (ElementId pid in pastedIds)
                {
                    Element dEl = doc.GetElement(pid);
                    if (dEl == null || dEl.GetType() != sEl.GetType()) continue;
                    double? aDst = ExtractDirAngle(dEl, dstView);
                    if (aDst.HasValue)
                        return ShopDrawingMath.ComputeAngleDeltaRad(aDst.Value, aSrc.Value);
                }
            }
            return null;
        }

        private static Box2DFt ComputeUnionView2DBox(Document doc, IEnumerable<ElementId> ids, View view)
        {
            double minU = double.MaxValue, maxU = double.MinValue;
            double minV = double.MaxValue, maxV = double.MinValue;
            bool any = false;

            foreach (ElementId id in ids)
            {
                Box2DFt b = ComputeView2DBox(doc, doc.GetElement(id), view);
                if (b == null) continue;
                if (b.MinU < minU) minU = b.MinU;
                if (b.MaxU > maxU) maxU = b.MaxU;
                if (b.MinV < minV) minV = b.MinV;
                if (b.MaxV > maxV) maxV = b.MaxV;
                any = true;
            }

            return any ? new Box2DFt { MinU = minU, MaxU = maxU, MinV = minV, MaxV = maxV } : null;
        }

        private static Box2DFt ComputeView2DBox(Document doc, Element el, View view)
        {
            if (el == null) return null;
            XYZ vr = view.RightDirection, vu = view.UpDirection;
            var pts = new List<XYZ>();

            void CollectPoints(Element e, bool insideGroup)
            {
                if (e == null) return;
                if (insideGroup && e is Dimension) return;

                if (e is Group g)
                {
                    foreach (ElementId mid in g.GetMemberIds())
                        CollectPoints(doc.GetElement(mid), insideGroup: true);
                    return;
                }
                if (e is DetailCurve dc && dc.GeometryCurve != null)
                {
                    foreach (XYZ p in dc.GeometryCurve.Tessellate()) pts.Add(p);
                    return;
                }
                if (e is FilledRegion fr)
                {
                    foreach (CurveLoop lp in fr.GetBoundaries())
                        foreach (Curve c in lp)
                            foreach (XYZ p in c.Tessellate()) pts.Add(p);
                    return;
                }
                if (e is TextNote tn)
                {
                    pts.Add(tn.Coord);
                    return;
                }
                if (e is FamilyInstance fi)
                {
                    if (fi.Location is LocationPoint lpPt && lpPt.Point != null)
                    {
                        pts.Add(lpPt.Point);
                        return;
                    }
                    if (fi.Location is LocationCurve lpCrv && lpCrv.Curve != null)
                    {
                        foreach (XYZ p in lpCrv.Curve.Tessellate()) pts.Add(p);
                        return;
                    }
                    int before = pts.Count;
                    try
                    {
                        GeometryElement ge = fi.get_Geometry(new Options { View = view, ComputeReferences = false });
                        if (ge != null) CollectGeomPoints(ge, pts);
                    }
                    catch { }
                    if (pts.Count > before) return;
                }
                BoundingBoxXYZ bb = e.get_BoundingBox(view);
                if (bb != null)
                {
                    pts.Add(new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z));
                    pts.Add(new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z));
                    pts.Add(new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z));
                    pts.Add(new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z));
                    pts.Add(new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z));
                    pts.Add(new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z));
                    pts.Add(new XYZ(bb.Min.X, bb.Max.Y, bb.Max.Z));
                    pts.Add(new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z));
                }
            }

            CollectPoints(el, insideGroup: false);
            if (pts.Count == 0) return null;

            return new Box2DFt
            {
                MinU = pts.Min(p => p.DotProduct(vr)),
                MaxU = pts.Max(p => p.DotProduct(vr)),
                MinV = pts.Min(p => p.DotProduct(vu)),
                MaxV = pts.Max(p => p.DotProduct(vu))
            };
        }

        private static void CollectGeomPoints(GeometryElement ge, List<XYZ> pts)
        {
            if (ge == null) return;
            foreach (GeometryObject obj in ge)
            {
                if (obj is GeometryInstance gi)
                {
                    try { CollectGeomPoints(gi.GetInstanceGeometry(), pts); } catch { }
                }
                else if (obj is Curve c)
                {
                    try { foreach (XYZ p in c.Tessellate()) pts.Add(p); } catch { }
                }
                else if (obj is PolyLine pl)
                {
                    try { foreach (XYZ p in pl.GetCoordinates()) pts.Add(p); } catch { }
                }
                else if (obj is Solid s && s.Volume > 1e-8)
                {
                    foreach (Edge e in s.Edges)
                    {
                        Curve ec = e.AsCurve();
                        if (ec != null)
                        {
                            pts.Add(ec.GetEndPoint(0));
                            pts.Add(ec.GetEndPoint(1));
                        }
                    }
                }
                else if (obj is Point p)
                {
                    pts.Add(p.Coord);
                }
            }
        }

        private static XYZ ComputeSolidCentroid(Wall wall)
        {
            if (wall == null) return null;
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = false });
                if (geom != null)
                {
                    double totalVol = 0;
                    XYZ sum = XYZ.Zero;
                    foreach (GeometryObject obj in geom)
                    {
                        if (obj is Solid s && s.Volume > 1e-6)
                        {
                            XYZ c = s.ComputeCentroid();
                            sum += c.Multiply(s.Volume);
                            totalVol += s.Volume;
                        }
                    }
                    if (totalVol > 1e-6) return sum.Divide(totalVol);
                }
            }
            catch { }
            BoundingBoxXYZ bb = wall.get_BoundingBox(null);
            return bb != null ? (bb.Min + bb.Max) * 0.5 : null;
        }

        private static GraphicsStyle GetInvisibleLineStyle(Document doc)
        {
            try
            {
                Category cat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                if (cat != null)
                {
                    foreach (Category sub in cat.SubCategories)
                    {
                        if ((sub.Name ?? string.Empty).IndexOf("invisible", StringComparison.OrdinalIgnoreCase) >= 0)
                            return sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                    }
                }
            }
            catch { }
            return null;
        }

        private static XYZ SafeDimLinePoint(Dimension dim)
        {
            if (dim == null) return null;
            try
            {
                if (dim.Curve is Line l) return l.Origin;
            }
            catch { }
            try
            {
                if (dim.NumberOfSegments > 0)
                {
                    XYZ so = dim.Segments.get_Item(0)?.Origin;
                    if (so != null) return so;
                }
            }
            catch { }
            return SafeDimOriginSingle(dim);
        }

        private static XYZ SafeDimOriginSingle(Dimension dim)
        {
            try { return dim.Origin; }
            catch { return null; }
        }

        private static string SafeStableRep(Document doc, Reference r)
        {
            if (doc == null || r == null) return string.Empty;
            try { return r.ConvertToStableRepresentation(doc) ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static string SafeStr(Func<string> getter)
        {
            try { return getter() ?? string.Empty; }
            catch { return string.Empty; }
        }

        private static Dimension TryCreateDimInSubTx(
            Document doc,
            View dstView,
            Line line,
            ReferenceArray refs,
            DimensionType dimType,
            int minRequiredSegments = 1,
            double minSingleValueFt = 0.0)
        {
            if (refs == null || refs.Size < 2 || line == null) return null;
            try
            {
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    Dimension d = dimType != null
                        ? doc.Create.NewDimension(dstView, line, refs, dimType)
                        : doc.Create.NewDimension(dstView, line, refs);
                    doc.Regenerate();
                    if (d != null && d.IsValidObject && doc.GetElement(d.Id) != null)
                    {
                        int actualSegs = d.NumberOfSegments > 0 ? d.NumberOfSegments : 1;
                        bool valOk = true;
                        if (minSingleValueFt > 0.0 && d.NumberOfSegments == 0)
                        {
                            try
                            {
                                if (!d.Value.HasValue || d.Value.Value < minSingleValueFt)
                                    valOk = false;
                            }
                            catch { }
                        }
                        else if (minRequiredSegments >= 2 && d.NumberOfSegments >= 2)
                        {
                            try
                            {
                                for (int sIdx = 0; sIdx < d.NumberOfSegments; sIdx++)
                                {
                                    double? sv = d.Segments.get_Item(sIdx)?.Value;
                                    if (!sv.HasValue || sv.Value < 0.005)
                                    {
                                        valOk = false;
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }
                        if (actualSegs >= minRequiredSegments && valOk)
                        {
                            st.Commit();
                            return d;
                        }
                    }
                    st.RollBack();
                }
            }
            catch { }
            return null;
        }
    }
}
