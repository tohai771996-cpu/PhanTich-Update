using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.CopyComponents;
using HT.PrecastModel.Revit.AssemblyManager;

namespace HT.PrecastModel.Revit.CopyComponents
{
    /// <summary>
    /// 4-Tier Hybrid 3D Component Placement Engine (CylindricalFace -> PlanarFace -> EphemeralRefPlane -> CopyTransform)
    /// powered by the shared CopyCoordinateMath.BuildPlannedPlacements engine.
    /// Supports per-target Flip180 / MirrorLeftRight, Proportional, FaceFilter (NF/FF), Auto Re-Array,
    /// Curved-wall Lesson #27 rotation fix, 2-point LocationCurve components, and 1-click Batch Undo.
    /// </summary>
    public static class CopyComponentsExecutionService
    {
        private const double CurvedRebateMaxDistFt = 25.0 / CopyCoordinateMath.FeetToMm; // 25 mm tolerance for rebate faces

        private static readonly HashSet<long> SkipParamBuiltInIds = new HashSet<long>
        {
            (long)BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM,
            (long)BuiltInParameter.INSTANCE_ELEVATION_PARAM,
            (long)BuiltInParameter.FAMILY_LEVEL_PARAM,
            (long)BuiltInParameter.INSTANCE_SCHEDULE_ONLY_LEVEL_PARAM,
            (long)BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM,
            (long)BuiltInParameter.ELEM_FAMILY_PARAM,
            (long)BuiltInParameter.ELEM_TYPE_PARAM
        };

        private static View GetSafeViewForRefPlane(Document doc)
        {
            View av = doc.ActiveView;
            if (av != null && !av.IsTemplate && (av is ViewPlan || av is View3D || av is ViewSection))
                return av;

            foreach (ViewPlan vp in new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>())
            {
                if (!vp.IsTemplate) return vp;
            }
            foreach (View3D v3 in new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>())
            {
                if (!v3.IsTemplate) return v3;
            }
            return av;
        }

        private static Level GetSafeLevelForHost(Document doc, Element host)
        {
            if (host != null && host.LevelId != null && host.LevelId != ElementId.InvalidElementId)
            {
                if (doc.GetElement(host.LevelId) is Level lvl)
                    return lvl;
            }
            return new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .FirstOrDefault();
        }

        private static int CopyInstanceParameters(FamilyInstance srcEl, FamilyInstance dstEl)
        {
            int copiedCount = 0;
            foreach (Parameter pSrc in srcEl.Parameters)
            {
                try
                {
                    if (pSrc == null || pSrc.IsReadOnly || !pSrc.HasValue || pSrc.Definition == null)
                        continue;
                    if (SkipParamBuiltInIds.Contains(pSrc.Id.Value))
                        continue;

                    Parameter pDst = dstEl.LookupParameter(pSrc.Definition.Name);
                    if (pDst == null || pDst.IsReadOnly) continue;

                    switch (pSrc.StorageType)
                    {
                        case StorageType.Double:
                            pDst.Set(pSrc.AsDouble());
                            copiedCount++;
                            break;
                        case StorageType.Integer:
                            pDst.Set(pSrc.AsInteger());
                            copiedCount++;
                            break;
                        case StorageType.String:
                            string valS = pSrc.AsString();
                            if (valS != null)
                            {
                                pDst.Set(valS);
                                copiedCount++;
                            }
                            break;
                        case StorageType.ElementId:
                            pDst.Set(pSrc.AsElementId());
                            copiedCount++;
                            break;
                    }
                }
                catch { }
            }
            return copiedCount;
        }

        private static XYZ GetElementAnchorPoint(FamilyInstance fi)
        {
            if (fi == null || !fi.IsValidObject) return null;
            if (fi.Location is LocationPoint lp) return lp.Point;
            if (fi.Location is LocationCurve lc && lc.Curve != null)
                return (lc.Curve.GetEndPoint(0) + lc.Curve.GetEndPoint(1)) * 0.5;
            return null;
        }

        private static (FamilyInstance NewElement, string MethodUsed) PlaceCurveComponent3D(
            Document doc,
            FamilyInstance elSrc,
            PlannedPlacementItem planned,
            RevitHostFrame fDst,
            bool copyParams)
        {
            XYZ p0 = CopyComponentsFrameService.ToXyz(planned.TargetStartPoint);
            XYZ p1 = CopyComponentsFrameService.ToXyz(planned.TargetEndPoint);
            XYZ nDTarget = CopyComponentsFrameService.ToXyz(planned.TargetNormal);

            if (p0.DistanceTo(p1) <= 0.005)
                return (null, "DegenerateCurve");

            FamilySymbol sym = elSrc.Symbol;
            if (!sym.IsActive)
                sym.Activate();

            FamilyInstance newEl = null;
            double faceDist = 0.0;
            string methodUsed = string.Empty;

            // Tier 1/2: PlanarFace line placement
            if (fDst.PlanarFaces != null && fDst.PlanarFaces.Count > 0)
            {
                List<PlanarFace> cands = fDst.PlanarFaces
                    .Where(f => f.FaceNormal.DotProduct(nDTarget) > 0.98)
                    .ToList();
                if (cands.Count > 0)
                {
                    XYZ mid = (p0 + p1) * 0.5;
                    PlanarFace bestFace = cands.OrderBy(f => Math.Abs((mid - f.Origin).DotProduct(f.FaceNormal))).First();
                    XYZ nF = bestFace.FaceNormal;
                    double fd0 = (p0 - bestFace.Origin).DotProduct(nF);
                    double fd1 = (p1 - bestFace.Origin).DotProduct(nF);
                    if (Math.Abs(fd0 - fd1) <= 0.02)
                    {
                        XYZ q0 = p0 - nF * fd0;
                        XYZ q1 = p1 - nF * fd1;
                        if (q0.DistanceTo(q1) > 0.005)
                        {
                            try
                            {
                                Line projLine = Line.CreateBound(q0, q1);
                                newEl = doc.Create.NewFamilyInstance(bestFace.Reference, projLine, sym);
                                faceDist = 0.5 * (fd0 + fd1);
                                methodUsed = "CurvePlanarFace";
                            }
                            catch
                            {
                                newEl = null;
                            }
                        }
                    }
                }
            }

            // Tier 3: Level-based line placement
            if (newEl == null)
            {
                try
                {
                    Level lvl = GetSafeLevelForHost(doc, fDst.Host);
                    Line line = Line.CreateBound(p0, p1);
                    if (lvl != null)
                    {
                        newEl = doc.Create.NewFamilyInstance(line, sym, lvl, StructuralType.NonStructural);
                        methodUsed = "CurveLevelHosted";
                    }
                }
                catch
                {
                    newEl = null;
                }
            }

            // Tier 4 Fallback: CopyElements + Move
            if (newEl == null)
            {
                ICollection<ElementId> copiedIds = ElementTransformUtils.CopyElements(
                    doc, new List<ElementId> { elSrc.Id }, XYZ.Zero);
                ElementId newId = copiedIds.First();
                newEl = doc.GetElement(newId) as FamilyInstance;
                XYZ curMid = GetElementAnchorPoint(newEl);
                XYZ dstMid = (p0 + p1) * 0.5;
                if (curMid != null)
                    ElementTransformUtils.MoveElement(doc, newId, dstMid - curMid);
                methodUsed = "CurveCopyTransform";
            }

            if (newEl != null)
            {
                if (copyParams)
                    CopyInstanceParameters(elSrc, newEl);

                if (methodUsed == "CurvePlanarFace")
                {
                    Parameter pOff = newEl.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM);
                    if (pOff != null && !pOff.IsReadOnly)
                        pOff.Set(Math.Abs(faceDist) >= 0.001 ? faceDist : 0.0);
                }
            }

            return (newEl, methodUsed);
        }

        private static (FamilyInstance NewElement, string MethodUsed) PlacePlannedComponent3D(
            Document doc,
            FamilyInstance elSrc,
            PlannedPlacementItem planned,
            RevitHostFrame fDst,
            bool copyParams,
            View refView)
        {
            if (planned.IsCurveBased)
                return PlaceCurveComponent3D(doc, elSrc, planned, fDst, copyParams);

            XYZ ptD = CopyComponentsFrameService.ToXyz(planned.TargetPoint);
            XYZ handD = CopyComponentsFrameService.ToXyz(planned.TargetHand);
            XYZ nDTarget = CopyComponentsFrameService.ToXyz(planned.TargetNormal);

            FamilySymbol sym = elSrc.Symbol;
            if (!sym.IsActive)
                sym.Activate();

            FamilyInstance newEl = null;
            double faceDist = 0.0;
            string methodUsed = string.Empty;

            // Tier 1: CylindricalFace on curved target host (<= 25 mm for curved wall + rebates, Lesson #27 rotation fix)
            if (fDst.CylindricalFaces != null && fDst.CylindricalFaces.Count > 0)
            {
                CylindricalFace bestCf = null;
                double bestDist = 999.0;
                XYZ bestProj = null;
                XYZ bestNorm = null;

                foreach (CylindricalFace cf in fDst.CylindricalFaces)
                {
                    IntersectionResult ir = cf.Project(ptD);
                    if (ir == null) continue;
                    XYZ nCf = cf.ComputeNormal(ir.UVPoint).Normalize();
                    if (nCf.DotProduct(nDTarget) > 0.98 && ir.Distance < bestDist)
                    {
                        bestDist = ir.Distance;
                        bestCf = cf;
                        bestProj = ir.XYZPoint;
                        bestNorm = nCf;
                    }
                }

                if (bestCf != null && bestDist <= CurvedRebateMaxDistFt)
                {
                    try
                    {
                        XYZ handTan = handD - bestNorm * handD.DotProduct(bestNorm);
                        XYZ placeDir = handTan.GetLength() > 1e-4 ? handTan.Normalize() : handD;

                        newEl = doc.Create.NewFamilyInstance(bestCf.Reference, bestProj, placeDir, sym);
                        doc.Regenerate();

                        // Lesson #27: Measure actual GetTotalTransform().BasisX & signed atan2 around BasisZ
                        Transform tr = newEl.GetTotalTransform();
                        XYZ bz = tr.BasisZ.Normalize();
                        XYZ bx = tr.BasisX.Normalize();
                        XYZ targetDir = handD - bz * handD.DotProduct(bz);
                        if (targetDir.GetLength() > 1e-4)
                        {
                            targetDir = targetDir.Normalize();
                            double cosA = bx.DotProduct(targetDir);
                            double sinA = bx.CrossProduct(targetDir).DotProduct(bz);
                            double ang = Math.Atan2(sinA, cosA);
                            if (Math.Abs(ang) > 1e-4)
                            {
                                Line axis = Line.CreateUnbound(tr.Origin, bz);
                                ElementTransformUtils.RotateElement(doc, newEl.Id, axis, ang);
                                doc.Regenerate();
                            }
                        }

                        faceDist = (ptD - bestProj).DotProduct(bestNorm);
                        methodUsed = "CylFaceHosted";
                    }
                    catch
                    {
                        newEl = null;
                    }
                }
            }

            // Tier 2: PlanarFace on target host (Lesson 1: orthogonal projection onto Face)
            if (newEl == null && fDst.PlanarFaces != null && fDst.PlanarFaces.Count > 0)
            {
                List<PlanarFace> cands = fDst.PlanarFaces
                    .Where(f => f.FaceNormal.DotProduct(nDTarget) > 0.98)
                    .ToList();

                if (cands.Count > 0)
                {
                    PlanarFace bestFace = cands.OrderBy(f => Math.Abs((ptD - f.Origin).DotProduct(f.FaceNormal))).First();
                    XYZ nF = bestFace.FaceNormal;
                    double fd = (ptD - bestFace.Origin).DotProduct(nF);
                    if (!fDst.Metrics.IsCurved || Math.Abs(fd) <= CurvedRebateMaxDistFt)
                    {
                        XYZ ptProj = ptD - nF * fd;
                        XYZ handTan = handD - nF * handD.DotProduct(nF);
                        XYZ placeDir = handTan.GetLength() > 1e-4 ? handTan.Normalize() : handD;
                        try
                        {
                            newEl = doc.Create.NewFamilyInstance(bestFace.Reference, ptProj, placeDir, sym);
                            faceDist = fd;
                            methodUsed = "PlanarFaceHosted";
                        }
                        catch
                        {
                            newEl = null;
                        }
                    }
                }
            }

            // Tier 3: Universal Ephemeral ReferencePlane at exact (ptD, nDTarget, handD)
            if (newEl == null)
            {
                try
                {
                    View vRp = refView ?? GetSafeViewForRefPlane(doc);
                    XYZ up = Math.Abs(nDTarget.Z) < 0.9 ? XYZ.BasisZ : XYZ.BasisX;
                    XYZ tangent = nDTarget.CrossProduct(up).Normalize();
                    XYZ cutVec = tangent.CrossProduct(nDTarget).Normalize();
                    ReferencePlane rp = doc.Create.NewReferencePlane(ptD, ptD + tangent, cutVec, vRp);
                    XYZ handTan = handD - nDTarget * handD.DotProduct(nDTarget);
                    XYZ placeDir = handTan.GetLength() > 1e-4 ? handTan.Normalize() : tangent;
                    newEl = doc.Create.NewFamilyInstance(rp.GetReference(), ptD, placeDir, sym);
                    doc.Delete(rp.Id);
                    faceDist = 0.0;
                    methodUsed = "EphemeralRefPlane";
                }
                catch
                {
                    newEl = null;
                }
            }

            // Tier 4 Fallback: CopyElements + 3D Move
            if (newEl == null)
            {
                ICollection<ElementId> copiedIds = ElementTransformUtils.CopyElements(
                    doc, new List<ElementId> { elSrc.Id }, XYZ.Zero);
                ElementId newId = copiedIds.First();
                newEl = doc.GetElement(newId) as FamilyInstance;
                if (newEl?.Location is LocationPoint curLp)
                    ElementTransformUtils.MoveElement(doc, newId, ptD - curLp.Point);
                methodUsed = "CopyTransform";
            }

            if (newEl != null)
            {
                if (copyParams)
                    CopyInstanceParameters(elSrc, newEl);

                if (methodUsed == "PlanarFaceHosted" || methodUsed == "CylFaceHosted")
                {
                    Parameter pOff = newEl.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM);
                    if (pOff != null && !pOff.IsReadOnly)
                        pOff.Set(Math.Abs(faceDist) >= 0.001 ? faceDist : 0.0);
                }
            }

            return (newEl, methodUsed);
        }

        public static CopyExecutionSummary ExecuteCopyBatch(UIDocument uidoc, CopyExecutionOptions options)
        {
            Document doc = uidoc.Document;
            var summary = new CopyExecutionSummary();
            void Log(string msg) => summary.LogLines.Add(msg);

            Element srcElem = doc.GetElement(new ElementId(options.SourceItemId));
            RevitHostFrame srcFrame = CopyComponentsFrameService.GetHostAndFrame(doc, srcElem);
            if (srcFrame?.Host == null)
                throw new InvalidOperationException("Không đọc được hình học của Assembly/Tường nguồn.");

            summary.SourceName = srcFrame.Assembly != null
                ? CopyComponentsFrameService.GetAssemblyMarkOrName(doc, srcFrame.Assembly)
                : $"Wall_{srcFrame.Host.Id.Value}";

            var selectedIdSet = new HashSet<long>(options.SelectedComponentIds ?? new List<long>());
            var srcById = new Dictionary<long, FamilyInstance>();
            foreach (FamilyInstance fi in srcFrame.Components)
            {
                if (fi != null && fi.IsValidObject)
                    srcById[fi.Id.Value] = fi;
            }
            // Also include explicitly selected IDs if not already in srcFrame.Components
            foreach (long sid in selectedIdSet)
            {
                if (!srcById.ContainsKey(sid) && doc.GetElement(new ElementId(sid)) is FamilyInstance fi && fi.IsValidObject)
                    srcById[sid] = fi;
            }

            List<CopyPreviewComponent> srcPreviewComps = CopyComponentsFrameService.BuildPreviewComponents(srcFrame);

            var hostCompsMap = CopyComponentsFrameService.BuildHostToComponentsMap(doc);
            var targetEntries = new List<(long TargetItemId, RevitHostFrame Frame)>();
            foreach (var (itemId, _) in options.Targets)
            {
                Element dstEl = doc.GetElement(new ElementId(itemId));
                RevitHostFrame tf = CopyComponentsFrameService.GetHostAndFrame(doc, dstEl, hostCompsMap);
                if (tf?.Host != null)
                    targetEntries.Add((itemId, tf));
            }

            if (selectedIdSet.Count == 0 || targetEntries.Count == 0)
                return summary;

            Log("==========================================================");
            Log($"BẮT ĐẦU COPY TỪ '{summary.SourceName}' SANG {targetEntries.Count} ĐÍCH " +
                $"(Mode={options.Mode}, Face={options.FaceFilter}, AutoReArray={options.EnableAutoReArray})");

            // Record existing AssemblyTypes & target original names before mutation (Lesson 13)
            var existingAsmTypes = new Dictionary<long, string>();
            foreach (AssemblyType at in new FilteredElementCollector(doc).OfClass(typeof(AssemblyType)).Cast<AssemblyType>())
                existingAsmTypes[at.Id.Value] = AssemblyDataCollector.GetTypeName(at);

            var targetOrigNames = new Dictionary<long, string>();
            foreach (var (_, tf) in targetEntries)
            {
                if (tf.Assembly != null)
                {
                    ElementId tid = tf.Assembly.GetTypeId();
                    Element tElem = tid != null ? doc.GetElement(tid) : null;
                    string orig = AssemblyDataCollector.GetTypeName(tElem);
                    if (string.IsNullOrEmpty(orig)) orig = AssemblyDataCollector.GetTypeName(tf.Assembly);
                    targetOrigNames[tf.Assembly.Id.Value] = orig;
                }
            }

            View refView = GetSafeViewForRefPlane(doc);

            // Transaction 1: Place Components & AddMemberIds
            using (var t1 = new Transaction(doc, "HPCE - Copy Assembly & Wall Components"))
            {
                t1.Start();
                try
                {
                    foreach (var (targetItemId, tfRaw) in targetEntries)
                    {
                        TargetPlacementOverride ov = null;
                        if (options.TargetOverrides != null)
                            options.TargetOverrides.TryGetValue(targetItemId, out ov);

                        bool flip180 = ov != null ? ov.Flip180 : options.FlipTargetOrientation;
                        bool mirrorLR = ov != null && ov.MirrorLeftRight;

                        AssemblyInstance asmD = tfRaw.Assembly;
                        Element hostD = tfRaw.Host;
                        string tLabel = asmD != null
                            ? CopyComponentsFrameService.GetAssemblyMarkOrName(doc, asmD)
                            : $"Wall_{hostD.Id.Value}";
                        string shapeTag = tfRaw.Metrics.IsCurved ? "Curved Arc" : "Straight";
                        string kindTag = asmD != null ? "Assembly" : "Tường lẻ";
                        string oriTag = (flip180 ? " | FLIP 180°" : string.Empty) + (mirrorLR ? " | MIRROR" : string.Empty);

                        Log($"--- Đang xử lý Đích: {tLabel} [{kindTag}, {shapeTag}, Host ID: {hostD.Id.Value}{oriTag}] ---");

                        List<CopyPreviewComponent> existingPreview = CopyComponentsFrameService.BuildPreviewComponents(tfRaw);
                        PlannedPlacementResult plan = CopyCoordinateMath.BuildPlannedPlacements(
                            srcFrame.Metrics,
                            tfRaw.Metrics,
                            srcPreviewComps,
                            existingPreview,
                            options.Mode,
                            options.FaceFilter,
                            options.EnableAutoReArray,
                            flip180,
                            mirrorLR,
                            selectedIdSet);

                        if (plan.ReArrayDeltas.Count > 0)
                        {
                            summary.ReArrayRowsAdjusted += plan.ReArrayDeltas.Count;
                            foreach (AutoReArrayDelta d in plan.ReArrayDeltas)
                                Log($"  [Auto Re-Array] {d.Label}: {d.SourceCount} -> {d.TargetCount} cái (@{d.SpacingMm} mm)");
                        }

                        var existingComps = new List<FamilyInstance>(tfRaw.Components);
                        var createdIds = new List<ElementId>();
                        int skippedCnt = 0;
                        int overwrittenCnt = 0;

                        foreach (PlannedPlacementItem planned in plan.Items)
                        {
                            if (!srcById.TryGetValue(planned.SourceElementId, out FamilyInstance elSrc) || elSrc == null || !elSrc.IsValidObject)
                                continue;

                            XYZ ptDEst = CopyComponentsFrameService.ToXyz(planned.TargetPoint);
                            long srcSymId = elSrc.Symbol.Id.Value;

                            // Duplicate detection within 25 mm on same FamilySymbol
                            FamilyInstance dupEl = null;
                            foreach (FamilyInstance exEl in existingComps)
                            {
                                if (exEl == null || !exEl.IsValidObject) continue;
                                if (exEl.Symbol != null && exEl.Symbol.Id.Value == srcSymId)
                                {
                                    XYZ exPt = GetElementAnchorPoint(exEl);
                                    if (exPt != null && exPt.DistanceTo(ptDEst) <= CopyCoordinateMath.DupRadiusFt)
                                    {
                                        dupEl = exEl;
                                        break;
                                    }
                                }
                            }

                            if (dupEl != null)
                            {
                                if (options.OverwriteDuplicates)
                                {
                                    try
                                    {
                                        existingComps.Remove(dupEl);
                                        doc.Delete(dupEl.Id);
                                        overwrittenCnt++;
                                    }
                                    catch { }
                                }
                                else if (options.SkipDuplicates)
                                {
                                    skippedCnt++;
                                    continue;
                                }
                            }

                            try
                            {
                                var (newEl, _) = PlacePlannedComponent3D(
                                    doc, elSrc, planned, tfRaw, options.CopyParameters, refView);
                                if (newEl != null)
                                {
                                    createdIds.Add(newEl.Id);
                                    existingComps.Add(newEl);
                                    summary.CreatedElementIds.Add(newEl.Id.Value);
                                }
                            }
                            catch (Exception exPlace)
                            {
                                string errMsg = $"Lỗi đặt component ID {elSrc.Id.Value} trên {tLabel}: {exPlace.Message}";
                                summary.Errors.Add(errMsg);
                                Log("  [!] " + errMsg);
                            }
                        }

                        doc.Regenerate();

                        if (options.AddToAssembly && asmD != null && createdIds.Count > 0)
                        {
                            try
                            {
                                asmD.AddMemberIds(createdIds);
                                doc.Regenerate();
                                if (!summary.AddedMembersByAssembly.TryGetValue(asmD.Id.Value, out List<long> addedList))
                                {
                                    addedList = new List<long>();
                                    summary.AddedMembersByAssembly[asmD.Id.Value] = addedList;
                                }
                                addedList.AddRange(createdIds.Select(id => id.Value));
                            }
                            catch (Exception exAdd)
                            {
                                string errMsg = $"Lỗi AddMemberIds trên {tLabel}: {exAdd.Message}";
                                summary.Errors.Add(errMsg);
                                Log("  [!] " + errMsg);
                            }
                        }

                        summary.TargetsProcessed++;
                        summary.CreatedTotal += createdIds.Count;
                        summary.SkippedTotal += skippedCnt;
                        summary.OverwrittenTotal += overwrittenCnt;
                        summary.Details.Add(new CopyTargetDetail
                        {
                            TargetLabel = tLabel,
                            Created = createdIds.Count,
                            Skipped = skippedCnt,
                            Overwritten = overwrittenCnt
                        });
                        Log($"  -> Hoàn tất {tLabel}: Tạo mới = {createdIds.Count}, Bỏ qua trùng = {skippedCnt}, Ghi đè = {overwrittenCnt}");
                    }

                    doc.Regenerate();
                    t1.Commit();
                }
                catch
                {
                    if (t1.HasStarted() && !t1.HasEnded())
                        t1.RollBack();
                    throw;
                }
            }

            // Transaction 2 (Lesson 13): Protect AssemblyType Names Post-Commit
            if (options.AddToAssembly)
            {
                using (var t2 = new Transaction(doc, "HPCE - Restore Assembly Type Names"))
                {
                    t2.Start();
                    try
                    {
                        foreach (var (_, tf) in targetEntries)
                        {
                            AssemblyInstance asmD = tf.Assembly;
                            if (asmD == null || !asmD.IsValidObject) continue;
                            if (!targetOrigNames.TryGetValue(asmD.Id.Value, out string origName) || string.IsNullOrEmpty(origName))
                                continue;

                            ElementId newTid = asmD.GetTypeId();
                            if (newTid == null || newTid == ElementId.InvalidElementId) continue;

                            Element newTypeElem = doc.GetElement(newTid);
                            string curTypeName = AssemblyDataCollector.GetTypeName(newTypeElem);

                            if (!string.Equals(curTypeName, origName, StringComparison.Ordinal))
                            {
                                if (!existingAsmTypes.ContainsKey(newTid.Value))
                                {
                                    string renamed = AssemblyDataCollector.SetTypeNameSafe(newTypeElem, origName);
                                    if (!string.IsNullOrEmpty(renamed))
                                    {
                                        existingAsmTypes[newTid.Value] = renamed;
                                        Log($"  [Info] Khôi phục tên AssemblyType '{origName}' sau khi cập nhật cấu kiện.");
                                    }
                                }
                                else
                                {
                                    Parameter pMark = asmD.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                                    if (pMark != null && !pMark.IsReadOnly)
                                        pMark.Set(origName);
                                    Log($"  [Lesson 13] Assembly '{origName}' trùng hình học với Type '{curTypeName}' -> Đã gán Mark = '{origName}'.");
                                }
                            }
                        }

                        doc.Regenerate();
                        t2.Commit();
                    }
                    catch
                    {
                        if (t2.HasStarted() && !t2.HasEnded())
                            t2.RollBack();
                    }
                }
            }

            try { uidoc.RefreshActiveView(); }
            catch { }

            Log($"HOÀN TẤT: Tạo mới = {summary.CreatedTotal}, Bỏ qua = {summary.SkippedTotal}, Ghi đè = {summary.OverwrittenTotal}.");
            return summary;
        }

        /// <summary>
        /// 1-click Batch Undo: detaches newly added members from their target Assemblies and deletes all created elements
        /// from the most recent ExecuteCopyBatch run in a single Transaction.
        /// </summary>
        public static (int DeletedCount, int DetachedCount, string Message) UndoLastCopyBatch(
            UIDocument uidoc,
            CopyExecutionSummary lastSummary)
        {
            if (uidoc?.Document == null || lastSummary == null || !lastSummary.CanUndo)
                return (0, 0, "Không có lượt Copy nào gần đây để hoàn tác.");

            Document doc = uidoc.Document;
            int detachedCount = 0;
            int deletedCount = 0;

            using (var tx = new Transaction(doc, "HPCE - Undo Copy Assembly Components"))
            {
                tx.Start();
                try
                {
                    if (lastSummary.AddedMembersByAssembly != null)
                    {
                        foreach (var kv in lastSummary.AddedMembersByAssembly)
                        {
                            if (!(doc.GetElement(new ElementId(kv.Key)) is AssemblyInstance asm) || !asm.IsValidObject)
                                continue;

                            ICollection<ElementId> curMembers = asm.GetMemberIds();
                            var curSet = new HashSet<long>(curMembers.Select(id => id.Value));
                            var toRemove = kv.Value
                                .Where(id => curSet.Contains(id))
                                .Select(id => new ElementId(id))
                                .ToList();

                            if (toRemove.Count > 0 && toRemove.Count < curMembers.Count)
                            {
                                try
                                {
                                    asm.RemoveMemberIds(toRemove);
                                    detachedCount += toRemove.Count;
                                }
                                catch { }
                            }
                        }
                        if (detachedCount > 0)
                            doc.Regenerate();
                    }

                    var validToDelete = new List<ElementId>();
                    foreach (long eid in lastSummary.CreatedElementIds)
                    {
                        Element el = doc.GetElement(new ElementId(eid));
                        if (el != null && el.IsValidObject)
                            validToDelete.Add(el.Id);
                    }

                    if (validToDelete.Count > 0)
                    {
                        ICollection<ElementId> deleted = doc.Delete(validToDelete);
                        deletedCount = deleted != null ? deleted.Count : validToDelete.Count;
                    }

                    doc.Regenerate();
                    tx.Commit();
                }
                catch
                {
                    if (tx.HasStarted() && !tx.HasEnded())
                        tx.RollBack();
                    throw;
                }
            }

            lastSummary.IsUndone = true;
            try { uidoc.RefreshActiveView(); }
            catch { }

            string msg = $"Đã hoàn tác: xóa {deletedCount} phụ kiện mới tạo (gỡ {detachedCount} thành viên khỏi Assembly).";
            return (deletedCount, detachedCount, msg);
        }
    }
}
