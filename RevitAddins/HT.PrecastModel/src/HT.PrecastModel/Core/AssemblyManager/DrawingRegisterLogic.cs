using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HT.PrecastModel.Core.AssemblyManager
{
    /// <summary>
    /// Pure C# port of drawing_register_core.py:
    /// Natural sorting, floor/group classification, date parsing, filtering, active revisions,
    /// Excel column letter mapping, and UTF-8 BOM CSV exports (Tabs 2 & 3).
    /// </summary>
    public static class DrawingRegisterLogic
    {
        private static readonly Regex NaturalSplitRegex = new Regex(@"(\d+)", RegexOptions.Compiled);
        private static readonly Regex DateRegex = new Regex(@"^(\d{1,2})[\./\-](\d{1,2})[\./\-](\d{2,4})$", RegexOptions.Compiled);
        private static readonly Regex BasementNumRegex = new Regex(@"^B\d+(?:[-_\s]|$)", RegexOptions.Compiled);
        private static readonly Regex GroundFloorNumRegex = new Regex(@"(?:^|[-_\s])[A-Z]{0,2}GF(?=[A-Z0-9\-_\s]|$)", RegexOptions.Compiled);
        private static readonly Regex LevelNumRegex = new Regex(@"(?:^|[-_\s])[A-Z]{0,2}L(\d{1,2})(?=[A-Z\-_\s]|$)", RegexOptions.Compiled);
        private static readonly Regex LevelWordRegex = new Regex(@"\bLEVEL\s*(\d{1,2})\b", RegexOptions.Compiled);
        private static readonly Regex RoofNumRegex = new Regex(@"(?:^|[-_\s])[A-Z]{0,2}RF(?=[A-Z0-9\-_\s]|$)", RegexOptions.Compiled);

        public static readonly IComparer<string> NaturalStringComparer = new NaturalComparerImpl();

        private sealed class NaturalComparerImpl : IComparer<string>
        {
            public int Compare(string x, string y) => CompareNatural(x, y);
        }

        /// <summary>
        /// Natural string comparison so "A2" &lt; "A10" and "GFP002" &lt; "GFP010".
        /// </summary>
        public static int CompareNatural(string a, string b)
        {
            string sa = a ?? string.Empty;
            string sb = b ?? string.Empty;
            if (sa.Length == 0 && sb.Length == 0) return 0;
            if (sa.Length == 0) return -1;
            if (sb.Length == 0) return 1;

            string[] partsA = NaturalSplitRegex.Split(sa).Where(p => p.Length > 0).ToArray();
            string[] partsB = NaturalSplitRegex.Split(sb).Where(p => p.Length > 0).ToArray();

            int len = Math.Min(partsA.Length, partsB.Length);
            for (int i = 0; i < len; i++)
            {
                string pa = partsA[i];
                string pb = partsB[i];
                bool numA = char.IsDigit(pa[0]);
                bool numB = char.IsDigit(pb[0]);

                if (numA != numB)
                    return numA ? -1 : 1; // digits before text, matching Python (0, int) vs (1, 0, str)

                if (numA)
                {
                    if (long.TryParse(pa, out long va) && long.TryParse(pb, out long vb))
                    {
                        int cmp = va.CompareTo(vb);
                        if (cmp != 0) return cmp;
                    }
                    int strCmp = string.Compare(pa, pb, StringComparison.Ordinal);
                    if (strCmp != 0) return strCmp;
                }
                else
                {
                    int cmp = string.Compare(pa.ToLowerInvariant(), pb.ToLowerInvariant(), StringComparison.Ordinal);
                    if (cmp != 0) return cmp;
                }
            }

            return partsA.Length.CompareTo(partsB.Length);
        }

        /// <summary>
        /// Parse Revit RevisionDate (e.g. "30.09.26", "7/10/2026") to DateTime or raw string fallback.
        /// </summary>
        public static (bool IsDate, DateTime DateValue, string RawText) ParseRevisionDate(string dateStr)
        {
            if (string.IsNullOrWhiteSpace(dateStr))
                return (false, default, string.Empty);

            string s = dateStr.Trim();
            Match m = DateRegex.Match(s);
            if (m.Success)
            {
                try
                {
                    int d = int.Parse(m.Groups[1].Value);
                    int mo = int.Parse(m.Groups[2].Value);
                    int y = int.Parse(m.Groups[3].Value);
                    if (y < 100) y += 2000;
                    var dt = new DateTime(y, mo, d);
                    return (true, dt, s);
                }
                catch
                {
                    // Invalid calendar date (e.g. 31/02/2026) -> fallback to raw string
                }
            }

            return (false, default, s);
        }

        /// <summary>
        /// Classify ViewSheet floor/section group -> (SortOrder, GroupTitle).
        /// Exact port of determine_sheet_group in drawing_register_core.py.
        /// </summary>
        public static (int Order, string GroupTitle) DetermineSheetGroup(
            string sheetNumber,
            string sheetName,
            bool isAssembly = false,
            string locationText = "")
        {
            string sNum = (sheetNumber ?? string.Empty).Trim().ToUpperInvariant();
            string sName = (sheetName ?? string.Empty).Trim().ToUpperInvariant();
            string loc = (locationText ?? string.Empty).Trim().ToUpperInvariant();

            if (!isAssembly && (
                sNum.StartsWith("P", StringComparison.Ordinal) ||
                sNum.StartsWith("0", StringComparison.Ordinal) ||
                sName.Contains("MARKING") ||
                sName.Contains("GENERAL")))
            {
                return (0, string.Empty);
            }

            if (sName.Contains("BASEMENT") || loc.Contains("BASEMENT") || BasementNumRegex.IsMatch(sNum))
                return (1, "BASEMENT");

            if (GroundFloorNumRegex.IsMatch(sNum) || sName.Contains("GROUND") || loc.Contains("GROUND") || loc == "GF")
                return (2, "GROUND FLOOR");

            Match mLvNum = LevelNumRegex.Match(sNum);
            if (mLvNum.Success && int.TryParse(mLvNum.Groups[1].Value, out int lv1) && lv1 >= 1)
                return (2 + lv1, $"LEVEL {lv1}");

            Match mLvName = LevelWordRegex.Match(sName);
            if (mLvName.Success && int.TryParse(mLvName.Groups[1].Value, out int lv2) && lv2 >= 1)
                return (2 + lv2, $"LEVEL {lv2}");

            if (sNum.Length >= 1 && sNum[0] >= '1' && sNum[0] <= '8')
            {
                int lv3 = sNum[0] - '0';
                return (2 + lv3, $"LEVEL {lv3}");
            }

            Match mLvLoc = LevelWordRegex.Match(loc);
            if (mLvLoc.Success && int.TryParse(mLvLoc.Groups[1].Value, out int lv4) && lv4 >= 1)
                return (2 + lv4, $"LEVEL {lv4}");

            if (sName.Contains("ROOF") || loc.Contains("ROOF") || RoofNumRegex.IsMatch(sNum))
                return (100, "ROOF");

            return (101, "OTHER SHEETS");
        }

        public static List<DrawingRegisterRowItem> SortSheetItems(
            IEnumerable<DrawingRegisterRowItem> items,
            bool sortAssemblyByName = true)
        {
            var list = items != null ? items.ToList() : new List<DrawingRegisterRowItem>();
            list.Sort((a, b) =>
            {
                int cmp = a.Order.CompareTo(b.Order);
                if (cmp != 0) return cmp;

                int rankA = (sortAssemblyByName && a.IsAssembly) ? 1 : 0;
                int rankB = (sortAssemblyByName && b.IsAssembly) ? 1 : 0;
                cmp = rankA.CompareTo(rankB);
                if (cmp != 0) return cmp;

                if (rankA == 1)
                {
                    cmp = CompareNatural(a.Name, b.Name);
                    if (cmp != 0) return cmp;
                    return CompareNatural(a.Number, b.Number);
                }

                cmp = CompareNatural(a.Number, b.Number);
                if (cmp != 0) return cmp;
                return CompareNatural(a.Name, b.Name);
            });
            return list;
        }

        public static List<DrawingRegisterRowItem> FilterRegisterRows(
            IEnumerable<DrawingRegisterRowItem> rows,
            string kindFilter = "all",
            string groupFilter = null,
            string issueFilter = "all",
            long? revIdFilter = null,
            string query = "",
            bool sortAssemblyByName = true,
            bool onlyChecked = false)
        {
            if (rows == null) return new List<DrawingRegisterRowItem>();
            string[] tokens = (query ?? string.Empty)
                .Trim()
                .ToLowerInvariant()
                .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

            var filtered = new List<DrawingRegisterRowItem>();
            foreach (DrawingRegisterRowItem r in rows)
            {
                if (onlyChecked && !r.IsChecked)
                    continue;
                if (kindFilter == "normal" && r.IsAssembly)
                    continue;
                if (kindFilter == "assembly" && !r.IsAssembly)
                    continue;
                if (!string.IsNullOrEmpty(groupFilter) && !string.Equals(r.GroupDisplay, groupFilter, StringComparison.Ordinal))
                    continue;

                if (issueFilter == "unmarked")
                {
                    if (r.IssueStatus != "Chưa tick" && r.IssueStatus != "—" && !string.IsNullOrEmpty(r.IssueStatus))
                        continue;
                }
                else if (issueFilter != "all" && !string.Equals(r.IssueStatus, issueFilter, StringComparison.Ordinal))
                {
                    continue;
                }

                if (revIdFilter.HasValue && !r.RevIdsPresent.Contains(revIdFilter.Value))
                    continue;

                if (tokens.Length > 0)
                {
                    bool allMatch = true;
                    foreach (string tok in tokens)
                    {
                        if (!r.SearchBlob.Contains(tok))
                        {
                            allMatch = false;
                            break;
                        }
                    }
                    if (!allMatch) continue;
                }

                filtered.Add(r);
            }

            return SortSheetItems(filtered, sortAssemblyByName);
        }

        public static string FormatRevHistoryDisplay(
            IEnumerable<ProjectRevisionInfo> revisions,
            IDictionary<long, string> revNumbersById,
            bool newestFirst = true)
        {
            if (revNumbersById == null || revNumbersById.Count == 0 || revisions == null)
                return "—";

            IEnumerable<ProjectRevisionInfo> ordered = newestFirst
                ? revisions.OrderByDescending(r => r.SequenceNumber)
                : revisions.OrderBy(r => r.SequenceNumber);

            var parts = new List<string>();
            foreach (ProjectRevisionInfo rev in ordered)
            {
                if (!revNumbersById.TryGetValue(rev.Id, out string rawNum) || string.IsNullOrWhiteSpace(rawNum))
                    continue;
                string numClean = rawNum.Trim();
                string dt = (rev.RevisionDate ?? string.Empty).Trim();
                parts.Add(!string.IsNullOrEmpty(dt)
                    ? $"{numClean} ({dt})"
                    : $"{numClean} [Seq {rev.SequenceNumber}]");
            }

            return parts.Count > 0 ? string.Join(", ", parts) : "—";
        }

        public static List<ProjectRevisionInfo> ResolveActiveRevisions(
            IEnumerable<ProjectRevisionInfo> revisions,
            IEnumerable<DrawingRegisterRowItem> selectedRows,
            bool dropUnused = true)
        {
            if (revisions == null) return new List<ProjectRevisionInfo>();
            List<DrawingRegisterRowItem> rowList = selectedRows?.ToList() ?? new List<DrawingRegisterRowItem>();

            var datedRevs = new List<ProjectRevisionInfo>();
            foreach (ProjectRevisionInfo r in revisions.OrderBy(x => x.SequenceNumber))
            {
                if (string.IsNullOrWhiteSpace(r.RevisionDate))
                    continue;

                int cnt = 0;
                foreach (DrawingRegisterRowItem row in rowList)
                {
                    if (row.RevNumbersById != null &&
                        row.RevNumbersById.TryGetValue(r.Id, out string val) &&
                        !string.IsNullOrWhiteSpace(val))
                    {
                        cnt++;
                    }
                }

                ProjectRevisionInfo copy = r.Clone();
                copy.SheetCount = cnt;
                datedRevs.Add(copy);
            }

            if (dropUnused && datedRevs.Any(r => r.SheetCount > 0))
                return datedRevs.Where(r => r.SheetCount > 0).ToList();

            return datedRevs;
        }

        /// <summary>
        /// 1-based column index -> Excel column letters (1 -> A, 26 -> Z, 27 -> AA, 66 -> BN).
        /// </summary>
        public static string GetColumnLetter(int colIdx)
        {
            if (colIdx <= 0) return "A";
            var sb = new StringBuilder();
            int n = colIdx;
            while (n > 0)
            {
                int rem = (n - 1) % 26;
                sb.Insert(0, (char)('A' + rem));
                n = (n - 1) / 26;
            }
            return sb.ToString();
        }

        public static string CsvEscape(string val)
        {
            string s = (val ?? string.Empty).Replace("\"", "\"\"");
            return $"\"{s}\"";
        }

        public static void ExportDrawingRegisterCsv(
            IList<DrawingRegisterRowItem> selectedRows,
            IList<ProjectRevisionInfo> revisions,
            string savePath)
        {
            var baseHeaders = new List<string>
            {
                "Nhóm / Tầng",
                "Sheet Number",
                "Tên Sheet",
                "Loại",
                "Assembly",
                "Giai Đoạn (Issue)",
                "Current Rev"
            };

            foreach (ProjectRevisionInfo rev in revisions)
            {
                string dt = (rev.RevisionDate ?? string.Empty).Trim();
                baseHeaders.Add(!string.IsNullOrEmpty(dt)
                    ? $"Rev [Seq {rev.SequenceNumber:D2}] ({dt})"
                    : $"Rev [Seq {rev.SequenceNumber:D2}]");
            }

            var sb = new StringBuilder();
            sb.Append(string.Join(",", baseHeaders.Select(CsvEscape))).Append("\r\n");

            foreach (DrawingRegisterRowItem r in selectedRows)
            {
                var cols = new List<string>
                {
                    r.GroupDisplay,
                    r.SheetNumber,
                    r.SheetName,
                    r.TypeLabel,
                    r.AssemblyName,
                    r.IssueStatus,
                    r.CurrentRev
                };

                foreach (ProjectRevisionInfo rev in revisions)
                {
                    string val = (r.RevNumbersById != null && r.RevNumbersById.TryGetValue(rev.Id, out string v)) ? v : string.Empty;
                    cols.Add(val);
                }

                sb.Append(string.Join(",", cols.Select(CsvEscape))).Append("\r\n");
            }

            File.WriteAllText(savePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        public static void ExportCloudAuditCsv(
            IList<CloudAuditRowItem> rows,
            string savePath)
        {
            string[] headers =
            {
                "Sheet Number",
                "Tên Sheet",
                "Assembly",
                "Số Cloud / Cloud ID",
                "Revision (Từ Cloud)",
                "Rev Tick Tay / Ngày",
                "Vị Trí Cloud (Owner View)",
                "Mark / Comments",
                "Trạng Thái Kiểm Soát"
            };

            var sb = new StringBuilder();
            sb.Append(string.Join(",", headers.Select(CsvEscape))).Append("\r\n");

            foreach (CloudAuditRowItem r in rows)
            {
                string[] cols =
                {
                    r.SheetNumber,
                    r.SheetName,
                    r.AssemblyName,
                    r.CloudCountDisplay,
                    r.CloudRevisionsDisplay,
                    r.ManualRevisionsDisplay,
                    r.OwnerViewsDisplay,
                    r.CommentsAndMarkDisplay,
                    r.AuditStatusText
                };
                sb.Append(string.Join(",", cols.Select(CsvEscape))).Append("\r\n");
            }

            File.WriteAllText(savePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
    }
}
