using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AssemblyManager;
using HT.PrecastModel.Revit.AssemblyManager;
using Microsoft.Win32;

namespace HT.PrecastModel.UI.AssemblyManager
{
    public partial class AssemblyManagerWindow : Window
    {
        private readonly AssemblyManagerExternalHandler _handler;
        private readonly ExternalEvent _extEvent;

        // Tab 1 state
        private List<AssemblyRowItem> _allRows = new List<AssemblyRowItem>();
        private List<AssemblyRowItem> _displayedRows = new List<AssemblyRowItem>();
        private List<ProjectRevisionInfo> _projectRevisions = new List<ProjectRevisionInfo>();

        // Tab 2 state
        private CloudAuditDataSnapshot _cloudAuditData = new CloudAuditDataSnapshot();
        private List<CloudAuditRowItem> _cloudSheetRows = new List<CloudAuditRowItem>();
        private List<CloudAuditRowItem> _cloudDetailRows = new List<CloudAuditRowItem>();
        private List<CloudAuditRowItem> _displayedCloudRows = new List<CloudAuditRowItem>();

        // Tab 3 state
        private DrawingRegisterSnapshot _registerData = new DrawingRegisterSnapshot();
        private List<DrawingRegisterRowItem> _regAllRows = new List<DrawingRegisterRowItem>();
        private List<DrawingRegisterRowItem> _regDisplayedRows = new List<DrawingRegisterRowItem>();
        private List<ProjectRevisionInfo> _regRevisions = new List<ProjectRevisionInfo>();
        private List<string> _regGroups = new List<string>();
        private string _regProjName = "PROJECT";
        private string _regProjNumber = string.Empty;
        private bool _suppressRegFilter;
        private bool _suppressCloudFilter;
        private bool _regRefreshPending;

        public AssemblyManagerWindow(
            AssemblyManagerFullSnapshot initialSnapshot,
            AssemblyManagerExternalHandler handler,
            ExternalEvent extEvent)
        {
            InitializeComponent();
            _handler = handler;
            _extEvent = extEvent;

            LoadInitialSnapshot(initialSnapshot ?? new AssemblyManagerFullSnapshot());
            WireEvents();
        }

        private void LoadInitialSnapshot(AssemblyManagerFullSnapshot snap)
        {
            _allRows = snap.AssemblyRows ?? new List<AssemblyRowItem>();
            _displayedRows = new List<AssemblyRowItem>(_allRows);
            _projectRevisions = snap.ProjectRevisions ?? new List<ProjectRevisionInfo>();

            _cloudAuditData = snap.CloudAuditData ?? new CloudAuditDataSnapshot();
            _cloudSheetRows = new List<CloudAuditRowItem>(_cloudAuditData.SheetRows ?? new List<CloudAuditRowItem>());
            _cloudDetailRows = new List<CloudAuditRowItem>(_cloudAuditData.CloudRows ?? new List<CloudAuditRowItem>());

            _registerData = snap.RegisterData ?? new DrawingRegisterSnapshot();
            _regAllRows = new List<DrawingRegisterRowItem>(_registerData.Rows ?? new List<DrawingRegisterRowItem>());
            _regRevisions = new List<ProjectRevisionInfo>(_registerData.Revisions ?? new List<ProjectRevisionInfo>());
            _regGroups = new List<string>(_registerData.Groups ?? new List<string>());
            _regProjName = _registerData.ProjectName ?? "PROJECT";
            _regProjNumber = _registerData.ProjectNumber ?? string.Empty;

            // Pre-select Assemblies or RevisionClouds already selected in Revit
            bool preselectedCloud = false;
            HashSet<long> selIds = snap.SelectedElementIds;
            if (selIds != null && selIds.Count > 0)
            {
                foreach (AssemblyRowItem r in _allRows)
                {
                    if (selIds.Contains(r.AssemblyId) || r.MemberIds.Any(mid => selIds.Contains(mid)))
                        r.IsChecked = true;
                }
                foreach (CloudAuditRowItem cr in _cloudDetailRows)
                {
                    if (selIds.Contains(cr.CloudId))
                    {
                        cr.IsChecked = true;
                        preselectedCloud = true;
                    }
                }
            }

            // Initialize Tab 1
            lvAssemblies.ItemsSource = _displayedRows;
            PopulateTab1RevisionCombo();
            UpdateTab1Kpi();

            // Initialize Tab 2
            PopulateCloudRevisionCombos();
            if (preselectedCloud)
            {
                rbCloudModeDetail.IsChecked = true;
                mainTabControl.SelectedIndex = 1;
            }
            else if (_allRows.Count == 0)
            {
                mainTabControl.SelectedIndex = 1;
            }

            if (_cloudAuditData.TotalClouds == 0)
                cboCloudStatusFilter.SelectedIndex = 1; // Tất cả

            UpdateCloudKpi();
            ApplyCloudFilter();

            // Initialize Tab 3
            PopulateRegisterCombos();
            ApplyRegisterFilter();
            UpdateRegisterKpi();
        }

        private void WireEvents()
        {
            // Tab 1 events
            txtSearch.TextChanged += (_, __) => ApplyTab1Filter();
            cboFilter.SelectionChanged += (_, __) => ApplyTab1Filter();
            btnSelectAll.Click += OnTab1SelectAll;
            btnDeselectAll.Click += OnTab1DeselectAll;
            btnRefresh.Click += OnRefreshAll;
            btnRenumber.Click += OnRenumber;
            btnSetIssue.Click += OnBatchSetIssue;
            btnAddRevision.Click += OnAddNewRevision;
            btnSetRevision.Click += OnTab1BatchSetRevision;
            btnSelectInRevit.Click += OnSelectInRevit;
            btnOpenSheet.Click += OnTab1OpenSheet;
            btnCreatePrintSet.Click += OnTab1CreatePrintSet;
            lvAssemblies.MouseDoubleClick += OnTab1DoubleClick;
            lvAssemblies.PreviewKeyDown += OnTab1KeyDown;
            lvAssemblies.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnTab1CheckBoxClick));
            btnClose.Click += (_, __) => Close();

            // Tab 2 events
            rbCloudModeSheet.Checked += (_, __) => ApplyCloudFilter();
            rbCloudModeDetail.Checked += (_, __) => ApplyCloudFilter();
            txtCloudSearch.TextChanged += (_, __) => ApplyCloudFilter();
            cboCloudRevFilter.SelectionChanged += (_, __) => { if (!_suppressCloudFilter) ApplyCloudFilter(); };
            cboCloudStatusFilter.SelectionChanged += (_, __) => { if (!_suppressCloudFilter) ApplyCloudFilter(); };
            btnCloudSelectAll.Click += OnCloudSelectAll;
            btnCloudDeselectAll.Click += OnCloudDeselectAll;
            btnCloudRefresh.Click += OnRefreshAll;
            btnCloudReassignRev.Click += OnCloudReassignRev;
            btnCloudRemoveManualRev.Click += OnCloudRemoveManualRev;
            btnCloudDelete.Click += OnCloudDelete;
            btnCloudExportCsv.Click += OnCloudExportCsv;
            btnCloudCreatePrintSet.Click += OnCloudCreatePrintSet;
            btnCloudZoomCloud.Click += OnCloudZoom;
            btnCloudOpenSheet.Click += OnCloudOpenSheet;
            btnCloudClose.Click += (_, __) => Close();
            lvRevisionClouds.MouseDoubleClick += OnCloudDoubleClick;
            lvRevisionClouds.PreviewKeyDown += OnCloudKeyDown;
            lvRevisionClouds.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnCloudCheckBoxClick));

            // Tab 3 events
            txtRegSearch.TextChanged += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            cboRegKindFilter.SelectionChanged += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            cboRegGroupFilter.SelectionChanged += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            cboRegIssueFilter.SelectionChanged += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            cboRegRevFilter.SelectionChanged += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            chkRegSortAsmByName.Checked += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            chkRegSortAsmByName.Unchecked += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            chkRegOnlyChecked.Checked += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            chkRegOnlyChecked.Unchecked += (_, __) => { if (!_suppressRegFilter) ApplyRegisterFilter(); };
            btnRegSelectAll.Click += OnRegSelectAll;
            btnRegDeselectAll.Click += OnRegDeselectAll;
            btnRegRefresh.Click += OnRefreshAll;
            btnRegAddRevision.Click += OnAddNewRevision;
            btnRegSetRevision.Click += OnRegSetRevision;
            btnRegRemoveRevision.Click += OnRegRemoveRevision;
            btnRegExportExcel.Click += OnRegExportExcel;
            btnRegExportCsv.Click += OnRegExportCsv;
            btnRegCreatePrintSet.Click += OnRegCreatePrintSet;
            btnRegOpenSheet.Click += OnRegOpenSheet;
            btnRegClose.Click += (_, __) => Close();
            lvDrawingRegister.MouseDoubleClick += OnRegDoubleClick;
            lvDrawingRegister.PreviewKeyDown += OnRegKeyDown;
            lvDrawingRegister.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRegCheckBoxClick));
        }

        // ======================================================================
        // SHARED DISPATCH & MESSAGE HELPERS
        // ======================================================================
        private void SafeUiInvoke(Action action)
        {
            if (Dispatcher.CheckAccess())
                action();
            else
                Dispatcher.Invoke(action);
        }

        private void RunInRevit(Action<UIApplication> action, string name)
        {
            _handler.SetAction(action, name);
            _extEvent.Raise();
        }

        private void ShowInfo(string message, string title = "Thông báo")
        {
            MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ShowError(string message, string title = "Lỗi")
        {
            MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private bool Confirm(string message, string title = "Xác nhận")
        {
            return MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        private bool GetSortAssemblyByName() => chkRegSortAsmByName.IsChecked == true;

        private void OnRefreshAll(object sender, RoutedEventArgs e)
        {
            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() => ApplyFullSnapshotRefresh(snap));
            }, "Refresh Assemblies, Revision Clouds and Drawing Register");
        }

        private void ApplyFullSnapshotRefresh(AssemblyManagerFullSnapshot snap, long? selectNewRevId = null)
        {
            // Preserve checked states across all 3 tabs
            var prevAsmChecked = new HashSet<long>(_allRows.Where(r => r.IsChecked).Select(r => r.AssemblyId));
            var prevCloudSheetChecked = new HashSet<long>(_cloudSheetRows.Where(r => r.IsChecked && r.SheetId > 0).Select(r => r.SheetId));
            var prevCloudDetailChecked = new HashSet<long>(_cloudDetailRows.Where(r => r.IsChecked && r.CloudId > 0).Select(r => r.CloudId));
            var prevRegChecked = new HashSet<long>(_regAllRows.Where(r => r.IsChecked).Select(r => r.SheetId));

            _allRows = snap.AssemblyRows ?? new List<AssemblyRowItem>();
            foreach (AssemblyRowItem r in _allRows)
            {
                if (prevAsmChecked.Contains(r.AssemblyId)) r.IsChecked = true;
            }

            _projectRevisions = snap.ProjectRevisions ?? new List<ProjectRevisionInfo>();
            PopulateTab1RevisionCombo(selectNewRevId);

            _cloudAuditData = snap.CloudAuditData ?? new CloudAuditDataSnapshot();
            _cloudSheetRows = new List<CloudAuditRowItem>(_cloudAuditData.SheetRows ?? new List<CloudAuditRowItem>());
            _cloudDetailRows = new List<CloudAuditRowItem>(_cloudAuditData.CloudRows ?? new List<CloudAuditRowItem>());
            foreach (CloudAuditRowItem r in _cloudSheetRows)
            {
                if (r.SheetId > 0 && prevCloudSheetChecked.Contains(r.SheetId)) r.IsChecked = true;
            }
            foreach (CloudAuditRowItem r in _cloudDetailRows)
            {
                if (r.CloudId > 0 && prevCloudDetailChecked.Contains(r.CloudId)) r.IsChecked = true;
            }
            PopulateCloudRevisionCombos();
            UpdateCloudKpi();
            ApplyCloudFilter();

            _registerData = snap.RegisterData ?? new DrawingRegisterSnapshot();
            _regAllRows = new List<DrawingRegisterRowItem>(_registerData.Rows ?? new List<DrawingRegisterRowItem>());
            _regRevisions = new List<ProjectRevisionInfo>(_registerData.Revisions ?? new List<ProjectRevisionInfo>());
            _regGroups = new List<string>(_registerData.Groups ?? new List<string>());
            _regProjName = _registerData.ProjectName ?? "PROJECT";
            _regProjNumber = _registerData.ProjectNumber ?? string.Empty;
            foreach (DrawingRegisterRowItem r in _regAllRows)
            {
                if (prevRegChecked.Contains(r.SheetId)) r.IsChecked = true;
            }
            PopulateRegisterCombos(selectNewRevId);
            ApplyRegisterFilter();
            UpdateRegisterKpi();

            ApplyTab1Filter();
            UpdateTab1Kpi();
        }

        // ======================================================================
        // TAB 1: PRECAST ASSEMBLIES
        // ======================================================================
        private void UpdateTab1Kpi()
        {
            int total = _allRows.Count;
            int hasSheet = _allRows.Count(r => r.HasSheet);
            int multiSheet = _allRows.Count(r => r.IsMultiSheet);
            int noSheet = total - hasSheet;
            int ifc = _allRows.Count(r => r.IsIFC);
            int ifa = _allRows.Count(r => r.IsIFA);
            int prep = _allRows.Count(r => r.IsPREP);

            lblKpiTotal.Text = total.ToString();
            lblKpiHasSheet.Text = hasSheet.ToString();
            lblKpiMultiSheet.Text = multiSheet.ToString();
            lblKpiNoSheet.Text = noSheet.ToString();
            lblKpiIFC.Text = ifc.ToString();
            lblKpiIFA.Text = ifa.ToString();
            lblKpiPrep.Text = prep.ToString();
            UpdateTab1CheckedCount();
        }

        private void UpdateTab1CheckedCount()
        {
            int totalChecked = _allRows.Count(r => r.IsChecked);
            int dispChecked = _displayedRows.Count(r => r.IsChecked);
            lblKpiChecked.Text = totalChecked.ToString();
            lblSelectedCount.Text = $"{dispChecked} / {_displayedRows.Count}";
        }

        private void ApplyTab1Filter()
        {
            _displayedRows = AssemblyManagerHelpers.FilterAssemblyRows(
                _allRows,
                txtSearch.Text,
                cboFilter.SelectedIndex);
            lvAssemblies.ItemsSource = _displayedRows;
            UpdateTab1CheckedCount();
        }

        private void OnTab1CheckBoxClick(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is CheckBox cb && cb.DataContext is AssemblyRowItem row)
            {
                row.IsChecked = cb.IsChecked == true;
                UpdateTab1CheckedCount();
            }
        }

        private void OnTab1KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Space) return;
            List<AssemblyRowItem> sel = lvAssemblies.SelectedItems.Cast<AssemblyRowItem>().ToList();
            if (sel.Count == 0) return;

            bool newState = !sel[0].IsChecked;
            foreach (AssemblyRowItem item in sel)
                item.IsChecked = newState;

            UpdateTab1CheckedCount();
            e.Handled = true;
        }

        private void OnTab1SelectAll(object sender, RoutedEventArgs e)
        {
            foreach (AssemblyRowItem r in _displayedRows) r.IsChecked = true;
            UpdateTab1CheckedCount();
        }

        private void OnTab1DeselectAll(object sender, RoutedEventArgs e)
        {
            foreach (AssemblyRowItem r in _displayedRows) r.IsChecked = false;
            UpdateTab1CheckedCount();
        }

        private void PopulateTab1RevisionCombo(long? selectedRevId = null)
        {
            cboBatchRevision.Items.Clear();
            if (_projectRevisions.Count == 0)
            {
                cboBatchRevision.Items.Add(new ComboBoxItem { Content = "(Dự án chưa có Revision)", Tag = null });
                cboBatchRevision.SelectedIndex = 0;
                return;
            }

            int selIdx = _projectRevisions.Count - 1;
            for (int i = 0; i < _projectRevisions.Count; i++)
            {
                ProjectRevisionInfo rev = _projectRevisions[i];
                cboBatchRevision.Items.Add(new ComboBoxItem
                {
                    Content = AssemblyManagerHelpers.FormatTab1RevisionLabel(rev),
                    Tag = rev.Id
                });
                if (selectedRevId.HasValue && rev.Id == selectedRevId.Value)
                    selIdx = i;
            }
            cboBatchRevision.SelectedIndex = selIdx;
        }

        private void OnRenumber(object sender, RoutedEventArgs e)
        {
            List<AssemblyRowItem> checkedRows = _displayedRows.Where(r => r.IsChecked).ToList();
            if (checkedRows.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn ít nhất 1 Assembly để đổi tên.");
                return;
            }

            string prefix = string.IsNullOrWhiteSpace(txtRenumberPrefix.Text) ? "PW-" : txtRenumberPrefix.Text.Trim();
            if (!int.TryParse(txtRenumberStart.Text?.Trim(), out int startNum))
                startNum = 1;

            bool syncSheet = chkRenumberSheet.IsChecked == true;
            bool syncViews = chkRenumberViews.IsChecked == true;

            string msg = $"Bạn có chắc chắn muốn đổi tên hàng loạt cho {checkedRows.Count} Assembly được chọn theo tiền tố '{prefix}' (bắt đầu từ {startNum})?";
            var opts = new List<string>();
            if (syncSheet) opts.Add("• Đồng bộ đổi Sheet Number theo tên Assembly mới");
            if (syncViews) opts.Add("• Đồng bộ đổi tên các View con bên trong Assembly");
            if (opts.Count > 0) msg += "\n\nTùy chọn kèm theo:\n" + string.Join("\n", opts);

            if (!Confirm(msg, "Xác nhận đổi tên hàng loạt"))
                return;

            var plan = new List<RenumberPlanItem>();
            for (int i = 0; i < checkedRows.Count; i++)
            {
                AssemblyRowItem r = checkedRows[i];
                string newName = AssemblyManagerHelpers.SanitizeName($"{prefix}{(startNum + i):D2}");
                plan.Add(new RenumberPlanItem
                {
                    AssemblyId = r.AssemblyId,
                    OldAssemblyName = r.AssemblyName,
                    NewAssemblyName = newName,
                    SheetIds = syncSheet ? r.GetSheetIds() : new List<long>(),
                    ViewIds = syncViews ? new List<long>(r.ViewIds) : new List<long>()
                });
            }

            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                var (asmCnt, shCnt, viewCnt) = AssemblyMutationService.RenumberAssemblies(uidoc, plan);
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    string doneMsg = $"Đã đổi tên thành công cho {asmCnt} Assembly!";
                    var details = new List<string>();
                    if (shCnt > 0) details.Add($"• Đồng bộ {shCnt} Sheet Number");
                    if (viewCnt > 0) details.Add($"• Đồng bộ {viewCnt} Tên View con");
                    if (details.Count > 0) doneMsg += "\n\nChi tiết:\n" + string.Join("\n", details);
                    ShowInfo(doneMsg, "Thành công");
                });
            }, "Renumber Assemblies, Sheets and Views");
        }

        private void OnBatchSetIssue(object sender, RoutedEventArgs e)
        {
            List<AssemblyRowItem> checkedRows = _displayedRows.Where(r => r.IsChecked && r.HasSheet).ToList();
            if (checkedRows.Count == 0)
            {
                ShowInfo("Vui lòng chọn ít nhất 1 Assembly đã có Sheet để gán giai đoạn Title Block.");
                return;
            }

            string choice = (cboBatchIssue.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "IFC";
            string targetIssue = choice.Contains("IFA") ? "IFA"
                : choice.ToUpperInvariant().Contains("PREP") ? "PREPARATION"
                : "IFC";

            if (!Confirm(
                $"Bạn có muốn gán giai đoạn '{targetIssue}' cho {checkedRows.Count} bản vẽ Assembly được chọn?\n(Cờ tương ứng trên Title Block sẽ được tick và các cờ khác được bỏ tick)",
                "Xác nhận gán Title Block"))
                return;

            List<long> tbIds = checkedRows.SelectMany(r => r.TitleBlockIds).Distinct().ToList();
            int rowCount = checkedRows.Count;
            bool sortByName = GetSortAssemblyByName();

            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                int updatedCount = AssemblyMutationService.BatchSetTitleBlockIssue(uidoc, tbIds, targetIssue);
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    ShowInfo(
                        $"Đã gán thành công giai đoạn '{targetIssue}' cho {rowCount} bản vẽ Assembly (tổng {updatedCount} Title Block)!",
                        "Thành công");
                });
            }, "Batch Set TitleBlock Issue Status");
        }

        private void OnAddNewRevision(object sender, RoutedEventArgs e)
        {
            string defaultDate = DateTime.Today.ToString("dd.MM.yy");
            var (confirmed, desc, dateStr) = PromptDialog.AskNewRevision(this, "FOR CONSTRUCTION", defaultDate);
            if (!confirmed) return;

            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                long newRevId = AssemblyMutationService.CreateProjectRevision(uidoc, desc, string.IsNullOrWhiteSpace(dateStr) ? defaultDate : dateStr);
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap, selectNewRevId: newRevId);
                    ShowInfo("Đã tạo thành công Revision mới và chọn sẵn trong danh sách!", "Thành công");
                });
            }, "Create Project Revision");
        }

        private void OnTab1BatchSetRevision(object sender, RoutedEventArgs e)
        {
            var selItem = cboBatchRevision.SelectedItem as ComboBoxItem;
            if (!(selItem?.Tag is long targetRevId))
            {
                ShowInfo("Vui lòng chọn một Revision hợp lệ trong danh sách (hoặc nhấn nút '+ Tạo' để thêm mới).");
                return;
            }

            string revDisplay = selItem.Content?.ToString() ?? "Revision";
            List<AssemblyRowItem> checkedRows = _displayedRows.Where(r => r.IsChecked).ToList();
            if (checkedRows.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn ít nhất 1 Assembly để gán Revision.");
                return;
            }

            List<AssemblyRowItem> checkedWithSheet = checkedRows.Where(r => r.HasSheet && r.Sheets.Count > 0).ToList();
            if (checkedWithSheet.Count == 0)
            {
                ShowInfo("Các Assembly được chọn hiện chưa có Sheet bản vẽ nào được tạo.\nVui lòng tạo Sheet trước khi gán Revision.");
                return;
            }

            List<long> sheetIds = checkedWithSheet.SelectMany(r => r.GetSheetIds()).Distinct().ToList();
            int noSheetCount = checkedRows.Count - checkedWithSheet.Count;
            string msg = $"Bạn có muốn gán Revision '{revDisplay}' cho {checkedWithSheet.Count} Assembly được chọn (tổng cộng {sheetIds.Count} Sheet bản vẽ)?";
            if (noSheetCount > 0)
                msg += $"\n(Lưu ý: {noSheetCount} Assembly chưa có Sheet sẽ được tự động bỏ qua)";

            if (!Confirm(msg, "Xác nhận gán Revision"))
                return;

            int asmCount = checkedWithSheet.Count;
            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                var (updatedCount, revNumStr) = AssemblyMutationService.BatchSetRevisionOnSheets(
                    uidoc, targetRevId, sheetIds, "Batch Set Revision on Sheets");
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    ShowInfo(
                        $"Đã gán thành công Revision '{revNumStr}' cho {updatedCount} Sheet bản vẽ (thuộc {asmCount} Assembly)!",
                        "Thành công");
                });
            }, "Batch Set Revision on Sheets");
        }

        private void OnSelectInRevit(object sender, RoutedEventArgs e)
        {
            List<AssemblyRowItem> rows = _displayedRows.Where(r => r.IsChecked).ToList();
            if (rows.Count == 0 && lvAssemblies.SelectedItem is AssemblyRowItem sel)
                rows.Add(sel);

            if (rows.Count == 0)
            {
                ShowInfo("Vui lòng chọn ít nhất một Assembly trong bảng.");
                return;
            }

            List<long> asmIds = rows.Select(r => r.AssemblyId).ToList();
            RunInRevit(uiapp => AssemblyMutationService.SelectElementsInRevit(uiapp.ActiveUIDocument, asmIds), "Select Assemblies in Revit");
        }

        private void OnTab1DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (!(lvAssemblies.SelectedItem is AssemblyRowItem row)) return;
            List<long> sheetIds = row.GetSheetIds();
            if (sheetIds.Count == 0)
            {
                ShowInfo($"Assembly '{row.AssemblyName}' hiện chưa có Sheet bản vẽ.");
                return;
            }
            OpenSheetsInRevit(sheetIds);
        }

        private void OnTab1OpenSheet(object sender, RoutedEventArgs e)
        {
            List<AssemblyRowItem> checkedWithSheet = _displayedRows.Where(r => r.IsChecked && r.HasSheet).ToList();
            var targetSheetIds = new List<long>();

            if (checkedWithSheet.Count > 0)
            {
                foreach (long sid in checkedWithSheet.SelectMany(r => r.GetSheetIds()))
                {
                    if (!targetSheetIds.Contains(sid)) targetSheetIds.Add(sid);
                }

                if (targetSheetIds.Count > 10 &&
                    !Confirm(
                        $"Bạn đang chọn mở {targetSheetIds.Count} Sheet (từ {checkedWithSheet.Count} Assembly) cùng lúc trong Revit.\nViệc mở quá nhiều tab có thể làm chậm Revit. Bạn có muốn tiếp tục?",
                        "Xác nhận mở nhiều Sheet"))
                    return;
            }
            else if (lvAssemblies.SelectedItem is AssemblyRowItem sel)
            {
                targetSheetIds.AddRange(sel.GetSheetIds());
            }

            if (targetSheetIds.Count == 0)
            {
                bool checkedAny = _displayedRows.Any(r => r.IsChecked);
                ShowInfo(checkedAny
                    ? "Các Assembly được chọn hiện chưa có Sheet bản vẽ nào được tạo."
                    : "Vui lòng tích chọn hoặc nhấp chọn ít nhất 1 Assembly có Sheet để mở bản vẽ.");
                return;
            }

            OpenSheetsInRevit(targetSheetIds);
        }

        private void OnTab1CreatePrintSet(object sender, RoutedEventArgs e)
        {
            List<AssemblyRowItem> rows = _displayedRows.Where(r => r.IsChecked && r.HasSheet).ToList();
            if (rows.Count == 0 && lvAssemblies.SelectedItem is AssemblyRowItem sel && sel.HasSheet)
                rows.Add(sel);

            if (rows.Count == 0)
            {
                bool checkedAny = _displayedRows.Any(r => r.IsChecked);
                ShowInfo(checkedAny
                    ? "Các Assembly được chọn hiện chưa có Sheet bản vẽ nào được tạo."
                    : "Vui lòng tích chọn ít nhất 1 Assembly đã có Sheet để tạo Set In.");
                return;
            }

            List<long> sheetIds = rows.SelectMany(r => r.GetSheetIds()).Distinct().ToList();
            string stageTag = AssemblyManagerHelpers.SuggestPrintSetStageTag(rows.Select(r => r.IssueStatus), "SHEETS");
            string defaultName = $"HT_{stageTag}_{DateTime.Now:yyyy-MM-dd}";
            string prompt = $"Nhập tên Set In cho {sheetIds.Count} Sheet bản vẽ (thuộc {rows.Count} Assembly được chọn)\n(Dùng cho lệnh Print Ctrl+P hoặc Export PDF / DWG):";
            CreatePrintSetFromSheetIds(sheetIds, defaultName, prompt, "Tạo Set In (Sheet Set)");
        }

        private void OpenSheetsInRevit(List<long> sheetIds)
        {
            RunInRevit(uiapp => AssemblyMutationService.OpenSheetsInRevit(uiapp.ActiveUIDocument, sheetIds), "Open Sheets");
        }

        private void CreatePrintSetFromSheetIds(List<long> sheetIds, string defaultName, string promptText, string dialogTitle)
        {
            if (sheetIds == null || sheetIds.Count == 0)
            {
                ShowInfo("Không có Sheet hợp lệ nào để tạo Set In.");
                return;
            }

            string rawName = PromptDialog.AskString(this, dialogTitle, promptText, defaultName);
            if (string.IsNullOrWhiteSpace(rawName)) return;

            string setName = AssemblyManagerHelpers.SanitizeName(rawName);
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;

                bool created = AssemblyMutationService.CreateOrOverwritePrintSet(
                    uidoc,
                    setName,
                    sheetIds,
                    (existingName, count) =>
                    {
                        bool allow = false;
                        SafeUiInvoke(() =>
                        {
                            allow = Confirm(
                                $"Set In có tên '{existingName}' đã tồn tại trong dự án Revit.\nBạn có muốn GHI ĐÈ (Overwrite) danh sách {count} bản vẽ mới này vào Set không?",
                                "Xác nhận ghi đè Set In");
                        });
                        return allow;
                    });

                if (created)
                {
                    SafeUiInvoke(() => ShowInfo(
                        $"Đã tạo thành công Set In '{setName}' chứa {sheetIds.Count} bản vẽ trong dự án Revit!\n\n" +
                        "👉 Bạn có thể nhấn Ctrl + P (Print) hoặc Export PDF/DWG, chọn mục 'Selected views/sheets' để in/xuất ngay.",
                        "Thành công"));
                }
            }, "Create ViewSheetSet");
        }

        // ======================================================================
        // TAB 2: REVISION CLOUD CONTROL & SHEET AUDIT
        // ======================================================================
        private void PopulateCloudRevisionCombos()
        {
            _suppressCloudFilter = true;
            try
            {
                long? prevFilterRevId = (cboCloudRevFilter.SelectedItem as ComboBoxItem)?.Tag as long?;

                cboCloudRevFilter.Items.Clear();
                cboCloudRevFilter.Items.Add(new ComboBoxItem { Content = "Tất cả các đợt Revision", Tag = null });

                cboCloudTargetRevision.Items.Clear();
                if (_projectRevisions.Count == 0)
                {
                    cboCloudTargetRevision.Items.Add(new ComboBoxItem { Content = "(Dự án chưa có Revision)", Tag = null });
                    cboCloudTargetRevision.SelectedIndex = 0;
                    cboCloudRevFilter.SelectedIndex = 0;
                    return;
                }

                int filterSelIdx = 0;
                for (int i = 0; i < _projectRevisions.Count; i++)
                {
                    ProjectRevisionInfo rev = _projectRevisions[i];
                    string label = AssemblyManagerHelpers.FormatTab2RevisionLabel(rev);
                    cboCloudRevFilter.Items.Add(new ComboBoxItem { Content = label, Tag = rev.Id });
                    if (prevFilterRevId.HasValue && rev.Id == prevFilterRevId.Value)
                        filterSelIdx = i + 1;

                    cboCloudTargetRevision.Items.Add(new ComboBoxItem { Content = label, Tag = rev.Id });
                }

                cboCloudRevFilter.SelectedIndex = filterSelIdx;
                cboCloudTargetRevision.SelectedIndex = _projectRevisions.Count - 1;
            }
            finally
            {
                _suppressCloudFilter = false;
            }
        }

        private List<CloudAuditRowItem> GetActiveCloudSourceRows()
        {
            return rbCloudModeDetail.IsChecked == true ? _cloudDetailRows : _cloudSheetRows;
        }

        private long? GetSelectedCloudFilterRevId()
        {
            return (cboCloudRevFilter.SelectedItem as ComboBoxItem)?.Tag as long?;
        }

        private void UpdateCloudKpi()
        {
            lblCloudKpiTotalSheets.Text = _cloudAuditData.TotalSheets.ToString();
            lblCloudKpiSheetsWithCloud.Text = _cloudAuditData.SheetsWithCloud.ToString();
            lblCloudKpiTotalClouds.Text = _cloudAuditData.TotalClouds.ToString();
            lblCloudKpiManualNoCloud.Text = _cloudAuditData.SheetsManualNoCloud.ToString();
            lblCloudKpiOrphanHidden.Text = _cloudAuditData.OrphanOrHiddenClouds.ToString();
            UpdateCloudCheckedCount();
        }

        private void UpdateCloudCheckedCount()
        {
            List<CloudAuditRowItem> src = GetActiveCloudSourceRows();
            int totalChecked = src.Count(r => r.IsChecked);
            int dispChecked = _displayedCloudRows.Count(r => r.IsChecked);
            lblCloudKpiChecked.Text = totalChecked.ToString();
            lblCloudSelectedCount.Text = $"{dispChecked} / {_displayedCloudRows.Count}";
        }

        private void ApplyCloudFilter()
        {
            _displayedCloudRows = AssemblyManagerHelpers.FilterCloudRows(
                GetActiveCloudSourceRows(),
                txtCloudSearch.Text,
                GetSelectedCloudFilterRevId(),
                cboCloudStatusFilter.SelectedIndex);
            lvRevisionClouds.ItemsSource = _displayedCloudRows;
            UpdateCloudCheckedCount();
        }

        private void OnCloudCheckBoxClick(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is CheckBox cb && cb.DataContext is CloudAuditRowItem row)
            {
                row.IsChecked = cb.IsChecked == true;
                UpdateCloudCheckedCount();
            }
        }

        private void OnCloudKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Space) return;
            List<CloudAuditRowItem> sel = lvRevisionClouds.SelectedItems.Cast<CloudAuditRowItem>().ToList();
            if (sel.Count == 0) return;

            bool newState = !sel[0].IsChecked;
            foreach (CloudAuditRowItem item in sel)
                item.IsChecked = newState;

            UpdateCloudCheckedCount();
            e.Handled = true;
        }

        private void OnCloudSelectAll(object sender, RoutedEventArgs e)
        {
            foreach (CloudAuditRowItem r in _displayedCloudRows) r.IsChecked = true;
            UpdateCloudCheckedCount();
        }

        private void OnCloudDeselectAll(object sender, RoutedEventArgs e)
        {
            foreach (CloudAuditRowItem r in _displayedCloudRows) r.IsChecked = false;
            UpdateCloudCheckedCount();
        }

        private List<CloudAuditRowItem> GetActiveCloudSelectionRows()
        {
            List<CloudAuditRowItem> checkedRows = _displayedCloudRows.Where(r => r.IsChecked).ToList();
            if (checkedRows.Count == 0 && lvRevisionClouds.SelectedItem is CloudAuditRowItem sel)
                checkedRows.Add(sel);
            return checkedRows;
        }

        private void OnCloudDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (lvRevisionClouds.SelectedItem is CloudAuditRowItem row)
                ZoomToCloudRows(new List<CloudAuditRowItem> { row });
        }

        private void OnCloudZoom(object sender, RoutedEventArgs e)
        {
            List<CloudAuditRowItem> rows = GetActiveCloudSelectionRows();
            if (rows.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn hoặc nhấp chọn 1 dòng trong bảng để Mở View & Zoom tới Cloud.");
                return;
            }
            ZoomToCloudRows(rows);
        }

        private void ZoomToCloudRows(List<CloudAuditRowItem> rows)
        {
            long? revFilter = GetSelectedCloudFilterRevId();
            var (ownerVid, sheetId, _) = rows[0].GetZoomTarget(revFilter);

            var allCids = new List<long>();
            foreach (CloudAuditRowItem r in rows)
            {
                foreach (long cid in r.GetTargetCloudIds(revFilter))
                {
                    if (!allCids.Contains(cid)) allCids.Add(cid);
                }
            }

            if (ownerVid <= 0 && sheetId <= 0)
            {
                ShowInfo("Dòng được chọn không có View hoặc Sheet hợp lệ để mở.");
                return;
            }

            RunInRevit(
                uiapp => AssemblyMutationService.ZoomToRevisionClouds(uiapp.ActiveUIDocument, ownerVid, sheetId, allCids),
                "Open View and Zoom to Revision Cloud");
        }

        private void OnCloudOpenSheet(object sender, RoutedEventArgs e)
        {
            List<CloudAuditRowItem> rows = GetActiveCloudSelectionRows();
            if (rows.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn hoặc nhấp chọn ít nhất 1 dòng để mở Sheet.");
                return;
            }

            List<long> sheetIds = rows.SelectMany(r => r.GetTargetSheetIds()).Where(id => id > 0).Distinct().ToList();
            if (sheetIds.Count == 0)
            {
                ShowInfo("Các dòng đang chọn là Cloud nằm ở View chưa đặt lên Sheet nào.\nBạn hãy bấm '🔍 Mở View & Zoom Cloud' để mở trực tiếp View chứa Cloud đó.", "Chưa có Sheet");
                return;
            }

            if (sheetIds.Count > 10 &&
                !Confirm($"Bạn đang chọn mở {sheetIds.Count} Sheet cùng lúc trong Revit.\nBạn có muốn tiếp tục?", "Xác nhận mở nhiều Sheet"))
                return;

            OpenSheetsInRevit(sheetIds);
        }

        private void OnCloudReassignRev(object sender, RoutedEventArgs e)
        {
            var selItem = cboCloudTargetRevision.SelectedItem as ComboBoxItem;
            if (!(selItem?.Tag is long targetRevId))
            {
                ShowInfo("Vui lòng chọn một đợt Revision đích hợp lệ trong danh sách.");
                return;
            }
            string targetLabel = selItem.Content?.ToString() ?? "Revision";

            List<CloudAuditRowItem> rows = _displayedCloudRows.Where(r => r.IsChecked).ToList();
            if (rows.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn (checkbox) ít nhất 1 dòng có đám mây Cloud để đổi đợt Revision.");
                return;
            }

            long? revFilter = GetSelectedCloudFilterRevId();
            List<long> cloudIds = rows.SelectMany(r => r.GetTargetCloudIds(revFilter)).Distinct().ToList();
            if (cloudIds.Count == 0)
            {
                ShowInfo("Các dòng được chọn không có đám mây Revision Cloud nào để đổi Revision.", "Không có Cloud");
                return;
            }

            if (!Confirm(
                $"Bạn có chắc chắn muốn chuyển {cloudIds.Count} đám mây Revision Cloud đang chọn sang đợt:\n'{targetLabel}' không?",
                "Xác nhận đổi Revision cho Cloud"))
                return;

            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                int updatedCnt = AssemblyMutationService.ReassignRevisionClouds(uidoc, cloudIds, targetRevId);
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    ShowInfo($"Đã chuyển thành công {updatedCnt} đám mây Revision Cloud sang '{targetLabel}'!", "Thành công");
                });
            }, "Batch Reassign Revision Clouds");
        }

        private void OnCloudRemoveManualRev(object sender, RoutedEventArgs e)
        {
            List<CloudAuditRowItem> checkedRows = _displayedCloudRows.Where(r => r.IsChecked).ToList();
            if (checkedRows.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn các Sheet cần gỡ bỏ Revision tick tay thừa (những đợt Revision không có đám mây Cloud trên Sheet).");
                return;
            }

            List<long> targetSheetIds = checkedRows
                .Where(r => r.IsSheetMode && r.HasManualNoCloud && r.SheetId > 0)
                .Select(r => r.SheetId)
                .Distinct()
                .ToList();

            if (targetSheetIds.Count == 0)
            {
                ShowInfo(
                    "Các dòng đang chọn không có đợt Revision tick tay thừa nào (hoặc bạn đang ở chế độ Từng Cloud — hãy chuyển sang chế độ '📑 Theo Sheet' để gỡ Rev tick tay).",
                    "Không có Rev tick tay thừa");
                return;
            }

            if (!Confirm(
                $"Bạn có muốn tự động gỡ bỏ các đợt Revision được tick thủ công (nhưng KHÔNG có đám mây Cloud nào) trên {targetSheetIds.Count} Sheet đang chọn không?\n\n" +
                "(Các Revision có đám mây Cloud thật trên Sheet vẫn được giữ nguyên 100%)",
                "Xác nhận gỡ Revision tick tay không có Cloud"))
                return;

            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                int cleanedSheets = AssemblyMutationService.CleanManualRevisionsWithoutClouds(uidoc, targetSheetIds);
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    ShowInfo($"Đã dọn sạch các đợt Revision tick tay không có Cloud trên {cleanedSheets} Sheet!", "Thành công");
                });
            }, "Clean Up Manual Revisions Without Clouds");
        }

        private void OnCloudDelete(object sender, RoutedEventArgs e)
        {
            List<CloudAuditRowItem> rows = _displayedCloudRows.Where(r => r.IsChecked).ToList();
            if (rows.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn (checkbox) ít nhất 1 dòng có đám mây Cloud để xóa.");
                return;
            }

            long? revFilter = GetSelectedCloudFilterRevId();
            List<long> cloudIds = rows.SelectMany(r => r.GetTargetCloudIds(revFilter)).Distinct().ToList();
            if (cloudIds.Count == 0)
            {
                ShowInfo("Các dòng đang chọn không có đám mây Revision Cloud nào để xóa.", "Không có Cloud");
                return;
            }

            if (!Confirm(
                $"⚠️ CẢNH BÁO: Bạn có chắc chắn muốn XÓA {cloudIds.Count} đám mây Revision Cloud đang chọn khỏi dự án Revit không?",
                "Xác nhận xóa Revision Cloud"))
                return;

            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                int deletedCnt = AssemblyMutationService.DeleteRevisionClouds(uidoc, cloudIds);
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    ShowInfo($"Đã xóa thành công {deletedCnt} đám mây Revision Cloud!", "Thành công");
                });
            }, "Batch Delete Revision Clouds");
        }

        private void OnCloudCreatePrintSet(object sender, RoutedEventArgs e)
        {
            List<CloudAuditRowItem> rows = GetActiveCloudSelectionRows();
            List<long> sheetIds = rows.SelectMany(r => r.GetTargetSheetIds()).Where(id => id > 0).Distinct().ToList();
            if (sheetIds.Count == 0)
            {
                ShowInfo("Vui lòng tích chọn ít nhất 1 dòng có Sheet hợp lệ để tạo Set In.");
                return;
            }

            long? revFilter = GetSelectedCloudFilterRevId();
            string revTag = "CLOUD_SHEETS";
            if (revFilter.HasValue)
            {
                ProjectRevisionInfo match = _projectRevisions.FirstOrDefault(r => r.Id == revFilter.Value);
                if (match != null)
                    revTag = $"REV_SEQ{match.SequenceNumber:D2}";
            }

            string defaultName = $"HT_{revTag}_{DateTime.Now:yyyy-MM-dd}";
            string prompt = $"Nhập tên Set In cho {sheetIds.Count} Sheet bản vẽ có Revision Cloud được chọn\n(Dùng cho lệnh Print Ctrl+P hoặc Export PDF / DWG):";
            CreatePrintSetFromSheetIds(sheetIds, defaultName, prompt, "Tạo Set In Theo Revision Cloud");
        }

        private void OnCloudExportCsv(object sender, RoutedEventArgs e)
        {
            List<CloudAuditRowItem> rowsToExport = _displayedCloudRows.Where(r => r.IsChecked).ToList();
            if (rowsToExport.Count == 0)
                rowsToExport = new List<CloudAuditRowItem>(_displayedCloudRows);

            if (rowsToExport.Count == 0)
            {
                ShowInfo("Không có dữ liệu nào trong bảng để xuất báo cáo.", "Bảng trống");
                return;
            }

            string modeTag = rbCloudModeDetail.IsChecked == true ? "CloudDetail" : "SheetAudit";
            var dlg = new SaveFileDialog
            {
                Filter = "CSV Excel UTF-8 (*.csv)|*.csv",
                DefaultExt = ".csv",
                FileName = $"RevisionCloud_{modeTag}_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                DrawingRegisterLogic.ExportCloudAuditCsv(rowsToExport, dlg.FileName);
                ShowInfo($"Đã xuất thành công báo cáo {rowsToExport.Count} dòng kiểm soát Revision Cloud ra file:\n{dlg.FileName}", "Xuất Báo Cáo Thành Công");
            }
            catch (Exception ex)
            {
                ShowError($"Lỗi khi ghi file CSV:\n{ex.Message}", "Lỗi Xuất File");
            }
        }

        // ======================================================================
        // TAB 3: DRAWING REGISTER (SỔ BẢN VẼ)
        // ======================================================================
        private void PopulateRegisterCombos(long? selectedTargetRevId = null)
        {
            _suppressRegFilter = true;
            try
            {
                string prevGrp = (cboRegGroupFilter.SelectedItem as ComboBoxItem)?.Tag as string;
                cboRegGroupFilter.Items.Clear();
                cboRegGroupFilter.Items.Add(new ComboBoxItem { Content = "Tất cả Nhóm / Tầng", Tag = null });
                int selGrpIdx = 0;
                for (int i = 0; i < _regGroups.Count; i++)
                {
                    string grp = _regGroups[i];
                    cboRegGroupFilter.Items.Add(new ComboBoxItem { Content = grp, Tag = grp });
                    if (!string.IsNullOrEmpty(prevGrp) && string.Equals(grp, prevGrp, StringComparison.Ordinal))
                        selGrpIdx = i + 1;
                }
                cboRegGroupFilter.SelectedIndex = selGrpIdx;

                long? prevRevId = (cboRegRevFilter.SelectedItem as ComboBoxItem)?.Tag as long?;
                List<ProjectRevisionInfo> revsDesc = _regRevisions.OrderByDescending(x => x.SequenceNumber).ToList();

                cboRegRevFilter.Items.Clear();
                cboRegRevFilter.Items.Add(new ComboBoxItem { Content = "Tất cả đợt Revision", Tag = null });
                int selRevIdx = 0;
                for (int i = 0; i < revsDesc.Count; i++)
                {
                    ProjectRevisionInfo rev = revsDesc[i];
                    string label = !string.IsNullOrEmpty(rev.ComboLabel) ? rev.ComboLabel : $"Seq {rev.SequenceNumber:D2}";
                    cboRegRevFilter.Items.Add(new ComboBoxItem { Content = label, Tag = rev.Id });
                    if (prevRevId.HasValue && rev.Id == prevRevId.Value)
                        selRevIdx = i + 1;
                }
                cboRegRevFilter.SelectedIndex = selRevIdx;

                long? keepRevId = selectedTargetRevId ?? (cboRegTargetRevision.SelectedItem as ComboBoxItem)?.Tag as long?;
                cboRegTargetRevision.Items.Clear();
                if (revsDesc.Count == 0)
                {
                    cboRegTargetRevision.Items.Add(new ComboBoxItem { Content = "(Dự án chưa có Revision)", Tag = null });
                    cboRegTargetRevision.SelectedIndex = 0;
                }
                else
                {
                    int targetSelIdx = 0;
                    for (int i = 0; i < revsDesc.Count; i++)
                    {
                        ProjectRevisionInfo rev = revsDesc[i];
                        cboRegTargetRevision.Items.Add(new ComboBoxItem
                        {
                            Content = AssemblyManagerHelpers.FormatRegisterTargetRevisionLabel(rev),
                            Tag = rev.Id
                        });
                        if (keepRevId.HasValue && rev.Id == keepRevId.Value)
                            targetSelIdx = i;
                    }
                    cboRegTargetRevision.SelectedIndex = targetSelIdx;
                }
            }
            finally
            {
                _suppressRegFilter = false;
            }
        }

        private void UpdateRegisterKpi()
        {
            lblRegKpiTotal.Text = _registerData.TotalSheets.ToString();
            lblRegKpiNormal.Text = _registerData.NormalSheets.ToString();
            lblRegKpiAsm.Text = _registerData.AssemblySheets.ToString();
            lblRegKpiRevCount.Text = _registerData.ActiveRevCount.ToString();
            UpdateRegisterCheckedCount();
        }

        private void UpdateRegisterCheckedCount()
        {
            int totalChecked = _regAllRows.Count(r => r.IsChecked);
            int dispChecked = _regDisplayedRows.Count(r => r.IsChecked);
            lblRegKpiChecked.Text = totalChecked.ToString();
            lblRegSelectedCount.Text = $"{dispChecked} / {_regDisplayedRows.Count}";
        }

        private void ApplyRegisterFilter()
        {
            string kindFilter = cboRegKindFilter.SelectedIndex switch
            {
                1 => "normal",
                2 => "assembly",
                _ => "all"
            };
            string grpFilter = (cboRegGroupFilter.SelectedItem as ComboBoxItem)?.Tag as string;
            string issueFilter = cboRegIssueFilter.SelectedIndex switch
            {
                1 => "IFC",
                2 => "IFA",
                3 => "PREPARATION",
                4 => "unmarked",
                _ => "all"
            };
            long? revIdFilter = (cboRegRevFilter.SelectedItem as ComboBoxItem)?.Tag as long?;
            bool sortByName = GetSortAssemblyByName();
            bool onlyChecked = chkRegOnlyChecked.IsChecked == true;

            _regDisplayedRows = DrawingRegisterLogic.FilterRegisterRows(
                _regAllRows,
                kindFilter,
                grpFilter,
                issueFilter,
                revIdFilter,
                txtRegSearch.Text,
                sortByName,
                onlyChecked);

            lvDrawingRegister.ItemsSource = _regDisplayedRows;
            UpdateRegisterCheckedCount();
        }

        private void OnRegCheckBoxClick(object sender, RoutedEventArgs e)
        {
            if (!(e.OriginalSource is CheckBox cb) || !(cb.DataContext is DrawingRegisterRowItem row))
                return;

            bool newState = cb.IsChecked == true;
            row.IsChecked = newState;

            if (!newState && chkRegOnlyChecked.IsChecked == true)
            {
                if (!_regRefreshPending)
                {
                    _regRefreshPending = true;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _regRefreshPending = false;
                        ApplyRegisterFilter();
                    }));
                }
            }
            else
            {
                UpdateRegisterCheckedCount();
            }
        }

        private void OnRegKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Space) return;
            List<DrawingRegisterRowItem> sel = lvDrawingRegister.SelectedItems.Cast<DrawingRegisterRowItem>().ToList();
            if (sel.Count == 0) return;

            bool newState = !sel[0].IsChecked;
            foreach (DrawingRegisterRowItem item in sel)
                item.IsChecked = newState;

            if (chkRegOnlyChecked.IsChecked == true)
                ApplyRegisterFilter();
            else
                UpdateRegisterCheckedCount();

            e.Handled = true;
        }

        private void OnRegSelectAll(object sender, RoutedEventArgs e)
        {
            foreach (DrawingRegisterRowItem r in _regDisplayedRows) r.IsChecked = true;
            UpdateRegisterCheckedCount();
        }

        private void OnRegDeselectAll(object sender, RoutedEventArgs e)
        {
            foreach (DrawingRegisterRowItem r in _regDisplayedRows) r.IsChecked = false;
            if (chkRegOnlyChecked.IsChecked == true)
                ApplyRegisterFilter();
            else
                UpdateRegisterCheckedCount();
        }

        private List<DrawingRegisterRowItem> GetRegTargetRows(bool fallbackToSelected, string actionLabel)
        {
            List<DrawingRegisterRowItem> rows = _regDisplayedRows.Where(r => r.IsChecked).ToList();
            if (rows.Count == 0 && fallbackToSelected)
                rows = lvDrawingRegister.SelectedItems.Cast<DrawingRegisterRowItem>().ToList();

            if (rows.Count == 0)
            {
                var displayedSet = new HashSet<DrawingRegisterRowItem>(_regDisplayedRows);
                int hiddenCnt = _regAllRows.Count(r => r.IsChecked && !displayedSet.Contains(r));
                if (hiddenCnt > 0)
                {
                    ShowInfo(
                        $"Đang có {hiddenCnt} Sheet đã tích chọn nhưng đang bị ẩn bởi bộ lọc hiện tại.\n" +
                        $"Hãy xóa bớt bộ lọc hoặc tích chọn trong danh sách đang hiển thị để {actionLabel}.",
                        "Chưa có Sheet hiển thị được chọn");
                }
                else
                {
                    ShowInfo($"Vui lòng tích chọn ít nhất 1 Sheet trong Sổ Bản Vẽ để {actionLabel}.");
                }
                return new List<DrawingRegisterRowItem>();
            }
            return rows;
        }

        private void OnRegSetRevision(object sender, RoutedEventArgs e)
        {
            var selItem = cboRegTargetRevision.SelectedItem as ComboBoxItem;
            if (!(selItem?.Tag is long targetRevId))
            {
                ShowInfo("Vui lòng chọn một đợt Revision hợp lệ (hoặc nhấn '+ Tạo' để thêm mới).");
                return;
            }
            string revDisplay = selItem.Content?.ToString() ?? "Revision";

            List<DrawingRegisterRowItem> rows = GetRegTargetRows(false, "gán Revision");
            if (rows.Count == 0) return;

            var sheetIds = new List<long>();
            int normCnt = 0, asmCnt = 0;
            foreach (DrawingRegisterRowItem r in rows)
            {
                if (r.SheetId > 0 && !sheetIds.Contains(r.SheetId))
                {
                    sheetIds.Add(r.SheetId);
                    if (r.IsAssembly) asmCnt++; else normCnt++;
                }
            }

            if (!Confirm(
                $"Bạn có muốn gán Revision:\n'{revDisplay}'\ncho {sheetIds.Count} Sheet đang chọn ({normCnt} Thường, {asmCnt} Assembly) không?",
                "Xác nhận gán Revision (Drawing Register)"))
                return;

            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                var (updatedCnt, _) = AssemblyMutationService.BatchSetRevisionOnSheets(
                    uidoc, targetRevId, sheetIds, "Drawing Register: Batch Set Revision");
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    ShowInfo($"Đã gán thành công Revision '{revDisplay}' cho {updatedCnt} Sheet bản vẽ!\n(Cả 3 tab đã được đồng bộ tự động.)", "Gán Revision Thành Công");
                });
            }, "Drawing Register: Batch Set Revision");
        }

        private void OnRegRemoveRevision(object sender, RoutedEventArgs e)
        {
            var selItem = cboRegTargetRevision.SelectedItem as ComboBoxItem;
            if (!(selItem?.Tag is long targetRevId))
            {
                ShowInfo("Vui lòng chọn đợt Revision cần gỡ khỏi các Sheet đang tích.");
                return;
            }
            string revDisplay = selItem.Content?.ToString() ?? "Revision";

            List<DrawingRegisterRowItem> rows = GetRegTargetRows(false, "gỡ Revision");
            if (rows.Count == 0) return;

            List<long> sheetIds = rows.Select(r => r.SheetId).Where(id => id > 0).Distinct().ToList();
            if (!Confirm(
                $"Bạn có chắc chắn muốn gỡ tick tay đợt Revision:\n'{revDisplay}'\nkhỏi {sheetIds.Count} Sheet đang chọn không?\n\n" +
                "(Nếu Sheet nào có đám mây Revision Cloud của đợt này thì sẽ giữ nguyên Cloud và báo lại cho bạn.)",
                "Xác nhận gỡ Revision (Drawing Register)"))
                return;

            bool sortByName = GetSortAssemblyByName();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null) return;
                var (removedCnt, cloudKeptCnt, untouchedCnt) = AssemblyMutationService.BatchRemoveManualRevisionFromSheets(
                    uidoc, targetRevId, sheetIds);
                AssemblyManagerFullSnapshot snap = AssemblyDataCollector.CollectFullSnapshot(uidoc, sortByName);
                SafeUiInvoke(() =>
                {
                    ApplyFullSnapshotRefresh(snap);
                    var lines = new List<string>
                    {
                        $"Kết quả gỡ Revision '{revDisplay}':",
                        $"• Đã gỡ tick tay: {removedCnt} Sheet"
                    };
                    if (cloudKeptCnt > 0) lines.Add($"• Giữ nguyên (có đám mây Cloud): {cloudKeptCnt} Sheet");
                    if (untouchedCnt > 0) lines.Add($"• Không có đợt Rev này: {untouchedCnt} Sheet");
                    lines.Add("\n(Cả 3 tab đã được đồng bộ tự động.)");
                    ShowInfo(string.Join("\n", lines), "Hoàn tất gỡ Revision");
                });
            }, "Drawing Register: Batch Remove Revision");
        }

        private void OnRegDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (lvDrawingRegister.SelectedItem is DrawingRegisterRowItem row && row.SheetId > 0)
                OpenSheetsInRevit(new List<long> { row.SheetId });
        }

        private void OnRegOpenSheet(object sender, RoutedEventArgs e)
        {
            List<DrawingRegisterRowItem> rows = GetRegTargetRows(true, "mở bản vẽ");
            if (rows.Count == 0) return;

            List<long> sheetIds = rows.Select(r => r.SheetId).Where(id => id > 0).Distinct().ToList();
            if (sheetIds.Count == 0) return;

            if (sheetIds.Count > 10 &&
                !Confirm($"Bạn đang chọn mở {sheetIds.Count} Sheet cùng lúc trong Revit.\nBạn có muốn tiếp tục?", "Xác nhận mở nhiều Sheet"))
                return;

            OpenSheetsInRevit(sheetIds);
        }

        private void OnRegCreatePrintSet(object sender, RoutedEventArgs e)
        {
            List<DrawingRegisterRowItem> rows = GetRegTargetRows(true, "tạo Set In");
            if (rows.Count == 0) return;

            List<long> sheetIds = rows.Select(r => r.SheetId).Where(id => id > 0).Distinct().ToList();
            string stageTag = AssemblyManagerHelpers.SuggestPrintSetStageTag(rows.Select(r => r.IssueStatus), "REGISTER");
            string defaultName = $"HT_DR_{stageTag}_{DateTime.Now:yyyy-MM-dd}";
            string prompt = $"Nhập tên Set In cho {sheetIds.Count} Sheet bản vẽ được chọn từ Sổ Bản Vẽ\n(Dùng cho lệnh Print Ctrl+P hoặc Export PDF / DWG):";
            CreatePrintSetFromSheetIds(sheetIds, defaultName, prompt, "Tạo Set In (Sheet Set)");
        }

        private void OnRegExportCsv(object sender, RoutedEventArgs e)
        {
            List<DrawingRegisterRowItem> rows = GetRegTargetRows(false, "xuất CSV");
            if (rows.Count == 0) return;

            bool dropUnused = chkRegDropEmptyRevs.IsChecked == true;
            bool sortByName = GetSortAssemblyByName();

            List<DrawingRegisterRowItem> orderedRows = DrawingRegisterLogic.SortSheetItems(rows, sortByName);
            List<ProjectRevisionInfo> exportRevs = DrawingRegisterLogic.ResolveActiveRevisions(_regRevisions, orderedRows, dropUnused);
            if (exportRevs.Count == 0)
                exportRevs = _regRevisions.OrderBy(r => r.SequenceNumber).ToList();

            string baseTag = AssemblyManagerHelpers.SanitizeName(!string.IsNullOrWhiteSpace(_regProjNumber) ? _regProjNumber : _regProjName);
            var dlg = new SaveFileDialog
            {
                Filter = "CSV Excel UTF-8 (*.csv)|*.csv",
                DefaultExt = ".csv",
                FileName = $"{baseTag}_Drawing_Register_{DateTime.Now:yyyyMMdd_HHmm}.csv"
            };
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                DrawingRegisterLogic.ExportDrawingRegisterCsv(orderedRows, exportRevs, dlg.FileName);
                ShowInfo($"Đã xuất thành công {orderedRows.Count} Sheet ({exportRevs.Count} cột Revision) ra file CSV:\n{dlg.FileName}", "Xuất CSV Thành Công");
            }
            catch (Exception ex)
            {
                ShowError($"Lỗi khi xuất file CSV Drawing Register:\n{ex.Message}");
            }
        }

        private void OnRegExportExcel(object sender, RoutedEventArgs e)
        {
            List<DrawingRegisterRowItem> rows = GetRegTargetRows(false, "xuất Excel Drawing Register");
            if (rows.Count == 0) return;

            bool dropUnused = chkRegDropEmptyRevs.IsChecked == true;
            bool sortByName = GetSortAssemblyByName();
            bool openAfter = chkRegOpenAfterExport.IsChecked == true;

            List<DrawingRegisterRowItem> orderedRows = DrawingRegisterLogic.SortSheetItems(rows, sortByName);
            List<ProjectRevisionInfo> exportRevs = DrawingRegisterLogic.ResolveActiveRevisions(_regRevisions, orderedRows, dropUnused);
            if (exportRevs.Count == 0)
            {
                ShowInfo(
                    "Dự án chưa có đợt Revision nào có Ngày phát hành (RevisionDate).\n" +
                    "Vui lòng nhập ngày Revision trong Revit (hoặc Tab 1 → Tạo Đợt Rev) trước khi xuất Excel chuẩn HPCE.",
                    "Thiếu Ngày Revision");
                return;
            }

            string baseTag = AssemblyManagerHelpers.SanitizeName(!string.IsNullOrWhiteSpace(_regProjNumber) ? _regProjNumber : _regProjName);
            var dlg = new SaveFileDialog
            {
                Filter = "Excel Workbook (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx",
                FileName = $"{baseTag}_Drawing_Issue_Register_{DateTime.Now:yyyyMMdd}.xlsx"
            };
            if (dlg.ShowDialog(this) != true) return;

            Cursor = Cursors.Wait;
            try
            {
                DrawingRegisterService.ExportDrawingRegisterXlsx(
                    orderedRows,
                    exportRevs,
                    dlg.FileName,
                    _regProjName,
                    _regProjNumber);
            }
            catch (Exception ex)
            {
                Cursor = null;
                ShowError($"Lỗi khi xuất Excel Drawing Register:\n{ex.Message}", "Lỗi Xuất Excel");
                return;
            }
            finally
            {
                Cursor = null;
            }

            if (openAfter)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
                }
                catch { }
            }

            ShowInfo(
                "Đã xuất thành công Drawing Issue Register!\n\n" +
                $"• Số bản vẽ đã xuất: {orderedRows.Count} Sheet\n" +
                $"• Số cột Revision: {exportRevs.Count} đợt\n" +
                $"• Đường dẫn: {dlg.FileName}",
                "Xuất Drawing Register Thành Công");
        }
    }
}
