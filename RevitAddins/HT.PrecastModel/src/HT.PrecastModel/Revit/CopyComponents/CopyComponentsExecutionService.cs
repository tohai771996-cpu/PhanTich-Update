using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.CopyComponents;
using HT.PrecastModel.Revit.AssemblyManager;

namespace HT.PrecastModel.Revit.CopyComponents
{
    /// <summary>
    /// 4-Tier Hybrid 3D Component Placement Engine (CylindricalFace -> PlanarFace -> EphemeralRefPlane -> CopyTransform)
    /// with 25 mm duplicate detection, instance parameter copying, AddMemberIds, and Lesson 13 AssemblyType name protection.
    /// </summary>
    public static class CopyComponentsExecutionService
    {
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

        private static (FamilyInstance NewElement, XYZ TargetPoint, string MethodUsed) PlaceSingleComponent3D(
            Document doc,
            FamilyInstance elSrc,
            RevitHostFrame fSrc,
            RevitHostFrame fDst,
            CoordinateMappingMode mode,
            bool copyParams,
            View refView)
        {
            if (!(elSrc.Location is LocationPoint lpSrc))
                return (null, null, "No LocationPoint");

            var (ptDVec, handDVec, nDTargetVec) = CopyCoordinateMath.ComputeTargetPointAndVectors(
                CopyComponentsFrameService.ToVec3(lpSrc.Point),
                CopyComponentsFrameService.ToVec3(elSrc.HandOrientation),
                CopyComponentsFrameService.ToVec3(elSrc.GetTransform().BasisZ),
                fSrc.Metrics,
                fDst.Metrics,
                mode);

            XYZ ptD = CopyComponentsFrameService.ToXyz(ptDVec);
            XYZ handD = CopyComponentsFrameService.ToXyz(handDVec);
            XYZ nDTarget = CopyComponentsFrameService.ToXyz(nDTargetVec);

            FamilySymbol sym = elSrc.Symbol;
            if (!sym.IsActive)
                sym.Activate();

            FamilyInstance newEl = null;
            double faceDist = 0.0;
            string methodUsed = string.Empty;

            // Tier 1: CylindricalFace on curved target host (<= 5 mm from surface)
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
                    if (nCf.DotProduct(nDTarget) > 0.985 && ir.Distance < bestDist)
                    {
                        bestDist = ir.Distance;
                        bestCf = cf;
                        bestProj = ir.XYZPoint;
                        bestNorm = nCf;
                    }
                }

                if (bestCf != null && bestDist <= 0.016)
                {
                    try
                    {
                        newEl = doc.Create.NewFamilyInstance(bestCf.Reference, bestProj, handD, sym);
                        doc.Regenerate();

                        XYZ curHand = newEl.HandOrientation;
                        double dotH = Math.Max(-1.0, Math.Min(1.0, curHand.DotProduct(handD)));
                        if (dotH < 0.9999)
                        {
                            XYZ crossH = curHand.CrossProduct(handD);
                            double ang = Math.Acos(dotH);
                            if (crossH.DotProduct(bestNorm) < 0)
                                ang = -ang;
                            Line axis = Line.CreateUnbound(bestProj, bestNorm);
                            ElementTransformUtils.RotateElement(doc, newEl.Id, axis, ang);
                            doc.Regenerate();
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
                    if (!fDst.Metrics.IsCurved || Math.Abs(fd) <= 0.016)
                    {
                        XYZ ptProj = ptD - nF * fd;
                        try
                        {
                            newEl = doc.Create.NewFamilyInstance(bestFace.Reference, ptProj, handD, sym);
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
                    newEl = doc.Create.NewFamilyInstance(rp.GetReference(), ptD, handD, sym);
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

                if (methodUsed == "PlanarFaceHosted")
                {
                    Parameter pOff = newEl.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM);
                    if (pOff != null && !pOff.IsReadOnly)
                        pOff.Set(Math.Abs(faceDist) >= 0.001 ? faceDist : 0.0);
                }
            }

            return (newEl, ptD, methodUsed);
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

            var selectedComponents = options.SelectedComponentIds
                .Select(id => doc.GetElement(new ElementId(id)) as FamilyInstance)
                .Where(fi => fi != null && fi.IsValidObject)
                .ToList();

            var hostCompsMap = CopyComponentsFrameService.BuildHostToComponentsMap(doc);
            var targetFrames = new List<RevitHostFrame>();
            foreach (var (itemId, _) in options.Targets)
            {
                Element dstEl = doc.GetElement(new ElementId(itemId));
                RevitHostFrame tf = CopyComponentsFrameService.GetHostAndFrame(doc, dstEl, hostCompsMap);
                if (tf?.Host != null)
                    targetFrames.Add(tf);
            }

            if (selectedComponents.Count == 0 || targetFrames.Count == 0)
                return summary;

            string modeLabel = options.Mode == CoordinateMappingMode.Center ? "center"
                : options.Mode == CoordinateMappingMode.Origin ? "origin" : "9zone";

            Log("==========================================================");
            Log($"BẮT ĐẦU COPY {selectedComponents.Count} COMPONENTS TỪ '{summary.SourceName}' SANG {targetFrames.Count} ĐÍCH (Mode={modeLabel}, Flip180={options.FlipTargetOrientation})");

            // Record existing AssemblyTypes & target original names before mutation (Lesson 13)
            var existingAsmTypes = new Dictionary<long, string>();
            foreach (AssemblyType at in new FilteredElementCollector(doc).OfClass(typeof(AssemblyType)).Cast<AssemblyType>())
                existingAsmTypes[at.Id.Value] = AssemblyDataCollector.GetTypeName(at);

            var targetOrigNames = new Dictionary<long, string>();
            foreach (RevitHostFrame tf in targetFrames)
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
                    foreach (RevitHostFrame tfRaw in targetFrames)
                    {
                        RevitHostFrame tf = options.FlipTargetOrientation
                            ? tfRaw.CloneWithMetrics(CopyCoordinateMath.FlipFrame180(tfRaw.Metrics))
                            : tfRaw;

                        AssemblyInstance asmD = tf.Assembly;
                        Element hostD = tf.Host;
                        string tLabel = asmD != null
                            ? CopyComponentsFrameService.GetAssemblyMarkOrName(doc, asmD)
                            : $"Wall_{hostD.Id.Value}";
                        string shapeTag = tf.Metrics.IsCurved ? "Curved Arc" : "Straight";
                        string kindTag = asmD != null ? "Assembly" : "Tuong le (No Assembly)";
                        string flipTag = options.FlipTargetOrientation ? " | FLIP 180 deg" : string.Empty;
                        Log($"--- Dang xu ly Dich: {tLabel} [{kindTag}, {shapeTag}, Host ID: {hostD.Id.Value}{flipTag}] ---");

                        var existingComps = new List<FamilyInstance>(tf.Components);
                        var createdIds = new List<ElementId>();
                        int skippedCnt = 0;
                        int overwrittenCnt = 0;

                        foreach (FamilyInstance elSrc in selectedComponents)
                        {
                            if (!(elSrc.Location is LocationPoint lpSrc)) continue;

                            var (ptDEstVec, _, _) = CopyCoordinateMath.ComputeTargetPointAndVectors(
                                CopyComponentsFrameService.ToVec3(lpSrc.Point),
                                CopyComponentsFrameService.ToVec3(elSrc.HandOrientation),
                                CopyComponentsFrameService.ToVec3(elSrc.GetTransform().BasisZ),
                                srcFrame.Metrics,
                                tf.Metrics,
                                options.Mode);
                            XYZ ptDEst = CopyComponentsFrameService.ToXyz(ptDEstVec);

                            // Duplicate detection within 25 mm on same FamilySymbol
                            long srcSymId = elSrc.Symbol.Id.Value;
                            FamilyInstance dupEl = null;
                            foreach (FamilyInstance exEl in existingComps)
                            {
                                if (exEl == null || !exEl.IsValidObject) continue;
                                if (exEl.Symbol != null && exEl.Symbol.Id.Value == srcSymId &&
                                    exEl.Location is LocationPoint exLp &&
                                    exLp.Point.DistanceTo(ptDEst) <= CopyCoordinateMath.DupRadiusFt)
                                {
                                    dupEl = exEl;
                                    break;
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
                                var (newEl, _, _) = PlaceSingleComponent3D(
                                    doc, elSrc, srcFrame, tf, options.Mode, options.CopyParameters, refView);
                                if (newEl != null)
                                {
                                    createdIds.Add(newEl.Id);
                                    existingComps.Add(newEl);
                                }
                            }
                            catch (Exception exPlace)
                            {
                                string errMsg = $"Loi dat component ID {elSrc.Id.Value} tren {tLabel}: {exPlace.Message}";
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
                            }
                            catch (Exception exAdd)
                            {
                                string errMsg = $"Loi AddMemberIds tren {tLabel}: {exAdd.Message}";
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
                        Log($"  -> Hoan tat {tLabel}: Tao moi = {createdIds.Count}, Bo qua trung = {skippedCnt}, Ghi de = {overwrittenCnt}");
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
                        foreach (RevitHostFrame tf in targetFrames)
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
                                        Log($"  [Info] Khoi phuc ten AssemblyType '{origName}' sau khi cap nhat cau kien.");
                                    }
                                }
                                else
                                {
                                    Parameter pMark = asmD.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                                    if (pMark != null && !pMark.IsReadOnly)
                                        pMark.Set(origName);
                                    Log($"  [Lesson 13] Assembly '{origName}' trung hinh hoc voi Type '{curTypeName}' -> Da gan Mark = '{origName}'.");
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
    }
}
