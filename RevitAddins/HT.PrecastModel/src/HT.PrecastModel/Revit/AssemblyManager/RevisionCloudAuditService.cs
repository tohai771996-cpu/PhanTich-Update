using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.AssemblyManager;

namespace HT.PrecastModel.Revit.AssemblyManager
{
    /// <summary>
    /// Tab 2 Revision Cloud &amp; Sheet Audit scanner.
    /// Exact C# port of RevisionCloudAuditEngine in rev_cloud_audit.py.
    /// </summary>
    public static class RevisionCloudAuditService
    {
        public static CloudAuditDataSnapshot CollectAuditData(
            Document doc,
            IList<ProjectRevisionInfo> projectRevisions = null)
        {
            if (doc == null)
                return new CloudAuditDataSnapshot();

            IList<ProjectRevisionInfo> revs = projectRevisions ?? AssemblyDataCollector.CollectProjectRevisions(doc);
            var revMap = new Dictionary<long, ProjectRevisionInfo>();
            foreach (ProjectRevisionInfo r in revs)
                revMap[r.Id] = r;

            // 1. AssemblyInstanceId -> AssemblyName
            var asmNameById = new Dictionary<long, string>();
            foreach (AssemblyInstance asm in new FilteredElementCollector(doc)
                .OfClass(typeof(AssemblyInstance))
                .WhereElementIsNotElementType()
                .Cast<AssemblyInstance>())
            {
                try
                {
                    Element at = doc.GetElement(asm.GetTypeId());
                    string aname = at != null ? AssemblyDataCollector.GetTypeName(at) : AssemblyDataCollector.GetTypeName(asm);
                    asmNameById[asm.Id.Value] = string.IsNullOrEmpty(aname) ? "Assembly" : aname;
                }
                catch { }
            }

            // 2. Views & ViewSheets
            var viewById = new Dictionary<long, View>();
            var allSheets = new List<ViewSheet>();
            foreach (View v in new FilteredElementCollector(doc)
                .OfClass(typeof(View))
                .WhereElementIsNotElementType()
                .Cast<View>())
            {
                try
                {
                    if (v.IsTemplate) continue;
                    viewById[v.Id.Value] = v;
                    if (v is ViewSheet sh)
                        allSheets.Add(sh);
                }
                catch { }
            }

            allSheets.Sort((a, b) => string.Compare(a.SheetNumber ?? string.Empty, b.SheetNumber ?? string.Empty, StringComparison.Ordinal));

            var viewToSheetsMap = new Dictionary<long, List<ViewSheet>>();
            var sheetAsmNameMap = new Dictionary<long, string>();

            foreach (ViewSheet sh in allSheets)
            {
                long shIdVal = sh.Id.Value;
                var asmNamesForSheet = new List<string>();

                // A. Direct AssociatedAssemblyInstanceId on ViewSheet
                try
                {
                    ElementId aid = sh.AssociatedAssemblyInstanceId;
                    if (aid != null && aid != ElementId.InvalidElementId && asmNameById.TryGetValue(aid.Value, out string an))
                        asmNamesForSheet.Add(an);
                }
                catch { }

                // B. Placed views on Sheet
                ISet<ElementId> placedVids = null;
                try { placedVids = sh.GetAllPlacedViews(); }
                catch { }

                if (placedVids != null)
                {
                    foreach (ElementId pvid in placedVids)
                    {
                        long pval = pvid.Value;
                        if (!viewToSheetsMap.TryGetValue(pval, out List<ViewSheet> sList))
                        {
                            sList = new List<ViewSheet>();
                            viewToSheetsMap[pval] = sList;
                        }
                        sList.Add(sh);

                        if (viewById.TryGetValue(pval, out View pvEl))
                        {
                            try
                            {
                                ElementId vaid = pvEl.AssociatedAssemblyInstanceId;
                                if (vaid != null && vaid != ElementId.InvalidElementId &&
                                    asmNameById.TryGetValue(vaid.Value, out string an) &&
                                    !asmNamesForSheet.Contains(an))
                                {
                                    asmNamesForSheet.Add(an);
                                }
                            }
                            catch { }
                        }
                    }
                }

                if (asmNamesForSheet.Count == 1)
                    sheetAsmNameMap[shIdVal] = asmNamesForSheet[0];
                else if (asmNamesForSheet.Count > 1)
                    sheetAsmNameMap[shIdVal] = string.Join(", ", asmNamesForSheet.Take(2)) + (asmNamesForSheet.Count > 2 ? "..." : string.Empty);
                else
                    sheetAsmNameMap[shIdVal] = "—";
            }

            // 3. Scan all RevisionClouds
            var cloudsBySheetId = new Dictionary<long, List<CloudItemInfo>>();
            var orphanCloudsByViewId = new Dictionary<long, List<CloudItemInfo>>();
            var allCloudInfos = new List<CloudItemInfo>();

            foreach (RevisionCloud cloud in new FilteredElementCollector(doc)
                .OfClass(typeof(RevisionCloud))
                .WhereElementIsNotElementType()
                .Cast<RevisionCloud>())
            {
                try
                {
                    long cidVal = cloud.Id.Value;
                    ElementId revId = cloud.RevisionId;
                    long revIdVal = (revId != null && revId != ElementId.InvalidElementId) ? revId.Value : -1;
                    revMap.TryGetValue(revIdVal, out ProjectRevisionInfo revInfo);

                    ElementId ownerVid = cloud.OwnerViewId;
                    long ownerVidVal = (ownerVid != null && ownerVid != ElementId.InvalidElementId) ? ownerVid.Value : -1;
                    View ownerView = null;
                    if (ownerVidVal > 0)
                    {
                        if (!viewById.TryGetValue(ownerVidVal, out ownerView))
                            ownerView = doc.GetElement(ownerVid) as View;
                    }

                    // Resolve host sheets
                    var sheetDict = new Dictionary<long, ViewSheet>();
                    if (ownerView is ViewSheet directSheet)
                    {
                        sheetDict[directSheet.Id.Value] = directSheet;
                    }
                    else
                    {
                        if (viewToSheetsMap.TryGetValue(ownerVidVal, out List<ViewSheet> mappedSheets))
                        {
                            foreach (ViewSheet sh in mappedSheets)
                                sheetDict[sh.Id.Value] = sh;
                        }

                        try
                        {
                            ISet<ElementId> sids = cloud.GetSheetIds();
                            if (sids != null)
                            {
                                foreach (ElementId sid in sids)
                                {
                                    long sval = sid.Value;
                                    if (!sheetDict.ContainsKey(sval))
                                    {
                                        View shEl = viewById.TryGetValue(sval, out View cached) ? cached : doc.GetElement(sid) as View;
                                        if (shEl is ViewSheet vs)
                                            sheetDict[sval] = vs;
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    List<ViewSheet> hostSheets = sheetDict.Values
                        .OrderBy(s => s.SheetNumber ?? string.Empty, StringComparer.Ordinal)
                        .ToList();
                    ViewSheet firstSheet = hostSheets.Count > 0 ? hostSheets[0] : null;
                    bool isOrphan = hostSheets.Count == 0;

                    // Hidden check
                    bool isHidden = false;
                    try
                    {
                        if (ownerView != null && cloud.IsHidden(ownerView))
                            isHidden = true;
                    }
                    catch { }
                    if (revInfo != null && revInfo.IsCloudVisibilityHidden)
                        isHidden = true;

                    // Mark & Comments
                    string markStr = string.Empty;
                    string commStr = string.Empty;
                    try
                    {
                        string m = cloud.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
                        if (!string.IsNullOrWhiteSpace(m)) markStr = m.Trim();
                    }
                    catch { }
                    try
                    {
                        string c = cloud.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString();
                        if (!string.IsNullOrWhiteSpace(c)) commStr = c.Trim();
                    }
                    catch { }

                    var mcParts = new List<string>();
                    if (!string.IsNullOrEmpty(markStr)) mcParts.Add($"Mark: {markStr}");
                    if (!string.IsNullOrEmpty(commStr)) mcParts.Add(commStr);
                    string markCommentStr = string.Join(" — ", mcParts);

                    string ownerViewLabel;
                    if (ownerView != null)
                    {
                        ownerViewLabel = ownerView is ViewSheet ovs
                            ? $"Trực tiếp trên Sheet ({ovs.SheetNumber})"
                            : ownerView.Name;
                    }
                    else
                    {
                        ownerViewLabel = "(View không xác định)";
                    }

                    // Related Assembly Name
                    string asmName = "—";
                    if (ownerView != null)
                    {
                        try
                        {
                            ElementId vaid = ownerView.AssociatedAssemblyInstanceId;
                            if (vaid != null && vaid != ElementId.InvalidElementId &&
                                asmNameById.TryGetValue(vaid.Value, out string an))
                                asmName = an;
                        }
                        catch { }
                    }
                    if ((string.IsNullOrEmpty(asmName) || asmName == "—") && firstSheet != null)
                    {
                        if (sheetAsmNameMap.TryGetValue(firstSheet.Id.Value, out string san))
                            asmName = san;
                    }

                    string sheetNumbersStr;
                    string sheetNamesStr;
                    if (hostSheets.Count > 0)
                    {
                        sheetNumbersStr = string.Join(", ", hostSheets.Select(s => s.SheetNumber ?? string.Empty));
                        var uniqNames = new List<string>();
                        foreach (ViewSheet s in hostSheets)
                        {
                            string sn = s.Name ?? string.Empty;
                            if (!uniqNames.Contains(sn)) uniqNames.Add(sn);
                        }
                        sheetNamesStr = string.Join(" | ", uniqNames);
                    }
                    else
                    {
                        sheetNumbersStr = "⚠️ (Chưa lên Sheet)";
                        sheetNamesStr = $"View: {ownerViewLabel}";
                    }

                    string firstSheetRevNum = GetRevNumOnSheet(firstSheet, revId);
                    var cInfo = new CloudItemInfo
                    {
                        CloudId = cidVal,
                        RevId = revIdVal,
                        RevSeq = revInfo?.SequenceNumber ?? 0,
                        RevShortLabel = AssemblyManagerHelpers.FormatRevShortLabel(revInfo, firstSheetRevNum),
                        RevFullLabel = AssemblyManagerHelpers.FormatRevFullLabel(revInfo, firstSheetRevNum),
                        RevDate = revInfo?.RevisionDate ?? string.Empty,
                        OwnerViewId = ownerVidVal,
                        OwnerViewLabel = ownerViewLabel,
                        SheetIds = hostSheets.Select(s => s.Id.Value).ToList(),
                        SheetNumbersStr = sheetNumbersStr,
                        SheetNamesStr = sheetNamesStr,
                        AssemblyName = asmName,
                        MarkStr = markStr,
                        CommentStr = commStr,
                        MarkCommentStr = markCommentStr,
                        IsOrphan = isOrphan,
                        IsHidden = isHidden,
                        IsOnMultiRevSheet = false
                    };
                    allCloudInfos.Add(cInfo);

                    if (hostSheets.Count > 0)
                    {
                        foreach (ViewSheet sh in hostSheets)
                        {
                            long sval = sh.Id.Value;
                            if (!cloudsBySheetId.TryGetValue(sval, out List<CloudItemInfo> cList))
                            {
                                cList = new List<CloudItemInfo>();
                                cloudsBySheetId[sval] = cList;
                            }
                            string shRevNum = GetRevNumOnSheet(sh, revId);
                            cList.Add(cInfo.CloneWithLabels(
                                AssemblyManagerHelpers.FormatRevShortLabel(revInfo, shRevNum),
                                AssemblyManagerHelpers.FormatRevFullLabel(revInfo, shRevNum)));
                        }
                    }
                    else
                    {
                        if (!orphanCloudsByViewId.TryGetValue(ownerVidVal, out List<CloudItemInfo> oList))
                        {
                            oList = new List<CloudItemInfo>();
                            orphanCloudsByViewId[ownerVidVal] = oList;
                        }
                        oList.Add(cInfo);
                    }
                }
                catch { }
            }

            // 4. Build SheetCloudAuditRows
            var sheetAuditRows = new List<CloudAuditRowItem>();
            var multiRevSheetIds = new HashSet<long>();

            foreach (ViewSheet sh in allSheets)
            {
                long sval = sh.Id.Value;
                List<CloudItemInfo> shClouds = cloudsBySheetId.TryGetValue(sval, out List<CloudItemInfo> cl) ? cl : new List<CloudItemInfo>();
                var cloudRevIds = new HashSet<long>(shClouds.Select(c => c.RevId));
                if (cloudRevIds.Count >= 2)
                    multiRevSheetIds.Add(sval);

                var manualOnlyRevs = new List<ProjectRevisionInfo>();
                try
                {
                    ICollection<ElementId> addRevIds = sh.GetAdditionalRevisionIds();
                    if (addRevIds != null)
                    {
                        foreach (ElementId rid in addRevIds)
                        {
                            long ridVal = rid.Value;
                            if (!cloudRevIds.Contains(ridVal) && revMap.TryGetValue(ridVal, out ProjectRevisionInfo rBase))
                            {
                                ProjectRevisionInfo rCopy = rBase.Clone();
                                rCopy.ShortLabel = AssemblyManagerHelpers.FormatRevShortLabel(rBase, GetRevNumOnSheet(sh, rid));
                                manualOnlyRevs.Add(rCopy);
                            }
                        }
                    }
                }
                catch { }

                string asmName = sheetAsmNameMap.TryGetValue(sval, out string an) ? an : "—";
                sheetAuditRows.Add(CloudAuditRowItem.CreateSheetModeRow(
                    sval, sh.SheetNumber, sh.Name, asmName, shClouds, manualOnlyRevs, isOrphanBucket: false));
            }

            // Prepend Orphan Bucket rows so unplaced-view clouds are surfaced at the top
            var orphanRows = orphanCloudsByViewId
                .OrderBy(kv => kv.Value.Count > 0 ? kv.Value[0].OwnerViewLabel : string.Empty, StringComparer.Ordinal)
                .Select(kv =>
                {
                    List<CloudItemInfo> oClouds = kv.Value;
                    string ovLabel = oClouds.Count > 0 ? oClouds[0].OwnerViewLabel : "Unplaced View";
                    string asmN = oClouds.Count > 0 ? oClouds[0].AssemblyName : "—";
                    return CloudAuditRowItem.CreateSheetModeRow(
                        -1, string.Empty, string.Empty, asmN, oClouds, new List<ProjectRevisionInfo>(),
                        isOrphanBucket: true, orphanViewName: ovLabel);
                })
                .ToList();

            var finalSheetRows = new List<CloudAuditRowItem>(orphanRows.Count + sheetAuditRows.Count);
            finalSheetRows.AddRange(orphanRows);
            finalSheetRows.AddRange(sheetAuditRows);

            // 5. Build RevisionCloudDetailRows
            foreach (CloudItemInfo cInfo in allCloudInfos)
            {
                if (cInfo.SheetIds.Any(sid => multiRevSheetIds.Contains(sid)))
                    cInfo.IsOnMultiRevSheet = true;
            }

            allCloudInfos.Sort((a, b) =>
            {
                int cmp = (a.IsOrphan ? 0 : 1).CompareTo(b.IsOrphan ? 0 : 1);
                if (cmp != 0) return cmp;
                cmp = string.Compare(a.SheetNumbersStr, b.SheetNumbersStr, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                cmp = string.Compare(a.RevShortLabel, b.RevShortLabel, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                return a.CloudId.CompareTo(b.CloudId);
            });

            List<CloudAuditRowItem> detailRows = allCloudInfos.Select(CloudAuditRowItem.CreateDetailModeRow).ToList();

            return new CloudAuditDataSnapshot
            {
                SheetRows = finalSheetRows,
                CloudRows = detailRows,
                TotalSheets = allSheets.Count,
                SheetsWithCloud = finalSheetRows.Count(r => !r.IsOrphanBucket && r.HasClouds),
                TotalClouds = detailRows.Count,
                SheetsManualNoCloud = finalSheetRows.Count(r => !r.IsOrphanBucket && r.HasManualNoCloud),
                OrphanOrHiddenClouds = detailRows.Count(r => r.HasOrphanOrHidden)
            };
        }

        private static string GetRevNumOnSheet(ViewSheet sheet, ElementId revId)
        {
            if (sheet == null || revId == null || revId == ElementId.InvalidElementId)
                return string.Empty;
            try
            {
                return sheet.GetRevisionNumberOnSheet(revId) ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
