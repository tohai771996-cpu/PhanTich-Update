using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using HT.PrecastModel.Core.AutoDim;
using HT.PrecastModel.Revit.AutoDim;
using Color = System.Windows.Media.Color;

namespace HT.PrecastModel.UI.AutoDim
{
    public sealed class FamilyCheckItem : INotifyPropertyChanged
    {
        private bool _isChecked;
        public string FamilyName { get; set; } = string.Empty;
        public int Count { get; set; }
        public string CountText => $"{Count}";
        public SolidColorBrush SwatchBrush { get; set; }

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (_isChecked != value)
                {
                    _isChecked = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked)));
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public partial class AutoDimProWindow : Window
    {
        private readonly UIApplication _uiApp;
        private readonly AutoDimExternalHandler _handler;
        private ExternalEvent _extEvent;

        private AutoDimSettings _settings;
        private ScannedWallModel _currentModel;
        private AutoDimCatalogSnapshot _catalog;
        private readonly List<FamilyCheckItem> _allFamilyItems = new List<FamilyCheckItem>();
        private readonly ObservableCollection<FamilyCheckItem> _visibleFamilyItems = new ObservableCollection<FamilyCheckItem>();
        private List<long> _lastCreatedIds = new List<long>();
        private bool _isLoading = true;

        public AutoDimProWindow(UIApplication uiApp, AutoDimExternalHandler handler, ExternalEvent extEvent, AutoDimScanResult initialScan)
        {
            InitializeComponent();

            _uiApp = uiApp;
            _handler = handler ?? throw new ArgumentNullException(nameof(handler));
            _extEvent = extEvent ?? throw new ArgumentNullException(nameof(extEvent));

            _settings = AutoDimConfigStorage.Load();
            LstFamilies.ItemsSource = _visibleFamilyItems;

            ApplySettingsToControls(_settings);
            WireEvents();

            _handler.ScanCompleted += OnScanCompleted;
            _handler.RunCompleted += OnRunCompleted;
            _handler.UndoCompleted += OnUndoCompleted;
            _handler.StatusReported += OnStatusReported;

            if (_uiApp != null)
                _uiApp.ViewActivated += OnRevitViewActivated;

            _isLoading = false;

            if (initialScan != null)
                ApplyScanResult(initialScan, resetView: true);
        }

        private void WireEvents()
        {
            TxtTopOffset.TextChanged += (_, __) => RedrawLiveView();
            TxtBottomOffset.TextChanged += (_, __) => RedrawLiveView();
            TxtLeftOffset.TextChanged += (_, __) => RedrawLiveView();
            TxtLayerSpacing.TextChanged += (_, __) => RedrawLiveView();
            ChkOverall.Click += (_, __) => RedrawLiveView();
            ChkDiagonal.Click += (_, __) => RedrawLiveView();
            ChkOpenings.Click += (_, __) => RedrawLiveView();
            ChkDummyJoints.Click += (_, __) => RedrawLiveView();
            ChkRecesses.Click += (_, __) => RedrawLiveView();
            ChkSpotTop.Click += (_, __) => RedrawLiveView();
            ChkSpotBottom.Click += (_, __) => RedrawLiveView();
            CboSpotTop.SelectionChanged += (_, __) => RedrawLiveView();
            CboSpotBottom.SelectionChanged += (_, __) => RedrawLiveView();

            LiveCanvas.ElementsClickedInPreview += ids =>
            {
                if (ids == null || ids.Count == 0 || _extEvent == null) return;
                _handler.PendingElementIds = ids;
                _handler.PendingAction = AutoDimActionKind.SelectElements;
                _extEvent.Raise();
            };

            LiveCanvas.ThemeChanged += isDark =>
            {
                _settings.DarkBlueprint = isDark;
                SaveCurrentSettings();
            };

            Closed += OnWindowClosed;
        }

        private void ApplySettingsToControls(AutoDimSettings cfg)
        {
            TxtTopOffset.Text = cfg.TopOffsetMm.ToString("0.#", CultureInfo.InvariantCulture);
            TxtBottomOffset.Text = cfg.BottomOffsetMm.ToString("0.#", CultureInfo.InvariantCulture);
            TxtLeftOffset.Text = cfg.LeftOffsetMm.ToString("0.#", CultureInfo.InvariantCulture);
            TxtLayerSpacing.Text = cfg.LayerSpacingMm.ToString("0.#", CultureInfo.InvariantCulture);

            ChkOverall.IsChecked = cfg.IncludeOverall;
            ChkDiagonal.IsChecked = cfg.IncludeDiagonal;
            ChkOpenings.IsChecked = cfg.IncludeOpenings;
            ChkDummyJoints.IsChecked = cfg.IncludeDummyJoints;
            ChkRecesses.IsChecked = cfg.IncludeRecesses;
            ChkSpotTop.IsChecked = cfg.SpotElevTop;
            ChkSpotBottom.IsChecked = cfg.SpotElevBottom;
            ChkAutoScan.IsChecked = cfg.AutoScanOnViewSwitch;
            LiveCanvas.DarkBlueprint = cfg.DarkBlueprint;
        }

        private AutoDimSettings ReadSettingsFromControls()
        {
            var cfg = _settings ?? new AutoDimSettings();
            cfg.TopOffsetMm = ParseDouble(TxtTopOffset.Text, 450.0);
            cfg.BottomOffsetMm = ParseDouble(TxtBottomOffset.Text, 450.0);
            cfg.LeftOffsetMm = ParseDouble(TxtLeftOffset.Text, 600.0);
            cfg.LayerSpacingMm = Math.Max(50.0, ParseDouble(TxtLayerSpacing.Text, 250.0));
            cfg.IncludeOverall = ChkOverall.IsChecked == true;
            cfg.IncludeDiagonal = ChkDiagonal.IsChecked == true;
            cfg.IncludeOpenings = ChkOpenings.IsChecked == true;
            cfg.IncludeDummyJoints = ChkDummyJoints.IsChecked == true;
            cfg.IncludeRecesses = ChkRecesses.IsChecked == true;
            cfg.SpotElevTop = ChkSpotTop.IsChecked == true;
            cfg.SpotElevBottom = ChkSpotBottom.IsChecked == true;
            cfg.AutoScanOnViewSwitch = ChkAutoScan.IsChecked == true;
            cfg.DarkBlueprint = LiveCanvas.DarkBlueprint;
            cfg.DimTypeName = (CboDimStyle.SelectedItem as NamedTypeId)?.Name ?? cfg.DimTypeName;
            cfg.SpotTypeTopName = (CboSpotTop.SelectedItem as NamedTypeId)?.Name ?? cfg.SpotTypeTopName;
            cfg.SpotTypeBottomName = (CboSpotBottom.SelectedItem as NamedTypeId)?.Name ?? cfg.SpotTypeBottomName;

            if (cfg.FamilyChecked == null)
                cfg.FamilyChecked = new Dictionary<string, bool>();
            foreach (FamilyCheckItem item in _allFamilyItems)
                cfg.FamilyChecked[item.FamilyName] = item.IsChecked;

            return cfg;
        }

        private void SaveCurrentSettings()
        {
            try { AutoDimConfigStorage.Save(ReadSettingsFromControls()); }
            catch { }
        }

        private static double ParseDouble(string raw, double fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string s = raw.Trim().Replace(',', '.');
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
        }

        private static SolidColorBrush MakeSwatch(string hex)
        {
            string h = (hex ?? "#0284C7").TrimStart('#');
            if (h.Length != 6) h = "0284C7";
            var b = new SolidColorBrush(Color.FromRgb(
                Convert.ToByte(h.Substring(0, 2), 16),
                Convert.ToByte(h.Substring(2, 2), 16),
                Convert.ToByte(h.Substring(4, 2), 16)));
            b.Freeze();
            return b;
        }

        private void PopulateTypeCombos(AutoDimCatalogSnapshot cat)
        {
            if (cat == null) return;
            _catalog = cat;

            CboDimStyle.ItemsSource = cat.LinearDimTypes;
            int dimIdx = FindBestIndex(cat.LinearDimTypes, _settings.DimTypeName, new[] { "2.5 MS ARIAL NARROW", "ARIAL NARROW" });
            if (dimIdx >= 0) CboDimStyle.SelectedIndex = dimIdx;

            CboSpotTop.ItemsSource = cat.SpotElevTypes;
            int topIdx = FindBestIndex(cat.SpotElevTypes, _settings.SpotTypeTopName, new[] { "1. TOP - SD", "TOP - SD", "TOP" });
            if (topIdx >= 0) CboSpotTop.SelectedIndex = topIdx;

            CboSpotBottom.ItemsSource = cat.SpotElevTypes;
            int botIdx = FindBestIndex(cat.SpotElevTypes, _settings.SpotTypeBottomName, new[] { "1. BOP - SD", "BOP - SD", "BOP", "BOT" });
            if (botIdx >= 0) CboSpotBottom.SelectedIndex = botIdx;
        }

        private static int FindBestIndex(List<NamedTypeId> items, string savedName, string[] fallbacks)
        {
            if (items == null || items.Count == 0) return -1;
            if (!string.IsNullOrWhiteSpace(savedName))
            {
                int idx = items.FindIndex(x => string.Equals(x.Name, savedName, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) return idx;
            }
            foreach (string key in fallbacks)
            {
                int idx = items.FindIndex(x => x.Name.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
                if (idx >= 0) return idx;
            }
            return 0;
        }

        private void ApplyScanResult(AutoDimScanResult scan, bool resetView)
        {
            if (scan == null) return;
            _isLoading = true;
            try
            {
                if (scan.Catalog != null && (_catalog == null || _catalog.LinearDimTypes.Count == 0))
                    PopulateTypeCombos(scan.Catalog);

                _currentModel = scan.Success ? scan.Model : null;
                _allFamilyItems.Clear();

                if (scan.Success && scan.Model != null)
                {
                    LblSubTitle.Text = $"Assembly: {scan.Model.AssemblyName}  |  View: {scan.Model.ViewName}";
                    LblSubTitle.Foreground = MakeSwatch("#15803D");
                    SetStatus(scan.StatusMessage, isError: false);

                    foreach (ScannedFamilyGroup g in scan.Model.FamilyGroups)
                    {
                        _allFamilyItems.Add(new FamilyCheckItem
                        {
                            FamilyName = g.FamilyName,
                            Count = g.Count,
                            IsChecked = g.IsChecked,
                            SwatchBrush = MakeSwatch(g.ColorHex)
                        });
                    }
                }
                else
                {
                    LblSubTitle.Text = scan.StatusMessage;
                    LblSubTitle.Foreground = MakeSwatch("#DC2626");
                    SetStatus(scan.StatusMessage, isError: true);
                }

                ApplyFamilyFilter();
            }
            finally
            {
                _isLoading = false;
            }

            RedrawLiveView(resetView: resetView);
        }

        private void ApplyFamilyFilter()
        {
            string q = (TxtFamilyFilter?.Text ?? string.Empty).Trim();
            _visibleFamilyItems.Clear();
            foreach (FamilyCheckItem item in _allFamilyItems)
            {
                if (string.IsNullOrEmpty(q) || item.FamilyName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                    _visibleFamilyItems.Add(item);
            }
            LblFamCount.Text = $"{_allFamilyItems.Count(i => i.IsChecked)} / {_allFamilyItems.Count} selected";
        }

        private HashSet<string> GetCheckedFamilyNames()
        {
            return new HashSet<string>(_allFamilyItems.Where(i => i.IsChecked).Select(i => i.FamilyName), StringComparer.OrdinalIgnoreCase);
        }

        private void RedrawLiveView(bool resetView = false)
        {
            if (_isLoading) return;
            if (_currentModel == null || !_currentModel.HasWall)
            {
                LiveCanvas.SetData(null, null, null, resetView: true);
                return;
            }

            AutoDimSettings cfg = ReadSettingsFromControls();
            HashSet<string> checkedSet = GetCheckedFamilyNames();
            LblFamCount.Text = $"{checkedSet.Count} / {_allFamilyItems.Count} selected";
            AutoDimLayoutPlan plan = AutoDimLayoutEngine.BuildLayout(_currentModel, cfg, checkedSet);
            LiveCanvas.SetData(_currentModel, plan, checkedSet, resetView: resetView);
        }

        private void SetStatus(string text, bool isError)
        {
            LblStatus.Text = text;
            LblStatus.Foreground = MakeSwatch(isError ? "#DC2626" : "#15803D");
        }

        private void OnRevitViewActivated(object sender, ViewActivatedEventArgs e)
        {
            if (ChkAutoScan?.IsChecked != true || _extEvent == null)
                return;
            try
            {
                _handler.SavedFamilyChecked = ReadSettingsFromControls().FamilyChecked;
                _handler.PendingAction = AutoDimActionKind.Scan;
                _extEvent.Raise();
            }
            catch { }
        }

        private void OnScanCompleted(AutoDimScanResult scan)
        {
            Dispatcher.BeginInvoke(new Action(() => ApplyScanResult(scan, resetView: true)));
        }

        private void OnRunCompleted(AutoDimRunResult run)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (run.CreatedElementIds.Count > 0)
                {
                    _lastCreatedIds = new List<long>(run.CreatedElementIds);
                    BtnUndo.IsEnabled = true;
                }
                SetStatus(run.Message, isError: !run.Success);
            }));
        }

        private void OnUndoCompleted(int deletedCount)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _lastCreatedIds.Clear();
                BtnUndo.IsEnabled = false;
                SetStatus($"Undone: deleted {deletedCount} dimensions/spots.", isError: false);
            }));
        }

        private void OnStatusReported(string msg, bool isErr)
        {
            Dispatcher.BeginInvoke(new Action(() => SetStatus(msg, isErr)));
        }

        private void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            if (_extEvent == null) return;
            SetStatus("Scanning active Revit view...", isError: false);
            _handler.SavedFamilyChecked = ReadSettingsFromControls().FamilyChecked;
            _handler.PendingAction = AutoDimActionKind.Scan;
            _extEvent.Raise();
        }

        private void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            if (_extEvent == null) return;
            AutoDimSettings cfg = ReadSettingsFromControls();
            SaveCurrentSettings();

            _handler.PendingRunRequest = new AutoDimRunRequest
            {
                Settings = cfg,
                ScannedModel = _currentModel,
                CheckedFamilies = GetCheckedFamilyNames(),
                SelectedDimTypeId = (CboDimStyle.SelectedItem as NamedTypeId)?.ElementIdValue,
                OverallDimTypeId = _catalog?.OverallDimTypeId,
                RedDimTypeId = _catalog?.RedDimTypeId,
                SelectedSpotTopId = (CboSpotTop.SelectedItem as NamedTypeId)?.ElementIdValue,
                SelectedSpotBottomId = (CboSpotBottom.SelectedItem as NamedTypeId)?.ElementIdValue
            };
            _handler.PendingAction = AutoDimActionKind.Run;
            SetStatus("Creating dimensions in Revit...", isError: false);
            _extEvent.Raise();
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e)
        {
            if (_extEvent == null || _lastCreatedIds.Count == 0) return;
            _handler.PendingElementIds = new List<long>(_lastCreatedIds);
            _handler.PendingAction = AutoDimActionKind.UndoLastRun;
            _extEvent.Raise();
        }

        private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (FamilyCheckItem item in _visibleFamilyItems) item.IsChecked = true;
            RedrawLiveView();
        }

        private void BtnSelectNone_Click(object sender, RoutedEventArgs e)
        {
            foreach (FamilyCheckItem item in _visibleFamilyItems) item.IsChecked = false;
            RedrawLiveView();
        }

        private void FamilyCheckBox_Click(object sender, RoutedEventArgs e) => RedrawLiveView();

        private void TxtFamilyFilter_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (!_isLoading) ApplyFamilyFilter();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private void OnWindowClosed(object sender, EventArgs e)
        {
            SaveCurrentSettings();
            if (_uiApp != null)
            {
                try { _uiApp.ViewActivated -= OnRevitViewActivated; }
                catch { }
            }
            _handler.ScanCompleted -= OnScanCompleted;
            _handler.RunCompleted -= OnRunCompleted;
            _handler.UndoCompleted -= OnUndoCompleted;
            _handler.StatusReported -= OnStatusReported;
            try
            {
                _extEvent?.Dispose();
                _extEvent = null;
            }
            catch { }
        }
    }
}
