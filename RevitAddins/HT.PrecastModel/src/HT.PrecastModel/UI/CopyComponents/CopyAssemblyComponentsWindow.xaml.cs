using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using HT.PrecastModel.Core.CopyComponents;
using HT.PrecastModel.Revit.CopyComponents;

namespace HT.PrecastModel.UI.CopyComponents
{
    public partial class CopyAssemblyComponentsWindow : Window
    {
        private readonly CopyComponentsExternalHandler _handler;
        private readonly ExternalEvent _extEvent;
        private readonly string _logPath;

        private List<HostCandidateItem> _allItems = new List<HostCandidateItem>();
        private List<HostCandidateItem> _visibleTargets = new List<HostCandidateItem>();
        private List<ComponentGroupItem> _compGroupItems = new List<ComponentGroupItem>();
        private HashSet<string> _unselectedCompKeys = new HashSet<string>(StringComparer.Ordinal);
        private long _currentSourceId = -1;
        private bool _suppressSourceSelection;

        public CopyAssemblyComponentsWindow(
            List<HostCandidateItem> initialItems,
            long initialSourceId,
            SourceInspectionPayload initialSourcePayload,
            CopyComponentsExternalHandler handler,
            ExternalEvent extEvent)
        {
            InitializeComponent();
            _handler = handler;
            _extEvent = extEvent;

            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HPCE", "Logs");
            try { Directory.CreateDirectory(logDir); } catch { }
            _logPath = Path.Combine(logDir, "copy_components_last.log");

            _allItems = initialItems ?? new List<HostCandidateItem>();
            _currentSourceId = initialSourceId;
            AttachCandidateSelectionHandlers();

            WireEvents();

            int asmCnt = _allItems.Count(i => i.IsAssembly);
            int wallCnt = _allItems.Count(i => !i.IsAssembly);
            AppendLog($"Sẵn sàng. Đã tải {asmCnt} Assemblies và {wallCnt} Tường lẻ (Standalone Walls).");

            _suppressSourceSelection = true;
            RefreshSourceCombo();
            _suppressSourceSelection = false;

            if (initialSourcePayload != null)
                ApplySourceInspection(initialSourcePayload);
            RefreshTargetList();
        }

        private void WireEvents()
        {
            txt_search_src.TextChanged += (_, __) => RefreshSourceCombo();
            cmb_source.SelectionChanged += OnSourceSelectionChanged;
            btn_pick_source.Click += OnPickSourceClick;
            btn_comp_all.Click += (_, __) => { foreach (ComponentGroupItem cg in _compGroupItems) cg.IsSelected = true; };
            btn_comp_none.Click += (_, __) => { foreach (ComponentGroupItem cg in _compGroupItems) cg.IsSelected = false; };

            txt_search_dst.TextChanged += (_, __) => RefreshTargetList();
            btn_pick_targets.Click += OnPickTargetsClick;
            btn_refresh.Click += OnRefreshClick;
            chk_show_walls.Checked += (_, __) => RefreshTargetList();
            chk_show_walls.Unchecked += (_, __) => RefreshTargetList();
            chk_only_picked.Checked += (_, __) => RefreshTargetList();
            chk_only_picked.Unchecked += (_, __) => RefreshTargetList();
            btn_dst_all.Click += OnDstSelectAllClick;
            btn_dst_none.Click += OnDstDeselectAllClick;

            chk_skip_dup.Checked += (_, __) => { if (chk_skip_dup.IsChecked == true) chk_overwrite_dup.IsChecked = false; };
            chk_overwrite_dup.Checked += (_, __) => { if (chk_overwrite_dup.IsChecked == true) chk_skip_dup.IsChecked = false; };

            btn_open_log.Click += OnOpenLogClick;
            btn_close.Click += (_, __) => Close();
            btn_run.Click += OnRunCopyClick;
        }

        private void AttachCandidateSelectionHandlers()
        {
            foreach (HostCandidateItem it in _allItems)
                it.SelectionChanged = UpdateDstCountLabel;
        }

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

        private void SetBusy(bool busy)
        {
            btn_run.IsEnabled = !busy;
            btn_pick_source.IsEnabled = !busy;
            btn_pick_targets.IsEnabled = !busy;
            btn_refresh.IsEnabled = !busy;
            cmb_source.IsEnabled = !busy;
        }

        private void AppendLog(string msg)
        {
            string line = $"[{DateTime.Now:HH:mm:ss}] {msg}\r\n";
            txt_log.AppendText(line);
            txt_log.ScrollToEnd();
            try
            {
                File.AppendAllText(_logPath, line, new UTF8Encoding(false));
            }
            catch { }
        }

        private void RefreshSourceCombo()
        {
            string q = (txt_search_src.Text ?? string.Empty).Trim().ToLowerInvariant();
            List<HostCandidateItem> filtered = _allItems
                .Where(it => (it.IsAssembly || it.HasComponents || it.ItemId == _currentSourceId) &&
                             (q.Length == 0 || (it.DisplayName ?? string.Empty).ToLowerInvariant().Contains(q)))
                .ToList();

            bool prevSuppress = _suppressSourceSelection;
            _suppressSourceSelection = true;
            try
            {
                cmb_source.ItemsSource = filtered;
                HostCandidateItem chosen = filtered.FirstOrDefault(it => it.ItemId == _currentSourceId)
                    ?? filtered.FirstOrDefault();
                cmb_source.SelectedItem = chosen;
            }
            finally
            {
                _suppressSourceSelection = prevSuppress;
            }

            if (!prevSuppress && cmb_source.SelectedItem is HostCandidateItem activeSrc && activeSrc.ItemId != _currentSourceId)
            {
                RequestInspectSource(activeSrc.ItemId);
            }
        }

        private void RefreshTargetList()
        {
            string q = (txt_search_dst.Text ?? string.Empty).Trim().ToLowerInvariant();
            long srcId = (cmb_source.SelectedItem as HostCandidateItem)?.ItemId ?? _currentSourceId;
            bool showWalls = chk_show_walls.IsChecked == true;
            bool onlyPicked = chk_only_picked.IsChecked == true;

            _visibleTargets = _allItems
                .Where(it => it.ItemId != srcId &&
                             (showWalls || it.IsAssembly || it.IsSelected) &&
                             (!onlyPicked || it.IsSelected) &&
                             (q.Length == 0 || (it.DisplayName ?? string.Empty).ToLowerInvariant().Contains(q)))
                .ToList();

            lst_targets.ItemsSource = _visibleTargets;
            UpdateDstCountLabel();
        }

        private void UpdateDstCountLabel()
        {
            long srcId = (cmb_source.SelectedItem as HostCandidateItem)?.ItemId ?? _currentSourceId;
            List<HostCandidateItem> sel = _allItems.Where(it => it.IsSelected && it.ItemId != srcId).ToList();
            int asmCnt = sel.Count(it => it.IsAssembly);
            int wallCnt = sel.Count(it => !it.IsAssembly);
            txt_dst_count.Text = $"Đã chọn: {sel.Count} Đích ({asmCnt} Assembly, {wallCnt} Tường lẻ)";
        }

        private void OnSourceSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_suppressSourceSelection) return;
            if (!(cmb_source.SelectedItem is HostCandidateItem srcItem))
            {
                txt_source_info.Text = "Chưa chọn Assembly/Tường nguồn.";
                _compGroupItems.Clear();
                lst_components.ItemsSource = null;
                return;
            }

            SaveUnselectedCompKeys();
            RequestInspectSource(srcItem.ItemId);
        }

        private void SaveUnselectedCompKeys()
        {
            _unselectedCompKeys = new HashSet<string>(
                _compGroupItems.Where(cg => !cg.IsSelected).Select(cg => cg.GroupKey),
                StringComparer.Ordinal);
        }

        private void RequestInspectSource(long itemId)
        {
            _currentSourceId = itemId;
            txt_source_info.Text = "Đang đọc hình học và danh sách phụ kiện nguồn...";
            RunInRevit(uiapp =>
            {
                Document doc = uiapp.ActiveUIDocument?.Document;
                if (doc == null) return;
                SourceInspectionPayload payload = CopyComponentsFrameService.InspectSourceElement(doc, itemId);
                SafeUiInvoke(() =>
                {
                    ApplySourceInspection(payload);
                    RefreshTargetList();
                });
            }, "Inspect Source Assembly or Wall");
        }

        private void ApplySourceInspection(SourceInspectionPayload payload)
        {
            if (payload == null) return;
            _currentSourceId = payload.SourceItemId;
            txt_source_info.Text = payload.InfoBanner ?? "Chưa chọn Assembly/Tường nguồn.";

            _compGroupItems = payload.ComponentGroups ?? new List<ComponentGroupItem>();
            foreach (ComponentGroupItem cg in _compGroupItems)
            {
                if (_unselectedCompKeys.Contains(cg.GroupKey))
                    cg.IsSelected = false;
            }
            lst_components.ItemsSource = _compGroupItems;
        }

        private void OnDstSelectAllClick(object sender, RoutedEventArgs e)
        {
            foreach (HostCandidateItem it in _visibleTargets) it.IsSelected = true;
            UpdateDstCountLabel();
        }

        private void OnDstDeselectAllClick(object sender, RoutedEventArgs e)
        {
            foreach (HostCandidateItem it in _allItems) it.IsSelected = false;
            if (chk_only_picked.IsChecked == true)
                RefreshTargetList();
            else
                UpdateDstCountLabel();
        }

        private void OnPickSourceClick(object sender, RoutedEventArgs e)
        {
            SetBusy(true);
            Hide();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                Document doc = uidoc?.Document;
                HostCandidateItem newCandidate = null;
                long? pickedId = null;
                SourceInspectionPayload payload = null;

                try
                {
                    if (doc != null)
                    {
                        Reference r = uidoc.Selection.PickObject(
                            ObjectType.Element,
                            new AssemblyOrHostSelectionFilter(),
                            "Click chọn Assembly hoặc Tường nguồn (Source Assembly / Wall)...");
                        if (r != null)
                        {
                            Element el = doc.GetElement(r.ElementId);
                            pickedId = CopyComponentsFrameService.ResolvePickedToItemId(doc, el);
                            if (pickedId.HasValue)
                            {
                                Element resolvedEl = doc.GetElement(new ElementId(pickedId.Value));
                                newCandidate = CopyComponentsFrameService.CreateCandidateFromElement(doc, resolvedEl);
                                payload = CopyComponentsFrameService.InspectSourceElement(doc, pickedId.Value);
                            }
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
                catch { }

                SafeUiInvoke(() =>
                {
                    Show();
                    Activate();
                    SetBusy(false);

                    if (pickedId.HasValue)
                    {
                        if (!_allItems.Any(i => i.ItemId == pickedId.Value) && newCandidate != null)
                        {
                            newCandidate.SelectionChanged = UpdateDstCountLabel;
                            _allItems.Add(newCandidate);
                        }
                        _currentSourceId = pickedId.Value;
                        _unselectedCompKeys.Clear();

                        _suppressSourceSelection = true;
                        RefreshSourceCombo();
                        _suppressSourceSelection = false;

                        if (payload != null)
                            ApplySourceInspection(payload);
                        RefreshTargetList();
                    }
                });
            }, "Pick Source Assembly or Wall");
        }

        private void OnPickTargetsClick(object sender, RoutedEventArgs e)
        {
            SetBusy(true);
            Hide();
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                Document doc = uidoc?.Document;
                var pickedIds = new HashSet<long>();
                var newCandidates = new List<HostCandidateItem>();

                try
                {
                    if (doc != null)
                    {
                        IList<Reference> refs = uidoc.Selection.PickObjects(
                            ObjectType.Element,
                            new AssemblyOrHostSelectionFilter(),
                            "Quét/Click chọn các Tường lẻ hoặc Assembly đích rồi nhấn Finish trên thanh Options Bar...");
                        if (refs != null)
                        {
                            var hostMap = CopyComponentsFrameService.BuildHostToComponentsMap(doc);
                            foreach (Reference r in refs)
                            {
                                Element el = doc.GetElement(r.ElementId);
                                long? aid = CopyComponentsFrameService.ResolvePickedToItemId(doc, el);
                                if (aid.HasValue && pickedIds.Add(aid.Value))
                                {
                                    Element resolvedEl = doc.GetElement(new ElementId(aid.Value));
                                    HostCandidateItem cand = CopyComponentsFrameService.CreateCandidateFromElement(doc, resolvedEl, hostMap);
                                    if (cand != null) newCandidates.Add(cand);
                                }
                            }
                        }
                    }
                }
                catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
                catch { }

                SafeUiInvoke(() =>
                {
                    Show();
                    Activate();
                    SetBusy(false);

                    if (pickedIds.Count > 0)
                    {
                        foreach (HostCandidateItem cand in newCandidates)
                        {
                            if (!_allItems.Any(i => i.ItemId == cand.ItemId))
                            {
                                cand.SelectionChanged = UpdateDstCountLabel;
                                _allItems.Add(cand);
                            }
                        }

                        foreach (HostCandidateItem it in _allItems)
                        {
                            if (pickedIds.Contains(it.ItemId))
                                it.IsSelected = true;
                        }

                        chk_only_picked.IsChecked = true;
                        RefreshTargetList();
                        AppendLog($"Đã pick {pickedIds.Count} Đích trên Model.");
                    }
                });
            }, "Pick Target Assemblies or Walls");
        }

        private void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            SaveUnselectedCompKeys();
            var prevSelected = new HashSet<long>(_allItems.Where(i => i.IsSelected).Select(i => i.ItemId));
            long keepSrc = _currentSourceId;

            SetBusy(true);
            RunInRevit(uiapp =>
            {
                Document doc = uiapp.ActiveUIDocument?.Document;
                if (doc == null)
                {
                    SafeUiInvoke(() => SetBusy(false));
                    return;
                }

                List<HostCandidateItem> fresh = CopyComponentsFrameService.CollectAllHostCandidates(doc, includeStandaloneWalls: true);
                long resolvedSrc = fresh.Any(i => i.ItemId == keepSrc)
                    ? keepSrc
                    : (fresh.FirstOrDefault(i => i.IsAssembly && i.HasComponents)?.ItemId ?? fresh.FirstOrDefault()?.ItemId ?? -1);
                SourceInspectionPayload payload = resolvedSrc > 0
                    ? CopyComponentsFrameService.InspectSourceElement(doc, resolvedSrc)
                    : null;

                SafeUiInvoke(() =>
                {
                    _allItems = fresh;
                    foreach (HostCandidateItem it in _allItems)
                    {
                        if (prevSelected.Contains(it.ItemId)) it.IsSelected = true;
                    }
                    AttachCandidateSelectionHandlers();
                    _currentSourceId = resolvedSrc;

                    _suppressSourceSelection = true;
                    RefreshSourceCombo();
                    _suppressSourceSelection = false;

                    if (payload != null) ApplySourceInspection(payload);
                    RefreshTargetList();
                    SetBusy(false);

                    int asmCnt = _allItems.Count(i => i.IsAssembly);
                    int wallCnt = _allItems.Count(i => !i.IsAssembly);
                    AppendLog($"Đã làm mới: {asmCnt} Assemblies và {wallCnt} Tường lẻ.");
                });
            }, "Refresh Copy Components Candidates");
        }

        private void OnOpenLogClick(object sender, RoutedEventArgs e)
        {
            if (File.Exists(_logPath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(_logPath) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "HPCE Log", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                MessageBox.Show(this, "Chưa có file log nào được tạo.", "HPCE Log", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void OnRunCopyClick(object sender, RoutedEventArgs e)
        {
            if (!(cmb_source.SelectedItem is HostCandidateItem srcItem))
            {
                MessageBox.Show(this, "Vui lòng chọn một Assembly hoặc Tường nguồn hợp lệ.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            List<long> selectedCompIds = _compGroupItems
                .Where(cg => cg.IsSelected)
                .SelectMany(cg => cg.ComponentIds)
                .Distinct()
                .ToList();

            if (selectedCompIds.Count == 0)
            {
                MessageBox.Show(this, "Vui lòng tích chọn ít nhất 1 loại Component để sao chép.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            List<HostCandidateItem> targetItems = _allItems
                .Where(it => it.IsSelected && it.ItemId != srcItem.ItemId)
                .ToList();

            if (targetItems.Count == 0)
            {
                MessageBox.Show(this, "Vui lòng tích chọn ít nhất 1 Assembly hoặc Tường lẻ đích.", "Cảnh báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SaveUnselectedCompKeys();
            CoordinateMappingMode mode = rb_mode_center.IsChecked == true ? CoordinateMappingMode.Center
                : rb_mode_origin.IsChecked == true ? CoordinateMappingMode.Origin
                : CoordinateMappingMode.NineZone;

            var options = new CopyExecutionOptions
            {
                SourceItemId = srcItem.ItemId,
                SourceIsAssembly = srcItem.IsAssembly,
                SelectedComponentIds = selectedCompIds,
                Targets = targetItems.Select(t => (t.ItemId, t.IsAssembly)).ToList(),
                Mode = mode,
                AddToAssembly = chk_add_to_asm.IsChecked == true,
                CopyParameters = chk_copy_params.IsChecked == true,
                SkipDuplicates = chk_skip_dup.IsChecked == true,
                OverwriteDuplicates = chk_overwrite_dup.IsChecked == true,
                FlipTargetOrientation = chk_flip_dir.IsChecked == true
            };

            var prevSelected = new HashSet<long>(_allItems.Where(i => i.IsSelected).Select(i => i.ItemId));
            long keepSrc = srcItem.ItemId;

            SetBusy(true);
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null)
                {
                    SafeUiInvoke(() => SetBusy(false));
                    return;
                }

                CopyExecutionSummary summary = null;
                Exception runError = null;
                List<HostCandidateItem> refreshedItems = null;

                try
                {
                    summary = CopyComponentsExecutionService.ExecuteCopyBatch(uidoc, options);
                    refreshedItems = CopyComponentsFrameService.CollectAllHostCandidates(uidoc.Document, includeStandaloneWalls: true);
                }
                catch (Exception ex)
                {
                    runError = ex;
                }

                SafeUiInvoke(() =>
                {
                    SetBusy(false);

                    if (runError != null)
                    {
                        AppendLog($"[LỖI NGHIÊM TRỌNG] Transaction RollBack: {runError.Message}");
                        MessageBox.Show(this, runError.Message, "Lỗi thực thi", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    if (summary != null)
                    {
                        foreach (string line in summary.LogLines)
                            AppendLog(line);
                    }

                    if (refreshedItems != null)
                    {
                        _allItems = refreshedItems;
                        foreach (HostCandidateItem it in _allItems)
                        {
                            if (prevSelected.Contains(it.ItemId)) it.IsSelected = true;
                        }
                        AttachCandidateSelectionHandlers();
                        _currentSourceId = keepSrc;

                        _suppressSourceSelection = true;
                        RefreshSourceCombo();
                        _suppressSourceSelection = false;
                        RefreshTargetList();
                    }

                    if (summary != null)
                    {
                        string msgDone =
                            "HOÀN TẤT SAO CHÉP COMPONENT 3D!\n\n" +
                            $"- Nguồn: {summary.SourceName}\n" +
                            $"- Số Đích (Assembly / Tường lẻ) đã xử lý: {summary.TargetsProcessed}\n" +
                            $"- Tổng Component tạo mới: {summary.CreatedTotal}\n" +
                            $"- Bỏ qua do trùng vị trí (< 25mm): {summary.SkippedTotal}\n" +
                            $"- Ghi đè (Xóa cũ): {summary.OverwrittenTotal}";
                        MessageBox.Show(this, msgDone, "HPCE - Copy Assembly & Wall Components", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                });
            }, "HPCE - Copy Assembly & Wall Components");
        }
    }
}
