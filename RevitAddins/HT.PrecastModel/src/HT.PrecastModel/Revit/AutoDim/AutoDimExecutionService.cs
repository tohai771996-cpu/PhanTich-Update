using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AutoDim;

namespace HT.PrecastModel.Revit.AutoDim
{
    public sealed class AutoDimRunRequest
    {
        public AutoDimSettings Settings { get; set; }
        public ScannedWallModel ScannedModel { get; set; }
        public long? TargetViewId { get; set; }
        public HashSet<string> CheckedFamilies { get; set; }
        public long? SelectedDimTypeId { get; set; }
        public long? OverallDimTypeId { get; set; }
        public long? RedDimTypeId { get; set; }
        public long? SelectedSpotTopId { get; set; }
        public long? SelectedSpotBottomId { get; set; }
    }

    public sealed class AutoDimRunResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<long> CreatedElementIds { get; } = new List<long>();
    }

    /// <summary>
    /// Faithfully executes all Auto Dim Pro dimension chains, Spot Elevations, and Diagonal Dim
    /// in a single atomic Revit Transaction (with Regenerate + RefreshActiveView per GEMINI.md Lesson 7).
    /// </summary>
    public static class AutoDimExecutionService
    {
        private const double MmToFeet = AutoDimLayoutEngine.MmToFeet;

        public static AutoDimRunResult Execute(UIDocument uidoc, AutoDimRunRequest req)
        {
            var res = new AutoDimRunResult();
            if (uidoc?.Document == null || req?.Settings == null)
            {
                res.Message = "Missing Revit document or settings.";
                return res;
            }

            Document doc = uidoc.Document;
            View activeView = req.TargetViewId.HasValue
                ? doc.GetElement(new ElementId(req.TargetViewId.Value)) as View
                : AutoDimReferenceResolver.ResolveTargetModelView(doc, doc.ActiveView);
            if (activeView == null || activeView.IsTemplate)
            {
                res.Message = "Please activate a valid model/assembly view or sheet.";
                return res;
            }

            // Auto-rescan if view changed since last scan
            ScannedWallModel model = req.ScannedModel;
            if (model == null || model.ViewIdValue != activeView.Id.Value)
            {
                AutoDimScanResult fresh = AutoDimScannerService.ScanView(doc, activeView, req.Settings.FamilyChecked);
                if (!fresh.Success || fresh.Model == null)
                {
                    res.Message = fresh.StatusMessage;
                    return res;
                }
                model = fresh.Model;
            }

            Wall targetWall = doc.GetElement(new ElementId(model.WallIdValue)) as Wall;
            if (targetWall == null || !targetWall.IsValidObject)
            {
                res.Message = "Wall no longer valid. Please Scan View again.";
                return res;
            }

            // Guarded dispatch for Curved (DB.Arc) and Skewed/Bent dual-wing walls — 0% impact on straight walls!
            if (CurvedAndSkewedAutoDimService.IsCurvedOrSkewedWall(targetWall))
                return CurvedAndSkewedAutoDimService.ExecuteForView(uidoc, activeView, targetWall, req);

            WallBoundaryEdges b = AutoDimReferenceResolver.GetWallBoundaryEdges(targetWall, activeView);
            if (b == null)
            {
                res.Message = "Failed to extract Wall boundary edges in active view.";
                return res;
            }

            DimensionType selDimType = req.SelectedDimTypeId.HasValue
                ? doc.GetElement(new ElementId(req.SelectedDimTypeId.Value)) as DimensionType
                : null;
            if (selDimType == null)
            {
                selDimType = new FilteredElementCollector(doc)
                    .OfClass(typeof(DimensionType))
                    .Cast<DimensionType>()
                    .FirstOrDefault(dt => dt.StyleType == DimensionStyleType.Linear);
            }

            DimensionType overallDimType = req.OverallDimTypeId.HasValue
                ? doc.GetElement(new ElementId(req.OverallDimTypeId.Value)) as DimensionType
                : null;
            overallDimType = overallDimType ?? selDimType;

            DimensionType redDimType = req.RedDimTypeId.HasValue
                ? doc.GetElement(new ElementId(req.RedDimTypeId.Value)) as DimensionType
                : null;
            if (redDimType == null)
            {
                var linearTypes = new FilteredElementCollector(doc)
                    .OfClass(typeof(DimensionType))
                    .Cast<DimensionType>()
                    .Where(dt => dt.StyleType == DimensionStyleType.Linear)
                    .ToList();
                redDimType = linearTypes.FirstOrDefault(dt =>
                    string.Equals(AutoDimReferenceResolver.GetSymbolName(dt), "2.5 MS ARIAL NARROW RED", StringComparison.OrdinalIgnoreCase))
                    ?? linearTypes.FirstOrDefault(dt =>
                        AutoDimReferenceResolver.GetSymbolName(dt).IndexOf("ARIAL NARROW", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        AutoDimReferenceResolver.GetSymbolName(dt).IndexOf("RED", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? linearTypes.FirstOrDefault(dt =>
                        AutoDimReferenceResolver.GetSymbolName(dt).IndexOf("RED", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? selDimType;
            }

            Element spotTypeTop = req.SelectedSpotTopId.HasValue ? doc.GetElement(new ElementId(req.SelectedSpotTopId.Value)) : null;
            Element spotTypeBot = req.SelectedSpotBottomId.HasValue ? doc.GetElement(new ElementId(req.SelectedSpotBottomId.Value)) : null;

            XYZ vr = activeView.RightDirection;
            XYZ vu = activeView.UpDirection;
            XYZ origin = b.FrontPt;
            double originU = origin.DotProduct(vr);
            double originV = origin.DotProduct(vu);

            XYZ MakePt(double u, double v) => origin + vr.Multiply(u - originU) + vu.Multiply(v - originV);

            Dimension SafeCreateDim(Line line, ReferenceArray refs, DimensionType dt, bool isOverall = false)
            {
                if (refs == null || refs.Size < 2 || line == null) return null;
                try
                {
                    Dimension d = dt != null
                        ? doc.Create.NewDimension(activeView, line, refs, dt)
                        : doc.Create.NewDimension(activeView, line, refs);
                    if (d != null && !isOverall && d.References.Size <= 2)
                    {
                        doc.Delete(d.Id);
                        return null;
                    }
                    if (d != null) res.CreatedElementIds.Add(d.Id.Value);
                    return d;
                }
                catch { return null; }
            }

            Dimension TryCreateRawDim(Line line, ReferenceArray refs, DimensionType dt)
            {
                if (refs == null || refs.Size < 2 || line == null) return null;
                try
                {
                    Dimension d = dt != null
                        ? doc.Create.NewDimension(activeView, line, refs, dt)
                        : doc.Create.NewDimension(activeView, line, refs);
                    if (d != null) res.CreatedElementIds.Add(d.Id.Value);
                    return d;
                }
                catch { return null; }
            }

            AutoDimSettings cfg = req.Settings;
            double topOffMm = cfg.TopOffsetMm;
            double botOffMm = cfg.BottomOffsetMm;
            double leftOffMm = cfg.LeftOffsetMm;
            double layerSpMm = Math.Max(50.0, cfg.LayerSpacingMm);
            double curGenTopOffMm = topOffMm;
            double curBotOffMm = botOffMm;
            int topLayerShift = 0;
            double wallMidUGlobal = 0.5 * (b.MinH + b.MaxH);
            bool hasLeftPlatesGlobal = model.Elements.Any(e =>
                e.Category == AutoDimFamilyCategory.CastInPlate &&
                (req.CheckedFamilies == null || req.CheckedFamilies.Contains(e.FamilyName)) &&
                e.U < wallMidUGlobal);
            bool hasRightPlatesGlobal = model.Elements.Any(e =>
                e.Category == AutoDimFamilyCategory.CastInPlate &&
                (req.CheckedFamilies == null || req.CheckedFamilies.Contains(e.FamilyName)) &&
                e.U >= wallMidUGlobal);
            bool hasLeftSideLifterGlobal = model.Elements.Any(e =>
                e.Category == AutoDimFamilyCategory.Lifter &&
                (req.CheckedFamilies == null || req.CheckedFamilies.Contains(e.FamilyName)) &&
                (b.MaxV - e.V) >= 550.0 * MmToFeet && e.U < wallMidUGlobal);
            bool hasRightSideLifterGlobal = model.Elements.Any(e =>
                e.Category == AutoDimFamilyCategory.Lifter &&
                (req.CheckedFamilies == null || req.CheckedFamilies.Contains(e.FamilyName)) &&
                (b.MaxV - e.V) >= 550.0 * MmToFeet && e.U >= wallMidUGlobal);
            bool hasBracingGlobal = model.Elements.Any(e =>
                e.Category == AutoDimFamilyCategory.BracingFerrule &&
                (req.CheckedFamilies == null || req.CheckedFamilies.Contains(e.FamilyName)));

            List<WallRecessRefs> wallRecesses = cfg.IncludeRecesses
                ? AutoDimReferenceResolver.GetWallHorizontalRecesses(targetWall, activeView)
                : new List<WallRecessRefs>();
            bool hasRecessesGlobal = wallRecesses.Count > 0;

            // Dynamic Left-side layer allocation matching AutoDimLayoutEngine & HPCE drafting standard
            int nextLeftLayer = 2;
            int leftSideLifterLayer = hasLeftSideLifterGlobal ? nextLeftLayer++ : 2;
            int ferruleInRecessLayer = hasRecessesGlobal ? nextLeftLayer++ : 2;
            int recessVerticalLayer = hasRecessesGlobal ? nextLeftLayer++ : 2;
            int bracingLayer = hasBracingGlobal ? nextLeftLayer++ : nextLeftLayer;
            int overallLeftLayer = Math.Max(4, nextLeftLayer);
            int rightOutsideFerruleLayer = (hasRightPlatesGlobal ? 1 : 0) + (hasRightSideLifterGlobal ? 1 : 0);

            // Helper: try vertical dim against a Ferrule using ordered candidate horizontal reference planes
            Dimension TryCreateVerticalFerruleDim(Line line, Reference refA, FamilyInstance ferrule, Reference refB, DimensionType dt)
            {
                if (line == null || ferrule == null) return null;
                var candidates = new List<Reference>();
                foreach (var rt in new[]
                {
                    FamilyInstanceReferenceType.CenterFrontBack,
                    FamilyInstanceReferenceType.CenterLeftRight,
                    FamilyInstanceReferenceType.CenterElevation
                })
                {
                    Reference r = ferrule.GetReferences(rt)?.FirstOrDefault();
                    if (r != null) candidates.Add(r);
                }
                Reference geomH = AutoDimReferenceResolver.GetHorizontalReference(ferrule, activeView, preferTop: false);
                if (geomH != null) candidates.Add(geomH);

                foreach (Reference ferRef in candidates)
                {
                    var refs = new ReferenceArray();
                    if (refA != null) refs.Append(refA);
                    refs.Append(ferRef);
                    if (refB != null) refs.Append(refB);
                    Dimension created = TryCreateRawDim(line, refs, dt);
                    if (created != null) return created;
                }
                return null;
            }

            Transaction ownTx = null;
            SubTransaction subTx = null;
            if (doc.IsModifiable)
            {
                subTx = new SubTransaction(doc);
                subTx.Start();
            }
            else
            {
                ownTx = new Transaction(doc, "Auto Dim Pro (C#)");
                ownTx.Start();
            }

            try
            {
                    // 0. Wall Openings
                    if (cfg.IncludeOpenings)
                    {
                        foreach (WallOpeningRefs op in AutoDimReferenceResolver.GetWallOpeningsFromGeometry(targetWall, activeView))
                        {
                            var refsH = new ReferenceArray();
                            refsH.Append(b.LeftRef);
                            refsH.Append(op.LeftRef);
                            refsH.Append(op.RightRef);
                            refsH.Append(b.RightRef);
                            XYZ p1H = MakePt(b.MinH - 1.0, op.CenterV);
                            XYZ p2H = MakePt(b.MaxH + 1.0, op.CenterV);
                            if (p1H.DistanceTo(p2H) > 0.05)
                                TryCreateRawDim(Line.CreateBound(p1H, p2H), refsH, selDimType);

                            var refsV = new ReferenceArray();
                            refsV.Append(b.BottomRef);
                            refsV.Append(op.BottomRef);
                            refsV.Append(op.TopRef);
                            refsV.Append(b.TopRef);
                            XYZ p1V = MakePt(op.CenterH, b.MinV - 1.0);
                            XYZ p2V = MakePt(op.CenterH, b.MaxV + 1.0);
                            if (p1V.DistanceTo(p2V) > 0.05)
                                TryCreateRawDim(Line.CreateBound(p1V, p2V), refsV, selDimType);
                        }
                    }

                    // 0b. Dummy Joints (Red Dim: Top Layer 0 Horizontal + Right Inner Top/Bottom Setbacks)
                    if (cfg.IncludeDummyJoints)
                    {
                        var dummyJoints = AutoDimReferenceResolver.GetWallDummyJoints(targetWall, activeView);
                        const double setbackMinFt = 10.0 * MmToFeet;
                        double rightInnerH = b.MaxH + Math.Max(220.0, leftOffMm - layerSpMm) * MmToFeet;

                        var vertDjs = dummyJoints.Where(d => d.IsVertical).OrderBy(d => d.MinU).ToList();
                        if (vertDjs.Count > 0)
                        {
                            var midPairs = new List<(Reference, double)>();
                            foreach (var dj in vertDjs)
                            {
                                if (dj.LeftRef != null) midPairs.Add((dj.LeftRef, dj.MinU));
                                if (dj.RightRef != null) midPairs.Add((dj.RightRef, dj.MaxU));
                            }
                            ReferenceArray refsDjH = AutoDimReferenceResolver.BuildDedupedRefArray(
                                b.LeftRef, b.MinH, midPairs, b.RightRef, b.MaxH, minGapFt: 0.005);
                            if (refsDjH.Size >= 3)
                            {
                                double vPosDj = b.MaxV + topOffMm * MmToFeet;
                                XYZ p1Dj = MakePt(b.MinH - 1.0, vPosDj);
                                XYZ p2Dj = MakePt(b.MaxH + 1.0, vPosDj);
                                if (p1Dj.DistanceTo(p2Dj) > 0.05 &&
                                    TryCreateRawDim(Line.CreateBound(p1Dj, p2Dj), refsDjH, redDimType) != null)
                                {
                                    topLayerShift = 1;
                                    curGenTopOffMm = topOffMm + topLayerShift * layerSpMm;
                                }
                            }

                            // Top & Bottom setback red dims (e.g. 100 mm from T.O.P / B.O.P) on Right inner side
                            WallDummyJointRefs repDj = vertDjs[vertDjs.Count - 1];
                            if ((b.MaxV - repDj.MaxV) > setbackMinFt && repDj.TopRef != null)
                            {
                                var refsTopSet = new ReferenceArray();
                                refsTopSet.Append(b.TopRef);
                                refsTopSet.Append(repDj.TopRef);
                                XYZ p1T = MakePt(rightInnerH, repDj.MaxV - 0.5);
                                XYZ p2T = MakePt(rightInnerH, b.MaxV + 0.5);
                                if (p1T.DistanceTo(p2T) > 0.05)
                                    TryCreateRawDim(Line.CreateBound(p1T, p2T), refsTopSet, redDimType);
                            }
                            if ((repDj.MinV - b.MinV) > setbackMinFt && repDj.BottomRef != null)
                            {
                                var refsBotSet = new ReferenceArray();
                                refsBotSet.Append(b.BottomRef);
                                refsBotSet.Append(repDj.BottomRef);
                                XYZ p1B = MakePt(rightInnerH, b.MinV - 0.5);
                                XYZ p2B = MakePt(rightInnerH, repDj.MinV + 0.5);
                                if (p1B.DistanceTo(p2B) > 0.05)
                                    TryCreateRawDim(Line.CreateBound(p1B, p2B), refsBotSet, redDimType);
                            }
                        }

                        var horizDjs = dummyJoints.Where(d => !d.IsVertical).OrderBy(d => d.MinV).ToList();
                        if (horizDjs.Count > 0)
                        {
                            var midPairs = new List<(Reference, double)>();
                            foreach (var dj in horizDjs)
                            {
                                if (dj.BottomRef != null) midPairs.Add((dj.BottomRef, dj.MinV));
                                if (dj.TopRef != null) midPairs.Add((dj.TopRef, dj.MaxV));
                            }
                            ReferenceArray refsDjV = AutoDimReferenceResolver.BuildDedupedRefArray(
                                b.BottomRef, b.MinV, midPairs, b.TopRef, b.MaxV, minGapFt: 0.005);
                            if (refsDjV.Size >= 3)
                            {
                                // Place cleanly on Right outer lane (+1 layer past leftOff) so it never collides with Right Ferrule dims
                                double rightOuterH = b.MaxH + (leftOffMm + layerSpMm) * MmToFeet;
                                XYZ p1V = MakePt(rightOuterH, b.MinV - 1.0);
                                XYZ p2V = MakePt(rightOuterH, b.MaxV + 1.0);
                                if (p1V.DistanceTo(p2V) > 0.05)
                                    TryCreateRawDim(Line.CreateBound(p1V, p2V), refsDjV, redDimType);
                            }
                        }
                    }

                    // 0c. Horizontal Wall Recesses vertical chain (e.g. [1790, 190, 1120] on L1P010, [3050, 160, 3040, 160, 1130] on TL5-CP010)
                    if (hasRecessesGlobal)
                    {
                        var recMids = new List<(Reference, double)>();
                        foreach (WallRecessRefs rec in wallRecesses.OrderBy(r => r.MinV))
                        {
                            if (rec.BottomRef != null) recMids.Add((rec.BottomRef, rec.MinV));
                            if (rec.TopRef != null) recMids.Add((rec.TopRef, rec.MaxV));
                        }
                        ReferenceArray refsRecV = AutoDimReferenceResolver.BuildDedupedRefArray(
                            b.BottomRef, b.MinV, recMids, b.TopRef, b.MaxV, minGapFt: 0.005);
                        if (refsRecV.Size >= 3)
                        {
                            double hPosRec = b.MinH - (leftOffMm + recessVerticalLayer * layerSpMm) * MmToFeet;
                            XYZ p1Rec = MakePt(hPosRec, b.MinV - 1.0);
                            XYZ p2Rec = MakePt(hPosRec, b.MaxV + 1.0);
                            if (p1Rec.DistanceTo(p2Rec) > 0.05)
                                TryCreateRawDim(Line.CreateBound(p1Rec, p2Rec), refsRecV, selDimType);
                        }
                    }

                    // Process each checked family group
                    foreach (ScannedFamilyGroup grp in model.FamilyGroups)
                    {
                        if (req.CheckedFamilies != null && !req.CheckedFamilies.Contains(grp.FamilyName))
                            continue;

                        var instances = grp.ElementIds
                            .Select(idVal => doc.GetElement(new ElementId(idVal)) as FamilyInstance)
                            .Where(fi => fi != null && fi.IsValidObject)
                            .ToList();
                        if (instances.Count == 0) continue;

                        switch (grp.Category)
                        {
                            case AutoDimFamilyCategory.VoidTube:
                            {
                                var tubes = instances
                                    .Select(fi => (fi, pt: (fi.Location as LocationPoint)?.Point))
                                    .Where(x => x.pt != null)
                                    .Select(x => (x.fi, h: x.pt.DotProduct(vr)))
                                    .OrderBy(x => x.h)
                                    .ToList();

                                var mids = new List<(Reference, double)>();
                                foreach (var (fi, h) in tubes)
                                {
                                    Reference r = fi.GetReferences(FamilyInstanceReferenceType.CenterFrontBack).FirstOrDefault()
                                               ?? fi.GetReferences(FamilyInstanceReferenceType.CenterLeftRight).FirstOrDefault();
                                    if (r != null) mids.Add((r, h));
                                }

                                ReferenceArray refsH = AutoDimReferenceResolver.BuildDedupedRefArray(b.LeftRef, b.MinH, mids, b.RightRef, b.MaxH);
                                if (refsH.Size >= 3)
                                {
                                    double vPos = b.MaxV + (topOffMm + topLayerShift * layerSpMm) * MmToFeet;
                                    XYZ p1 = MakePt(b.MinH - 1.0, vPos);
                                    XYZ p2 = MakePt(b.MaxH + 1.0, vPos);
                                    if (p1.DistanceTo(p2) > 0.05)
                                        SafeCreateDim(Line.CreateBound(p1, p2), refsH, selDimType);
                                }

                                if (tubes.Count > 0)
                                {
                                    FamilyInstance first = tubes[0].fi;
                                    Reference botTube = AutoDimReferenceResolver.GetHorizontalReference(first, activeView, preferTop: false)
                                                     ?? first.GetReferences(FamilyInstanceReferenceType.Bottom).FirstOrDefault()
                                                     ?? first.GetReferences(FamilyInstanceReferenceType.CenterElevation).FirstOrDefault()
                                                     ?? first.GetReferences(FamilyInstanceReferenceType.Top).FirstOrDefault();
                                    if (botTube != null)
                                    {
                                        var refsV = new ReferenceArray();
                                        refsV.Append(b.TopRef);
                                        refsV.Append(botTube);
                                        double hPos = b.MinH - (leftOffMm + 1 * layerSpMm) * MmToFeet;
                                        XYZ p1 = MakePt(hPos, b.MinV - 1.0);
                                        XYZ p2 = MakePt(hPos, b.MaxV + 1.0);
                                        if (p1.DistanceTo(p2) > 0.05)
                                            TryCreateRawDim(Line.CreateBound(p1, p2), refsV, selDimType);
                                    }
                                }
                                break;
                            }

                            case AutoDimFamilyCategory.GroutTube:
                            {
                                var tubes = instances
                                    .Select(fi => (fi, pt: (fi.Location as LocationPoint)?.Point))
                                    .Where(x => x.pt != null)
                                    .Select(x => (x.fi, h: x.pt.DotProduct(vr)))
                                    .OrderBy(x => x.h)
                                    .ToList();

                                var mids = new List<(Reference, double)>();
                                foreach (var (fi, h) in tubes)
                                {
                                    Reference r = fi.GetReferences(FamilyInstanceReferenceType.CenterFrontBack).FirstOrDefault()
                                               ?? fi.GetReferences(FamilyInstanceReferenceType.CenterLeftRight).FirstOrDefault();
                                    if (r != null) mids.Add((r, h));
                                }

                                ReferenceArray refsH = AutoDimReferenceResolver.BuildDedupedRefArray(b.LeftRef, b.MinH, mids, b.RightRef, b.MaxH);
                                if (refsH.Size >= 3)
                                {
                                    double vPos = b.MinV - curBotOffMm * MmToFeet;
                                    XYZ p1 = MakePt(b.MinH - 1.0, vPos);
                                    XYZ p2 = MakePt(b.MaxH + 1.0, vPos);
                                    if (p1.DistanceTo(p2) > 0.05)
                                    {
                                        if (SafeCreateDim(Line.CreateBound(p1, p2), refsH, selDimType) != null)
                                            curBotOffMm += layerSpMm;
                                    }
                                }

                                if (tubes.Count > 0)
                                {
                                    FamilyInstance first = tubes[0].fi;
                                    TubeGeomInfo gInfo = AutoDimReferenceResolver.GetGroutTubeInfo(first, activeView, b.MinV, b.MaxV);
                                    Reference topTube = gInfo.EdgeRef
                                                     ?? AutoDimReferenceResolver.GetHorizontalReference(first, activeView, preferTop: true)
                                                     ?? first.GetReferences(FamilyInstanceReferenceType.Top).FirstOrDefault();
                                    if (topTube != null)
                                    {
                                        var refsV = new ReferenceArray();
                                        refsV.Append(b.BottomRef);
                                        refsV.Append(topTube);
                                        double hPos = b.MinH - (leftOffMm + 1 * layerSpMm) * MmToFeet;
                                        XYZ p1 = MakePt(hPos, b.MinV - 1.0);
                                        XYZ p2 = MakePt(hPos, b.MaxV + 1.0);
                                        if (p1.DistanceTo(p2) > 0.05)
                                            TryCreateRawDim(Line.CreateBound(p1, p2), refsV, selDimType);
                                    }
                                }
                                break;
                            }

                            case AutoDimFamilyCategory.BracingFerrule:
                            {
                                var fers = instances
                                    .Select(fi => (fi, pt: (fi.Location as LocationPoint)?.Point))
                                    .Where(x => x.pt != null)
                                    .Select(x => (x.fi, h: x.pt.DotProduct(vr), v: x.pt.DotProduct(vu)))
                                    .OrderBy(x => x.h)
                                    .ToList();

                                if (fers.Count > 0)
                                {
                                    double avgV = fers.Average(x => x.v);
                                    var mids = new List<(Reference, double)>();
                                    foreach (var (fi, h, _) in fers)
                                    {
                                        Reference r = fi.GetReferences(FamilyInstanceReferenceType.CenterFrontBack).FirstOrDefault()
                                                   ?? fi.GetReferences(FamilyInstanceReferenceType.CenterLeftRight).FirstOrDefault();
                                        if (r != null) mids.Add((r, h));
                                    }
                                    ReferenceArray refsH = AutoDimReferenceResolver.BuildDedupedRefArray(b.LeftRef, b.MinH, mids, b.RightRef, b.MaxH);
                                    if (refsH.Size >= 3)
                                    {
                                        double dimV = avgV - 350.0 * MmToFeet;
                                        XYZ p1 = MakePt(b.MinH - 1.0, dimV);
                                        XYZ p2 = MakePt(b.MaxH + 1.0, dimV);
                                        if (p1.DistanceTo(p2) > 0.05)
                                            TryCreateRawDim(Line.CreateBound(p1, p2), refsH, selDimType);
                                    }

                                    FamilyInstance first = fers[0].fi;
                                    Reference feRef = first.GetReferences(FamilyInstanceReferenceType.CenterLeftRight).FirstOrDefault()
                                                   ?? first.GetReferences(FamilyInstanceReferenceType.CenterFrontBack).FirstOrDefault();
                                    if (feRef != null)
                                    {
                                        var refsV = new ReferenceArray();
                                        refsV.Append(b.BottomRef);
                                        refsV.Append(feRef);
                                        double hPos = b.MinH - (leftOffMm + bracingLayer * layerSpMm) * MmToFeet;
                                        XYZ p1 = MakePt(hPos, b.MinV - 1.0);
                                        XYZ p2 = MakePt(hPos, avgV + 1.0);
                                        if (p1.DistanceTo(p2) > 0.05)
                                            TryCreateRawDim(Line.CreateBound(p1, p2), refsV, selDimType);
                                    }
                                }
                                break;
                            }

                            case AutoDimFamilyCategory.StandardFerrule:
                            {
                                var fers = instances
                                    .Select(fi => (fi, pt: (fi.Location as LocationPoint)?.Point))
                                    .Where(x => x.pt != null)
                                    .Select(x => (x.fi, h: x.pt.DotProduct(vr), v: x.pt.DotProduct(vu)))
                                    .OrderBy(x => x.v)
                                    .ToList();

                                if (fers.Count > 0)
                                {
                                    // Group ferrules into horizontal elevation rows (150 mm band tolerance)
                                    double bandTolFt = 150.0 * MmToFeet;
                                    var rows = new List<List<(FamilyInstance fi, double h, double v)>>();
                                    foreach (var item in fers)
                                    {
                                        if (rows.Count == 0 || Math.Abs(item.v - rows[rows.Count - 1][0].v) > bandTolFt)
                                            rows.Add(new List<(FamilyInstance, double, double)> { item });
                                        else
                                            rows[rows.Count - 1].Add(item);
                                    }

                                    double dimOffFt = rows.Count > 1 ? 300.0 * MmToFeet : 600.0 * MmToFeet;
                                    const double recessPadFt = 10.0 * MmToFeet;
                                    const double stepVTolFt = 3.0 * MmToFeet; // 3 mm: distinct elevation sub-groups inside same recess
                                    int outIdx = 0;

                                    foreach (var row in rows)
                                    {
                                        var sortedRow = row.OrderBy(x => x.h).ToList();
                                        double avgV = sortedRow.Average(x => x.v);
                                        double dimV = avgV + dimOffFt;
                                        var mids = new List<(Reference, double)>();
                                        foreach (var (fi, h, _) in sortedRow)
                                        {
                                            Reference r = AutoDimReferenceResolver.GetVerticalReference(fi, activeView)
                                                       ?? fi.GetReferences(FamilyInstanceReferenceType.CenterLeftRight).FirstOrDefault()
                                                       ?? fi.GetReferences(FamilyInstanceReferenceType.CenterFrontBack).FirstOrDefault();
                                            if (r != null) mids.Add((r, h));
                                        }
                                        ReferenceArray refsH = AutoDimReferenceResolver.BuildDedupedRefArray(b.LeftRef, b.MinH, mids, b.RightRef, b.MaxH);
                                        XYZ p1 = MakePt(b.MinH - 1.0, dimV);
                                        XYZ p2 = MakePt(b.MaxH + 1.0, dimV);
                                        if (refsH.Size >= 3 && p1.DistanceTo(p2) > 0.05)
                                            TryCreateRawDim(Line.CreateBound(p1, p2), refsH, selDimType);

                                        // Cluster ferrules in this row into distinct elevation sub-groups (> 3 mm apart)
                                        var vSubGroups = new List<List<(FamilyInstance fi, double h, double v)>>();
                                        foreach (var item in sortedRow.OrderBy(x => x.v))
                                        {
                                            if (vSubGroups.Count == 0 || Math.Abs(item.v - vSubGroups[vSubGroups.Count - 1][0].v) > stepVTolFt)
                                                vSubGroups.Add(new List<(FamilyInstance, double, double)> { item });
                                            else
                                                vSubGroups[vSubGroups.Count - 1].Add(item);
                                        }
                                        vSubGroups = vSubGroups.OrderBy(g => g.Average(x => x.h)).ToList();

                                        // Vertical positioning rule:
                                        // - Inside a Wall Recess -> dim EVERY distinct elevation sub-group [Recess Bottom -> Ferrule -> Recess Top].
                                        //   * 1 elevation  -> Left side at ferruleInRecessLayer (e.g. L1P010 [95, 95])
                                        //   * 2+ elevations -> Left sub-group on Left inner edge (e.g. [65, 95]), Right sub-group on Right inner edge (e.g. [80, 80])
                                        // - Outside any Recess -> dim to NEAREST panel edge (Wall Top or Wall Bottom) on Right side.
                                        WallRecessRefs hostRec = hasRecessesGlobal
                                            ? wallRecesses.FirstOrDefault(r => avgV >= r.MinV - recessPadFt && avgV <= r.MaxV + recessPadFt)
                                            : null;

                                        if (hostRec != null && hostRec.BottomRef != null && hostRec.TopRef != null)
                                        {
                                            if (vSubGroups.Count == 1)
                                            {
                                                var repItem = vSubGroups[0].OrderBy(x => x.h).First();
                                                double hPosRecFer = b.MinH - (leftOffMm + ferruleInRecessLayer * layerSpMm) * MmToFeet;
                                                XYZ p1V = MakePt(hPosRecFer, hostRec.MinV - 0.5);
                                                XYZ p2V = MakePt(hPosRecFer, hostRec.MaxV + 0.5);
                                                if (p1V.DistanceTo(p2V) > 0.05)
                                                    TryCreateVerticalFerruleDim(Line.CreateBound(p1V, p2V), hostRec.BottomRef, repItem.fi, hostRec.TopRef, selDimType);
                                            }
                                            else
                                            {
                                                int leftSubIdx = 0;
                                                int rightSubIdx = 0;
                                                for (int sgIdx = 0; sgIdx < vSubGroups.Count; sgIdx++)
                                                {
                                                    var sg = vSubGroups[sgIdx].OrderBy(x => x.h).ToList();
                                                    double sgAvgU = sg.Average(x => x.h);
                                                    bool placeRight = vSubGroups.Count == 2 ? (sgIdx == 1) : (sgAvgU >= wallMidUGlobal);

                                                    if (!placeRight)
                                                    {
                                                        var repItem = sg[0]; // leftmost ferrule of left sub-group
                                                        double hPosL = !hasLeftPlatesGlobal
                                                            ? b.MinH - (280.0 + leftSubIdx * layerSpMm) * MmToFeet
                                                            : b.MinH - (leftOffMm + (ferruleInRecessLayer + leftSubIdx) * layerSpMm) * MmToFeet;
                                                        XYZ p1V = MakePt(hPosL, hostRec.MinV - 0.5);
                                                        XYZ p2V = MakePt(hPosL, hostRec.MaxV + 0.5);
                                                        if (p1V.DistanceTo(p2V) > 0.05)
                                                            TryCreateVerticalFerruleDim(Line.CreateBound(p1V, p2V), hostRec.BottomRef, repItem.fi, hostRec.TopRef, selDimType);
                                                        leftSubIdx++;
                                                    }
                                                    else
                                                    {
                                                        var repItem = sg[sg.Count - 1]; // rightmost ferrule of right sub-group
                                                        double rightInnerOffMm = Math.Max(260.0, leftOffMm - layerSpMm);
                                                        double hPosR = b.MaxH + (rightInnerOffMm + rightSubIdx * layerSpMm) * MmToFeet;
                                                        XYZ p1V = MakePt(hPosR, hostRec.MinV - 0.5);
                                                        XYZ p2V = MakePt(hPosR, hostRec.MaxV + 0.5);
                                                        if (p1V.DistanceTo(p2V) > 0.05)
                                                            TryCreateVerticalFerruleDim(Line.CreateBound(p1V, p2V), hostRec.BottomRef, repItem.fi, hostRec.TopRef, selDimType);
                                                        rightSubIdx++;
                                                    }
                                                }
                                            }
                                        }
                                        else
                                        {
                                            foreach (var sg in vSubGroups)
                                            {
                                                var repItem = sg.OrderByDescending(x => x.h).First();
                                                double repV = repItem.v;
                                                double distTop = Math.Abs(b.MaxV - repV);
                                                double distBot = Math.Abs(repV - b.MinV);
                                                bool nearTop = distTop <= distBot;
                                                double hPosOut = b.MaxH + (leftOffMm + (rightOutsideFerruleLayer + outIdx) * layerSpMm) * MmToFeet;
                                                XYZ p1V = MakePt(hPosOut, nearTop ? repV - 0.5 : b.MinV - 0.5);
                                                XYZ p2V = MakePt(hPosOut, nearTop ? b.MaxV + 0.5 : repV + 0.5);
                                                if (p1V.DistanceTo(p2V) > 0.05)
                                                {
                                                    if (nearTop)
                                                        TryCreateVerticalFerruleDim(Line.CreateBound(p1V, p2V), null, repItem.fi, b.TopRef, selDimType);
                                                    else
                                                        TryCreateVerticalFerruleDim(Line.CreateBound(p1V, p2V), b.BottomRef, repItem.fi, null, selDimType);
                                                }
                                                outIdx++;
                                            }
                                        }
                                    }
                                }
                                break;
                            }

                            case AutoDimFamilyCategory.Lifter:
                            {
                                var topL = new List<(FamilyInstance fi, double h)>();
                                var sideL = new List<(FamilyInstance fi, double h, double v)>();
                                foreach (FamilyInstance fi in instances)
                                {
                                    XYZ pt = (fi.Location as LocationPoint)?.Point;
                                    if (pt == null) continue;
                                    double hVal = pt.DotProduct(vr);
                                    double vVal = pt.DotProduct(vu);
                                    if ((b.MaxV - vVal) < 550.0 * MmToFeet) topL.Add((fi, hVal));
                                    else sideL.Add((fi, hVal, vVal));
                                }

                                if (topL.Count > 0)
                                {
                                    var mids = new List<(Reference, double)>();
                                    foreach (var (fi, h) in topL.OrderBy(x => x.h))
                                    {
                                        Reference r = fi.GetReferences(FamilyInstanceReferenceType.CenterFrontBack).FirstOrDefault()
                                                   ?? fi.GetReferences(FamilyInstanceReferenceType.CenterLeftRight).FirstOrDefault();
                                        if (r != null) mids.Add((r, h));
                                    }
                                    ReferenceArray refs = AutoDimReferenceResolver.BuildDedupedRefArray(b.LeftRef, b.MinH, mids, b.RightRef, b.MaxH);
                                    if (refs.Size >= 3)
                                    {
                                        double vPos = b.MaxV + (topOffMm + (1 + topLayerShift) * layerSpMm) * MmToFeet;
                                        XYZ p1 = MakePt(b.MinH - 1.0, vPos);
                                        XYZ p2 = MakePt(b.MaxH + 1.0, vPos);
                                        if (p1.DistanceTo(p2) > 0.05)
                                            SafeCreateDim(Line.CreateBound(p1, p2), refs, selDimType);
                                    }
                                }

                                if (sideL.Count > 0)
                                {
                                    double wallMidU = 0.5 * (b.MinH + b.MaxH);
                                    var leftSl = sideL.Where(x => x.h < wallMidU).OrderBy(x => x.v).ToList();
                                    var rightSl = sideL.Where(x => x.h >= wallMidU).OrderBy(x => x.v).ToList();

                                    if (leftSl.Count > 0)
                                    {
                                        var mids = leftSl
                                            .Select(x => (r: AutoDimReferenceResolver.GetSideLifterReference(x.fi, activeView), x.v))
                                            .Where(x => x.r != null);
                                        ReferenceArray refs = AutoDimReferenceResolver.BuildDedupedRefArray(b.BottomRef, b.MinV, mids, b.TopRef, b.MaxV);
                                        if (refs.Size >= 3)
                                        {
                                            double hPos = b.MinH - (leftOffMm + leftSideLifterLayer * layerSpMm) * MmToFeet;
                                            XYZ p1 = MakePt(hPos, b.MinV - 1.0);
                                            XYZ p2 = MakePt(hPos, b.MaxV + 1.0);
                                            if (p1.DistanceTo(p2) > 0.05)
                                                TryCreateRawDim(Line.CreateBound(p1, p2), refs, selDimType);
                                        }
                                    }

                                    if (rightSl.Count > 0)
                                    {
                                        var mids = rightSl
                                            .Select(x => (r: AutoDimReferenceResolver.GetSideLifterReference(x.fi, activeView), x.v))
                                            .Where(x => x.r != null);
                                        ReferenceArray refs = AutoDimReferenceResolver.BuildDedupedRefArray(b.BottomRef, b.MinV, mids, b.TopRef, b.MaxV);
                                        if (refs.Size >= 3)
                                        {
                                            double hPos = b.MaxH + (leftOffMm + 1 * layerSpMm) * MmToFeet;
                                            XYZ p1 = MakePt(hPos, b.MinV - 1.0);
                                            XYZ p2 = MakePt(hPos, b.MaxV + 1.0);
                                            if (p1.DistanceTo(p2) > 0.05)
                                                TryCreateRawDim(Line.CreateBound(p1, p2), refs, selDimType);
                                        }
                                    }
                                }
                                break;
                            }

                            case AutoDimFamilyCategory.CastInPlate:
                            {
                                var plates = instances
                                    .Select(fi => (fi, info: AutoDimReferenceResolver.GetPlateBoundaryRefs(fi, activeView)))
                                    .Where(x => x.info != null)
                                    .ToList();

                                if (plates.Count > 0)
                                {
                                    double wallMidU = 0.5 * (b.MinH + b.MaxH);
                                    var leftPlates = plates.Where(x => x.info.UMid < wallMidU).OrderByDescending(x => x.info.VMid).ToList();
                                    var rightPlates = plates.Where(x => x.info.UMid >= wallMidU).OrderByDescending(x => x.info.VMid).ToList();

                                    if (leftPlates.Count > 0)
                                    {
                                        var refsV = new ReferenceArray();
                                        refsV.Append(b.TopRef);
                                        bool anyPlate = false;
                                        double lastV = b.MaxV;
                                        foreach (var (_, pi) in leftPlates)
                                        {
                                            if (pi.TopRef != null && pi.BotRef != null && Math.Abs(pi.VMax - lastV) > 0.005)
                                            {
                                                refsV.Append(pi.TopRef);
                                                refsV.Append(pi.BotRef);
                                                lastV = pi.VMin;
                                                anyPlate = true;
                                            }
                                        }
                                        refsV.Append(b.BottomRef);
                                        if (anyPlate && refsV.Size >= 3)
                                        {
                                            double hPos = b.MinH - leftOffMm * MmToFeet;
                                            XYZ p1 = MakePt(hPos, b.MinV - 1.0);
                                            XYZ p2 = MakePt(hPos, b.MaxV + 1.0);
                                            if (p1.DistanceTo(p2) > 0.05)
                                                TryCreateRawDim(Line.CreateBound(p1, p2), refsV, selDimType);
                                        }

                                        PlateBoundaryInfo topL = leftPlates[0].info;
                                        if (topL.LeftRef != null && topL.RightRef != null)
                                        {
                                            var refsH = new ReferenceArray();
                                            refsH.Append(b.LeftRef);
                                            refsH.Append(topL.LeftRef);
                                            refsH.Append(topL.RightRef);
                                            XYZ p1 = MakePt(b.MinH - 1.0, topL.VMid);
                                            XYZ p2 = MakePt(b.MaxH + 1.0, topL.VMid);
                                            if (p1.DistanceTo(p2) > 0.05)
                                                TryCreateRawDim(Line.CreateBound(p1, p2), refsH, selDimType);
                                        }
                                    }

                                    if (rightPlates.Count > 0)
                                    {
                                        var refsV = new ReferenceArray();
                                        refsV.Append(b.TopRef);
                                        bool anyPlate = false;
                                        double lastV = b.MaxV;
                                        foreach (var (_, pi) in rightPlates)
                                        {
                                            if (pi.TopRef != null && pi.BotRef != null && Math.Abs(pi.VMax - lastV) > 0.005)
                                            {
                                                refsV.Append(pi.TopRef);
                                                refsV.Append(pi.BotRef);
                                                lastV = pi.VMin;
                                                anyPlate = true;
                                            }
                                        }
                                        refsV.Append(b.BottomRef);
                                        if (anyPlate && refsV.Size >= 3)
                                        {
                                            double hPos = b.MaxH + leftOffMm * MmToFeet;
                                            XYZ p1 = MakePt(hPos, b.MinV - 1.0);
                                            XYZ p2 = MakePt(hPos, b.MaxV + 1.0);
                                            if (p1.DistanceTo(p2) > 0.05)
                                                TryCreateRawDim(Line.CreateBound(p1, p2), refsV, selDimType);
                                        }

                                        PlateBoundaryInfo topR = rightPlates[0].info;
                                        if (topR.LeftRef != null && topR.RightRef != null)
                                        {
                                            var refsH = new ReferenceArray();
                                            refsH.Append(topR.LeftRef);
                                            refsH.Append(topR.RightRef);
                                            refsH.Append(b.RightRef);
                                            XYZ p1 = MakePt(b.MinH - 1.0, topR.VMid);
                                            XYZ p2 = MakePt(b.MaxH + 1.0, topR.VMid);
                                            if (p1.DistanceTo(p2) > 0.05)
                                                TryCreateRawDim(Line.CreateBound(p1, p2), refsH, selDimType);
                                        }
                                    }
                                }
                                break;
                            }

                            default:
                            {
                                var gens = instances
                                    .Select(fi => (fi, pt: (fi.Location as LocationPoint)?.Point))
                                    .Where(x => x.pt != null)
                                    .Select(x => (x.fi, h: x.pt.DotProduct(vr)))
                                    .OrderBy(x => x.h)
                                    .ToList();
                                var mids = new List<(Reference, double)>();
                                foreach (var (fi, h) in gens)
                                {
                                    Reference r = fi.GetReferences(FamilyInstanceReferenceType.CenterFrontBack).FirstOrDefault()
                                               ?? fi.GetReferences(FamilyInstanceReferenceType.CenterLeftRight).FirstOrDefault();
                                    if (r != null) mids.Add((r, h));
                                }
                                ReferenceArray refsH = AutoDimReferenceResolver.BuildDedupedRefArray(b.LeftRef, b.MinH, mids, b.RightRef, b.MaxH);
                                if (refsH.Size >= 3)
                                {
                                    double vPos = b.MaxV + curGenTopOffMm * MmToFeet;
                                    XYZ p1 = MakePt(b.MinH - 1.0, vPos);
                                    XYZ p2 = MakePt(b.MaxH + 1.0, vPos);
                                    if (p1.DistanceTo(p2) > 0.05 && SafeCreateDim(Line.CreateBound(p1, p2), refsH, selDimType) != null)
                                        curGenTopOffMm += layerSpMm;
                                }
                                break;
                            }
                        }
                    }

                    // Overall Width & Height
                    if (cfg.IncludeOverall)
                    {
                        var refsOw = new ReferenceArray();
                        refsOw.Append(b.LeftRef);
                        refsOw.Append(b.RightRef);
                        double vPos = b.MaxV + (topOffMm + (2 + topLayerShift) * layerSpMm) * MmToFeet;
                        XYZ p1W = MakePt(b.MinH - 1.0, vPos);
                        XYZ p2W = MakePt(b.MaxH + 1.0, vPos);
                        if (p1W.DistanceTo(p2W) > 0.05)
                            TryCreateRawDim(Line.CreateBound(p1W, p2W), refsOw, overallDimType);

                        var refsOh = new ReferenceArray();
                        refsOh.Append(b.BottomRef);
                        refsOh.Append(b.TopRef);
                        double hPos = b.MinH - (leftOffMm + overallLeftLayer * layerSpMm) * MmToFeet;
                        XYZ p1H = MakePt(hPos, b.MinV - 1.0);
                        XYZ p2H = MakePt(hPos, b.MaxV + 1.0);
                        if (p1H.DistanceTo(p2H) > 0.05)
                            TryCreateRawDim(Line.CreateBound(p1H, p2H), refsOh, overallDimType);
                    }

                    // Spot Elevations (Overall Layer + 2 Left)
                    if (cfg.SpotElevTop || cfg.SpotElevBottom)
                    {
                        double spotOffFt = (leftOffMm + (overallLeftLayer + 2.0) * layerSpMm) * MmToFeet;
                        double leaderExtFt = 0.5 * layerSpMm * MmToFeet;
                        double bendH = b.MinH - spotOffFt;
                        double endH = bendH - leaderExtFt;

                        if (cfg.SpotElevTop && spotTypeTop != null)
                        {
                            try
                            {
                                XYZ pt = MakePt(b.MinH, b.MaxV);
                                XYZ bend = MakePt(bendH, b.MaxV);
                                XYZ end = MakePt(endH, b.MaxV);
                                SpotDimension s1 = doc.Create.NewSpotElevation(activeView, b.TopRef, pt, bend, end, pt, true);
                                if (s1 != null)
                                {
                                    s1.ChangeTypeId(spotTypeTop.Id);
                                    res.CreatedElementIds.Add(s1.Id.Value);
                                }
                            }
                            catch { }
                        }

                        if (cfg.SpotElevBottom && spotTypeBot != null)
                        {
                            try
                            {
                                XYZ pt = MakePt(b.MinH, b.MinV);
                                XYZ bend = MakePt(bendH, b.MinV);
                                XYZ end = MakePt(endH, b.MinV);
                                SpotDimension s2 = doc.Create.NewSpotElevation(activeView, b.BottomRef, pt, bend, end, pt, true);
                                if (s2 != null)
                                {
                                    s2.ChangeTypeId(spotTypeBot.Id);
                                    res.CreatedElementIds.Add(s2.Id.Value);
                                }
                            }
                            catch { }
                        }
                    }

                    // Diagonal Dimension (BL -> TR): Tier 1 native 3D corner vertex (Lesson 24), Tier 2 invisible DetailCurves
                    if (cfg.IncludeDiagonal)
                    {
                        try
                        {
                            XYZ ptBl = MakePt(b.MinH, b.MinV);
                            XYZ ptTr = MakePt(b.MaxH, b.MaxV);
                            if (ptBl.DistanceTo(ptTr) > 0.05)
                            {
                                Line lineDiag = Line.CreateBound(ptBl, ptTr);
                                DimensionType diagType = selDimType ?? overallDimType;
                                Dimension dDiag = null;

                                Reference refBl = AutoDimReferenceResolver.ResolveWallCornerEndpointRef(targetWall, activeView, b.MinH, b.MinV);
                                Reference refTr = AutoDimReferenceResolver.ResolveWallCornerEndpointRef(targetWall, activeView, b.MaxH, b.MaxV);
                                if (refBl != null && refTr != null)
                                {
                                    var refsDiag = new ReferenceArray();
                                    refsDiag.Append(refBl);
                                    refsDiag.Append(refTr);
                                    dDiag = TryCreateRawDim(lineDiag, refsDiag, diagType);
                                }

                                if (dDiag == null)
                                {
                                    XYZ safeOff = vr.Multiply(0.02);
                                    DetailCurve dt1 = doc.Create.NewDetailCurve(activeView, Line.CreateBound(ptBl, ptBl + safeOff));
                                    DetailCurve dt2 = doc.Create.NewDetailCurve(activeView, Line.CreateBound(ptTr, ptTr - safeOff));
                                    try
                                    {
                                        Category linesCat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                                        if (linesCat != null)
                                        {
                                            foreach (Category sub in linesCat.SubCategories)
                                            {
                                                if (sub.Name == "<Invisible lines>" || sub.Name == "<Đường nét ẩn>")
                                                {
                                                    GraphicsStyle gs = sub.GetGraphicsStyle(GraphicsStyleType.Projection);
                                                    if (gs != null) { dt1.LineStyle = gs; dt2.LineStyle = gs; }
                                                    break;
                                                }
                                            }
                                        }
                                    }
                                    catch { }

                                    var refsDiag = new ReferenceArray();
                                    refsDiag.Append(dt1.GeometryCurve.GetEndPointReference(0));
                                    refsDiag.Append(dt2.GeometryCurve.GetEndPointReference(0));
                                    res.CreatedElementIds.Add(dt1.Id.Value);
                                    res.CreatedElementIds.Add(dt2.Id.Value);
                                    TryCreateRawDim(lineDiag, refsDiag, diagType);
                                }
                            }
                        }
                        catch { }
                    }

                    doc.Regenerate();
                    if (subTx != null) subTx.Commit();
                    else ownTx?.Commit();
                }
                catch (Exception ex)
                {
                    if (subTx != null && subTx.GetStatus() == TransactionStatus.Started)
                        subTx.RollBack();
                    if (ownTx != null && ownTx.GetStatus() == TransactionStatus.Started)
                        ownTx.RollBack();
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
            res.Message = res.CreatedElementIds.Count > 0
                ? $"SUCCESS: Created {res.CreatedElementIds.Count} dimension/spot elements in '{activeView.Name}'."
                : "No dimensions created. Check active view or selected families.";
            return res;
        }

        public static int DeleteElements(UIDocument uidoc, IEnumerable<long> elementIds)
        {
            if (uidoc?.Document == null || elementIds == null) return 0;
            Document doc = uidoc.Document;
            var ids = elementIds
                .Select(v => new ElementId(v))
                .Where(id => doc.GetElement(id) != null)
                .ToList();
            if (ids.Count == 0) return 0;

            using (var t = new Transaction(doc, "Undo Auto Dim Pro"))
            {
                t.Start();
                doc.Delete(ids);
                doc.Regenerate();
                t.Commit();
            }
            try { uidoc.RefreshActiveView(); } catch { }
            return ids.Count;
        }
    }
}
