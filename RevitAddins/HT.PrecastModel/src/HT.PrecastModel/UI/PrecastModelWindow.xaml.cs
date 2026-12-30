using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfTextBox = System.Windows.Controls.TextBox;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;
using HT.PrecastModel.Revit;

namespace HT.PrecastModel.UI
{
    public partial class PrecastModelWindow : Window
    {
        private readonly UIDocument _uidoc;
        private readonly Element _targetWall;
        private readonly Element _targetRecess;
        private readonly WallMetrics _wallMetrics;
        private readonly RevitMeshExtractor _meshExtractor;
        private readonly WallPreviewContext _wallPreviewContext;
        private SelectableWallFace _selectedHostFace;
        private bool _isInitializing = true;
        private bool _suppressHostFaceSync;

        public bool ContinueRunning { get; private set; }
        public PlacementResult LastResult { get; private set; }

        public PrecastModelWindow(UIDocument uidoc, Element targetWall, Element targetRecess)
        {
            InitializeComponent();

            _uidoc = uidoc ?? throw new ArgumentNullException(nameof(uidoc));
            _targetWall = targetWall ?? throw new ArgumentNullException(nameof(targetWall));
            _targetRecess = targetRecess;
            _meshExtractor = new RevitMeshExtractor(_uidoc.Document);
            _wallPreviewContext = _meshExtractor.ExtractWallContext(_targetWall, _targetRecess);
            _wallMetrics = _wallPreviewContext.Metrics;
            Real3DPreview.Initialize(_meshExtractor);
            Real2DPreview.Initialize(_meshExtractor);

            string recessInfo = _wallMetrics.HasRecess
                ? $"Recess Z = {_wallMetrics.RecessZMm:0} mm"
                : $"No Recess (Preview Z = {_wallMetrics.RecessZMm:0} mm)";
            TxtWallSummary.Text =
                $"Wall L = {_wallMetrics.LengthMm:0} mm  |  H = {_wallMetrics.HeightMm:0} mm  |  T = {_wallMetrics.WidthMm:0} mm  |  {recessInfo}";

            PopulateFamilies();
            ApplySettingsToControls(ConfigStorage.Load());
            _selectedHostFace = ResolveFaceForComboIndex(CmbHostFace.SelectedIndex);
            UpdateRebateToggleUi();
            UpdateWallSummaryBanner();
            WirePreviewEvents();
            Real3DPreview.HostFacePicked += OnHostFacePickedOn3D;

            _isInitializing = false;
            Loaded += (_, __) => RedrawPreview();
        }

        private void PopulateFamilies()
        {
            FamilyCatalog catalog = FamilyCatalogService.Collect(_uidoc.Document);
            SetupCombo(CmbGrout, catalog.Grout);
            SetupCombo(CmbVoid, catalog.Void);
            SetupCombo(CmbTopLifter, catalog.TopLifter);
            SetupCombo(CmbEdgeLifter, catalog.EdgeLifter);
            SetupCombo(CmbFerrule, catalog.Ferrule);
            SetupCombo(CmbBracing, catalog.Bracing);

            CmbEdgePosition.SelectedIndex = 0;
            CmbHostFace.SelectedIndex = 0;
        }

        private static void SetupCombo(WpfComboBox cmb, List<FamilyItem> items)
        {
            cmb.ItemsSource = items;
            if (items != null && items.Count > 0)
                cmb.SelectedIndex = 0;
        }

        private static void RestoreCombo(WpfComboBox cmb, string targetName)
        {
            if (string.IsNullOrWhiteSpace(targetName) || !(cmb.ItemsSource is IEnumerable<FamilyItem> items))
                return;

            int idx = 0;
            foreach (FamilyItem item in items)
            {
                if (string.Equals(item.Name, targetName, StringComparison.Ordinal))
                {
                    cmb.SelectedIndex = idx;
                    return;
                }
                idx++;
            }
        }

        private void ApplySettingsToControls(PrecastSettings cfg)
        {
            if (cfg == null) return;

            RestoreCombo(CmbGrout, cfg.GroutFamilyName);
            RestoreCombo(CmbVoid, cfg.VoidFamilyName);
            RestoreCombo(CmbTopLifter, cfg.TopLifterFamilyName);
            RestoreCombo(CmbEdgeLifter, cfg.EdgeLifterFamilyName);
            RestoreCombo(CmbFerrule, cfg.FerruleFamilyName);
            RestoreCombo(CmbBracing, cfg.BracingFamilyName);

            ChkGrout.IsChecked = cfg.PlaceGrout;
            ChkVoid.IsChecked = cfg.PlaceVoid;
            ChkTopLifter.IsChecked = cfg.PlaceTopLifter;
            ChkEdgeLifter.IsChecked = cfg.PlaceEdgeLifter;
            ChkFerrule.IsChecked = cfg.PlaceFerrule;
            ChkBracing.IsChecked = cfg.PlaceBracing;

            ChkGroutEqual.IsChecked = cfg.GroutEqualEdge;
            ChkVoidEqual.IsChecked = cfg.VoidEqualEdge;
            TxtGroutEdgeL.Text = cfg.GroutEdgeLeft ?? "150";
            TxtGroutEdgeR.Text = cfg.GroutEdgeRight ?? "150";
            TxtVoidEdgeL.Text = cfg.VoidEdgeLeft ?? "150";
            TxtVoidEdgeR.Text = cfg.VoidEdgeRight ?? "150";

            ChkTopLifterCustom.IsChecked = cfg.TopLifterCustom;
            ChkEdgeLifterCustom.IsChecked = cfg.EdgeLifterCustom;
            TxtTopLifterDist.Text = cfg.TopLifterCustomDist ?? "900";
            TxtEdgeLifterDist.Text = cfg.EdgeLifterCustomDist ?? "1200";
            TxtTopLifterQty.Text = cfg.TopLifterCustomQty ?? "2";
            TxtEdgeLifterQty.Text = cfg.EdgeLifterCustomQty ?? "2";

            ChkBracingCustom.IsChecked = cfg.BracingCustom;
            ChkBracingHeightCustom.IsChecked = cfg.BracingHeightCustom;
            TxtBracingQty.Text = cfg.BracingCustomQty ?? "2";
            TxtBracingDist.Text = cfg.BracingCustomDist ?? "900";
            TxtBracingHeight.Text = cfg.BracingCustomHeight ?? "1500";

            TxtGroutOffset.Text = cfg.GroutOffset ?? "0";
            TxtVoidOffset.Text = cfg.VoidOffset ?? "0";
            TxtTopLifterOffset.Text = cfg.TopLifterOffset ?? "0";
            TxtEdgeLifterOffset.Text = cfg.EdgeLifterOffset ?? "0";
            TxtFerruleOffset.Text = cfg.FerruleOffset ?? "0";

            TxtGroutQty.Text = cfg.GroutQty ?? "5";
            TxtGroutSpacing.Text = cfg.GroutSpacing ?? "600";
            TxtVoidQty.Text = cfg.VoidQty ?? "5";
            TxtVoidSpacing.Text = cfg.VoidSpacing ?? "600";

            TxtFerruleStart.Text = cfg.FerruleStart ?? "150";
            TxtFerruleEnd.Text = cfg.FerruleEnd ?? "150";
            TxtFerruleSpacing.Text = cfg.FerruleSpacing ?? "600";
            TxtPropParam.Text = cfg.PropParamName ?? "Prop Height";

            if (cfg.EdgePositionIndex >= 0 && cfg.EdgePositionIndex < CmbEdgePosition.Items.Count)
                CmbEdgePosition.SelectedIndex = cfg.EdgePositionIndex;

            if (cfg.HostFaceModeIndex >= 0 && cfg.HostFaceModeIndex < CmbHostFace.Items.Count)
                CmbHostFace.SelectedIndex = cfg.HostFaceModeIndex;
        }

        private PrecastSettings ReadSettingsFromControls()
        {
            return new PrecastSettings
            {
                GroutFamilyName = (CmbGrout.SelectedItem as FamilyItem)?.Name,
                VoidFamilyName = (CmbVoid.SelectedItem as FamilyItem)?.Name,
                TopLifterFamilyName = (CmbTopLifter.SelectedItem as FamilyItem)?.Name,
                EdgeLifterFamilyName = (CmbEdgeLifter.SelectedItem as FamilyItem)?.Name,
                FerruleFamilyName = (CmbFerrule.SelectedItem as FamilyItem)?.Name,
                BracingFamilyName = (CmbBracing.SelectedItem as FamilyItem)?.Name,

                PlaceGrout = ChkGrout.IsChecked == true,
                PlaceVoid = ChkVoid.IsChecked == true,
                PlaceTopLifter = ChkTopLifter.IsChecked == true,
                PlaceEdgeLifter = ChkEdgeLifter.IsChecked == true,
                PlaceFerrule = ChkFerrule.IsChecked == true,
                PlaceBracing = ChkBracing.IsChecked == true,

                GroutEqualEdge = ChkGroutEqual.IsChecked == true,
                VoidEqualEdge = ChkVoidEqual.IsChecked == true,
                GroutEdgeLeft = TxtGroutEdgeL.Text,
                GroutEdgeRight = TxtGroutEdgeR.Text,
                VoidEdgeLeft = TxtVoidEdgeL.Text,
                VoidEdgeRight = TxtVoidEdgeR.Text,

                TopLifterCustom = ChkTopLifterCustom.IsChecked == true,
                EdgeLifterCustom = ChkEdgeLifterCustom.IsChecked == true,
                TopLifterCustomDist = TxtTopLifterDist.Text,
                EdgeLifterCustomDist = TxtEdgeLifterDist.Text,
                TopLifterCustomQty = TxtTopLifterQty.Text,
                EdgeLifterCustomQty = TxtEdgeLifterQty.Text,

                BracingCustom = ChkBracingCustom.IsChecked == true,
                BracingHeightCustom = ChkBracingHeightCustom.IsChecked == true,
                BracingCustomQty = TxtBracingQty.Text,
                BracingCustomDist = TxtBracingDist.Text,
                BracingCustomHeight = TxtBracingHeight.Text,

                GroutOffset = TxtGroutOffset.Text,
                VoidOffset = TxtVoidOffset.Text,
                TopLifterOffset = TxtTopLifterOffset.Text,
                EdgeLifterOffset = TxtEdgeLifterOffset.Text,
                FerruleOffset = TxtFerruleOffset.Text,

                GroutQty = TxtGroutQty.Text,
                GroutSpacing = TxtGroutSpacing.Text,
                VoidQty = TxtVoidQty.Text,
                VoidSpacing = TxtVoidSpacing.Text,

                FerruleStart = TxtFerruleStart.Text,
                FerruleEnd = TxtFerruleEnd.Text,
                FerruleSpacing = TxtFerruleSpacing.Text,
                PropParamName = TxtPropParam.Text,

                EdgePositionIndex = Math.Max(0, CmbEdgePosition.SelectedIndex),
                HostFaceModeIndex = Math.Max(0, CmbHostFace.SelectedIndex)
            };
        }

        private void WirePreviewEvents()
        {
            WpfTextBox[] textBoxes =
            {
                TxtGroutOffset, TxtVoidOffset, TxtTopLifterOffset, TxtEdgeLifterOffset, TxtFerruleOffset,
                TxtGroutQty, TxtGroutSpacing, TxtGroutEdgeL, TxtGroutEdgeR,
                TxtVoidQty, TxtVoidSpacing, TxtVoidEdgeL, TxtVoidEdgeR,
                TxtTopLifterDist, TxtEdgeLifterDist, TxtTopLifterQty, TxtEdgeLifterQty,
                TxtFerruleStart, TxtFerruleEnd, TxtFerruleSpacing,
                TxtPropParam, TxtBracingQty, TxtBracingDist, TxtBracingHeight
            };
            foreach (WpfTextBox tb in textBoxes)
                tb.TextChanged += (_, __) => RedrawPreview();

            CheckBox[] checkBoxes =
            {
                ChkGrout, ChkVoid, ChkTopLifter, ChkEdgeLifter, ChkFerrule, ChkBracing,
                ChkGroutEqual, ChkVoidEqual, ChkTopLifterCustom, ChkEdgeLifterCustom,
                ChkBracingCustom, ChkBracingHeightCustom, ChkSnapFerruleToRebate
            };
            foreach (CheckBox cb in checkBoxes)
                cb.Click += (_, __) => RedrawPreview();

            CmbHostFace.SelectionChanged += (_, __) => OnHostFaceComboChanged();
            CmbEdgePosition.SelectionChanged += (_, __) => RedrawPreview();

            // Switching any Family type updates the real 3D mesh immediately
            WpfComboBox[] familyCombos = { CmbGrout, CmbVoid, CmbTopLifter, CmbEdgeLifter, CmbFerrule, CmbBracing };
            foreach (WpfComboBox cmb in familyCombos)
                cmb.SelectionChanged += (_, __) => RedrawPreview();
        }

        private SelectableWallFace ResolveFaceForComboIndex(int idx)
        {
            HostFaceMode mode = idx switch
            {
                1 => HostFaceMode.EdgeTopBottomFace,
                2 => HostFaceMode.BackExteriorFace,
                _ => HostFaceMode.FrontInteriorFace
            };
            return _wallPreviewContext.FindDefaultFaceForMode(mode);
        }

        private WallMetrics GetEffectiveWallMetrics()
        {
            double activeLengthMm = (_selectedHostFace != null && _selectedHostFace.HostLengthMm > 1.0)
                ? _selectedHostFace.HostLengthMm
                : _wallMetrics.LengthMm;

            return new WallMetrics
            {
                LengthMm = activeLengthMm,
                HeightMm = _wallMetrics.HeightMm,
                WidthMm = _wallMetrics.WidthMm,
                BottomZFt = _wallMetrics.BottomZFt,
                TopZFt = _wallMetrics.TopZFt,
                RecessZMm = _wallMetrics.RecessZMm,
                HasRecess = _wallMetrics.HasRecess
            };
        }

        private SelectableWallFace GetActiveRebateFace()
        {
            return _wallPreviewContext.FindBestRebateFaceForSide(_selectedHostFace)
                ?? _wallPreviewContext.DetectedRebateFace;
        }

        private void UpdateRebateToggleUi()
        {
            SelectableWallFace rebateFace = GetActiveRebateFace();
            if (rebateFace != null)
            {
                ChkSnapFerruleToRebate.Content = $"Auto-snap Ferrules → {rebateFace.Label}";
                ChkSnapFerruleToRebate.Visibility = System.Windows.Visibility.Visible;
            }
            else
            {
                ChkSnapFerruleToRebate.Visibility = System.Windows.Visibility.Collapsed;
            }
        }

        private void UpdateWallSummaryBanner()
        {
            WallMetrics eff = GetEffectiveWallMetrics();
            string recessInfo = eff.HasRecess
                ? $"Recess Z = {eff.RecessZMm:0} mm"
                : $"No Recess (Preview Z = {eff.RecessZMm:0} mm)";

            if (_wallPreviewContext.IsCurvedWall)
            {
                string faceRad = (_selectedHostFace != null && _selectedHostFace.CurvedArc.HasValue)
                    ? $"R = {_selectedHostFace.CurvedArc.Value.RadiusMm:0} mm"
                    : $"R = {_wallPreviewContext.WallArcRadiusMm:0} mm";
                TxtWallSummary.Text =
                    $"Curved Wall ({faceRad}, {_wallPreviewContext.WallArcSweepDeg:0.#}°)  |  Host Arc L = {eff.LengthMm:0} mm  |  H = {eff.HeightMm:0} mm  |  T = {eff.WidthMm:0} mm  |  {recessInfo}";
            }
            else
            {
                TxtWallSummary.Text =
                    $"Wall L = {eff.LengthMm:0} mm  |  H = {eff.HeightMm:0} mm  |  T = {eff.WidthMm:0} mm  |  {recessInfo}";
            }
        }

        private void OnHostFaceComboChanged()
        {
            if (_isInitializing || _suppressHostFaceSync)
                return;

            int idx = CmbHostFace.SelectedIndex;
            if (idx != (int)HostFaceMode.CustomPickedFace)
                _selectedHostFace = ResolveFaceForComboIndex(idx);

            UpdateRebateToggleUi();
            UpdateWallSummaryBanner();
            RedrawPreview();
        }

        private void OnHostFacePickedOn3D(SelectableWallFace pickedFace)
        {
            if (pickedFace == null)
                return;

            _selectedHostFace = pickedFace;
            _suppressHostFaceSync = true;
            try
            {
                if (pickedFace.Kind == WallFaceKind.FrontInterior && !pickedFace.IsRebateFace)
                {
                    CmbHostFace.SelectedIndex = (int)HostFaceMode.FrontInteriorFace;
                }
                else if (pickedFace.Kind == WallFaceKind.BackExterior && !pickedFace.IsRebateFace)
                {
                    CmbHostFace.SelectedIndex = (int)HostFaceMode.BackExteriorFace;
                }
                else
                {
                    CmbHostFaceCustomItem.Content = $"3D Picked: {pickedFace.Label}";
                    CmbHostFace.SelectedIndex = (int)HostFaceMode.CustomPickedFace;
                }
            }
            finally
            {
                _suppressHostFaceSync = false;
            }

            UpdateRebateToggleUi();
            UpdateWallSummaryBanner();
            StatusText.Text = $"Host face: {pickedFace.Label}";
            RedrawPreview();
        }

        private void RedrawPreview()
        {
            if (_isInitializing) return;

            LblPreviewError.Visibility = System.Windows.Visibility.Hidden;
            try
            {
                PrecastSettings settings = ReadSettingsFromControls();
                WallMetrics effMetrics = GetEffectiveWallMetrics();
                PlacementPlan plan = PrecastCalculator.ComputePlan(effMetrics, settings);
                SelectableWallFace rebateFace = GetActiveRebateFace();
                bool snapRebate = ChkSnapFerruleToRebate.Visibility == System.Windows.Visibility.Visible &&
                                  ChkSnapFerruleToRebate.IsChecked == true;

                var state = new Preview3DState
                {
                    WallContext = _wallPreviewContext,
                    Plan = plan,
                    Settings = settings,
                    SelectedHostFace = _selectedHostFace,
                    RebateHostFace = rebateFace,
                    SnapFerruleToRebate = snapRebate,
                    GroutSymbol = (CmbGrout.SelectedItem as FamilyItem)?.Symbol,
                    VoidSymbol = (CmbVoid.SelectedItem as FamilyItem)?.Symbol,
                    TopLifterSymbol = (CmbTopLifter.SelectedItem as FamilyItem)?.Symbol,
                    EdgeLifterSymbol = (CmbEdgeLifter.SelectedItem as FamilyItem)?.Symbol,
                    FerruleSymbol = (CmbFerrule.SelectedItem as FamilyItem)?.Symbol,
                    BracingSymbol = (CmbBracing.SelectedItem as FamilyItem)?.Symbol
                };

                // Update BOTH Real 3D Model and Real Orthographic 2D Shop-Drawing Dimensions
                Real3DPreview.UpdateScene(state);
                Real2DPreview.UpdateScene(state);
            }
            catch (Exception ex)
            {
                LblPreviewError.Text = "Error drawing preview: " + ex.Message;
                LblPreviewError.Visibility = System.Windows.Visibility.Visible;
            }
        }

        private bool ValidateNumericInputs(PrecastSettings cfg, out string errorMsg)
        {
            var checksDouble = new (bool active, string label, string raw)[]
            {
                (cfg.PlaceGrout, "Grout Offset Z", cfg.GroutOffset),
                (cfg.PlaceGrout && !cfg.GroutEqualEdge, "Grout Spacing", cfg.GroutSpacing),
                (cfg.PlaceGrout && cfg.GroutEqualEdge, "Grout Edge Left", cfg.GroutEdgeLeft),
                (cfg.PlaceGrout && cfg.GroutEqualEdge, "Grout Edge Right", cfg.GroutEdgeRight),
                (cfg.PlaceVoid, "Void Offset Z", cfg.VoidOffset),
                (cfg.PlaceVoid && !cfg.VoidEqualEdge, "Void Spacing", cfg.VoidSpacing),
                (cfg.PlaceVoid && cfg.VoidEqualEdge, "Void Edge Left", cfg.VoidEdgeLeft),
                (cfg.PlaceVoid && cfg.VoidEqualEdge, "Void Edge Right", cfg.VoidEdgeRight),
                (cfg.PlaceTopLifter, "Top Lifter Offset Z", cfg.TopLifterOffset),
                (cfg.PlaceTopLifter && cfg.TopLifterCustom, "Top Lifter Spacing", cfg.TopLifterCustomDist),
                (cfg.PlaceEdgeLifter, "Edge Lifter Offset Z", cfg.EdgeLifterOffset),
                (cfg.PlaceEdgeLifter && cfg.EdgeLifterCustom, "Edge Lifter Spacing", cfg.EdgeLifterCustomDist),
                (cfg.PlaceFerrule, "Ferrule Offset Z", cfg.FerruleOffset),
                (cfg.PlaceFerrule, "Ferrule Start", cfg.FerruleStart),
                (cfg.PlaceFerrule, "Ferrule End", cfg.FerruleEnd),
                (cfg.PlaceFerrule, "Ferrule Spacing", cfg.FerruleSpacing),
                (cfg.PlaceBracing && cfg.BracingCustom, "Bracing Spacing", cfg.BracingCustomDist),
                (cfg.PlaceBracing && cfg.BracingHeightCustom, "Bracing Custom Height", cfg.BracingCustomHeight)
            };

            foreach (var (active, label, raw) in checksDouble)
            {
                if (active && !PrecastSettings.TryParseStrictDouble(raw, out _))
                {
                    errorMsg = $"Giá trị '{label}' không hợp lệ: \"{raw}\".";
                    return false;
                }
            }

            var checksInt = new (bool active, string label, string raw)[]
            {
                (cfg.PlaceGrout, "Grout Qty", cfg.GroutQty),
                (cfg.PlaceVoid, "Void Qty", cfg.VoidQty),
                (cfg.PlaceTopLifter && cfg.TopLifterCustom, "Top Lifter Qty", cfg.TopLifterCustomQty),
                (cfg.PlaceEdgeLifter && cfg.EdgeLifterCustom, "Edge Lifter Qty", cfg.EdgeLifterCustomQty),
                (cfg.PlaceBracing && cfg.BracingCustom, "Bracing Qty", cfg.BracingCustomQty)
            };

            foreach (var (active, label, raw) in checksInt)
            {
                if (active && (!PrecastSettings.TryParseStrictInt(raw, out int val) || val < 0))
                {
                    errorMsg = $"Giá trị số nguyên '{label}' không hợp lệ: \"{raw}\".";
                    return false;
                }
            }

            errorMsg = null;
            return true;
        }

        private bool ExecutePlacement()
        {
            PrecastSettings settings = ReadSettingsFromControls();
            ConfigStorage.Save(settings);

            if (!ValidateNumericInputs(settings, out string validationError))
            {
                TaskDialog.Show("Precast Model — Lỗi nhập số liệu", validationError);
                return false;
            }

            SelectableWallFace rebateFace = GetActiveRebateFace();
            bool snapRebate = ChkSnapFerruleToRebate.Visibility == System.Windows.Visibility.Visible &&
                              ChkSnapFerruleToRebate.IsChecked == true;

            var req = new PlacementRequest
            {
                TargetWall = _targetWall,
                TargetRecess = _targetRecess,
                Settings = settings,
                WallContext = _wallPreviewContext,
                SelectedHostFace = _selectedHostFace,
                RebateHostFace = rebateFace,
                SnapFerruleToRebate = snapRebate,
                GroutSymbol = (CmbGrout.SelectedItem as FamilyItem)?.Symbol,
                VoidSymbol = (CmbVoid.SelectedItem as FamilyItem)?.Symbol,
                TopLifterSymbol = (CmbTopLifter.SelectedItem as FamilyItem)?.Symbol,
                EdgeLifterSymbol = (CmbEdgeLifter.SelectedItem as FamilyItem)?.Symbol,
                FerruleSymbol = (CmbFerrule.SelectedItem as FamilyItem)?.Symbol,
                BracingSymbol = (CmbBracing.SelectedItem as FamilyItem)?.Symbol
            };

            PlacementResult res = PrecastPlacementService.Execute(_uidoc, req);
            LastResult = res;

            if (!res.Success)
            {
                TaskDialog.Show("Precast Model — Lỗi đặt cấu kiện", res.ErrorMessage ?? "Không rõ nguyên nhân.");
                return false;
            }

            StatusText.Text = res.BuildSummary();
            return true;
        }

        private void BtnRun_Click(object sender, RoutedEventArgs e)
        {
            if (ExecutePlacement())
            {
                ContinueRunning = false;
                Close();
            }
        }

        private void BtnRunNext_Click(object sender, RoutedEventArgs e)
        {
            if (ExecutePlacement())
            {
                ContinueRunning = true;
                Close();
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            ConfigStorage.Save(ReadSettingsFromControls());
            ContinueRunning = false;
            Close();
        }
    }
}
