using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.AssemblyManager;

namespace HT.PrecastModel.Revit.AssemblyManager
{
    /// <summary>
    /// Tab 3 Drawing Register Revit scanner &amp; HPCE-standard Excel COM Exporter (zero NuGet dependencies).
    /// Exact C# port of drawing_register_core.py.
    /// </summary>
    public static class DrawingRegisterService
    {
        private static readonly string[] SheetLocationParamNames =
        {
            "LOCATION", "Location", "Sheet Level", "LEVEL", "Level", "Building Level"
        };

        public static string GetSheetLocationText(ViewSheet sheet)
        {
            if (sheet == null) return string.Empty;
            foreach (string pname in SheetLocationParamNames)
            {
                try
                {
                    Parameter p = sheet.LookupParameter(pname);
                    if (p != null && p.HasValue)
                    {
                        string val = p.AsString();
                        if (string.IsNullOrWhiteSpace(val))
                            val = p.AsValueString();
                        if (!string.IsNullOrWhiteSpace(val))
                            return val.Trim();
                    }
                }
                catch { }
            }
            return string.Empty;
        }

        public static DrawingRegisterSnapshot CollectDrawingRegisterData(Document doc, bool sortAssemblyByName = true)
        {
            if (doc == null)
                return new DrawingRegisterSnapshot();

            List<ViewSheet> sheets = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(s => !s.IsPlaceholder && !s.IsTemplate)
                .ToList();

            // Map TitleBlocks per Sheet once (O(N))
            var sheetTbMap = new Dictionary<long, List<Element>>();
            foreach (Element tb in new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsNotElementType())
            {
                try
                {
                    ElementId oid = tb.OwnerViewId;
                    if (oid == null || oid == ElementId.InvalidElementId) continue;
                    long oval = oid.Value;
                    if (!sheetTbMap.TryGetValue(oval, out List<Element> list))
                    {
                        list = new List<Element>();
                        sheetTbMap[oval] = list;
                    }
                    list.Add(tb);
                }
                catch { }
            }

            // Map AssemblyInstance names once
            var asmNameMap = new Dictionary<long, string>();
            foreach (AssemblyInstance a in new FilteredElementCollector(doc)
                .OfClass(typeof(AssemblyInstance))
                .WhereElementIsNotElementType()
                .Cast<AssemblyInstance>())
            {
                try
                {
                    string aname = a.Name ?? string.Empty;
                    if (string.IsNullOrEmpty(aname))
                    {
                        Element at = doc.GetElement(a.GetTypeId());
                        aname = AssemblyDataCollector.GetTypeName(at);
                    }
                    asmNameMap[a.Id.Value] = aname;
                }
                catch { }
            }

            // Collect Revisions ordered by SequenceNumber
            List<ProjectRevisionInfo> revList = AssemblyDataCollector.CollectProjectRevisions(doc);
            var revElemIds = revList.ToDictionary(r => r.Id, r => new ElementId(r.Id));

            var rows = new List<DrawingRegisterRowItem>();
            int normCnt = 0;
            int asmCnt = 0;
            var seenGroups = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (ViewSheet s in sheets)
            {
                long sidVal = s.Id.Value;
                string sNum = (s.SheetNumber ?? string.Empty).Trim();
                string sName = (s.Name ?? string.Empty).Trim();

                ElementId aid = s.AssociatedAssemblyInstanceId;
                bool isAsm = aid != null && aid != ElementId.InvalidElementId && aid.Value > 0;
                string asmName = string.Empty;
                if (isAsm)
                {
                    asmCnt++;
                    asmNameMap.TryGetValue(aid.Value, out asmName);
                }
                else
                {
                    normCnt++;
                }

                string locTxt = isAsm ? GetSheetLocationText(s) : string.Empty;
                var (grpOrder, grpTitle) = DrawingRegisterLogic.DetermineSheetGroup(sNum, sName, isAsm, locTxt);
                List<Element> tbs = sheetTbMap.TryGetValue(sidVal, out List<Element> tbList) ? tbList : new List<Element>();
                string issueStatus = AssemblyDataCollector.GetSheetIssueStatus(tbs);
                string currentRev = AssemblyDataCollector.GetSheetCurrentRevision(s, tbs);

                var revNumbersById = new Dictionary<long, string>();
                foreach (ProjectRevisionInfo rev in revList)
                {
                    string rnum = string.Empty;
                    try { rnum = s.GetRevisionNumberOnSheet(revElemIds[rev.Id]) ?? string.Empty; }
                    catch { }

                    if (!string.IsNullOrWhiteSpace(rnum))
                    {
                        revNumbersById[rev.Id] = rnum.Trim();
                        rev.SheetCount++;
                    }
                }

                string histStr = DrawingRegisterLogic.FormatRevHistoryDisplay(revList, revNumbersById, newestFirst: true);
                DrawingRegisterRowItem row = DrawingRegisterRowItem.Create(
                    sidVal, sNum, sName, isAsm, asmName, grpOrder, grpTitle,
                    issueStatus, currentRev, revNumbersById, histStr);
                rows.Add(row);

                if (!seenGroups.TryGetValue(row.GroupDisplay, out int existingOrder) || grpOrder < existingOrder)
                    seenGroups[row.GroupDisplay] = grpOrder;
            }

            foreach (ProjectRevisionInfo rev in revList)
                rev.ComboLabel = AssemblyManagerHelpers.FormatRegisterFilterRevisionLabel(rev);

            List<DrawingRegisterRowItem> sortedRows = DrawingRegisterLogic.SortSheetItems(rows, sortAssemblyByName);
            List<string> groupsOrdered = seenGroups.Keys
                .OrderBy(g => seenGroups[g])
                .ThenBy(g => g, StringComparer.Ordinal)
                .ToList();

            ProjectInfo projInfo = doc.ProjectInformation;
            string projName = !string.IsNullOrWhiteSpace(projInfo?.Name)
                ? projInfo.Name
                : (!string.IsNullOrWhiteSpace(doc.Title) ? doc.Title : "PROJECT");
            string projNumber = !string.IsNullOrWhiteSpace(projInfo?.Number)
                ? projInfo.Number
                : "PROJECT_NO";

            return new DrawingRegisterSnapshot
            {
                Rows = sortedRows,
                Revisions = revList,
                Groups = groupsOrdered,
                TotalSheets = sortedRows.Count,
                NormalSheets = normCnt,
                AssemblySheets = asmCnt,
                ActiveRevCount = revList.Count(r => r.SheetCount > 0 && !string.IsNullOrWhiteSpace(r.RevisionDate)),
                ProjectName = projName,
                ProjectNumber = projNumber
            };
        }

        /// <summary>
        /// Writes HPCE-standard Drawing Issue Register workbook (.xlsx) via late-bound Excel COM.
        /// Keeps HT.PrecastModel as a zero-dependency single DLL while matching drawing_register_core.py 1:1.
        /// </summary>
        public static void ExportDrawingRegisterXlsx(
            IList<DrawingRegisterRowItem> selectedRows,
            IList<ProjectRevisionInfo> revisions,
            string savePath,
            string projName,
            string projNumber)
        {
            Type excelType = Type.GetTypeFromProgID("Excel.Application");
            if (excelType == null)
            {
                throw new InvalidOperationException(
                    "Không tìm thấy Microsoft Excel trên máy tính. Vui lòng cài đặt MS Excel để sử dụng tính năng xuất .xlsx.");
            }

            dynamic excelApp = null;
            dynamic workbooks = null;
            dynamic wb = null;
            dynamic ws = null;

            try
            {
                excelApp = Activator.CreateInstance(excelType);
                excelApp.Visible = false;
                excelApp.DisplayAlerts = false;

                workbooks = excelApp.Workbooks;
                wb = workbooks.Add();
                ws = wb.ActiveSheet;
                ws.Name = "MAIN";

                ws.Cells.Font.Name = "MS Gothic";
                ws.Cells.Font.Size = 10;

                ws.Columns[1].ColumnWidth = 20.0;
                ws.Columns[2].ColumnWidth = 65.0;
                ws.Columns[3].ColumnWidth = 2.5;
                ws.Columns[4].ColumnWidth = 6.5;

                int numRevs = revisions.Count;
                int maxCol = Math.Max(4 + numRevs, 66);
                for (int c = 5; c <= maxCol; c++)
                    ws.Columns[c].ColumnWidth = 3.5;

                ws.Rows[1].RowHeight = 20.0;
                ws.Rows[2].RowHeight = 20.0;
                ws.Rows[3].RowHeight = 20.0;
                ws.Rows[4].RowHeight = 89.25;
                ws.Rows[5].RowHeight = 20.0;

                dynamic cellTitle = ws.Cells[1, 2];
                cellTitle.Value2 = "DRAWING ISSUE REGISTER";
                cellTitle.Font.Size = 20;
                cellTitle.Font.Bold = true;
                cellTitle.Font.Color = 7093532; // #1C3D6C (OLE BGR)

                dynamic cellPName = ws.Cells[1, 5];
                cellPName.Value2 = "PROJECT: " + (string.IsNullOrWhiteSpace(projName) ? "PROJECT" : projName.ToUpperInvariant());
                cellPName.Font.Bold = true;
                cellPName.Font.Size = 15;

                dynamic cellPNum = ws.Cells[2, 5];
                cellPNum.Value2 = "PROJECT NO.: " + (projNumber ?? string.Empty);
                cellPNum.Font.Bold = true;
                cellPNum.Font.Size = 15;

                dynamic hdrNo = ws.Cells[3, 1];
                hdrNo.Value2 = "DRAWING NO.";
                hdrNo.Font.Size = 12;
                hdrNo.Font.Bold = true;
                hdrNo.HorizontalAlignment = -4108; // xlCenter
                hdrNo.VerticalAlignment = -4108;

                dynamic hdrTitle = ws.Cells[3, 2];
                hdrTitle.Value2 = "TITLE";
                hdrTitle.Font.Size = 12;
                hdrTitle.Font.Bold = true;
                hdrTitle.HorizontalAlignment = -4108;
                hdrTitle.VerticalAlignment = -4108;

                int lastRevCol = Math.Max(5, 4 + numRevs);
                dynamic revHdrRange = ws.Range[ws.Cells[3, 5], ws.Cells[3, lastRevCol]];
                if (lastRevCol > 5)
                    revHdrRange.Merge();
                revHdrRange.Value2 = "R E V I S I O N S";
                revHdrRange.Font.Size = 12;
                revHdrRange.Font.Bold = true;
                revHdrRange.HorizontalAlignment = -4108;
                revHdrRange.VerticalAlignment = -4108;

                dynamic cellSubC = ws.Cells[4, 3];
                cellSubC.Value2 = "DD-MM-YY";
                cellSubC.Font.Size = 11;
                cellSubC.HorizontalAlignment = -4108;
                cellSubC.VerticalAlignment = -4108;

                dynamic cellSubD = ws.Cells[4, 4];
                cellSubD.Value2 = "Current Vision";
                cellSubD.Font.Size = 11;
                cellSubD.HorizontalAlignment = -4108;
                cellSubD.VerticalAlignment = -4108;
                cellSubD.WrapText = true;

                for (int i = 0; i < numRevs; i++)
                {
                    int cIdx = 5 + i;
                    dynamic cellDate = ws.Cells[4, cIdx];
                    var (isDt, dtVal, rawVal) = DrawingRegisterLogic.ParseRevisionDate(revisions[i].RevisionDate);
                    if (isDt)
                    {
                        cellDate.Value2 = dtVal.ToOADate();
                        cellDate.NumberFormat = "d/mm/yyyy";
                    }
                    else
                    {
                        cellDate.Value2 = rawVal;
                    }
                    cellDate.Orientation = -4171; // xlUpward
                    cellDate.HorizontalAlignment = -4108;
                    cellDate.VerticalAlignment = -4108;
                    cellDate.Font.Size = 11;
                    cellDate.Font.Bold = false;
                }

                int currentRow = 6;
                string lastGroup = null;
                string lookupEndCol = DrawingRegisterLogic.GetColumnLetter(maxCol);

                foreach (DrawingRegisterRowItem item in selectedRows)
                {
                    string grpTitle = item.GroupTitle ?? string.Empty;
                    if (!string.IsNullOrEmpty(grpTitle) && !string.Equals(grpTitle, lastGroup, StringComparison.Ordinal))
                    {
                        if (currentRow > 6)
                        {
                            ws.Rows[currentRow].RowHeight = 20.0;
                            currentRow++;
                        }

                        ws.Rows[currentRow].RowHeight = 20.0;
                        dynamic grpCell = ws.Cells[currentRow, 1];
                        grpCell.Value2 = grpTitle;
                        grpCell.Font.Size = 13;
                        grpCell.Font.Bold = true;
                        grpCell.HorizontalAlignment = -4108;
                        grpCell.VerticalAlignment = -4108;

                        dynamic grpRange = ws.Range[ws.Cells[currentRow, 1], ws.Cells[currentRow, lastRevCol]];
                        grpRange.Interior.Color = 11382189;

                        lastGroup = grpTitle;
                        currentRow++;
                    }

                    ws.Rows[currentRow].RowHeight = 20.0;

                    dynamic cellNum = ws.Cells[currentRow, 1];
                    cellNum.Value2 = item.Number ?? string.Empty;
                    cellNum.Font.Size = 13;
                    cellNum.HorizontalAlignment = -4108;
                    cellNum.VerticalAlignment = -4108;

                    dynamic cellName = ws.Cells[currentRow, 2];
                    cellName.Value2 = item.Name ?? string.Empty;
                    cellName.Font.Size = 13;
                    cellName.HorizontalAlignment = -4131; // xlLeft
                    cellName.VerticalAlignment = -4108;

                    string formulaStr = $"=LOOKUP(2,1/((E{currentRow}:{lookupEndCol}{currentRow}<>\"\")*(E{currentRow}:{lookupEndCol}{currentRow}<>0)),E{currentRow}:{lookupEndCol}{currentRow})";
                    dynamic cellCurr = ws.Cells[currentRow, 4];
                    cellCurr.Formula = formulaStr;
                    cellCurr.Font.Size = 13;
                    cellCurr.HorizontalAlignment = -4108;
                    cellCurr.VerticalAlignment = -4108;
                    cellCurr.Interior.Color = 14017275;

                    for (int i = 0; i < numRevs; i++)
                    {
                        int cIdx = 5 + i;
                        long rid = revisions[i].Id;
                        if (item.RevNumbersById != null &&
                            item.RevNumbersById.TryGetValue(rid, out string revNum) &&
                            !string.IsNullOrWhiteSpace(revNum))
                        {
                            dynamic cellRev = ws.Cells[currentRow, cIdx];
                            cellRev.Value2 = revNum;
                            cellRev.Font.Size = 13;
                            cellRev.HorizontalAlignment = -4108;
                            cellRev.VerticalAlignment = -4108;
                        }
                    }

                    currentRow++;
                }

                dynamic dataTableRange = ws.Range[ws.Cells[3, 1], ws.Cells[Math.Max(3, currentRow - 1), lastRevCol]];
                dataTableRange.Borders.LineStyle = 1; // xlContinuous
                dataTableRange.Borders.Weight = 2;    // xlThin
                dataTableRange.Borders.Color = 0;

                wb.SaveAs(savePath);
            }
            finally
            {
                if (wb != null)
                {
                    try { wb.Close(false); } catch { }
                    ReleaseCom(wb);
                }
                ReleaseCom(ws);
                ReleaseCom(workbooks);
                if (excelApp != null)
                {
                    try { excelApp.Quit(); } catch { }
                    ReleaseCom(excelApp);
                }
            }
        }

        private static void ReleaseCom(object obj)
        {
            if (obj == null) return;
            try
            {
                if (Marshal.IsComObject(obj))
                    Marshal.ReleaseComObject(obj);
            }
            catch { }
        }
    }
}
