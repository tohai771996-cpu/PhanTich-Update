using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AssemblyManager;

namespace HT.PrecastModel.Revit.AssemblyManager
{
    /// <summary>
    /// Encapsulates all Revit API write Transactions &amp; interactive navigation operations
    /// for Assembly Manager Tabs 1, 2, and 3.
    /// Always calls doc.Regenerate() before t.Commit() and uidoc.RefreshActiveView() after t.Commit().
    /// </summary>
    public static class AssemblyMutationService
    {
        public static (int AsmCount, int SheetCount, int ViewCount) RenumberAssemblies(
            UIDocument uidoc,
            IList<RenumberPlanItem> plan)
        {
            Document doc = uidoc.Document;
            int updatedAsmCount = 0;
            int updatedSheetCount = 0;
            int updatedViewCount = 0;

            using (var t = new Transaction(doc, "Renumber Assemblies, Sheets and Views"))
            {
                t.Start();
                try
                {
                    // Phase 1: Temporary rename to avoid SheetNumber / AssemblyType collisions within the batch
                    for (int i = 0; i < plan.Count; i++)
                    {
                        RenumberPlanItem item = plan[i];
                        string tempTag = $"_HTTMP_{i}_";

                        if (doc.GetElement(new ElementId(item.AssemblyId)) is AssemblyInstance asm)
                        {
                            Element asmType = doc.GetElement(asm.GetTypeId());
                            if (asmType != null)
                            {
                                try
                                {
                                    string curTName = AssemblyDataCollector.GetTypeName(asmType);
                                    AssemblyDataCollector.SetTypeNameSafe(asmType, curTName + tempTag);
                                }
                                catch { }
                            }
                        }

                        for (int sIdx = 0; sIdx < item.SheetIds.Count; sIdx++)
                        {
                            if (doc.GetElement(new ElementId(item.SheetIds[sIdx])) is ViewSheet sh)
                            {
                                try { sh.SheetNumber = sh.SheetNumber + $"{tempTag}{sIdx}"; }
                                catch { }
                            }
                        }
                    }

                    // Phase 2: Official rename
                    foreach (RenumberPlanItem item in plan)
                    {
                        string oldName = item.OldAssemblyName ?? string.Empty;
                        string newName = item.NewAssemblyName ?? string.Empty;

                        // 1. AssemblyType Name & ALL_MODEL_MARK
                        if (doc.GetElement(new ElementId(item.AssemblyId)) is AssemblyInstance asm)
                        {
                            Element asmType = doc.GetElement(asm.GetTypeId());
                            if (asmType != null)
                            {
                                AssemblyDataCollector.SetTypeNameSafe(asmType, newName);
                                updatedAsmCount++;
                            }

                            try
                            {
                                Parameter pMark = asm.get_Parameter(BuiltInParameter.ALL_MODEL_MARK);
                                if (pMark != null && !pMark.IsReadOnly)
                                    pMark.Set(newName);
                            }
                            catch { }
                        }

                        // 2. Sheet Numbers & Sheet Names (supports multi-sheet .1, .2)
                        int totalShForAsm = item.SheetIds.Count;
                        for (int sIdx = 0; sIdx < totalShForAsm; sIdx++)
                        {
                            if (!(doc.GetElement(new ElementId(item.SheetIds[sIdx])) is ViewSheet sh))
                                continue;

                            string cleanSNum = sh.SheetNumber ?? string.Empty;
                            int tmpPos = cleanSNum.IndexOf("_HTTMP_", StringComparison.Ordinal);
                            if (tmpPos >= 0)
                                cleanSNum = cleanSNum.Substring(0, tmpPos);

                            string targetSNum;
                            if (!string.IsNullOrEmpty(oldName) && cleanSNum.Contains(oldName))
                                targetSNum = cleanSNum.Replace(oldName, newName);
                            else if (totalShForAsm >= 2)
                                targetSNum = $"{newName}.{sIdx + 1}";
                            else
                                targetSNum = newName;

                            string finalSNum = targetSNum;
                            int scnt = 1;
                            while (scnt <= 50)
                            {
                                try
                                {
                                    sh.SheetNumber = finalSNum;
                                    updatedSheetCount++;
                                    break;
                                }
                                catch
                                {
                                    finalSNum = $"{targetSNum}_{scnt}";
                                    scnt++;
                                }
                            }

                            try
                            {
                                if (!string.IsNullOrEmpty(oldName) && sh.Name != null && sh.Name.Contains(oldName))
                                    sh.Name = sh.Name.Replace(oldName, newName);
                            }
                            catch { }
                        }

                        // 3. Child View Names
                        foreach (long vid in item.ViewIds)
                        {
                            try
                            {
                                if (doc.GetElement(new ElementId(vid)) is View v && !(v is ViewSheet))
                                {
                                    string vName = v.Name ?? string.Empty;
                                    if (!string.IsNullOrEmpty(oldName) && vName.Contains(oldName))
                                    {
                                        string targetVName = vName.Replace(oldName, newName);
                                        string finalVName = targetVName;
                                        int vcnt = 1;
                                        while (vcnt <= 50)
                                        {
                                            try
                                            {
                                                v.Name = finalVName;
                                                updatedViewCount++;
                                                break;
                                            }
                                            catch
                                            {
                                                finalVName = $"{targetVName}_{vcnt}";
                                                vcnt++;
                                            }
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                    }

                    doc.Regenerate();
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            uidoc.RefreshActiveView();
            return (updatedAsmCount, updatedSheetCount, updatedViewCount);
        }

        public static int BatchSetTitleBlockIssue(
            UIDocument uidoc,
            IList<long> titleBlockIds,
            string targetIssue)
        {
            Document doc = uidoc.Document;
            int updatedCount = 0;

            using (var t = new Transaction(doc, "Batch Set TitleBlock Issue Status"))
            {
                t.Start();
                try
                {
                    foreach (long tbId in titleBlockIds)
                    {
                        Element tb = doc.GetElement(new ElementId(tbId));
                        if (tb == null) continue;

                        AssemblyDataCollector.SetTitleBlockFlag(tb, AssemblyManagerHelpers.ParamNamesIfc, targetIssue == "IFC");
                        AssemblyDataCollector.SetTitleBlockFlag(tb, AssemblyManagerHelpers.ParamNamesIfa, targetIssue == "IFA");
                        AssemblyDataCollector.SetTitleBlockFlag(tb, AssemblyManagerHelpers.ParamNamesPrep, targetIssue == "PREPARATION");
                        updatedCount++;
                    }

                    doc.Regenerate();
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            uidoc.RefreshActiveView();
            return updatedCount;
        }

        public static long CreateProjectRevision(UIDocument uidoc, string description, string dateStr)
        {
            Document doc = uidoc.Document;
            long newId = -1;

            using (var t = new Transaction(doc, "Create Project Revision"))
            {
                t.Start();
                try
                {
                    Revision newRev = Revision.Create(doc);
                    if (!string.IsNullOrEmpty(description))
                        newRev.Description = description;
                    if (!string.IsNullOrEmpty(dateStr))
                        newRev.RevisionDate = dateStr;

                    doc.Regenerate();
                    newId = newRev.Id.Value;
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            return newId;
        }

        public static (int UpdatedCount, string RevNumStr) BatchSetRevisionOnSheets(
            UIDocument uidoc,
            long targetRevId,
            IList<long> sheetIds,
            string transactionName)
        {
            Document doc = uidoc.Document;
            if (!(doc.GetElement(new ElementId(targetRevId)) is Revision targetRev))
                return (0, string.Empty);

            string revNumStr = string.Empty;
            try { revNumStr = targetRev.RevisionNumber ?? string.Empty; }
            catch { }
            if (string.IsNullOrEmpty(revNumStr))
                revNumStr = targetRev.SequenceNumber.ToString();

            var targetIdSet = new HashSet<long>(sheetIds);
            var tbsBySheet = CollectTitleBlocksForSheets(doc, targetIdSet);

            int updatedCount = 0;
            using (var t = new Transaction(doc, transactionName))
            {
                t.Start();
                try
                {
                    foreach (long sid in sheetIds)
                    {
                        if (doc.GetElement(new ElementId(sid)) is ViewSheet sh)
                        {
                            tbsBySheet.TryGetValue(sid, out List<Element> tbs);
                            var (applied, _) = AssemblyDataCollector.ApplyRevisionToSheet(targetRev, sh, tbs, revNumStr);
                            if (applied) updatedCount++;
                        }
                    }

                    doc.Regenerate();
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            uidoc.RefreshActiveView();
            return (updatedCount, revNumStr);
        }

        public static (int RemovedCount, int CloudKeptCount, int UntouchedCount) BatchRemoveManualRevisionFromSheets(
            UIDocument uidoc,
            long targetRevId,
            IList<long> sheetIds)
        {
            Document doc = uidoc.Document;
            var cloudRevsBySheet = CollectCloudRevisionsBySheet(doc);
            var tbsBySheet = CollectTitleBlocksForSheets(doc, new HashSet<long>(sheetIds));

            int removedCnt = 0;
            int cloudKeptCnt = 0;
            int untouchedCnt = 0;
            var modifiedSheets = new List<(ViewSheet Sheet, long SheetId)>();

            using (var t = new Transaction(doc, "Drawing Register: Batch Remove Revision"))
            {
                t.Start();
                try
                {
                    foreach (long sid in sheetIds)
                    {
                        if (!(doc.GetElement(new ElementId(sid)) is ViewSheet sh))
                            continue;

                        bool hasCloud = cloudRevsBySheet.TryGetValue(sid, out HashSet<long> cSet) && cSet.Contains(targetRevId);
                        List<ElementId> currAdd = sh.GetAdditionalRevisionIds()?.ToList() ?? new List<ElementId>();
                        bool hasManual = currAdd.Any(rid => rid.Value == targetRevId);

                        if (hasCloud)
                        {
                            cloudKeptCnt++;
                        }
                        else if (hasManual)
                        {
                            List<ElementId> keptAdd = currAdd.Where(rid => rid.Value != targetRevId).ToList();
                            sh.SetAdditionalRevisionIds(keptAdd);
                            modifiedSheets.Add((sh, sid));
                            removedCnt++;
                        }
                        else
                        {
                            untouchedCnt++;
                        }
                    }

                    if (modifiedSheets.Count > 0)
                    {
                        doc.Regenerate();
                        foreach (var (sh, sid) in modifiedSheets)
                        {
                            tbsBySheet.TryGetValue(sid, out List<Element> tbs);
                            string newCurr = AssemblyDataCollector.GetSheetCurrentRevision(sh, tbs);
                            string valStr = newCurr == "—" ? string.Empty : newCurr;
                            AssemblyDataCollector.SetFallbackRevisionParams(sh, valStr);
                            if (tbs != null)
                            {
                                foreach (Element tb in tbs)
                                    AssemblyDataCollector.SetFallbackRevisionParams(tb, valStr);
                            }
                        }
                    }

                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            uidoc.RefreshActiveView();
            return (removedCnt, cloudKeptCnt, untouchedCnt);
        }

        public static int ReassignRevisionClouds(UIDocument uidoc, IList<long> cloudIds, long targetRevId)
        {
            Document doc = uidoc.Document;
            var revElemId = new ElementId(targetRevId);
            int updatedCnt = 0;

            using (var t = new Transaction(doc, "Batch Reassign Revision Clouds"))
            {
                t.Start();
                try
                {
                    foreach (long cid in cloudIds)
                    {
                        if (doc.GetElement(new ElementId(cid)) is RevisionCloud cl)
                        {
                            try
                            {
                                cl.RevisionId = revElemId;
                                updatedCnt++;
                            }
                            catch { }
                        }
                    }

                    doc.Regenerate();
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            uidoc.RefreshActiveView();
            return updatedCnt;
        }

        public static int CleanManualRevisionsWithoutClouds(UIDocument uidoc, IList<long> sheetIds)
        {
            Document doc = uidoc.Document;
            var cloudRevsBySheet = CollectCloudRevisionsBySheet(doc);
            int cleanedSheets = 0;

            using (var t = new Transaction(doc, "Clean Up Manual Revisions Without Clouds"))
            {
                t.Start();
                try
                {
                    foreach (long sid in sheetIds)
                    {
                        if (!(doc.GetElement(new ElementId(sid)) is ViewSheet sh))
                            continue;

                        HashSet<long> cloudRids = cloudRevsBySheet.TryGetValue(sid, out HashSet<long> set)
                            ? set
                            : new HashSet<long>();
                        List<ElementId> currAdd = sh.GetAdditionalRevisionIds()?.ToList() ?? new List<ElementId>();
                        List<ElementId> keptAdd = currAdd.Where(rid => cloudRids.Contains(rid.Value)).ToList();
                        if (keptAdd.Count != currAdd.Count)
                        {
                            sh.SetAdditionalRevisionIds(keptAdd);
                            cleanedSheets++;
                        }
                    }

                    doc.Regenerate();
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            uidoc.RefreshActiveView();
            return cleanedSheets;
        }

        public static int DeleteRevisionClouds(UIDocument uidoc, IList<long> cloudIds)
        {
            Document doc = uidoc.Document;
            int deletedCnt = 0;

            using (var t = new Transaction(doc, "Batch Delete Revision Clouds"))
            {
                t.Start();
                try
                {
                    foreach (long cid in cloudIds)
                    {
                        try
                        {
                            var eid = new ElementId(cid);
                            if (doc.GetElement(eid) != null)
                            {
                                doc.Delete(eid);
                                deletedCnt++;
                            }
                        }
                        catch { }
                    }

                    doc.Regenerate();
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            uidoc.RefreshActiveView();
            return deletedCnt;
        }

        public static void SelectElementsInRevit(UIDocument uidoc, IList<long> elementIds)
        {
            if (uidoc == null || elementIds == null || elementIds.Count == 0) return;
            var ids = elementIds.Select(id => new ElementId(id)).ToList();
            uidoc.Selection.SetElementIds(ids);
            try { uidoc.ShowElements(ids); }
            catch { }
        }

        public static void OpenSheetsInRevit(UIDocument uidoc, IList<long> sheetIds)
        {
            if (uidoc == null || sheetIds == null || sheetIds.Count == 0) return;
            Document doc = uidoc.Document;

            // Open in reverse order so the first sheet (.1) becomes the top active tab
            for (int i = sheetIds.Count - 1; i >= 0; i--)
            {
                try
                {
                    if (doc.GetElement(new ElementId(sheetIds[i])) is ViewSheet sh)
                        uidoc.ActiveView = sh;
                }
                catch { }
            }
        }

        public static void ZoomToRevisionClouds(
            UIDocument uidoc,
            long ownerViewId,
            long sheetId,
            IList<long> cloudIds)
        {
            if (uidoc == null) return;
            Document doc = uidoc.Document;

            // Open Sheet first if distinct from OwnerView so user has the Sheet tab right beside the OwnerView
            if (sheetId > 0 && ownerViewId > 0 && sheetId != ownerViewId)
            {
                try
                {
                    if (doc.GetElement(new ElementId(sheetId)) is ViewSheet shEl)
                        uidoc.ActiveView = shEl;
                }
                catch { }
            }

            View targetView = null;
            if (ownerViewId > 0)
                targetView = doc.GetElement(new ElementId(ownerViewId)) as View;
            if (targetView == null && sheetId > 0)
                targetView = doc.GetElement(new ElementId(sheetId)) as View;

            if (targetView != null)
            {
                try { uidoc.ActiveView = targetView; }
                catch { }
            }

            if (cloudIds != null && cloudIds.Count > 0)
            {
                var validCids = cloudIds
                    .Select(id => new ElementId(id))
                    .Where(eid => doc.GetElement(eid) != null)
                    .ToList();

                if (validCids.Count > 0)
                {
                    try { uidoc.Selection.SetElementIds(validCids); }
                    catch { }

                    try
                    {
                        List<ElementId> sameViewCids = targetView != null
                            ? validCids.Where(eid => doc.GetElement(eid)?.OwnerViewId == targetView.Id).ToList()
                            : new List<ElementId>();

                        IList<ElementId> showList = sameViewCids.Count > 0
                            ? sameViewCids
                            : new List<ElementId> { validCids[0] };
                        uidoc.ShowElements(showList);
                    }
                    catch { }
                }
            }
        }

        public static ViewSheetSet FindExistingPrintSet(Document doc, string setName)
        {
            if (doc == null || string.IsNullOrWhiteSpace(setName)) return null;
            foreach (ViewSheetSet s in new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)).Cast<ViewSheetSet>())
            {
                string sName = AssemblyDataCollector.GetTypeName(s);
                if (!string.IsNullOrWhiteSpace(sName) &&
                    string.Equals(sName.Trim(), setName.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return s;
                }
            }
            return null;
        }

        public static bool CreateOrOverwritePrintSet(
            UIDocument uidoc,
            string setName,
            IList<long> sheetIds,
            Func<string, int, bool> confirmOverwriteCallback)
        {
            Document doc = uidoc.Document;
            ViewSheetSet existing = FindExistingPrintSet(doc, setName);
            if (existing != null)
            {
                bool allowOverwrite = confirmOverwriteCallback?.Invoke(setName, sheetIds.Count) ?? false;
                if (!allowOverwrite)
                    return false;
            }

            using (var t = new Transaction(doc, $"Create ViewSheetSet: {setName}"))
            {
                t.Start();
                try
                {
                    if (existing != null)
                    {
                        try
                        {
                            doc.Delete(existing.Id);
                            doc.Regenerate();
                        }
                        catch { }
                    }

                    var vSet = new ViewSet();
                    foreach (long sid in sheetIds)
                    {
                        if (doc.GetElement(new ElementId(sid)) is ViewSheet sh)
                            vSet.Insert(sh);
                    }

                    PrintManager printMgr = doc.PrintManager;
                    ViewSheetSetting vSetting = printMgr.ViewSheetSetting;
                    vSetting.CurrentViewSheetSet.Views = vSet;
                    vSetting.SaveAs(setName);

                    doc.Regenerate();
                    t.Commit();
                }
                catch
                {
                    if (t.HasStarted() && !t.HasEnded())
                        t.RollBack();
                    throw;
                }
            }

            return true;
        }

        private static Dictionary<long, List<Element>> CollectTitleBlocksForSheets(Document doc, HashSet<long> sheetIdSet)
        {
            var map = new Dictionary<long, List<Element>>();
            foreach (Element tb in new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsNotElementType())
            {
                try
                {
                    ElementId oid = tb.OwnerViewId;
                    if (oid == null || oid == ElementId.InvalidElementId) continue;
                    long oval = oid.Value;
                    if (!sheetIdSet.Contains(oval)) continue;
                    if (!map.TryGetValue(oval, out List<Element> list))
                    {
                        list = new List<Element>();
                        map[oval] = list;
                    }
                    list.Add(tb);
                }
                catch { }
            }
            return map;
        }

        private static Dictionary<long, HashSet<long>> CollectCloudRevisionsBySheet(Document doc)
        {
            var map = new Dictionary<long, HashSet<long>>();
            foreach (RevisionCloud cl in new FilteredElementCollector(doc)
                .OfClass(typeof(RevisionCloud))
                .WhereElementIsNotElementType()
                .Cast<RevisionCloud>())
            {
                try
                {
                    ElementId rid = cl.RevisionId;
                    if (rid == null || rid == ElementId.InvalidElementId || rid.Value <= 0) continue;
                    ISet<ElementId> sids = cl.GetSheetIds();
                    if (sids == null) continue;
                    foreach (ElementId sid in sids)
                    {
                        long sval = sid.Value;
                        if (!map.TryGetValue(sval, out HashSet<long> set))
                        {
                            set = new HashSet<long>();
                            map[sval] = set;
                        }
                        set.Add(rid.Value);
                    }
                }
                catch { }
            }
            return map;
        }
    }
}
