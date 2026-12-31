using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace HT.PrecastModel.Core.AssemblyManager
{
    /// <summary>
    /// Pure C# helpers & filtering rules shared across Assembly Manager Tabs 1, 2, and 3.
    /// Zero Revit API / WPF dependencies so all logic can be unit tested directly.
    /// </summary>
    public static class AssemblyManagerHelpers
    {
        public static readonly string[] ParamNamesIfc = { "FOR CONSTRUCTION", "FOR_CONSTRUCTION", "ISSUE FOR CONSTRUCTION" };
        public static readonly string[] ParamNamesIfa = { "FOR APPROVAL", "FOR_APPROVAL", "ISSUE FOR APPROVAL" };
        public static readonly string[] ParamNamesPrep = { "FOR PREPARATION", "FOR_PREPARATION", "ISSUE FOR PREPARATION", "FOR PREOARATION" };
        public static readonly string[] FallbackRevisionParamNames = { "Current Revision", "Revision", "REV", "Rev", "Phiên bản" };

        private static readonly Regex InvalidRevitNameRegex = new Regex(@"[\\:\{\}\[\]\|;<>?\´`~*]", RegexOptions.Compiled);

        public static string SanitizeName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName))
                return "Assembly";
            string cleaned = InvalidRevitNameRegex.Replace(rawName.Trim(), "_");
            return string.IsNullOrWhiteSpace(cleaned) ? "Assembly" : cleaned;
        }

        public static string FormatTab1RevisionLabel(ProjectRevisionInfo rev)
        {
            if (rev == null) return string.Empty;
            string prefix = !string.IsNullOrEmpty(rev.RevisionNumber) && rev.RevisionNumber != rev.SequenceNumber.ToString()
                ? $"Rev {rev.RevisionNumber} (Seq {rev.SequenceNumber})"
                : $"Seq {rev.SequenceNumber:D2}";

            string text = !string.IsNullOrEmpty(rev.Description)
                ? $"{prefix} — {rev.Description}"
                : prefix;

            if (!string.IsNullOrEmpty(rev.RevisionDate))
                text += $" ({rev.RevisionDate})";
            return text;
        }

        public static string FormatTab2RevisionLabel(ProjectRevisionInfo rev)
        {
            if (rev == null) return string.Empty;
            string prefix = !string.IsNullOrEmpty(rev.RevisionNumber) && rev.RevisionNumber != rev.SequenceNumber.ToString()
                ? $"Rev {rev.RevisionNumber} (Seq {rev.SequenceNumber:D2})"
                : $"Seq {rev.SequenceNumber:D2}";

            string text = !string.IsNullOrEmpty(rev.Description)
                ? $"{prefix} — {rev.Description}"
                : prefix;

            if (!string.IsNullOrEmpty(rev.RevisionDate))
                text += $" ({rev.RevisionDate})";
            return text;
        }

        public static string FormatRevShortLabel(ProjectRevisionInfo rev, string sheetRevNumber = "")
        {
            if (rev == null) return "Rev ?";
            string rNum = !string.IsNullOrWhiteSpace(sheetRevNumber) ? sheetRevNumber.Trim() : (rev.RevisionNumber ?? string.Empty);
            if (!string.IsNullOrEmpty(rNum) && rNum != rev.SequenceNumber.ToString())
                return $"Rev {rNum} [Seq {rev.SequenceNumber:D2}]";
            return $"Seq {rev.SequenceNumber:D2}";
        }

        public static string FormatRevFullLabel(ProjectRevisionInfo rev, string sheetRevNumber = "")
        {
            string shortLabel = FormatRevShortLabel(rev, sheetRevNumber);
            if (rev != null && !string.IsNullOrWhiteSpace(rev.Description))
                return $"{shortLabel} — {rev.Description}";
            return shortLabel;
        }

        public static string FormatRegisterTargetRevisionLabel(ProjectRevisionInfo rev)
        {
            if (rev == null) return string.Empty;
            var parts = new List<string> { $"Seq {rev.SequenceNumber:D2}" };
            string desc = (rev.Description ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(desc))
                parts.Add(desc);
            string lbl = string.Join(" — ", parts);
            string dt = (rev.RevisionDate ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(dt))
                lbl += $" ({dt})";
            return lbl;
        }

        public static string FormatRegisterFilterRevisionLabel(ProjectRevisionInfo rev)
        {
            if (rev == null) return string.Empty;
            var parts = new List<string> { $"Seq {rev.SequenceNumber:D2}" };
            string dt = (rev.RevisionDate ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(dt))
                parts.Add(dt);
            string desc = (rev.Description ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(desc))
                parts.Add(desc.Length > 28 ? desc.Substring(0, 28) + "..." : desc);
            return $"{string.Join(" — ", parts)} ({rev.SheetCount} Sheets)";
        }

        public static List<AssemblyRowItem> FilterAssemblyRows(
            IEnumerable<AssemblyRowItem> allRows,
            string searchQuery,
            int filterMode)
        {
            if (allRows == null) return new List<AssemblyRowItem>();
            string q = (searchQuery ?? string.Empty).Trim().ToLowerInvariant();

            var result = new List<AssemblyRowItem>();
            foreach (AssemblyRowItem r in allRows)
            {
                if (q.Length > 0)
                {
                    bool matches =
                        (r.AssemblyName ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.SheetNumber ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.SheetName ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.LevelName ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.IssueStatus ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.CurrentRevision ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.SheetCountDisplay ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.StatusText ?? string.Empty).ToLowerInvariant().Contains(q);
                    if (!matches) continue;
                }

                switch (filterMode)
                {
                    case 1: if (!r.IsIFC) continue; break;
                    case 2: if (!r.IsIFA) continue; break;
                    case 3: if (!r.IsPREP) continue; break;
                    case 4: if (!r.HasSheet || r.IsIFC || r.IsIFA || r.IsPREP) continue; break;
                    case 5: if (!r.HasSheet) continue; break;
                    case 6: if (!r.IsMultiSheet) continue; break;
                    case 7: if (r.HasSheet) continue; break;
                    case 8: if (r.ViewCount > 0) continue; break;
                }

                result.Add(r);
            }

            return result;
        }

        public static List<CloudAuditRowItem> FilterCloudRows(
            IEnumerable<CloudAuditRowItem> sourceRows,
            string searchQuery,
            long? revIdFilter,
            int statusMode)
        {
            if (sourceRows == null) return new List<CloudAuditRowItem>();
            string q = (searchQuery ?? string.Empty).Trim().ToLowerInvariant();

            var result = new List<CloudAuditRowItem>();
            foreach (CloudAuditRowItem r in sourceRows)
            {
                if (q.Length > 0)
                {
                    bool matches =
                        (r.SheetNumber ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.SheetName ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.AssemblyName ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.CloudCountDisplay ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.CloudRevisionsDisplay ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.ManualRevisionsDisplay ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.OwnerViewsDisplay ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.CommentsAndMarkDisplay ?? string.Empty).ToLowerInvariant().Contains(q) ||
                        (r.AuditStatusText ?? string.Empty).ToLowerInvariant().Contains(q);
                    if (!matches) continue;
                }

                if (revIdFilter.HasValue && !r.MatchesRevId(revIdFilter.Value))
                    continue;

                switch (statusMode)
                {
                    case 0: if (!r.HasClouds) continue; break;
                    case 2: if (!r.HasManualNoCloud) continue; break;
                    case 3: if (!r.IsMultiRevCloud) continue; break;
                    case 4: if (!r.HasOrphanOrHidden) continue; break;
                    case 5: if (!r.IsAssemblyRelated) continue; break;
                    case 6: if (!r.HasNoCloudAndNoRev) continue; break;
                }

                result.Add(r);
            }

            return result;
        }

        public static string SuggestPrintSetStageTag(IEnumerable<string> issueStatuses, string fallbackTag)
        {
            var stages = new HashSet<string>(
                (issueStatuses ?? Enumerable.Empty<string>())
                    .Where(s => !string.IsNullOrWhiteSpace(s) && s != "—" && s != "Chưa tick"),
                StringComparer.Ordinal);

            if (stages.Count == 1) return stages.First();
            if (stages.Contains("IFC")) return "IFC";
            if (stages.Contains("IFA")) return "IFA";
            if (stages.Contains("PREPARATION")) return "PREP";
            return fallbackTag;
        }
    }
}
