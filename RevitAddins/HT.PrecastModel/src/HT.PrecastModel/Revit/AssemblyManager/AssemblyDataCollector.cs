using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AssemblyManager;

namespace HT.PrecastModel.Revit.AssemblyManager
{
    /// <summary>
    /// Collects Assemblies, Views, Sheets, TitleBlocks, and Project Revisions for Tab 1
    /// and provides shared Revit parameter helpers across all 3 Assembly Manager tabs.
    /// </summary>
    public static class AssemblyDataCollector
    {
        public static string GetTypeName(Element elem)
        {
            if (elem == null) return string.Empty;
            try
            {
                if (!string.IsNullOrEmpty(elem.Name))
                    return elem.Name;
            }
            catch { }

            try
            {
                Parameter p = elem.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_NAME);
                string v = p?.AsString();
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch { }

            try
            {
                Parameter p = elem.get_Parameter(BuiltInParameter.SYMBOL_NAME_PARAM);
                string v = p?.AsString();
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch { }

            return string.Empty;
        }

        public static string SetTypeNameSafe(Element elem, string targetName)
        {
            if (elem == null || string.IsNullOrWhiteSpace(targetName))
                return string.Empty;

            string cur = GetTypeName(elem);
            if (string.Equals(cur, targetName, StringComparison.Ordinal))
                return cur;

            string candidate = targetName;
            int counter = 1;
            while (counter <= 99)
            {
                try
                {
                    elem.Name = candidate;
                    return candidate;
                }
                catch
                {
                    candidate = $"{targetName}_{counter}";
                    counter++;
                }
            }

            return cur;
        }

        public static bool CheckTitleBlockFlag(Element tb, string[] candidateNames)
        {
            if (tb == null || candidateNames == null || candidateNames.Length == 0)
                return false;

            var normCandidates = new HashSet<string>(
                candidateNames.Select(c => c.Trim().ToLowerInvariant()),
                StringComparer.Ordinal);

            // 1. Direct lookup
            foreach (string cname in candidateNames)
            {
                try
                {
                    Parameter p = tb.LookupParameter(cname);
                    if (p != null && p.StorageType == StorageType.Integer)
                        return p.AsInteger() == 1;
                }
                catch { }

                try
                {
                    IList<Parameter> plist = tb.GetParameters(cname);
                    if (plist != null)
                    {
                        foreach (Parameter p in plist)
                        {
                            if (p != null && p.StorageType == StorageType.Integer)
                                return p.AsInteger() == 1;
                        }
                    }
                }
                catch { }
            }

            // 2. Fallback scan across all parameters (case-insensitive & trimmed)
            try
            {
                foreach (Parameter p in tb.Parameters)
                {
                    try
                    {
                        string pname = p?.Definition?.Name?.Trim().ToLowerInvariant();
                        if (pname != null && normCandidates.Contains(pname) && p.StorageType == StorageType.Integer)
                            return p.AsInteger() == 1;
                    }
                    catch { }
                }
            }
            catch { }

            return false;
        }

        public static bool SetTitleBlockFlag(Element tb, string[] candidateNames, bool targetVal)
        {
            if (tb == null || candidateNames == null || candidateNames.Length == 0)
                return false;

            int intVal = targetVal ? 1 : 0;
            var normCandidates = new HashSet<string>(
                candidateNames.Select(c => c.Trim().ToLowerInvariant()),
                StringComparer.Ordinal);
            bool found = false;

            foreach (string cname in candidateNames)
            {
                try
                {
                    IList<Parameter> plist = tb.GetParameters(cname);
                    if (plist != null)
                    {
                        foreach (Parameter p in plist)
                        {
                            if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer)
                            {
                                p.Set(intVal);
                                found = true;
                            }
                        }
                    }
                }
                catch { }
            }

            if (found) return true;

            try
            {
                foreach (Parameter p in tb.Parameters)
                {
                    try
                    {
                        string pname = p?.Definition?.Name?.Trim().ToLowerInvariant();
                        if (pname != null && normCandidates.Contains(pname) && !p.IsReadOnly && p.StorageType == StorageType.Integer)
                        {
                            p.Set(intVal);
                            found = true;
                        }
                    }
                    catch { }
                }
            }
            catch { }

            return found;
        }

        public static string GetSheetIssueStatus(IList<Element> titleblocks)
        {
            if (titleblocks == null || titleblocks.Count == 0)
                return "—";

            bool hasIfc = false;
            bool hasIfa = false;
            bool hasPrep = false;

            foreach (Element tb in titleblocks)
            {
                if (CheckTitleBlockFlag(tb, AssemblyManagerHelpers.ParamNamesIfc)) hasIfc = true;
                if (CheckTitleBlockFlag(tb, AssemblyManagerHelpers.ParamNamesIfa)) hasIfa = true;
                if (CheckTitleBlockFlag(tb, AssemblyManagerHelpers.ParamNamesPrep)) hasPrep = true;
            }

            if (hasIfc) return "IFC";
            if (hasIfa) return "IFA";
            if (hasPrep) return "PREPARATION";
            return "Chưa tick";
        }

        public static string GetSheetCurrentRevision(ViewSheet sheet, IList<Element> titleblocks = null)
        {
            if (sheet == null) return "—";

            // 1. BuiltInParameter SHEET_CURRENT_REVISION
            try
            {
                Parameter p = sheet.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION);
                string v = p?.AsString();
                if (!string.IsNullOrWhiteSpace(v))
                    return v.Trim();
            }
            catch { }

            // 2. ViewSheet.GetCurrentRevision() & GetRevisionNumberOnSheet()
            try
            {
                ElementId revId = sheet.GetCurrentRevision();
                if (revId != null && revId != ElementId.InvalidElementId)
                {
                    string revNum = sheet.GetRevisionNumberOnSheet(revId);
                    if (!string.IsNullOrWhiteSpace(revNum))
                        return revNum.Trim();

                    if (sheet.Document.GetElement(revId) is Revision revElem)
                    {
                        try
                        {
                            string rn = revElem.RevisionNumber;
                            if (!string.IsNullOrWhiteSpace(rn))
                                return rn.Trim();
                        }
                        catch { }

                        if (revElem.SequenceNumber > 0)
                            return revElem.SequenceNumber.ToString();
                    }
                }
            }
            catch { }

            // 3. Fallback parameters on ViewSheet
            foreach (string cname in AssemblyManagerHelpers.FallbackRevisionParamNames)
            {
                try
                {
                    Parameter p = sheet.LookupParameter(cname);
                    string v = p?.AsString();
                    if (!string.IsNullOrWhiteSpace(v))
                        return v.Trim();
                }
                catch { }
            }

            // 4. Fallback parameters on TitleBlocks
            if (titleblocks != null)
            {
                foreach (Element tb in titleblocks)
                {
                    foreach (string cname in AssemblyManagerHelpers.FallbackRevisionParamNames)
                    {
                        try
                        {
                            Parameter p = tb.LookupParameter(cname);
                            string v = p?.AsString();
                            if (!string.IsNullOrWhiteSpace(v))
                                return v.Trim();
                        }
                        catch { }
                    }
                }
            }

            return "—";
        }

        public static void SetFallbackRevisionParams(Element elem, string value)
        {
            if (elem == null) return;
            string safeVal = value ?? string.Empty;
            foreach (string cname in AssemblyManagerHelpers.FallbackRevisionParamNames)
            {
                try
                {
                    Parameter p = elem.LookupParameter(cname);
                    if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String)
                        p.Set(safeVal);
                }
                catch { }
            }
        }

        public static (bool Applied, string SheetRevNum) ApplyRevisionToSheet(
            Revision targetRev,
            ViewSheet sheet,
            IList<Element> titleblocks,
            string revNumFallback)
        {
            bool applied = false;
            try
            {
                var currIds = sheet.GetAdditionalRevisionIds()?.ToList() ?? new List<ElementId>();
                long targetIdVal = targetRev.Id.Value;
                if (!currIds.Any(id => id.Value == targetIdVal))
                {
                    currIds.Add(targetRev.Id);
                    sheet.SetAdditionalRevisionIds(currIds);
                }
                applied = true;
            }
            catch { }

            string sheetRevNum = string.Empty;
            try
            {
                sheetRevNum = sheet.GetRevisionNumberOnSheet(targetRev.Id) ?? string.Empty;
            }
            catch { }

            if (string.IsNullOrWhiteSpace(sheetRevNum))
                sheetRevNum = revNumFallback ?? string.Empty;

            SetFallbackRevisionParams(sheet, sheetRevNum);
            if (titleblocks != null)
            {
                foreach (Element tb in titleblocks)
                    SetFallbackRevisionParams(tb, sheetRevNum);
            }

            return (applied, sheetRevNum);
        }

        public static List<ProjectRevisionInfo> CollectProjectRevisions(Document doc)
        {
            var result = new List<ProjectRevisionInfo>();
            if (doc == null) return result;

            try
            {
                List<Revision> revs = new FilteredElementCollector(doc)
                    .OfClass(typeof(Revision))
                    .Cast<Revision>()
                    .OrderBy(r => r.SequenceNumber)
                    .ToList();

                foreach (Revision r in revs)
                {
                    string rNum = string.Empty;
                    try
                    {
                        // Throws InvalidOperationException when project numbering is Per Sheet
                        rNum = r.RevisionNumber ?? string.Empty;
                    }
                    catch
                    {
                        rNum = string.Empty;
                    }

                    bool cloudVisHidden = false;
                    try
                    {
                        string visStr = r.Visibility.ToString();
                        if (!visStr.Contains("Cloud"))
                            cloudVisHidden = true;
                    }
                    catch { }

                    result.Add(new ProjectRevisionInfo
                    {
                        Id = r.Id.Value,
                        SequenceNumber = r.SequenceNumber,
                        RevisionNumber = rNum,
                        Description = r.Description ?? string.Empty,
                        RevisionDate = r.RevisionDate ?? string.Empty,
                        IsCloudVisibilityHidden = cloudVisHidden
                    });
                }
            }
            catch { }

            return result;
        }

        public static List<AssemblyRowItem> CollectAssemblyRows(Document doc)
        {
            var rows = new List<AssemblyRowItem>();
            if (doc == null) return rows;

            List<AssemblyInstance> assemblies = new FilteredElementCollector(doc)
                .OfClass(typeof(AssemblyInstance))
                .WhereElementIsNotElementType()
                .Cast<AssemblyInstance>()
                .ToList();

            if (assemblies.Count == 0)
                return rows;

            var asmViewsMap = new Dictionary<long, List<View>>();
            var asmSheetsMap = new Dictionary<long, List<ViewSheet>>();

            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).WhereElementIsNotElementType().Cast<View>())
            {
                try
                {
                    ElementId aid = v.AssociatedAssemblyInstanceId;
                    if (aid == null || aid == ElementId.InvalidElementId)
                        continue;

                    long aidVal = aid.Value;
                    if (v is ViewSheet sh)
                    {
                        if (!asmSheetsMap.TryGetValue(aidVal, out List<ViewSheet> sList))
                        {
                            sList = new List<ViewSheet>();
                            asmSheetsMap[aidVal] = sList;
                        }
                        sList.Add(sh);
                    }
                    else
                    {
                        if (!asmViewsMap.TryGetValue(aidVal, out List<View> vList))
                        {
                            vList = new List<View>();
                            asmViewsMap[aidVal] = vList;
                        }
                        vList.Add(v);
                    }
                }
                catch { }
            }

            var sheetTbMap = new Dictionary<long, List<Element>>();
            foreach (Element tb in new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsNotElementType())
            {
                try
                {
                    ElementId sid = tb.OwnerViewId;
                    if (sid == null || sid == ElementId.InvalidElementId) continue;
                    long sVal = sid.Value;
                    if (!sheetTbMap.TryGetValue(sVal, out List<Element> tbList))
                    {
                        tbList = new List<Element>();
                        sheetTbMap[sVal] = tbList;
                    }
                    tbList.Add(tb);
                }
                catch { }
            }

            var sortedAssemblies = assemblies
                .OrderBy(a =>
                {
                    Element at = doc.GetElement(a.GetTypeId());
                    string name = at != null ? GetTypeName(at) : GetTypeName(a);
                    return name ?? string.Empty;
                }, StringComparer.Ordinal)
                .ToList();

            foreach (AssemblyInstance asm in sortedAssemblies)
            {
                long aidVal = asm.Id.Value;
                List<View> views = asmViewsMap.TryGetValue(aidVal, out List<View> vl) ? vl : new List<View>();
                List<ViewSheet> sheets = asmSheetsMap.TryGetValue(aidVal, out List<ViewSheet> sl)
                    ? sl.OrderBy(s => s.SheetNumber ?? string.Empty, StringComparer.Ordinal).ToList()
                    : new List<ViewSheet>();

                var titleblocks = new List<Element>();
                var sheetBasics = new List<SheetBasicInfo>();
                foreach (ViewSheet sh in sheets)
                {
                    List<Element> shTbs = sheetTbMap.TryGetValue(sh.Id.Value, out List<Element> tbs) ? tbs : new List<Element>();
                    titleblocks.AddRange(shTbs);
                    sheetBasics.Add(new SheetBasicInfo
                    {
                        SheetId = sh.Id.Value,
                        SheetNumber = sh.SheetNumber ?? string.Empty,
                        SheetName = sh.Name ?? string.Empty,
                        CurrentRevision = GetSheetCurrentRevision(sh, shTbs.Count > 0 ? shTbs : titleblocks)
                    });
                }

                Element asmType = doc.GetElement(asm.GetTypeId());
                string asmName = asmType != null ? GetTypeName(asmType) : GetTypeName(asm);
                if (string.IsNullOrEmpty(asmName)) asmName = "Assembly";

                ICollection<ElementId> memberIds = asm.GetMemberIds();
                string levelName = string.Empty;
                foreach (ElementId mid in memberIds)
                {
                    Element m = doc.GetElement(mid);
                    if (m == null) continue;
                    Parameter pLvl = m.get_Parameter(BuiltInParameter.WALL_BASE_CONSTRAINT)
                        ?? m.get_Parameter(BuiltInParameter.LEVEL_PARAM);
                    if (pLvl != null)
                    {
                        Element lvlElem = doc.GetElement(pLvl.AsElementId());
                        if (lvlElem != null && !string.IsNullOrEmpty(lvlElem.Name))
                        {
                            levelName = lvlElem.Name;
                            break;
                        }
                    }
                }

                var row = new AssemblyRowItem
                {
                    AssemblyId = aidVal,
                    AssemblyName = asmName,
                    CategoryName = asm.Category?.Name ?? "Assembly",
                    LevelName = levelName,
                    MemberCount = memberIds.Count,
                    MemberIds = memberIds.Select(id => id.Value).ToList(),
                    ViewCount = views.Count,
                    ViewIds = views.Select(v => v.Id.Value).ToList(),
                    TitleBlockIds = titleblocks.Select(tb => tb.Id.Value).ToList(),
                    Sheets = sheetBasics,
                    IssueStatus = sheets.Count > 0 ? GetSheetIssueStatus(titleblocks) : "—"
                };
                row.RefreshComputedDisplay();
                rows.Add(row);
            }

            return rows;
        }

        public static AssemblyManagerFullSnapshot CollectFullSnapshot(UIDocument uidoc, bool sortAssemblyByName = true)
        {
            Document doc = uidoc?.Document;
            if (doc == null)
                return new AssemblyManagerFullSnapshot();

            List<ProjectRevisionInfo> projectRevs = CollectProjectRevisions(doc);
            List<AssemblyRowItem> asmRows = CollectAssemblyRows(doc);
            CloudAuditDataSnapshot cloudData = RevisionCloudAuditService.CollectAuditData(doc, projectRevs);
            DrawingRegisterSnapshot regData = DrawingRegisterService.CollectDrawingRegisterData(doc, sortAssemblyByName);

            var selIds = new HashSet<long>();
            try
            {
                ICollection<ElementId> curSel = uidoc.Selection?.GetElementIds();
                if (curSel != null)
                {
                    foreach (ElementId eid in curSel)
                        selIds.Add(eid.Value);
                }
            }
            catch { }

            return new AssemblyManagerFullSnapshot
            {
                AssemblyRows = asmRows,
                ProjectRevisions = projectRevs,
                CloudAuditData = cloudData,
                RegisterData = regData,
                SelectedElementIds = selIds
            };
        }
    }
}
