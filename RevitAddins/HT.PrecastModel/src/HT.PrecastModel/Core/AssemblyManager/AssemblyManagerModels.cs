using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace HT.PrecastModel.Core.AssemblyManager
{
    public abstract class CheckableRowBase : INotifyPropertyChanged
    {
        private bool _isChecked;

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked == value) return;
                _isChecked = value;
                OnPropertyChanged(nameof(IsChecked));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public void RaiseAllChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public sealed class ProjectRevisionInfo
    {
        public long Id { get; set; }
        public int SequenceNumber { get; set; }
        public string RevisionNumber { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string RevisionDate { get; set; } = string.Empty;
        public int SheetCount { get; set; }
        public bool IsCloudVisibilityHidden { get; set; }

        public string ShortLabel { get; set; } = string.Empty;
        public string ComboLabel { get; set; } = string.Empty;

        public ProjectRevisionInfo Clone()
        {
            return new ProjectRevisionInfo
            {
                Id = Id,
                SequenceNumber = SequenceNumber,
                RevisionNumber = RevisionNumber,
                Description = Description,
                RevisionDate = RevisionDate,
                SheetCount = SheetCount,
                IsCloudVisibilityHidden = IsCloudVisibilityHidden,
                ShortLabel = ShortLabel,
                ComboLabel = ComboLabel
            };
        }
    }

    public sealed class SheetBasicInfo
    {
        public long SheetId { get; set; }
        public string SheetNumber { get; set; } = string.Empty;
        public string SheetName { get; set; } = string.Empty;
        public string CurrentRevision { get; set; } = "—";
    }

    /// <summary>
    /// Tab 1 row model — represents one Precast AssemblyInstance and its associated Views/Sheets/TitleBlocks.
    /// </summary>
    public sealed class AssemblyRowItem : CheckableRowBase
    {
        public long AssemblyId { get; set; }
        public string AssemblyName { get; set; } = "Assembly";
        public string CategoryName { get; set; } = "Assembly";
        public string LevelName { get; set; } = string.Empty;
        public int MemberCount { get; set; }
        public int ViewCount { get; set; }

        public List<long> MemberIds { get; set; } = new List<long>();
        public List<long> ViewIds { get; set; } = new List<long>();
        public List<long> TitleBlockIds { get; set; } = new List<long>();
        public List<SheetBasicInfo> Sheets { get; set; } = new List<SheetBasicInfo>();

        public int SheetCount { get; private set; }
        public bool HasSheet { get; private set; }
        public bool IsMultiSheet { get; private set; }

        public string SheetCountDisplay { get; private set; } = "0";
        public string SheetNumber { get; private set; } = "(Chưa có)";
        public string SheetName { get; private set; } = "—";
        public string CurrentRevision { get; private set; } = "—";
        public string IssueStatus { get; set; } = "—";
        public bool IsIFC { get; private set; }
        public bool IsIFA { get; private set; }
        public bool IsPREP { get; private set; }
        public string StatusText { get; private set; } = "Chưa có View";

        public List<long> GetSheetIds() => Sheets.Select(s => s.SheetId).ToList();

        public void RefreshComputedDisplay()
        {
            Sheets = Sheets
                .Where(s => s != null)
                .OrderBy(s => s.SheetNumber ?? string.Empty, StringComparer.Ordinal)
                .ToList();

            SheetCount = Sheets.Count;
            HasSheet = SheetCount > 0;
            IsMultiSheet = SheetCount >= 2;
            SheetCountDisplay = SheetCount >= 2 ? $"📑 {SheetCount} Sheets" : SheetCount.ToString();

            if (HasSheet)
            {
                SheetNumber = string.Join(", ", Sheets.Select(s => s.SheetNumber ?? string.Empty));

                var uniqueNames = new List<string>();
                foreach (SheetBasicInfo s in Sheets)
                {
                    string sn = s.SheetName ?? string.Empty;
                    if (!uniqueNames.Contains(sn))
                        uniqueNames.Add(sn);
                }
                SheetName = string.Join(" | ", uniqueNames);

                var uniqueRevs = new List<string>();
                foreach (SheetBasicInfo s in Sheets)
                {
                    string rv = string.IsNullOrWhiteSpace(s.CurrentRevision) ? "—" : s.CurrentRevision;
                    if (!uniqueRevs.Contains(rv))
                        uniqueRevs.Add(rv);
                }
                CurrentRevision = uniqueRevs.Count > 0 ? string.Join(", ", uniqueRevs) : "—";

                IsIFC = string.Equals(IssueStatus, "IFC", StringComparison.Ordinal);
                IsIFA = string.Equals(IssueStatus, "IFA", StringComparison.Ordinal);
                IsPREP = string.Equals(IssueStatus, "PREPARATION", StringComparison.Ordinal);

                string stageLabel = (IsIFC || IsIFA || IsPREP) ? IssueStatus : "Chưa tick";
                StatusText = SheetCount >= 2
                    ? $"📑 Đã có {SheetCount} Sheets ({stageLabel})"
                    : $"Đã có Sheet ({stageLabel})";
            }
            else
            {
                SheetNumber = "(Chưa có)";
                SheetName = "—";
                CurrentRevision = "—";
                IssueStatus = "—";
                IsIFC = false;
                IsIFA = false;
                IsPREP = false;
                StatusText = ViewCount > 0 ? "Thiếu Sheet" : "Chưa có View";
            }

            RaiseAllChanged();
        }
    }

    /// <summary>
    /// Individual RevisionCloud metadata collected from Revit for Tab 2 audit.
    /// </summary>
    public sealed class CloudItemInfo
    {
        public long CloudId { get; set; }
        public long RevId { get; set; } = -1;
        public int RevSeq { get; set; }
        public string RevShortLabel { get; set; } = "Rev ?";
        public string RevFullLabel { get; set; } = "Rev ?";
        public string RevDate { get; set; } = string.Empty;
        public long OwnerViewId { get; set; } = -1;
        public string OwnerViewLabel { get; set; } = "(View không xác định)";
        public List<long> SheetIds { get; set; } = new List<long>();
        public string SheetNumbersStr { get; set; } = string.Empty;
        public string SheetNamesStr { get; set; } = string.Empty;
        public string AssemblyName { get; set; } = "—";
        public string MarkStr { get; set; } = string.Empty;
        public string CommentStr { get; set; } = string.Empty;
        public string MarkCommentStr { get; set; } = string.Empty;
        public bool IsOrphan { get; set; }
        public bool IsHidden { get; set; }
        public bool IsOnMultiRevSheet { get; set; }

        public CloudItemInfo CloneWithLabels(string shortLabel, string fullLabel)
        {
            return new CloudItemInfo
            {
                CloudId = CloudId,
                RevId = RevId,
                RevSeq = RevSeq,
                RevShortLabel = shortLabel,
                RevFullLabel = fullLabel,
                RevDate = RevDate,
                OwnerViewId = OwnerViewId,
                OwnerViewLabel = OwnerViewLabel,
                SheetIds = new List<long>(SheetIds),
                SheetNumbersStr = SheetNumbersStr,
                SheetNamesStr = SheetNamesStr,
                AssemblyName = AssemblyName,
                MarkStr = MarkStr,
                CommentStr = CommentStr,
                MarkCommentStr = MarkCommentStr,
                IsOrphan = IsOrphan,
                IsHidden = IsHidden,
                IsOnMultiRevSheet = IsOnMultiRevSheet
            };
        }
    }

    /// <summary>
    /// Tab 2 row model — supports both "Theo Sheet" (IsSheetMode=true) and "Từng Cloud" (IsSheetMode=false).
    /// </summary>
    public sealed class CloudAuditRowItem : CheckableRowBase
    {
        public bool IsSheetMode { get; set; }
        public bool IsOrphanBucket { get; set; }
        public long SheetId { get; set; } = -1;
        public long CloudId { get; set; } = -1;
        public long CloudRevId { get; set; } = -1;
        public long OwnerViewId { get; set; } = -1;
        public List<long> SheetIds { get; set; } = new List<long>();
        public List<CloudItemInfo> CloudItems { get; set; } = new List<CloudItemInfo>();
        public HashSet<long> CloudRevIds { get; set; } = new HashSet<long>();
        public HashSet<long> ManualRevIds { get; set; } = new HashSet<long>();

        public string SheetNumber { get; set; } = string.Empty;
        public string SheetName { get; set; } = string.Empty;
        public string AssemblyName { get; set; } = "—";
        public bool IsAssemblyRelated { get; set; }
        public int CloudCount { get; set; }
        public bool HasClouds { get; set; }
        public string CloudCountDisplay { get; set; } = "0";
        public string CloudRevisionsDisplay { get; set; } = "—";
        public string ManualRevisionsDisplay { get; set; } = "—";
        public string OwnerViewsDisplay { get; set; } = "—";
        public string CommentsAndMarkDisplay { get; set; } = "—";
        public int HiddenCloudCount { get; set; }
        public bool HasManualNoCloud { get; set; }
        public bool IsMultiRevCloud { get; set; }
        public bool HasOrphanOrHidden { get; set; }
        public bool HasNoCloudAndNoRev { get; set; }
        public string AuditStatusText { get; set; } = string.Empty;

        public bool MatchesRevId(long? revId)
        {
            if (!revId.HasValue) return true;
            if (IsSheetMode)
                return CloudRevIds.Contains(revId.Value) || ManualRevIds.Contains(revId.Value);
            return CloudRevId == revId.Value;
        }

        public List<long> GetTargetCloudIds(long? filterRevId = null)
        {
            if (IsSheetMode)
            {
                var ids = new List<long>();
                foreach (CloudItemInfo c in CloudItems)
                {
                    if (filterRevId.HasValue && c.RevId != filterRevId.Value)
                        continue;
                    ids.Add(c.CloudId);
                }
                return ids;
            }

            if (filterRevId.HasValue && CloudRevId != filterRevId.Value)
                return new List<long>();
            return CloudId > 0 ? new List<long> { CloudId } : new List<long>();
        }

        public List<long> GetTargetSheetIds()
        {
            if (IsSheetMode)
                return SheetId > 0 ? new List<long> { SheetId } : new List<long>();
            return new List<long>(SheetIds);
        }

        public (long OwnerViewId, long SheetId, List<long> SameViewCloudIds) GetZoomTarget(long? filterRevId = null)
        {
            if (!IsSheetMode)
            {
                long firstSheet = SheetIds.Count > 0 ? SheetIds[0] : -1;
                var list = CloudId > 0 ? new List<long> { CloudId } : new List<long>();
                return (OwnerViewId, firstSheet, list);
            }

            List<CloudItemInfo> candidates = CloudItems
                .Where(c => !filterRevId.HasValue || c.RevId == filterRevId.Value)
                .ToList();
            if (candidates.Count == 0)
                candidates = CloudItems;

            if (candidates.Count > 0)
            {
                long targetViewId = candidates[0].OwnerViewId;
                List<long> sameViewIds = candidates
                    .Where(c => c.OwnerViewId == targetViewId)
                    .Select(c => c.CloudId)
                    .ToList();
                return (targetViewId, SheetId, sameViewIds);
            }

            return (SheetId, SheetId, new List<long>());
        }

        public static CloudAuditRowItem CreateSheetModeRow(
            long sheetId,
            string sheetNumber,
            string sheetName,
            string asmName,
            List<CloudItemInfo> cloudItems,
            List<ProjectRevisionInfo> manualOnlyRevs,
            bool isOrphanBucket = false,
            string orphanViewName = "")
        {
            var row = new CloudAuditRowItem
            {
                IsSheetMode = true,
                IsOrphanBucket = isOrphanBucket,
                SheetId = sheetId,
                CloudItems = cloudItems != null ? new List<CloudItemInfo>(cloudItems) : new List<CloudItemInfo>(),
                SheetNumber = isOrphanBucket ? "⚠️ (Chưa lên Sheet)" : (sheetNumber ?? string.Empty),
                SheetName = isOrphanBucket
                    ? $"View: {(string.IsNullOrWhiteSpace(orphanViewName) ? "Chưa đặt lên Sheet" : orphanViewName)}"
                    : (sheetName ?? string.Empty),
                AssemblyName = string.IsNullOrWhiteSpace(asmName) ? "—" : asmName
            };
            row.IsAssemblyRelated = !string.IsNullOrWhiteSpace(row.AssemblyName) && row.AssemblyName != "—";
            if (sheetId > 0) row.SheetIds.Add(sheetId);

            row.CloudCount = row.CloudItems.Count;
            row.HasClouds = row.CloudCount > 0;
            row.CloudCountDisplay = row.CloudCount > 0
                ? $"☁️ {row.CloudCount} Cloud{(row.CloudCount > 1 ? "s" : string.Empty)}"
                : "0";

            // Aggregate Cloud Revisions newest -> oldest by SequenceNumber
            var revCounts = new Dictionary<long, int>();
            var revOrder = new List<long>();
            var revLabels = new Dictionary<long, string>();
            var revSeqs = new Dictionary<long, int>();

            foreach (CloudItemInfo c in row.CloudItems)
            {
                if (!revCounts.ContainsKey(c.RevId))
                {
                    revCounts[c.RevId] = 0;
                    revOrder.Add(c.RevId);
                    revLabels[c.RevId] = c.RevShortLabel;
                    revSeqs[c.RevId] = c.RevSeq;
                }
                revCounts[c.RevId]++;
            }

            List<long> revOrderDesc = revOrder.OrderByDescending(rid => revSeqs[rid]).ToList();
            row.CloudRevIds = new HashSet<long>(revOrder);
            row.IsMultiRevCloud = row.CloudRevIds.Count >= 2;
            row.CloudRevisionsDisplay = revOrderDesc.Count > 0
                ? string.Join(", ", revOrderDesc.Select(rid => $"{revLabels[rid]} ({revCounts[rid]})"))
                : "—";

            // Manual revisions without clouds (newest -> oldest)
            List<ProjectRevisionInfo> manualList = manualOnlyRevs ?? new List<ProjectRevisionInfo>();
            row.ManualRevIds = new HashSet<long>(manualList.Select(r => r.Id));
            row.HasManualNoCloud = row.ManualRevIds.Count > 0;
            if (manualList.Count > 0)
            {
                var sortedManual = manualList.OrderByDescending(r => r.SequenceNumber).ToList();
                row.ManualRevisionsDisplay = "⚠️ " + string.Join(", ", sortedManual.Select(r => r.ShortLabel));
            }
            else
            {
                row.ManualRevisionsDisplay = "—";
            }

            // Owner views display
            var viewCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var viewOrder = new List<string>();
            foreach (CloudItemInfo c in row.CloudItems)
            {
                string vl = c.OwnerViewLabel ?? string.Empty;
                if (!viewCounts.ContainsKey(vl))
                {
                    viewCounts[vl] = 0;
                    viewOrder.Add(vl);
                }
                viewCounts[vl]++;
            }
            row.OwnerViewsDisplay = viewOrder.Count > 0
                ? string.Join(", ", viewOrder.Select(vl => viewCounts[vl] > 1 ? $"{vl} ({viewCounts[vl]})" : vl))
                : "—";

            // Mark & Comments
            var notes = new List<string>();
            foreach (CloudItemInfo c in row.CloudItems)
            {
                if (!string.IsNullOrEmpty(c.MarkCommentStr) && !notes.Contains(c.MarkCommentStr))
                    notes.Add(c.MarkCommentStr);
            }
            row.CommentsAndMarkDisplay = notes.Count > 0 ? string.Join(" | ", notes) : "—";

            row.HiddenCloudCount = row.CloudItems.Count(c => c.IsHidden);
            row.HasOrphanOrHidden = row.IsOrphanBucket || row.HiddenCloudCount > 0;
            row.HasNoCloudAndNoRev = !row.HasClouds && !row.HasManualNoCloud && !row.IsOrphanBucket;

            if (row.IsOrphanBucket)
                row.AuditStatusText = $"🚨 Cloud ở View chưa lên Sheet ({row.CloudCount})";
            else if (row.HiddenCloudCount > 0)
                row.AuditStatusText = $"🚨 Có {row.HiddenCloudCount} Cloud đang bị Ẩn (Hidden)!";
            else if (row.HasClouds && row.HasManualNoCloud)
                row.AuditStatusText = "⚠️ Có Cloud + Có Rev tick tay lẻ";
            else if (row.HasManualNoCloud && !row.HasClouds)
                row.AuditStatusText = "⚠️ Tick Rev nhưng KHÔNG có Cloud!";
            else if (row.IsMultiRevCloud)
                row.AuditStatusText = $"🔀 Đang có {row.CloudRevIds.Count} đợt Rev Cloud";
            else if (row.HasClouds)
                row.AuditStatusText = $"✅ Hợp lệ ({row.CloudCount} Cloud)";
            else
                row.AuditStatusText = "⚪ Không có Cloud";

            return row;
        }

        public static CloudAuditRowItem CreateDetailModeRow(CloudItemInfo info)
        {
            var row = new CloudAuditRowItem
            {
                IsSheetMode = false,
                IsOrphanBucket = info.IsOrphan,
                CloudId = info.CloudId,
                CloudRevId = info.RevId,
                OwnerViewId = info.OwnerViewId,
                SheetIds = new List<long>(info.SheetIds),
                SheetId = info.SheetIds.Count > 0 ? info.SheetIds[0] : -1,
                SheetNumber = info.SheetNumbersStr ?? string.Empty,
                SheetName = info.SheetNamesStr ?? string.Empty,
                AssemblyName = string.IsNullOrWhiteSpace(info.AssemblyName) ? "—" : info.AssemblyName,
                CloudCount = 1,
                HasClouds = true,
                CloudCountDisplay = $"#{info.CloudId}",
                CloudRevisionsDisplay = info.RevFullLabel ?? "—",
                ManualRevisionsDisplay = !string.IsNullOrWhiteSpace(info.RevDate) ? $"Ngày: {info.RevDate}" : "—",
                OwnerViewsDisplay = info.OwnerViewLabel ?? "—",
                CommentsAndMarkDisplay = string.IsNullOrWhiteSpace(info.MarkCommentStr) ? "—" : info.MarkCommentStr,
                HasManualNoCloud = false,
                IsMultiRevCloud = info.IsOnMultiRevSheet,
                HasOrphanOrHidden = info.IsOrphan || info.IsHidden,
                HasNoCloudAndNoRev = false
            };

            row.IsAssemblyRelated = !string.IsNullOrWhiteSpace(row.AssemblyName) && row.AssemblyName != "—";
            row.CloudRevIds.Add(info.RevId);

            if (info.IsOrphan && info.IsHidden)
                row.AuditStatusText = "🚨 Cloud Mồ côi & Đang bị Ẩn!";
            else if (info.IsOrphan)
                row.AuditStatusText = "🚨 Cloud ở View chưa đặt lên Sheet!";
            else if (info.IsHidden)
                row.AuditStatusText = "🚨 Cloud đang bị Ẩn (Hidden in View)!";
            else
                row.AuditStatusText = "✅ Đã đặt trên Sheet";

            return row;
        }
    }

    public sealed class CloudAuditDataSnapshot
    {
        public List<CloudAuditRowItem> SheetRows { get; set; } = new List<CloudAuditRowItem>();
        public List<CloudAuditRowItem> CloudRows { get; set; } = new List<CloudAuditRowItem>();
        public int TotalSheets { get; set; }
        public int SheetsWithCloud { get; set; }
        public int TotalClouds { get; set; }
        public int SheetsManualNoCloud { get; set; }
        public int OrphanOrHiddenClouds { get; set; }
    }

    /// <summary>
    /// Tab 3 row model — represents one ViewSheet (Normal or Assembly) in the Drawing Register.
    /// </summary>
    public sealed class DrawingRegisterRowItem : CheckableRowBase
    {
        public long SheetId { get; set; }
        public string Number { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public bool IsAssembly { get; set; }
        public int Order { get; set; }
        public string GroupTitle { get; set; } = string.Empty;

        public string SheetNumber { get; set; } = string.Empty;
        public string SheetName { get; set; } = "(Không tên)";
        public string AssemblyName { get; set; } = "—";
        public string TypeLabel { get; set; } = "Thường";
        public string GroupDisplay { get; set; } = "CHUNG / MARKING";
        public string IssueStatus { get; set; } = "—";
        public string CurrentRev { get; set; } = "—";
        public Dictionary<long, string> RevNumbersById { get; set; } = new Dictionary<long, string>();
        public HashSet<long> RevIdsPresent { get; set; } = new HashSet<long>();
        public string RevHistoryDisplay { get; set; } = "—";
        public string SearchBlob { get; set; } = string.Empty;

        public static DrawingRegisterRowItem Create(
            long sheetId,
            string number,
            string name,
            bool isAssembly,
            string asmName,
            int order,
            string groupTitle,
            string issueStatus,
            string currentRev,
            Dictionary<long, string> revNumbersById,
            string revHistoryDisplay)
        {
            string num = number ?? string.Empty;
            string nm = name ?? string.Empty;
            string grp = groupTitle ?? string.Empty;

            var row = new DrawingRegisterRowItem
            {
                SheetId = sheetId,
                Number = num,
                Name = nm,
                IsAssembly = isAssembly,
                Order = order,
                GroupTitle = grp,
                SheetNumber = num,
                SheetName = string.IsNullOrEmpty(nm) ? "(Không tên)" : nm,
                AssemblyName = string.IsNullOrEmpty(asmName) ? "—" : asmName,
                TypeLabel = isAssembly ? "Assembly" : "Thường",
                GroupDisplay = string.IsNullOrEmpty(grp) ? "CHUNG / MARKING" : grp,
                IssueStatus = string.IsNullOrEmpty(issueStatus) ? "—" : issueStatus,
                CurrentRev = string.IsNullOrEmpty(currentRev) ? "—" : currentRev,
                RevNumbersById = revNumbersById != null
                    ? new Dictionary<long, string>(revNumbersById)
                    : new Dictionary<long, string>(),
                RevHistoryDisplay = string.IsNullOrEmpty(revHistoryDisplay) ? "—" : revHistoryDisplay
            };

            row.RevIdsPresent = new HashSet<long>(row.RevNumbersById.Keys);
            row.SearchBlob = $"{row.SheetNumber} {row.SheetName} {row.AssemblyName} {row.GroupDisplay} {row.IssueStatus} {row.CurrentRev} {row.RevHistoryDisplay}".ToLowerInvariant();
            return row;
        }
    }

    public sealed class DrawingRegisterSnapshot
    {
        public List<DrawingRegisterRowItem> Rows { get; set; } = new List<DrawingRegisterRowItem>();
        public List<ProjectRevisionInfo> Revisions { get; set; } = new List<ProjectRevisionInfo>();
        public List<string> Groups { get; set; } = new List<string>();
        public int TotalSheets { get; set; }
        public int NormalSheets { get; set; }
        public int AssemblySheets { get; set; }
        public int ActiveRevCount { get; set; }
        public string ProjectName { get; set; } = "PROJECT";
        public string ProjectNumber { get; set; } = "PROJECT_NO";
    }

    public sealed class AssemblyManagerFullSnapshot
    {
        public List<AssemblyRowItem> AssemblyRows { get; set; } = new List<AssemblyRowItem>();
        public List<ProjectRevisionInfo> ProjectRevisions { get; set; } = new List<ProjectRevisionInfo>();
        public CloudAuditDataSnapshot CloudAuditData { get; set; } = new CloudAuditDataSnapshot();
        public DrawingRegisterSnapshot RegisterData { get; set; } = new DrawingRegisterSnapshot();
        public HashSet<long> SelectedElementIds { get; set; } = new HashSet<long>();
    }

    public sealed class RenumberPlanItem
    {
        public long AssemblyId { get; set; }
        public string OldAssemblyName { get; set; } = string.Empty;
        public string NewAssemblyName { get; set; } = string.Empty;
        public List<long> SheetIds { get; set; } = new List<long>();
        public List<long> ViewIds { get; set; } = new List<long>();
    }
}
