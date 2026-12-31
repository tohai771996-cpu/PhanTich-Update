using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.AutoDim;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.AutoDim;
using HT.PrecastModel.Revit.ShopDrawing;

namespace HT.PrecastModel.UI.ShopDrawing
{
    public partial class ShopDrawingProWindow : Window
    {
        private readonly ShopDrawingExternalHandler _handler;
        private readonly ExternalEvent _extEvent;

        private List<SheetPickItem> _templateSheets = new List<SheetPickItem>();
        private List<AssemblyTargetItem> _allAssemblies = new List<AssemblyTargetItem>();
        private SheetTemplateSnapshot _currentSnapshot;
        private AutoDimCatalogSnapshot _dimCatalog;
        private AutoDimSettings _autoDimSettings;
        private long _lastCreatedSheetId = -1;
        private bool _isLoading = true;
        private bool _isBusy;

        public ShopDrawingProWindow(
            Document initialDoc,
            UIDocument initialUidoc,
            ShopDrawingExternalHandler handler,
            ExternalEvent extEvent)
        {
            InitializeComponent();
            _handler = handler;
            _extEvent = extEvent;

            if (_handler != null)
            {
                _handler.RunCompleted += OnRunCompleted;
                _handler.AssembliesPicked += OnAssembliesPicked;
                _handler.DataRefreshed += OnDataRefreshed;
                _handler.TemplateAnalyzed += OnTemplateAnalyzed;
                _handler.ActiveSheetResolved += OnActiveSheetResolved;
                _handler.StatusReported += OnStatusReported;
            }

            Closed += OnWindowClosed;

            LoadInitialDataSync(initialDoc, initialUidoc);
            _isLoading = false;
            RefreshPreview();
            UpdateActionButtonVisual();
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            if (_handler != null)
            {
                _handler.RunCompleted -= OnRunCompleted;
                _handler.AssembliesPicked -= OnAssembliesPicked;
                _handler.DataRefreshed -= OnDataRefreshed;
                _handler.TemplateAnalyzed -= OnTemplateAnalyzed;
                _handler.ActiveSheetResolved -= OnActiveSheetResolved;
                _handler.StatusReported -= OnStatusReported;
            }
            try { _extEvent?.Dispose(); } catch { }
        }

        private void LoadInitialDataSync(Document doc, UIDocument uidoc)
        {
            if (doc == null) return;

            var payload = new ShopDrawingRefreshPayload
            {
                TemplateSheets = SheetTemplateAnalyzer.GetAvailableTemplateSheets(doc),
                Assemblies = SheetTemplateAnalyzer.GetTargetAssemblies(doc),
                DimCatalog = AutoDimScannerService.CollectCatalog(doc),
                ActiveSheetId = (doc.ActiveView is ViewSheet actSh) ? actSh.Id.Value : -1
            };

            if (uidoc != null)
            {
                try
                {
                    foreach (ElementId id in uidoc.Selection.GetElementIds())
                    {
                        Element el = doc.GetElement(id);
                        if (el is AssemblyInstance a) payload.CurrentlySelectedAssemblyIds.Add(a.Id.Value);
                        else if (el != null && el.AssemblyInstanceId != ElementId.InvalidElementId)
                            payload.CurrentlySelectedAssemblyIds.Add(el.AssemblyInstanceId.Value);
                    }
                }
                catch { }
            }

            ApplyRefreshPayload(payload, preserveChecked: false, initialDoc: doc);
        }

        private void ApplyRefreshPayload(ShopDrawingRefreshPayload payload, bool preserveChecked, Document initialDoc = null)
        {
            if (payload == null) return;
            var prevChecked = preserveChecked
                ? new HashSet<long>(_allAssemblies.Where(a => a.IsChecked).Select(a => a.AssemblyId))
                : payload.CurrentlySelectedAssemblyIds;

            long prevTemplateId = (CboTemplateSheet.SelectedItem as SheetPickItem)?.SheetId ?? -1;

            _isLoading = true;
            try
            {
                _templateSheets = payload.TemplateSheets ?? new List<SheetPickItem>();
                ApplyTemplateSearchFilter(keepSheetId: prevTemplateId, activeSheetId: payload.ActiveSheetId, triggerAnalyze: false);

                _allAssemblies = payload.Assemblies ?? new List<AssemblyTargetItem>();
                foreach (var a in _allAssemblies)
                    a.IsChecked = prevChecked.Contains(a.AssemblyId);
                ApplyAssemblyFilter();

                _dimCatalog = payload.DimCatalog;
                _autoDimSettings = AutoDimConfigStorage.Load();
                if (_dimCatalog != null)
                {
                    CboTab2DimStyle.ItemsSource = _dimCatalog.LinearDimTypes;
                    CboTab2DimStyle.SelectedIndex = FindBestIndex(_dimCatalog.LinearDimTypes, _autoDimSettings.DimTypeName, new[] { "2.5 MS ARIAL NARROW", "ARIAL NARROW" });

                    CboTab2SpotTop.ItemsSource = _dimCatalog.SpotElevTypes;
                    CboTab2SpotTop.SelectedIndex = FindBestIndex(_dimCatalog.SpotElevTypes, _autoDimSettings.SpotTypeTopName, new[] { "1. TOP - SD", "TOP - SD", "TOP" });

                    CboTab2SpotBot.ItemsSource = _dimCatalog.SpotElevTypes;
                    CboTab2SpotBot.SelectedIndex = FindBestIndex(_dimCatalog.SpotElevTypes, _autoDimSettings.SpotTypeBottomName, new[] { "1. BOP - SD", "BOP - SD", "BOP", "BOT" });
                }
            }
            finally
            {
                _isLoading = false;
            }

            if (CboTemplateSheet.SelectedItem is SheetPickItem pick)
            {
                if (initialDoc != null)
                {
                    ViewSheet sh = initialDoc.GetElement(new ElementId(pick.SheetId)) as ViewSheet;
                    ApplyTemplateSnapshot(sh != null ? SheetTemplateAnalyzer.AnalyzeTemplateSheet(initialDoc, sh) : null);
                }
                else
                {
                    RequestAnalyzeTemplate(pick.SheetId);
                }
            }
        }

        private void ApplyTemplateSnapshot(SheetTemplateSnapshot snap)
        {
            _currentSnapshot = snap;
            if (_currentSnapshot != null)
            {
                LblTemplateSummary.Text = _currentSnapshot.SummaryText;
                IcTemplateViews.ItemsSource = _currentSnapshot.Viewports;
                IcTemplateSchedules.ItemsSource = _currentSnapshot.Schedules;
                IcTemplateLegends.ItemsSource = _currentSnapshot.Legends;
            }
            else
            {
                LblTemplateSummary.Text = "Không đọc được cấu trúc Sheet mẫu.";
                IcTemplateViews.ItemsSource = null;
                IcTemplateSchedules.ItemsSource = null;
                IcTemplateLegends.ItemsSource = null;
            }

            RefreshPreview();
        }

        private static int FindBestIndex(List<NamedTypeId> items, string saved, string[] fallbacks)
        {
            if (items == null || items.Count == 0) return -1;
            if (!string.IsNullOrWhiteSpace(saved))
            {
                int i = items.FindIndex(x => string.Equals(x.Name, saved, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) return i;
            }
            foreach (string fb in fallbacks)
            {
                int i = items.FindIndex(x => x.Name.IndexOf(fb, StringComparison.OrdinalIgnoreCase) >= 0);
                if (i >= 0) return i;
            }
            return 0;
        }

        private void RequestAnalyzeTemplate(long sheetId)
        {
            if (_handler == null || _extEvent == null) return;
            _handler.PendingSheetId = sheetId;
            _handler.PendingAction = ShopDrawingActionKind.AnalyzeTemplate;
            _extEvent.Raise();
        }

        private ShopDrawingTabMode GetActiveTabMode()
        {
            int idx = MainTabControl?.SelectedIndex ?? 0;
            if (idx == 1) return ShopDrawingTabMode.SheetAndAutoDim;
            if (idx == 2) return ShopDrawingTabMode.FullClone;
            return ShopDrawingTabMode.LayoutOnly;
        }

        private void RefreshPreview()
        {
            if (_isLoading || SheetPreview == null) return;
            var selViews = _currentSnapshot != null ? new HashSet<long>(_currentSnapshot.Viewports.Where(v => v.IsSelected).Select(v => v.ViewId)) : null;
            var selScheds = _currentSnapshot != null ? new HashSet<long>(_currentSnapshot.Schedules.Where(s => s.IsSelected).Select(s => s.ScheduleViewId)) : null;
            var selLegs = _currentSnapshot != null ? new HashSet<long>(_currentSnapshot.Legends.Where(l => l.IsSelected).Select(l => l.LegendViewId)) : null;

            SheetPreview.UpdatePreview(
                _currentSnapshot,
                GetActiveTabMode(),
                ChkIncludeViews?.IsChecked == true,
                ChkIncludeSchedules?.IsChecked == true,
                ChkIncludeLegends?.IsChecked == true,
                selViews,
                selScheds,
                selLegs);
        }

        private void UpdateActionButtonVisual()
        {
            if (BtnExecute == null) return;
            ShopDrawingTabMode mode = GetActiveTabMode();
            if (mode == ShopDrawingTabMode.LayoutOnly)
            {
                BtnExecute.Content = "Chạy Gói A — Tạo Sheet, Views & Schedules";
                BtnExecute.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x02, 0x84, 0xC7));
            }
            else if (mode == ShopDrawingTabMode.SheetAndAutoDim)
            {
                BtnExecute.Content = "Chạy Gói B — Tạo Sheet + Auto Dim Pro";
                BtnExecute.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x05, 0x96, 0x69));
            }
            else
            {
                BtnExecute.Content = "Chạy Gói C — Full Clone 3.0 (2D + Tags + Dims)";
                BtnExecute.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x7C, 0x3A, 0xED));
            }
        }

        private void ApplyTemplateSearchFilter(long keepSheetId, long activeSheetId, bool triggerAnalyze)
        {
            string q = (TxtTemplateSearch?.Text ?? string.Empty).Trim();
            if (LblTemplateSearchHint != null)
                LblTemplateSearchHint.Visibility = string.IsNullOrEmpty(q)
                    ? System.Windows.Visibility.Visible
                    : System.Windows.Visibility.Collapsed;

            List<SheetPickItem> filtered = string.IsNullOrEmpty(q)
                ? _templateSheets
                : _templateSheets.Where(s =>
                    s.SheetNumber.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.SheetName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();

            if (LblTemplateCount != null)
                LblTemplateCount.Text = string.IsNullOrEmpty(q)
                    ? $"{_templateSheets.Count} sheet"
                    : $"{filtered.Count}/{_templateSheets.Count} sheet";

            bool prevLoading = _isLoading;
            _isLoading = true;
            try
            {
                CboTemplateSheet.ItemsSource = filtered;
                int idx = keepSheetId > 0 ? filtered.FindIndex(s => s.SheetId == keepSheetId) : -1;
                if (idx < 0 && string.IsNullOrEmpty(q))
                    idx = filtered.FindIndex(s => string.Equals(s.SheetNumber, "L1P010", StringComparison.OrdinalIgnoreCase));
                if (idx < 0 && activeSheetId > 0)
                    idx = filtered.FindIndex(s => s.SheetId == activeSheetId);
                if (idx < 0 && filtered.Count > 0)
                    idx = 0;

                CboTemplateSheet.SelectedIndex = idx;
            }
            finally
            {
                _isLoading = prevLoading;
            }

            if (triggerAnalyze)
            {
                if (CboTemplateSheet.SelectedItem is SheetPickItem pick)
                    RequestAnalyzeTemplate(pick.SheetId);
                else
                    ApplyTemplateSnapshot(null);
            }
        }

        private void ApplyAssemblyFilter()
        {
            if (LstAssemblies == null) return;
            string q = (TxtAsmSearch?.Text ?? string.Empty).Trim();
            int fIdx = CboAsmFilter?.SelectedIndex ?? 0;

            IEnumerable<AssemblyTargetItem> filtered = _allAssemblies;
            if (fIdx == 1) filtered = filtered.Where(a => !a.HasSheet);
            else if (fIdx == 2) filtered = filtered.Where(a => a.IsIncomplete);

            if (!string.IsNullOrEmpty(q))
                filtered = filtered.Where(a => a.AssemblyName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);

            LstAssemblies.ItemsSource = filtered.ToList();
            UpdateSelectedCountLabel();
        }

        private void UpdateSelectedCountLabel()
        {
            if (LblSelectedCount == null) return;
            int cnt = _allAssemblies.Count(a => a.IsChecked);
            LblSelectedCount.Text = $"Đã chọn: {cnt} / {_allAssemblies.Count}";
        }

        private void SetBusy(bool busy, string statusMsg = null)
        {
            _isBusy = busy;
            BtnExecute.IsEnabled = !busy;
            BtnPickFromModel.IsEnabled = !busy;
            BtnRefresh.IsEnabled = !busy;
            if (!string.IsNullOrEmpty(statusMsg))
                LblStatus.Text = statusMsg;
        }

        // ---- ExternalEvent Callbacks (marshaled onto UI thread) ----

        private void OnRunCompleted(ShopDrawingRunReport report)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SetBusy(false);
                if (report == null) return;

                var firstOk = report.Items.FirstOrDefault(i => i.Success && i.SheetId > 0);
                if (firstOk != null)
                {
                    _lastCreatedSheetId = firstOk.SheetId;
                    BtnOpenLastSheet.IsEnabled = true;
                }

                LblStatus.Text = report.Summary;
                string detailLines = string.Join("\n", report.Items.Select(i => $"• {i.AssemblyName}: {i.Message}"));
                var dlg = new TaskDialog("Shop Drawing Pro — Kết quả")
                {
                    MainInstruction = report.Summary,
                    MainContent = detailLines,
                    MainIcon = report.OverallSuccess ? TaskDialogIcon.TaskDialogIconInformation : TaskDialogIcon.TaskDialogIconWarning
                };
                dlg.Show();

                // Refresh assembly status badges while preserving checked selection
                if (_handler != null && _extEvent != null)
                {
                    _handler.PendingAction = ShopDrawingActionKind.RefreshData;
                    _extEvent.Raise();
                }
            }));
        }

        private void OnAssembliesPicked(List<long> pickedIds)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SetBusy(false);
                if (pickedIds != null && pickedIds.Count > 0)
                {
                    var pickedSet = new HashSet<long>(pickedIds);
                    foreach (var a in _allAssemblies)
                    {
                        if (pickedSet.Contains(a.AssemblyId))
                            a.IsChecked = true;
                    }
                    LstAssemblies.Items.Refresh();
                    UpdateSelectedCountLabel();
                    LblStatus.Text = $"Đã chọn thêm {pickedSet.Count} Assembly từ Model.";
                }
                Activate();
            }));
        }

        private void OnDataRefreshed(ShopDrawingRefreshPayload payload)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SetBusy(false);
                ApplyRefreshPayload(payload, preserveChecked: true);
                LblStatus.Text = $"Đã làm mới: {_templateSheets.Count} Sheet mẫu, {_allAssemblies.Count} Assembly.";
            }));
        }

        private void OnTemplateAnalyzed(SheetTemplateSnapshot snap)
        {
            Dispatcher.BeginInvoke(new Action(() => ApplyTemplateSnapshot(snap)));
        }

        private void OnActiveSheetResolved(long sheetId, string sheetNumber)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                TxtTemplateSearch.Text = string.Empty;
                ApplyTemplateSearchFilter(keepSheetId: sheetId, activeSheetId: sheetId, triggerAnalyze: true);
                LblStatus.Text = $"Đã chọn Sheet mẫu đang mở: {sheetNumber}.";
            }));
        }

        private void OnStatusReported(string msg, bool isErr)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SetBusy(false);
                LblStatus.Text = msg;
                LblStatus.Foreground = new SolidColorBrush(isErr
                    ? System.Windows.Media.Color.FromRgb(0xDC, 0x26, 0x26)
                    : System.Windows.Media.Color.FromRgb(0x47, 0x55, 0x69));
            }));
        }

        // ---- UI Event Handlers ----

        private void CboTemplateSheet_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            if (CboTemplateSheet.SelectedItem is SheetPickItem pick)
                RequestAnalyzeTemplate(pick.SheetId);
        }

        private void TxtTemplateSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isLoading) return;
            long prevId = (CboTemplateSheet.SelectedItem as SheetPickItem)?.SheetId ?? -1;
            ApplyTemplateSearchFilter(keepSheetId: prevId, activeSheetId: -1, triggerAnalyze: true);
        }

        private void BtnClearTemplateSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtTemplateSearch.Text = string.Empty;
            TxtTemplateSearch.Focus();
        }

        private void BtnUseActiveSheet_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _handler == null || _extEvent == null) return;
            _handler.PendingAction = ShopDrawingActionKind.UseActiveSheet;
            _extEvent.Raise();
        }

        private void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoading) return;
            UpdateActionButtonVisual();
            RefreshPreview();
        }

        private void PreviewFilter_Changed(object sender, RoutedEventArgs e) => RefreshPreview();
        private void TxtAsmSearch_TextChanged(object sender, TextChangedEventArgs e) { if (!_isLoading) ApplyAssemblyFilter(); }
        private void CboAsmFilter_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_isLoading) ApplyAssemblyFilter(); }
        private void AsmCheckBox_Click(object sender, RoutedEventArgs e) => UpdateSelectedCountLabel();

        private void BtnSelectAllAsm_Click(object sender, RoutedEventArgs e)
        {
            if (LstAssemblies.ItemsSource is IEnumerable<AssemblyTargetItem> visible)
            {
                foreach (var a in visible) a.IsChecked = true;
                LstAssemblies.Items.Refresh();
                UpdateSelectedCountLabel();
            }
        }

        private void BtnSelectNoneAsm_Click(object sender, RoutedEventArgs e)
        {
            foreach (var a in _allAssemblies) a.IsChecked = false;
            LstAssemblies.Items.Refresh();
            UpdateSelectedCountLabel();
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _handler == null || _extEvent == null) return;
            SetBusy(true, "Đang làm mới dữ liệu từ Revit...");
            _handler.PendingAction = ShopDrawingActionKind.RefreshData;
            _extEvent.Raise();
        }

        private void BtnPickFromModel_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _handler == null || _extEvent == null) return;
            SetBusy(true, "Click chọn Assembly / Tấm tường trên Revit (bấm Finish khi xong)...");
            _handler.PendingAction = ShopDrawingActionKind.PickAssemblies;
            _extEvent.Raise();
        }

        private void BtnExecute_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy || _handler == null || _extEvent == null) return;
            if (_currentSnapshot == null)
            {
                LblStatus.Text = "Vui lòng chọn Sheet mẫu hợp lệ.";
                return;
            }

            var targetIds = _allAssemblies.Where(a => a.IsChecked).Select(a => a.AssemblyId).ToList();
            if (targetIds.Count == 0)
            {
                TaskDialog.Show("Shop Drawing Pro", "Vui lòng tick chọn ít nhất 1 Assembly đích (hoặc bấm 'Pick trên Model').");
                return;
            }

            var autoDimCfg = _autoDimSettings ?? new AutoDimSettings();
            autoDimCfg.IncludeOverall = ChkTab2Overall.IsChecked == true;
            autoDimCfg.IncludeDiagonal = ChkTab2Diagonal.IsChecked == true;
            autoDimCfg.IncludeOpenings = ChkTab2Openings.IsChecked == true;
            autoDimCfg.IncludeDummyJoints = ChkTab2DummyJoints.IsChecked == true;
            autoDimCfg.IncludeRecesses = ChkTab2Recesses.IsChecked == true;
            autoDimCfg.SpotElevTop = ChkTab2Spots.IsChecked == true;
            autoDimCfg.SpotElevBottom = ChkTab2Spots.IsChecked == true;

            var opts = new ShopDrawingRunOptions
            {
                Mode = GetActiveTabMode(),
                ExistingPolicy = RadRebuildFresh.IsChecked == true
                    ? ExistingSheetPolicy.RebuildFresh
                    : ExistingSheetPolicy.FillMissingOnly,
                TemplateSheetId = _currentSnapshot.SheetId,
                IncludeViews = ChkIncludeViews.IsChecked == true,
                IncludeSchedules = ChkIncludeSchedules.IsChecked == true,
                IncludeLegends = ChkIncludeLegends.IsChecked == true,
                CopyTitleBlockFlags = ChkCopyTitleBlockFlags.IsChecked == true,
                SyncDetailNumbers = ChkSyncDetailNumbers.IsChecked == true,
                SelectedTemplateViewIds = new HashSet<long>(_currentSnapshot.Viewports.Where(v => v.IsSelected).Select(v => v.ViewId)),
                SelectedTemplateScheduleIds = new HashSet<long>(_currentSnapshot.Schedules.Where(s => s.IsSelected).Select(s => s.ScheduleViewId)),
                SelectedTemplateLegendIds = new HashSet<long>(_currentSnapshot.Legends.Where(l => l.IsSelected).Select(l => l.LegendViewId)),

                AutoDimSettings = autoDimCfg,
                AutoDimStyleId = (CboTab2DimStyle.SelectedItem as NamedTypeId)?.ElementIdValue,
                AutoDimOverallStyleId = _dimCatalog?.OverallDimTypeId,
                AutoDimRedStyleId = _dimCatalog?.RedDimTypeId,
                AutoDimSpotTopId = (CboTab2SpotTop.SelectedItem as NamedTypeId)?.ElementIdValue,
                AutoDimSpotBottomId = (CboTab2SpotBot.SelectedItem as NamedTypeId)?.ElementIdValue,

                Clone2DDetailsAndGroups = ChkTab3Clone2D.IsChecked == true,
                CloneDimensions = ChkTab3CloneDims.IsChecked == true,
                CloneSpotElevations = ChkTab3CloneSpots.IsChecked == true,
                CloneIndependentTags = ChkTab3CloneTags.IsChecked == true,
                ResyncViewportsAfterClone = ChkTab3ResyncVps.IsChecked == true,
                CleanExistingAnnotations = ChkTab3CleanExisting.IsChecked == true,
                FlipViewDirection = ChkTab3FlipViewDir.IsChecked == true
            };
            opts.TargetAssemblyIds.AddRange(targetIds);

            SetBusy(true, $"Đang chạy cho {targetIds.Count} Assembly ({opts.Mode})...");
            _handler.PendingRunOptions = opts;
            _handler.PendingAction = ShopDrawingActionKind.ExecuteRun;
            _extEvent.Raise();
        }

        private void BtnOpenLastSheet_Click(object sender, RoutedEventArgs e)
        {
            if (_lastCreatedSheetId <= 0 || _handler == null || _extEvent == null) return;
            _handler.PendingSheetId = _lastCreatedSheetId;
            _handler.PendingAction = ShopDrawingActionKind.OpenSheet;
            _extEvent.Raise();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
