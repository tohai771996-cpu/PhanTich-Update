using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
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
        private readonly string _projectKey;

        private CopyComponentsUserPrefs _prefs = new CopyComponentsUserPrefs();
        private List<HostCandidateItem> _allItems = new List<HostCandidateItem>();
        private List<HostCandidateItem> _visibleTargets = new List<HostCandidateItem>();
        private List<ComponentGroupItem> _compGroupItems = new List<ComponentGroupItem>();
        private HashSet<string> _unselectedCompKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<long, CopyPreviewPanelData> _targetPreviewCache = new Dictionary<long, CopyPreviewPanelData>();

        private CopyPreviewPanelData _sourcePreviewData;
        private CopyPreviewPanelData _activeTargetPreviewData;
        private long _currentSourceId = -1;
        private long _activePreviewTargetId = -1;
        private CopyExecutionSummary _lastSummary;
        private bool _suppressSourceSelection;
        private bool _suppressPrefSave;
        private bool _suppressOverridePreview;

        public CopyAssemblyComponentsWindow(
            List<HostCandidateItem> initialItems,
            long initialSourceId,
            SourceInspectionPayload initialSourcePayload,
            CopyComponentsExternalHandler handler,
            ExternalEvent extEvent,
            string projectKey = "")
        {
            InitializeComponent();
            _handler = handler;
            _extEvent = extEvent;
            _projectKey = projectKey ?? string.Empty;

            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HPCE", "Logs");
            try { Directory.CreateDirectory(logDir); } catch { }
            _logPath = Path.Combine(logDir, "copy_components_last.log");

            _prefs = CopyComponentsConfigStorage.Load();
            ApplyUserPrefsToUi();

            _allItems = initialItems ?? new List<HostCandidateItem>();
            _currentSourceId = initialSourceId;
            AttachCandidateHandlers();

            WireEvents();

            int asmCnt = _allItems.Count(i => i.IsAssembly);
            int wallCnt = _allItems.Count(i => !i.IsAssembly);
            AppendLog($"Sẵn sàng (Fast Scan). Đã tải {asmCnt} Assemblies và {wallCnt} Tường lẻ.");

            _suppressSourceSelection = true;
            RefreshSourceCombo();
            _suppressSourceSelection = false;

            if (initialSourcePayload != null)
                ApplySourceInspection(initialSourcePayload);
            RefreshTargetList();
            UpdateUndoButton();
            UpdateLivePreview();
        }

        private void ApplyUserPrefsToUi()
        {
            _suppressPrefSave = true;
            try
            {
                if (Enum.TryParse(_prefs.MappingMode, true, out CoordinateMappingMode m))
                {
                    rb_mode_9zone.IsChecked = m == CoordinateMappingMode.NineZone;
                    rb_mode_proportional.IsChecked = m == CoordinateMappingMode.Proportional;
                    rb_mode_center.IsChecked = m == CoordinateMappingMode.Center;
                    rb_mode_origin.IsChecked = m == CoordinateMappingMode.Origin;
                }

                foreach (ComboBoxItem item in cmb_face_filter.Items)
                {
                    if (string.Equals(item.Tag?.ToString(), _prefs.FaceFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        cmb_face_filter.SelectedItem = item;
                        break;
                    }
                }

                chk_auto_rearray.IsChecked = _prefs.EnableAutoReArray;
                chk_add_to_asm.IsChecked = _prefs.AddToAssembly;
                chk_copy_params.IsChecked = _prefs.CopyParameters;
                chk_skip_dup.IsChecked = _prefs.SkipDuplicates;
                chk_overwrite_dup.IsChecked = _prefs.OverwriteDuplicates;
                preview_canvas.SetTheme(_prefs.DarkBlueprintTheme);
            }
            finally
            {
                _suppressPrefSave = false;
            }
        }

        private void SaveCurrentUserPrefs()
        {
            if (_suppressPrefSave) return;
            _prefs.MappingMode = GetSelectedMappingMode().ToString();
            _prefs.FaceFilter = GetSelectedFaceFilter().ToString();
            _prefs.EnableAutoReArray = chk_auto_rearray.IsChecked == true;
            _prefs.AddToAssembly = chk_add_to_asm.IsChecked == true;
            _prefs.CopyParameters = chk_copy_params.IsChecked == true;
            _prefs.SkipDuplicates = chk_skip_dup.IsChecked == true;
            _prefs.OverwriteDuplicates = chk_overwrite_dup.IsChecked == true;
            _prefs.DarkBlueprintTheme = preview_canvas.IsDarkTheme;

            if (cmb_source.SelectedItem is HostCandidateItem srcItem && !string.IsNullOrWhiteSpace(srcItem.Name))
                _prefs.SetPreferredSourceName(_projectKey, srcItem.Name);

            CopyComponentsConfigStorage.Save(_prefs);
        }

        private void WireEvents()
        {
            txt_search_src.TextChanged += (_, __) => RefreshSourceCombo();
            cmb_source.SelectionChanged += OnSourceSelectionChanged;
            btn_pick_source.Click += OnPickSourceClick;
            btn_comp_all.Click += (_, __) =>
            {
                foreach (ComponentGroupItem cg in _compGroupItems) cg.IsSelected = true;
                UpdateLivePreview();
            };
            btn_comp_none.Click += (_, __) =>
            {
                foreach (ComponentGroupItem cg in _compGroupItems) cg.IsSelected = false;
                UpdateLivePreview();
            };

            rb_mode_9zone.Checked += OnOptionChangedForPreview;
            rb_mode_proportional.Checked += OnOptionChangedForPreview;
            rb_mode_center.Checked += OnOptionChangedForPreview;
            rb_mode_origin.Checked += OnOptionChangedForPreview;
            cmb_face_filter.SelectionChanged += (_, __) => OnOptionChangedForPreview(null, null);
            chk_auto_rearray.Checked += OnOptionChangedForPreview;
            chk_auto_rearray.Unchecked += OnOptionChangedForPreview;
            chk_add_to_asm.Checked += (_, __) => SaveCurrentUserPrefs();
            chk_add_to_asm.Unchecked += (_, __) => SaveCurrentUserPrefs();
            chk_copy_params.Checked += (_, __) => SaveCurrentUserPrefs();
            chk_copy_params.Unchecked += (_, __) => SaveCurrentUserPrefs();

            chk_skip_dup.Checked += (_, __) =>
            {
                if (chk_skip_dup.IsChecked == true) chk_overwrite_dup.IsChecked = false;
                SaveCurrentUserPrefs();
            };
            chk_skip_dup.Unchecked += (_, __) => SaveCurrentUserPrefs();
            chk_overwrite_dup.Checked += (_, __) =>
            {
                if (chk_overwrite_dup.IsChecked == true) chk_skip_dup.IsChecked = false;
                SaveCurrentUserPrefs();
            };
            chk_overwrite_dup.Unchecked += (_, __) => SaveCurrentUserPrefs();

            txt_search_dst.TextChanged += (_, __) => RefreshTargetList();
            cmb_target_filter.SelectionChanged += (_, __) => RefreshTargetList();
            chk_show_walls.Checked += (_, __) => RefreshTargetList();
            chk_show_walls.Unchecked += (_, __) => RefreshTargetList();
            btn_pick_targets.Click += OnPickTargetsClick;
            btn_refresh.Click += OnRefreshClick;
            btn_dst_all.Click += OnDstSelectAllClick;
            btn_dst_none.Click += OnDstDeselectAllClick;
            btn_batch_flip.Click += OnBatchFlipSelectedClick;
            btn_batch_mirror.Click += OnBatchMirrorSelectedClick;

            lst_targets.SelectionChanged += OnTargetListSelectionChanged;

            preview_canvas.PreviewTargetOverrideChanged += (targetId, flip, mirror) =>
            {
                HostCandidateItem item = _allItems.FirstOrDefault(i => i.ItemId == targetId);
                if (item != null)
                {
                    item.Flip180 = flip;
                    item.MirrorLeftRight = mirror;
                }
            };
            preview_canvas.ThemeChanged += _ => SaveCurrentUserPrefs();

            btn_open_log.Click += OnOpenLogClick;
            btn_undo_last.Click += OnUndoLastClick;
            btn_close.Click += (_, __) => { SaveCurrentUserPrefs(); Close(); };
            btn_run.Click += OnRunCopyClick;
        }

        private void OnOptionChangedForPreview(object sender, RoutedEventArgs e)
        {
            SaveCurrentUserPrefs();
            UpdateLivePreview();
        }

        private CoordinateMappingMode GetSelectedMappingMode()
        {
            if (rb_mode_proportional.IsChecked == true) return CoordinateMappingMode.Proportional;
            if (rb_mode_center.IsChecked == true) return CoordinateMappingMode.Center;
            if (rb_mode_origin.IsChecked == true) return CoordinateMappingMode.Origin;
            return CoordinateMappingMode.NineZone;
        }

        private TargetFaceFilter GetSelectedFaceFilter()
        {
            if (cmb_face_filter.SelectedItem is ComboBoxItem item &&
                Enum.TryParse(item.Tag?.ToString(), true, out TargetFaceFilter filter))
                return filter;
            return TargetFaceFilter.All;
        }

        private string GetTargetFilterTag()
        {
            if (cmb_target_filter.SelectedItem is ComboBoxItem item)
                return item.Tag?.ToString() ?? "All";
            return "All";
        }

        private void AttachCandidateHandlers()
        {
            foreach (HostCandidateItem it in _allItems)
            {
                it.SelectionChanged = UpdateDstCountLabel;
                it.OverrideChanged = OnCandidateOverrideChanged;
            }
        }

        private void OnCandidateOverrideChanged(HostCandidateItem item)
        {
            if (item == null || _suppressOverridePreview) return;
            UpdateDstCountLabel();
            if (item.ItemId == _activePreviewTargetId)
                UpdateLivePreview();
            else if (_visibleTargets.Contains(item))
                lst_targets.SelectedItem = item;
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
            btn_undo_last.IsEnabled = !busy && (_lastSummary?.CanUndo ?? false);
        }

        private void UpdateUndoButton()
        {
            bool canUndo = _lastSummary?.CanUndo ?? false;
            btn_undo_last.IsEnabled = canUndo;
            btn_undo_last.Content = canUndo
                ? $"↶ Undo lần chạy vừa rồi ({_lastSummary.CreatedElementIds.Count} cái)"
                : "↶ Undo lần chạy vừa rồi";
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
                RequestInspectSource(activeSrc.ItemId);
        }

        private void RefreshTargetList()
        {
            string q = (txt_search_dst.Text ?? string.Empty).Trim().ToLowerInvariant();
            HostCandidateItem srcItem = cmb_source.SelectedItem as HostCandidateItem;
            long srcId = srcItem?.ItemId ?? _currentSourceId;
            int srcHeightMm = _sourcePreviewData?.HeightMm ?? srcItem?.HeightMm ?? 0;

            bool showWalls = chk_show_walls.IsChecked == true;
            string filterTag = GetTargetFilterTag();

            _visibleTargets = _allItems
                .Where(it =>
                {
                    if (it.ItemId == srcId) return false;
                    if (!showWalls && !it.IsAssembly && !it.IsSelected) return false;

                    if (filterTag == "Empty" && it.ComponentCount > 0) return false;
                    if (filterTag == "Curved" && !it.IsCurved) return false;
                    if (filterTag == "Selected" && !it.IsSelected) return false;
                    if (filterTag == "SameHeight" && srcHeightMm > 0 && Math.Abs(it.HeightMm - srcHeightMm) > 50) return false;

                    if (q.Length > 0 && !(it.DisplayName ?? string.Empty).ToLowerInvariant().Contains(q))
                        return false;
                    return true;
                })
                .ToList();

            lst_targets.ItemsSource = _visibleTargets;
            UpdateDstCountLabel();

            // Auto-preview first visible target if none active yet
            if (_activePreviewTargetId <= 0 && _visibleTargets.Count > 0)
            {
                lst_targets.SelectedItem = _visibleTargets[0];
            }
        }

        private void UpdateDstCountLabel()
        {
            long srcId = (cmb_source.SelectedItem as HostCandidateItem)?.ItemId ?? _currentSourceId;
            List<HostCandidateItem> sel = _allItems.Where(it => it.IsSelected && it.ItemId != srcId).ToList();
            int asmCnt = sel.Count(it => it.IsAssembly);
            int wallCnt = sel.Count(it => !it.IsAssembly);
            int flipCnt = sel.Count(it => it.Flip180);
            int mirCnt = sel.Count(it => it.MirrorLeftRight);
            string oriExtra = (flipCnt > 0 || mirCnt > 0) ? $" • {flipCnt} Flip, {mirCnt} Mir" : string.Empty;
            txt_dst_count.Text = $"Đã chọn: {sel.Count} Đích ({asmCnt} Asm, {wallCnt} Tường lẻ{oriExtra})";
        }

        private void OnSourceSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSourceSelection) return;
            if (!(cmb_source.SelectedItem is HostCandidateItem srcItem))
            {
                txt_source_info.Text = "Chưa chọn Assembly/Tường nguồn.";
                _compGroupItems.Clear();
                lst_components.ItemsSource = null;
                _sourcePreviewData = null;
                UpdateLivePreview();
                return;
            }

            SaveUnselectedCompKeys();
            SaveCurrentUserPrefs();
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
                    UpdateLivePreview();
                });
            }, "Inspect Source Assembly or Wall");
        }

        private void ApplySourceInspection(SourceInspectionPayload payload)
        {
            if (payload == null) return;
            _currentSourceId = payload.SourceItemId;
            txt_source_info.Text = payload.InfoBanner ?? "Chưa chọn Assembly/Tường nguồn.";
            _sourcePreviewData = payload.PreviewData;

            _compGroupItems = payload.ComponentGroups ?? new List<ComponentGroupItem>();
            foreach (ComponentGroupItem cg in _compGroupItems)
            {
                if (_unselectedCompKeys.Contains(cg.GroupKey))
                    cg.IsSelected = false;
                cg.SelectionChanged = UpdateLivePreview;
            }
            lst_components.ItemsSource = _compGroupItems;
        }

        private void OnTargetListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!(lst_targets.SelectedItem is HostCandidateItem selectedTarget))
                return;

            RequestTargetPreview(selectedTarget.ItemId);
        }

        private void RequestTargetPreview(long targetItemId)
        {
            _activePreviewTargetId = targetItemId;
            if (_targetPreviewCache.TryGetValue(targetItemId, out CopyPreviewPanelData cached))
            {
                _activeTargetPreviewData = cached;
                preview_canvas.SetLoading(false);
                UpdateLivePreview();
                return;
            }

            preview_canvas.SetLoading(true, "Đang đọc hình học tấm Đích cho Live Preview...");
            RunInRevit(uiapp =>
            {
                Document doc = uiapp.ActiveUIDocument?.Document;
                if (doc == null) return;
                CopyPreviewPanelData data = CopyComponentsFrameService.ExtractPreviewPanelData(doc, targetItemId);
                SafeUiInvoke(() =>
                {
                    if (data != null)
                        _targetPreviewCache[targetItemId] = data;

                    if (_activePreviewTargetId == targetItemId)
                    {
                        _activeTargetPreviewData = data;
                        preview_canvas.SetLoading(false);
                        UpdateLivePreview();
                    }
                });
            }, "Extract Target Live Preview Data");
        }

        private void UpdateLivePreview()
        {
            List<long> selIds = _compGroupItems
                .Where(cg => cg.IsSelected)
                .SelectMany(cg => cg.ComponentIds)
                .Distinct()
                .ToList();

            HostCandidateItem activeTargetItem = _allItems.FirstOrDefault(i => i.ItemId == _activePreviewTargetId);
            bool flip = activeTargetItem?.Flip180 ?? false;
            bool mirror = activeTargetItem?.MirrorLeftRight ?? false;

            preview_canvas.UpdateState(
                _sourcePreviewData,
                _activeTargetPreviewData,
                selIds,
                GetSelectedMappingMode(),
                GetSelectedFaceFilter(),
                chk_auto_rearray.IsChecked == true,
                flip,
                mirror);
        }

        private void OnDstSelectAllClick(object sender, RoutedEventArgs e)
        {
            foreach (HostCandidateItem it in _visibleTargets) it.IsSelected = true;
            UpdateDstCountLabel();
        }

        private void OnDstDeselectAllClick(object sender, RoutedEventArgs e)
        {
            foreach (HostCandidateItem it in _allItems) it.IsSelected = false;
            if (GetTargetFilterTag() == "Selected")
                RefreshTargetList();
            else
                UpdateDstCountLabel();
        }

        private void OnBatchFlipSelectedClick(object sender, RoutedEventArgs e)
        {
            long srcId = (cmb_source.SelectedItem as HostCandidateItem)?.ItemId ?? _currentSourceId;
            List<HostCandidateItem> sel = _allItems.Where(i => i.IsSelected && i.ItemId != srcId).ToList();
            if (sel.Count == 0) return;
            bool newState = !sel.All(i => i.Flip180);
            _suppressOverridePreview = true;
            try
            {
                foreach (HostCandidateItem it in sel) it.Flip180 = newState;
            }
            finally
            {
                _suppressOverridePreview = false;
            }
            UpdateDstCountLabel();
            UpdateLivePreview();
        }

        private void OnBatchMirrorSelectedClick(object sender, RoutedEventArgs e)
        {
            long srcId = (cmb_source.SelectedItem as HostCandidateItem)?.ItemId ?? _currentSourceId;
            List<HostCandidateItem> sel = _allItems.Where(i => i.IsSelected && i.ItemId != srcId).ToList();
            if (sel.Count == 0) return;
            bool newState = !sel.All(i => i.MirrorLeftRight);
            _suppressOverridePreview = true;
            try
            {
                foreach (HostCandidateItem it in sel) it.MirrorLeftRight = newState;
            }
            finally
            {
                _suppressOverridePreview = false;
            }
            UpdateDstCountLabel();
            UpdateLivePreview();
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
                            newCandidate.OverrideChanged = OnCandidateOverrideChanged;
                            _allItems.Add(newCandidate);
                        }
                        _currentSourceId = pickedId.Value;
                        _unselectedCompKeys.Clear();

                        _suppressSourceSelection = true;
                        RefreshSourceCombo();
                        _suppressSourceSelection = false;

                        if (payload != null)
                            ApplySourceInspection(payload);
                        SaveCurrentUserPrefs();
                        RefreshTargetList();
                        UpdateLivePreview();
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
                                cand.OverrideChanged = OnCandidateOverrideChanged;
                                _allItems.Add(cand);
                            }
                        }

                        foreach (HostCandidateItem it in _allItems)
                        {
                            if (pickedIds.Contains(it.ItemId))
                                it.IsSelected = true;
                        }

                        // Switch quick filter to "Chỉ mục đã chọn"
                        foreach (ComboBoxItem item in cmb_target_filter.Items)
                        {
                            if (string.Equals(item.Tag?.ToString(), "Selected", StringComparison.OrdinalIgnoreCase))
                            {
                                cmb_target_filter.SelectedItem = item;
                                break;
                            }
                        }
                        RefreshTargetList();
                        if (_visibleTargets.Count > 0)
                            lst_targets.SelectedItem = _visibleTargets[0];
                        AppendLog($"Đã pick {pickedIds.Count} Đích trên Model.");
                    }
                });
            }, "Pick Target Assemblies or Walls");
        }

        private void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            SaveUnselectedCompKeys();
            var prevState = _allItems.ToDictionary(i => i.ItemId, i => (i.IsSelected, i.Flip180, i.MirrorLeftRight));
            long keepSrc = _currentSourceId;
            long keepPreviewTarget = _activePreviewTargetId;
            _targetPreviewCache.Clear();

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
                CopyPreviewPanelData refreshedTargetPreview = keepPreviewTarget > 0
                    ? CopyComponentsFrameService.ExtractPreviewPanelData(doc, keepPreviewTarget)
                    : null;

                SafeUiInvoke(() =>
                {
                    _allItems = fresh;
                    foreach (HostCandidateItem it in _allItems)
                    {
                        if (prevState.TryGetValue(it.ItemId, out var st))
                        {
                            it.IsSelected = st.IsSelected;
                            it.Flip180 = st.Flip180;
                            it.MirrorLeftRight = st.MirrorLeftRight;
                        }
                    }
                    AttachCandidateHandlers();
                    _currentSourceId = resolvedSrc;

                    if (refreshedTargetPreview != null)
                    {
                        _targetPreviewCache[keepPreviewTarget] = refreshedTargetPreview;
                        _activeTargetPreviewData = refreshedTargetPreview;
                    }

                    _suppressSourceSelection = true;
                    RefreshSourceCombo();
                    _suppressSourceSelection = false;

                    if (payload != null) ApplySourceInspection(payload);
                    RefreshTargetList();
                    UpdateLivePreview();
                    SetBusy(false);

                    int asmCnt = _allItems.Count(i => i.IsAssembly);
                    int wallCnt = _allItems.Count(i => !i.IsAssembly);
                    AppendLog($"Đã làm mới (Fast Scan): {asmCnt} Assemblies và {wallCnt} Tường lẻ.");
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

        private void OnUndoLastClick(object sender, RoutedEventArgs e)
        {
            if (_lastSummary == null || !_lastSummary.CanUndo) return;

            MessageBoxResult confirm = MessageBox.Show(
                this,
                $"Bạn có chắc chắn muốn hoàn tác lượt Copy gần nhất?\n\n" +
                $"• Xóa {_lastSummary.CreatedElementIds.Count} phụ kiện mới tạo\n" +
                $"• Gỡ các phụ kiện đó khỏi Assembly đích tương ứng",
                "Xác nhận Undo Copy Components",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            CopyExecutionSummary summaryToUndo = _lastSummary;
            var prevState = _allItems.ToDictionary(i => i.ItemId, i => (i.IsSelected, i.Flip180, i.MirrorLeftRight));
            long keepPreviewTarget = _activePreviewTargetId;
            _targetPreviewCache.Clear();

            SetBusy(true);
            RunInRevit(uiapp =>
            {
                UIDocument uidoc = uiapp.ActiveUIDocument;
                if (uidoc?.Document == null)
                {
                    SafeUiInvoke(() => SetBusy(false));
                    return;
                }

                string undoMsg = string.Empty;
                Exception undoErr = null;
                List<HostCandidateItem> refreshed = null;
                CopyPreviewPanelData refreshedTargetPreview = null;

                try
                {
                    var (_, _, msg) = CopyComponentsExecutionService.UndoLastCopyBatch(uidoc, summaryToUndo);
                    undoMsg = msg;
                    refreshed = CopyComponentsFrameService.CollectAllHostCandidates(uidoc.Document, includeStandaloneWalls: true);
                    if (keepPreviewTarget > 0)
                        refreshedTargetPreview = CopyComponentsFrameService.ExtractPreviewPanelData(uidoc.Document, keepPreviewTarget);
                }
                catch (Exception ex)
                {
                    undoErr = ex;
                }

                SafeUiInvoke(() =>
                {
                    SetBusy(false);
                    if (undoErr != null)
                    {
                        AppendLog($"[LỖI UNDO] {undoErr.Message}");
                        MessageBox.Show(this, undoErr.Message, "Lỗi hoàn tác", MessageBoxButton.OK, MessageBoxImage.Error);
                        return;
                    }

                    AppendLog($"[UNDO] {undoMsg}");
                    if (refreshed != null)
                    {
                        _allItems = refreshed;
                        foreach (HostCandidateItem it in _allItems)
                        {
                            if (prevState.TryGetValue(it.ItemId, out var st))
                            {
                                it.IsSelected = st.IsSelected;
                                it.Flip180 = st.Flip180;
                                it.MirrorLeftRight = st.MirrorLeftRight;
                            }
                        }
                        AttachCandidateHandlers();
                        RefreshTargetList();
                    }

                    if (refreshedTargetPreview != null)
                    {
                        _targetPreviewCache[keepPreviewTarget] = refreshedTargetPreview;
                        _activeTargetPreviewData = refreshedTargetPreview;
                    }

                    UpdateUndoButton();
                    UpdateLivePreview();
                });
            }, "HPCE - Undo Copy Assembly Components");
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
            SaveCurrentUserPrefs();

            var targetOverrides = new Dictionary<long, TargetPlacementOverride>();
            foreach (HostCandidateItem t in targetItems)
            {
                targetOverrides[t.ItemId] = new TargetPlacementOverride
                {
                    TargetItemId = t.ItemId,
                    Flip180 = t.Flip180,
                    MirrorLeftRight = t.MirrorLeftRight
                };
            }

            var options = new CopyExecutionOptions
            {
                SourceItemId = srcItem.ItemId,
                SourceIsAssembly = srcItem.IsAssembly,
                SelectedComponentIds = selectedCompIds,
                Targets = targetItems.Select(t => (t.ItemId, t.IsAssembly)).ToList(),
                Mode = GetSelectedMappingMode(),
                FaceFilter = GetSelectedFaceFilter(),
                EnableAutoReArray = chk_auto_rearray.IsChecked == true,
                AddToAssembly = chk_add_to_asm.IsChecked == true,
                CopyParameters = chk_copy_params.IsChecked == true,
                SkipDuplicates = chk_skip_dup.IsChecked == true,
                OverwriteDuplicates = chk_overwrite_dup.IsChecked == true,
                FlipTargetOrientation = false,
                TargetOverrides = targetOverrides
            };

            var prevState = _allItems.ToDictionary(i => i.ItemId, i => (i.IsSelected, i.Flip180, i.MirrorLeftRight));
            long keepSrc = srcItem.ItemId;
            long keepPreviewTarget = _activePreviewTargetId;
            _targetPreviewCache.Clear();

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
                CopyPreviewPanelData refreshedTargetPreview = null;

                try
                {
                    summary = CopyComponentsExecutionService.ExecuteCopyBatch(uidoc, options);
                    refreshedItems = CopyComponentsFrameService.CollectAllHostCandidates(uidoc.Document, includeStandaloneWalls: true);
                    if (keepPreviewTarget > 0)
                        refreshedTargetPreview = CopyComponentsFrameService.ExtractPreviewPanelData(uidoc.Document, keepPreviewTarget);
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
                        _lastSummary = summary;
                        foreach (string line in summary.LogLines)
                            AppendLog(line);
                    }

                    if (refreshedItems != null)
                    {
                        _allItems = refreshedItems;
                        foreach (HostCandidateItem it in _allItems)
                        {
                            if (prevState.TryGetValue(it.ItemId, out var st))
                            {
                                it.IsSelected = st.IsSelected;
                                it.Flip180 = st.Flip180;
                                it.MirrorLeftRight = st.MirrorLeftRight;
                            }
                        }
                        AttachCandidateHandlers();
                        _currentSourceId = keepSrc;

                        _suppressSourceSelection = true;
                        RefreshSourceCombo();
                        _suppressSourceSelection = false;
                        RefreshTargetList();
                    }

                    if (refreshedTargetPreview != null)
                    {
                        _targetPreviewCache[keepPreviewTarget] = refreshedTargetPreview;
                        _activeTargetPreviewData = refreshedTargetPreview;
                    }

                    UpdateUndoButton();
                    UpdateLivePreview();

                    if (summary != null)
                    {
                        string reArrayLine = summary.ReArrayRowsAdjusted > 0
                            ? $"\n- Số hàng đã tự rải lại (Auto Re-Array): {summary.ReArrayRowsAdjusted}"
                            : string.Empty;
                        string msgDone =
                            "HOÀN TẤT SAO CHÉP COMPONENT 3D!\n\n" +
                            $"- Nguồn: {summary.SourceName}\n" +
                            $"- Số Đích đã xử lý: {summary.TargetsProcessed}\n" +
                            $"- Tổng Component tạo mới: {summary.CreatedTotal}{reArrayLine}\n" +
                            $"- Bỏ qua do trùng (< 25mm): {summary.SkippedTotal}\n" +
                            $"- Ghi đè (Xóa cũ): {summary.OverwrittenTotal}\n\n" +
                            "(Nếu muốn hoàn tác ngay, bấm nút 'Undo lần chạy vừa rồi' ở góc dưới trái)";
                        MessageBox.Show(this, msgDone, "HPCE - Copy Assembly Components Pro", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                });
            }, "HPCE - Copy Assembly & Wall Components");
        }
    }
}
