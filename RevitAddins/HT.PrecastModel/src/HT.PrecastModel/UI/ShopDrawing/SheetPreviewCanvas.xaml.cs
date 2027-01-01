using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HT.PrecastModel.Core.ShopDrawing;

namespace HT.PrecastModel.UI.ShopDrawing
{
    public enum PreviewCanvasViewMode
    {
        SheetA3 = 0,
        ElevationSection = 1
    }

    public partial class SheetPreviewCanvas : UserControl
    {
        private enum DragKind
        {
            None = 0,
            SectionFullZ,
            SectionLocalZU,
            SheetViewport,
            SheetSchedule,
            PanView
        }

        private sealed class SectionComboItem
        {
            public long ViewId { get; set; }
            public string Label { get; set; }
            public bool IsLocalDetail { get; set; }
            public override string ToString() => Label;
        }

        private sealed class HitBox
        {
            public DragKind Kind { get; set; }
            public long TargetId { get; set; }
            public Rect Bounds { get; set; }
        }

        private SheetTemplateSnapshot _snapshot;
        private AssemblyElevationPreviewData _assemblyPreview;
        private AssemblyLayoutOverride _activeOverride;
        private ShopDrawingTabMode _mode = ShopDrawingTabMode.LayoutOnly;
        private PreviewCanvasViewMode _viewMode = PreviewCanvasViewMode.ElevationSection;
        private bool _darkBlueprint;

        private HashSet<long> _selectedViewIds;
        private HashSet<long> _selectedSchedIds;
        private HashSet<long> _selectedLegendIds;
        private bool _showViews = true;
        private bool _showSchedules = true;
        private bool _showLegends = true;

        private readonly List<HitBox> _hitBoxes = new List<HitBox>();
        private bool _suppressControlEvents;
        private long _selectedSectionViewId = -1;
        private long _hoveredTargetId = -1;
        private DragKind _hoveredKind = DragKind.None;

        // Interactive zoom & pan state (Elevation view)
        private double _zoomFactor = 1.0;
        private double _panOffsetX;
        private double _panOffsetY;

        // Cached coordinate transforms for current redraw
        private double _elevScale = 1.0, _elevOffX, _elevOffY, _elevWallH = 1.0, _elevWallL = 1.0;
        private double _sheetScale = 1.0, _sheetMinX, _sheetMaxX, _sheetMinY, _sheetMaxY;

        // Active mouse drag state
        private DragKind _dragKind = DragKind.None;
        private long _dragTargetId = -1;
        private Point _dragStartPx;
        private double _dragOrigDx, _dragOrigDy;
        private double _dragAnchorOffsetU;
        private double _panStartX, _panStartY;

        public event Action OverrideChanged;
        public event Action ApplyOverrideToAllRequested;
        public event Action ResetOverrideRequested;

        public SheetPreviewCanvas()
        {
            InitializeComponent();
        }

        public bool IsInteractiveTab1 =>
            _mode == ShopDrawingTabMode.LayoutOnly || _mode == ShopDrawingTabMode.SheetAndAutoDim;

        public void UpdatePreview(
            SheetTemplateSnapshot snap,
            ShopDrawingTabMode mode,
            bool showViews,
            bool showSchedules,
            bool showLegends,
            HashSet<long> selectedViewIds = null,
            HashSet<long> selectedSchedIds = null,
            HashSet<long> selectedLegendIds = null,
            AssemblyElevationPreviewData assemblyPreview = null,
            AssemblyLayoutOverride activeOverride = null)
        {
            bool snapChanged = !ReferenceEquals(_snapshot, snap);
            bool asmChanged = (_assemblyPreview?.AssemblyId ?? -1) != (assemblyPreview?.AssemblyId ?? -1);

            _snapshot = snap;
            _mode = mode;
            _showViews = showViews;
            _showSchedules = showSchedules;
            _showLegends = showLegends;
            _selectedViewIds = selectedViewIds;
            _selectedSchedIds = selectedSchedIds;
            _selectedLegendIds = selectedLegendIds;
            _assemblyPreview = assemblyPreview;
            _activeOverride = IsInteractiveTab1 ? activeOverride : null;

            if (snapChanged)
                PopulateSectionCombo();

            if (asmChanged)
            {
                _zoomFactor = 1.0;
                _panOffsetX = 0.0;
                _panOffsetY = 0.0;
            }

            UpdateToolbarVisibility();
            SyncControlBarValues();
            Redraw();
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

        private void PopulateSectionCombo()
        {
            _suppressControlEvents = true;
            try
            {
                var items = new List<SectionComboItem>();
                if (_snapshot != null)
                {
                    foreach (var vp in _snapshot.Viewports)
                    {
                        if (vp.Role == ViewRoleKind.SectionTopDownFull || vp.Role == ViewRoleKind.SectionTopDownDetail)
                        {
                            string tag = vp.IsLocalDetailCrop ? "(Chi tiết)" : "(Toàn tấm)";
                            items.Add(new SectionComboItem
                            {
                                ViewId = vp.ViewId,
                                Label = $"{vp.ViewName} {tag}",
                                IsLocalDetail = vp.IsLocalDetailCrop
                            });
                        }
                    }
                }
                CboEditSection.ItemsSource = items;
                if (items.Count > 0)
                {
                    int keep = items.FindIndex(x => x.ViewId == _selectedSectionViewId);
                    CboEditSection.SelectedIndex = keep >= 0 ? keep : 0;
                    _selectedSectionViewId = ((SectionComboItem)CboEditSection.SelectedItem).ViewId;
                }
                else
                {
                    _selectedSectionViewId = -1;
                }
            }
            finally
            {
                _suppressControlEvents = false;
            }
        }

        private void UpdateToolbarVisibility()
        {
            bool isTab1 = IsInteractiveTab1;
            PnlTab1Toolbar.Visibility = isTab1 ? Visibility.Visible : Visibility.Collapsed;
            LblModeBadge.Visibility = isTab1 ? Visibility.Collapsed : Visibility.Visible;
            SectionControlBar.Visibility = isTab1 ? Visibility.Visible : Visibility.Collapsed;

            bool isElev = isTab1 && _viewMode == PreviewCanvasViewMode.ElevationSection;
            BdgLegend.Visibility = (isElev && _assemblyPreview != null) ? Visibility.Visible : Visibility.Collapsed;
            BdgHud.Visibility = isTab1 ? Visibility.Visible : Visibility.Collapsed;

            // Theme colors for floating HUD pills
            BdgLegend.Background = Hex(_darkBlueprint ? "#D90F172A" : "#EBFFFFFF");
            BdgLegend.BorderBrush = Hex(_darkBlueprint ? "#334155" : "#CBD5E1");
            BdgHud.Background = Hex(_darkBlueprint ? "#D90F172A" : "#EBFFFFFF");
            BdgHud.BorderBrush = Hex(_darkBlueprint ? "#334155" : "#CBD5E1");
            var legTextBrush = Hex(_darkBlueprint ? "#CBD5E1" : "#334155");
            LblLegCp1.Foreground = legTextBrush;
            LblLegFer.Foreground = legTextBrush;
            LblLegLift.Foreground = legTextBrush;
            LblLegBrac.Foreground = legTextBrush;
            LblLegTube.Foreground = legTextBrush;
            LblLegRec.Foreground = legTextBrush;
            TxtHud.Foreground = Hex(_darkBlueprint ? "#94A3B8" : "#475569");

            if (isTab1)
            {
                BtnModeElevation.Background = Hex(isElev ? "#0284C7" : "#000000", isElev ? (byte)255 : (byte)0);
                BtnModeElevation.Foreground = Hex(isElev ? "#FFFFFF" : "#94A3B8");
                BtnModeSheet.Background = Hex(!isElev ? "#0284C7" : "#000000", !isElev ? (byte)255 : (byte)0);
                BtnModeSheet.Foreground = Hex(!isElev ? "#FFFFFF" : "#94A3B8");

                BtnToggleTheme.Content = _darkBlueprint ? "CAD Sáng" : "Blueprint";
                BtnToggleTheme.Background = Hex(_darkBlueprint ? "#1E3A5F" : "#1E293B");
                BtnFitView.Visibility = isElev ? Visibility.Visible : Visibility.Collapsed;

                PnlElevControls.Visibility = isElev ? Visibility.Visible : Visibility.Collapsed;
                LblSheetDragHint.Visibility = !isElev ? Visibility.Visible : Visibility.Collapsed;

                bool hasOv = _activeOverride != null && _activeOverride.HasAnyOverride;
                BtnApplyAll.IsEnabled = hasOv;
                BtnApplyAll.Opacity = hasOv ? 1.0 : 0.4;
                BtnResetOverride.IsEnabled = hasOv;
                BtnResetOverride.Opacity = hasOv ? 1.0 : 0.4;

                BdgCustomState.Visibility = hasOv ? Visibility.Visible : Visibility.Collapsed;
                DotStatus.Fill = Hex(hasOv ? "#F59E0B" : (_mode == ShopDrawingTabMode.SheetAndAutoDim ? "#34D399" : "#38BDF8"));

                string modeTag = _mode == ShopDrawingTabMode.SheetAndAutoDim ? "Gói 2 (+AutoDim)" : "Gói 1";
                TxtHud.Text = isElev
                    ? $"{modeTag}  •  {(int)Math.Round(_zoomFactor * 100)}%  •  Kéo A/B  •  Chuột phải Pan  •  Cuộn Zoom"
                    : $"{modeTag}  •  Kéo khung Viewport / Schedule trên A3";
            }
            else
            {
                BdgCustomState.Visibility = Visibility.Collapsed;
                DotStatus.Fill = Hex(_mode == ShopDrawingTabMode.SheetAndAutoDim ? "#34D399" : "#C084FC");
                LblModeBadge.Text = _mode == ShopDrawingTabMode.SheetAndAutoDim
                    ? "TAB 2: SHEET + AUTO DIM PRO (GÓI B)"
                    : "TAB 3: FULL CLONE 3.0 (GÓI C)";
                LblModeBadge.Foreground = Hex(_mode == ShopDrawingTabMode.SheetAndAutoDim ? "#34D399" : "#C084FC");
            }
        }

        private void SyncControlBarValues()
        {
            if (!IsInteractiveTab1 || _viewMode != PreviewCanvasViewMode.ElevationSection) return;
            _suppressControlEvents = true;
            try
            {
                TemplateViewportInfo secVp = GetSelectedSectionTemplate();
                if (secVp == null || _assemblyPreview == null)
                {
                    TxtSectionZ.Text = string.Empty;
                    TxtSectionW.Text = string.Empty;
                    PnlLocalCropControls.Visibility = Visibility.Collapsed;
                    return;
                }

                SectionPlacementOverride ov = null;
                _activeOverride?.SectionOverrides.TryGetValue(secVp.ViewId, out ov);

                double cutNorm = ov?.CutPlaneNormAlongViewDir ?? secVp.CutPlaneNormAlongViewDir;
                double zRatio = ShopDrawingMath.BottomHeightRatioFromCutNorm(cutNorm);
                double zMm = Math.Round(zRatio * _assemblyPreview.HeightMm);
                TxtSectionZ.Text = zMm.ToString("0", CultureInfo.InvariantCulture);

                PnlLocalCropControls.Visibility = secVp.IsLocalDetailCrop ? Visibility.Visible : Visibility.Collapsed;
                if (secVp.IsLocalDetailCrop)
                {
                    double wFt = ov?.DetailCropWidthFt ?? secVp.CropWidthFt;
                    TxtSectionW.Text = Math.Round(wFt * 304.8).ToString("0", CultureInfo.InvariantCulture);

                    double uNorm = ov?.DetailAnchorNormU ?? secVp.DetailAnchorNormU;
                    StyleSnapButton(BtnSnapLeft, uNorm < 0.25);
                    StyleSnapButton(BtnSnapCenter, uNorm >= 0.25 && uNorm <= 0.75);
                    StyleSnapButton(BtnSnapRight, uNorm > 0.75);
                }
            }
            finally
            {
                _suppressControlEvents = false;
            }
        }

        private static void StyleSnapButton(Button btn, bool active)
        {
            if (btn == null) return;
            btn.Background = active ? Hex("#EA580C") : Brushes.Transparent;
            btn.Foreground = active ? Brushes.White : Hex("#C2410C");
        }

        private TemplateViewportInfo GetSelectedSectionTemplate()
        {
            if (_snapshot == null || _selectedSectionViewId <= 0) return null;
            return _snapshot.Viewports.FirstOrDefault(v => v.ViewId == _selectedSectionViewId);
        }

        private SectionPlacementOverride GetOrCreateSectionOverride(long viewId)
        {
            if (_activeOverride == null) return null;
            if (!_activeOverride.SectionOverrides.TryGetValue(viewId, out SectionPlacementOverride ov))
            {
                ov = new SectionPlacementOverride { TemplateViewId = viewId };
                _activeOverride.SectionOverrides[viewId] = ov;
            }
            return ov;
        }

        private static SolidColorBrush Hex(string hex, byte alpha = 255)
        {
            string h = (hex ?? "#0284C7").TrimStart('#');
            if (h.Length != 6) h = "0284C7";
            var b = new SolidColorBrush(Color.FromArgb(
                alpha,
                Convert.ToByte(h.Substring(0, 2), 16),
                Convert.ToByte(h.Substring(2, 2), 16),
                Convert.ToByte(h.Substring(4, 2), 16)));
            b.Freeze();
            return b;
        }

        // =========================================================================
        // RENDERING DISPATCH
        // =========================================================================

        private void Redraw()
        {
            if (DrawCanvas == null) return;
            DrawCanvas.Children.Clear();
            _hitBoxes.Clear();

            DrawCanvas.Background = Hex(_darkBlueprint ? "#0B1220" : "#F1F5F9");

            if (_snapshot == null)
            {
                LblHeader.Text = "A3 SHEET BLUEPRINT PREVIEW — Chọn Sheet mẫu";
                return;
            }

            if (IsInteractiveTab1 && _viewMode == PreviewCanvasViewMode.ElevationSection)
                RedrawElevationMode();
            else
                RedrawSheetA3Mode();
        }

        // =========================================================================
        // MODE 1: HIGH-CRAFT CAD ELEVATION LIVE VIEW + REVIT SECTION HEADS A / B
        // =========================================================================

        private void RedrawElevationMode()
        {
            double cw = DrawCanvas.ActualWidth;
            double ch = DrawCanvas.ActualHeight;
            if (cw < 60 || ch < 60) return;

            if (_assemblyPreview == null)
            {
                LblHeader.Text = "LIVE VIEW MẶT ĐỨNG — Click chọn 1 Assembly bên trái";
                DrawCenteredEmptyState(cw, ch);
                return;
            }

            var p = _assemblyPreview;
            string kindSuffix = string.IsNullOrEmpty(p.WallKindBadge) ? string.Empty : $"   •   [{p.WallKindBadge}]";
            LblHeader.Text = $"TẤM {p.AssemblyName}   •   {p.LengthMm:0} × {p.HeightMm:0} × {p.ThicknessMm:0} mm{kindSuffix}";

            double padL = 78, padR = 76, padT = 38, padB = 38;
            _elevWallL = Math.Max(0.5, p.LengthFt);
            _elevWallH = Math.Max(0.5, p.HeightFt);

            double fitScale = Math.Min((cw - padL - padR) / _elevWallL, (ch - padT - padB) / _elevWallH);
            _elevScale = Math.Max(4.0, fitScale * _zoomFactor);

            double wPx = _elevWallL * _elevScale;
            double hPx = _elevWallH * _elevScale;
            _elevOffX = padL + (cw - padL - padR - wPx) * 0.5 + _panOffsetX;
            _elevOffY = padT + (ch - padT - padB - hPx) * 0.5 + _panOffsetY;

            Point ToPx(double uFt, double vFt) => new Point(
                _elevOffX + uFt * _elevScale,
                _elevOffY + (_elevWallH - vFt) * _elevScale);

            // 1. Subtle CAD drafting grid (500mm minor / 1000mm major)
            DrawEngineeringGrid(cw, ch);

            // 2. Concrete panel ambient drop shadow + smooth gradient body
            var shadow = new Rectangle
            {
                Width = wPx,
                Height = hPx,
                Fill = Hex(_darkBlueprint ? "#000000" : "#64748B", _darkBlueprint ? (byte)110 : (byte)42),
                RadiusX = 2, RadiusY = 2
            };
            Canvas.SetLeft(shadow, _elevOffX + 4);
            Canvas.SetTop(shadow, _elevOffY + 5);
            DrawCanvas.Children.Add(shadow);

            var concreteGrad = new LinearGradientBrush(
                _darkBlueprint ? Color.FromRgb(0x1B, 0x2B, 0x44) : Color.FromRgb(0xFF, 0xFF, 0xFF),
                _darkBlueprint ? Color.FromRgb(0x12, 0x1E, 0x32) : Color.FromRgb(0xEE, 0xF2, 0xF6),
                90.0);
            concreteGrad.Freeze();

            var wallRect = new Rectangle
            {
                Width = wPx,
                Height = hPx,
                Fill = concreteGrad,
                Stroke = Hex(_darkBlueprint ? "#E2E8F0" : "#0F172A"),
                StrokeThickness = 2.0
            };
            Canvas.SetLeft(wallRect, _elevOffX);
            Canvas.SetTop(wallRect, _elevOffY);
            DrawCanvas.Children.Add(wallRect);

            // 2b. Bent/Skewed fold-crease vertical dashed lines OR Curved panel subtle vertical contour ribs
            if (p.WallKind == WallGeometryKind.SkewedBent && p.FoldCreaseUOffsetsFt.Count > 0)
            {
                foreach (double cu in p.FoldCreaseUOffsetsFt)
                {
                    double cx = _elevOffX + cu * _elevScale;
                    DrawCanvas.Children.Add(new Line
                    {
                        X1 = cx, Y1 = _elevOffY,
                        X2 = cx, Y2 = _elevOffY + hPx,
                        Stroke = Hex(_darkBlueprint ? "#38BDF8" : "#0284C7"),
                        StrokeThickness = 1.4,
                        StrokeDashArray = new DoubleCollection { 5, 3 }
                    });
                }
            }
            else if (p.WallKind == WallGeometryKind.Curved)
            {
                foreach (double frac in new[] { 0.15, 0.32, 0.68, 0.85 })
                {
                    double cx = _elevOffX + frac * wPx;
                    DrawCanvas.Children.Add(new Line
                    {
                        X1 = cx, Y1 = _elevOffY + 2,
                        X2 = cx, Y2 = _elevOffY + hPx - 2,
                        Stroke = Hex(_darkBlueprint ? "#334155" : "#CBD5E1"),
                        StrokeThickness = 0.8,
                        StrokeDashArray = new DoubleCollection { 3, 4 }
                    });
                }
            }

            // 3. Bevel / Chamfer zone with diagonal hatch lines (e.g. L2P024 left bevel)
            if (p.FrontFaceMinU > 0.05)
                DrawBevelZone(_elevOffX, _elevOffY, p.FrontFaceMinU * _elevScale, hPx, p.FrontFaceMinU * 304.8, isLeft: true);
            if (p.FrontFaceMaxU < _elevWallL - 0.05)
            {
                double bx = _elevOffX + p.FrontFaceMaxU * _elevScale;
                double bw = (_elevOffX + wPx) - bx;
                DrawBevelZone(bx, _elevOffY, bw, hPx, (_elevWallL - p.FrontFaceMaxU) * 304.8, isLeft: false);
            }

            // 4. Horizontal Recess Bands with true 45-deg architectural hatching
            foreach (var rec in p.Recesses)
            {
                Point tl = ToPx(rec.MinU, rec.MaxV);
                Point br = ToPx(rec.MaxU, rec.MinV);
                DrawHatchedBand(tl.X, tl.Y, Math.Max(4, br.X - tl.X), Math.Max(4, br.Y - tl.Y));
            }

            // 5. Door / Window Openings
            foreach (var op in p.Openings)
            {
                Point tl = ToPx(op.MinU, op.MaxV);
                Point br = ToPx(op.MaxU, op.MinV);
                double ow = Math.Max(4, br.X - tl.X);
                double oh = Math.Max(4, br.Y - tl.Y);
                var oBox = new Rectangle
                {
                    Width = ow, Height = oh,
                    Fill = Hex(_darkBlueprint ? "#0B1220" : "#E2E8F0"),
                    Stroke = Hex(_darkBlueprint ? "#94A3B8" : "#334155"),
                    StrokeThickness = 1.5
                };
                Canvas.SetLeft(oBox, tl.X); Canvas.SetTop(oBox, tl.Y);
                DrawCanvas.Children.Add(oBox);
                var crossBrush = Hex(_darkBlueprint ? "#334155" : "#94A3B8");
                DrawCanvas.Children.Add(new Line { X1 = tl.X, Y1 = tl.Y, X2 = br.X, Y2 = br.Y, Stroke = crossBrush, StrokeThickness = 0.9, StrokeDashArray = new DoubleCollection { 4, 3 } });
                DrawCanvas.Children.Add(new Line { X1 = tl.X, Y1 = br.Y, X2 = br.X, Y2 = tl.Y, Stroke = crossBrush, StrokeThickness = 0.9, StrokeDashArray = new DoubleCollection { 4, 3 } });
            }

            // 6. Authentic Precast CAD Accessories (ordered back-to-front: Tubes -> CP1 -> Lifters -> Bracing -> Ferrules)
            foreach (var acc in p.Accessories.Where(a => a.Kind == PreviewAccessoryKind.GroutTube || a.Kind == PreviewAccessoryKind.VoidTube))
                DrawTubeSymbol(acc, ToPx);

            foreach (var acc in p.Accessories.Where(a => a.Kind == PreviewAccessoryKind.CastInPlate))
                DrawCastInPlateSymbol(acc, ToPx);

            foreach (var acc in p.Accessories.Where(a => a.Kind == PreviewAccessoryKind.Lifter))
                DrawLifterSymbol(acc, ToPx);

            foreach (var acc in p.Accessories.Where(a => a.Kind == PreviewAccessoryKind.Bracing))
                DrawBracingSymbol(acc, ToPx);

            foreach (var acc in p.Accessories.Where(a => a.Kind == PreviewAccessoryKind.Ferrule))
                DrawFerruleSymbol(acc, ToPx);

            // 7. Architectural Overall Dimension Lines (Top L & Left H with 45° ticks + T.O.P / B.O.P)
            DrawCadOverallDimensions(_elevOffX, _elevOffY, wPx, hPx, p.LengthMm, p.HeightMm);

            // 8. Interactive Revit-Style Section Cut Markers (Full Section A first, Local Detail B on top)
            var secVps = _snapshot.Viewports
                .Where(v => v.Role == ViewRoleKind.SectionTopDownFull || v.Role == ViewRoleKind.SectionTopDownDetail)
                .OrderBy(v => v.IsLocalDetailCrop ? 1 : 0)
                .ToList();

            foreach (var sec in secVps)
            {
                bool isActive = _showViews && (_selectedViewIds == null || _selectedViewIds.Contains(sec.ViewId));
                if (!isActive) continue;

                SectionPlacementOverride ov = null;
                _activeOverride?.SectionOverrides.TryGetValue(sec.ViewId, out ov);

                double tmplZRatio = ShopDrawingMath.BottomHeightRatioFromCutNorm(sec.CutPlaneNormAlongViewDir);
                double effCutNorm = ov?.CutPlaneNormAlongViewDir ?? sec.CutPlaneNormAlongViewDir;
                double effZRatio = ShopDrawingMath.BottomHeightRatioFromCutNorm(effCutNorm);
                double effVFt = effZRatio * _elevWallH;
                double effZMm = Math.Round(effVFt * 304.8);
                double tmplZMm = Math.Round(tmplZRatio * _elevWallH * 304.8);

                bool isSelected = sec.ViewId == _selectedSectionViewId;
                bool isHovered = sec.ViewId == _hoveredTargetId && (_hoveredKind == DragKind.SectionFullZ || _hoveredKind == DragKind.SectionLocalZU);
                string shortCode = !string.IsNullOrEmpty(sec.DetailNumber) ? sec.DetailNumber : sec.ViewName.Split(' ')[0];

                if (!sec.IsLocalDetailCrop)
                {
                    DrawFullSectionMarker(sec, shortCode, ToPx(0, tmplZRatio * _elevWallH).Y, ToPx(0, effVFt).Y,
                        wPx, hPx, effZMm, tmplZMm, isSelected, isHovered, cw);
                }
                else
                {
                    double tmplAnchorU = sec.DetailAnchorNormU * _elevWallL;
                    double effAnchorNormU = ov?.DetailAnchorNormU ?? sec.DetailAnchorNormU;
                    double effAnchorU = effAnchorNormU * _elevWallL;
                    double effCropWFt = (ov?.DetailCropWidthFt.HasValue == true && ov.DetailCropWidthFt.Value > 0.3)
                        ? ov.DetailCropWidthFt.Value
                        : Math.Max(0.8, sec.CropWidthFt);
                    double halfW = 0.5 * effCropWFt;

                    double x0 = ToPx(Math.Max(-0.4, effAnchorU - halfW), effVFt).X;
                    double x1 = ToPx(Math.Min(_elevWallL + 0.4, effAnchorU + halfW), effVFt).X;
                    double yEff = ToPx(effAnchorU, effVFt).Y;

                    double tx0 = ToPx(Math.Max(-0.4, tmplAnchorU - 0.5 * Math.Max(0.8, sec.CropWidthFt)), tmplZRatio * _elevWallH).X;
                    double tx1 = ToPx(Math.Min(_elevWallL + 0.4, tmplAnchorU + 0.5 * Math.Max(0.8, sec.CropWidthFt)), tmplZRatio * _elevWallH).X;
                    double ty = ToPx(tmplAnchorU, tmplZRatio * _elevWallH).Y;

                    DrawLocalSectionMarker(sec, shortCode, x0, x1, yEff, tx0, tx1, ty,
                        effZMm, tmplZMm, effAnchorNormU, isSelected, isHovered, cw);
                }
            }
        }

        private void DrawCenteredEmptyState(double cw, double ch)
        {
            var card = new Border
            {
                Background = Hex(_darkBlueprint ? "#152238" : "#FFFFFF"),
                BorderBrush = Hex(_darkBlueprint ? "#334155" : "#CBD5E1"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 12, 18, 12),
                Child = new TextBlock
                {
                    Text = "Click vào 1 Assembly trong danh sách bên trái\nđể mở Live View mặt đứng và kéo thả vị trí Section A / B.",
                    FontSize = 11.5,
                    Foreground = Hex(_darkBlueprint ? "#CBD5E1" : "#475569"),
                    TextAlignment = TextAlignment.Center
                }
            };
            card.Measure(new Size(cw, ch));
            Canvas.SetLeft(card, (cw - card.DesiredSize.Width) * 0.5);
            Canvas.SetTop(card, (ch - card.DesiredSize.Height) * 0.5);
            DrawCanvas.Children.Add(card);
        }

        private void DrawEngineeringGrid(double cw, double ch)
        {
            double stepFt = 500.0 / 304.8; // 500 mm grid
            double stepPx = stepFt * _elevScale;
            if (stepPx < 14) { stepFt = 1000.0 / 304.8; stepPx = stepFt * _elevScale; }
            if (stepPx < 10) return;

            var minorBrush = Hex(_darkBlueprint ? "#132036" : "#E5ECF3");
            var majorBrush = Hex(_darkBlueprint ? "#1C2E4A" : "#D6E0EB");

            int iStart = (int)Math.Floor(-_elevOffX / stepPx) - 1;
            int iEnd = (int)Math.Ceiling((cw - _elevOffX) / stepPx) + 1;
            for (int i = iStart; i <= iEnd; i++)
            {
                double x = _elevOffX + i * stepPx;
                bool major = (i % 2 == 0);
                DrawCanvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = ch, Stroke = major ? majorBrush : minorBrush, StrokeThickness = major ? 0.9 : 0.6 });
            }

            double botY = _elevOffY + _elevWallH * _elevScale;
            int jStart = (int)Math.Floor((botY - ch) / stepPx) - 1;
            int jEnd = (int)Math.Ceiling(botY / stepPx) + 1;
            for (int j = jStart; j <= jEnd; j++)
            {
                double y = botY - j * stepPx;
                bool major = (j % 2 == 0);
                DrawCanvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = cw, Y2 = y, Stroke = major ? majorBrush : minorBrush, StrokeThickness = major ? 0.9 : 0.6 });
            }
        }

        private void DrawBevelZone(double x, double y, double w, double h, double bevelMm, bool isLeft)
        {
            if (w < 1.5 || h < 4) return;
            var fill = new Rectangle { Width = w, Height = h, Fill = Hex(_darkBlueprint ? "#38BDF8" : "#64748B", 36) };
            Canvas.SetLeft(fill, x); Canvas.SetTop(fill, y);
            DrawCanvas.Children.Add(fill);

            // Clipped diagonal chamfer hatch
            var hatchBrush = Hex(_darkBlueprint ? "#38BDF8" : "#64748B", 110);
            double pitch = 9.0;
            for (double d = -h; d < w + h; d += pitch)
            {
                double x1 = x + Math.Max(0, d);
                double y1 = y + Math.Max(0, -d);
                double x2 = x + Math.Min(w, d + h);
                double y2 = y + Math.Min(h, h - (d + h - w));
                if (x2 > x1 + 0.5 && y2 > y1 + 0.5)
                    DrawCanvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = hatchBrush, StrokeThickness = 0.7 });
            }

            double edgeX = isLeft ? x + w : x;
            DrawCanvas.Children.Add(new Line
            {
                X1 = edgeX, Y1 = y, X2 = edgeX, Y2 = y + h,
                Stroke = Hex(_darkBlueprint ? "#7DD3FC" : "#475569"),
                StrokeThickness = 1.2,
                StrokeDashArray = new DoubleCollection { 4, 2 }
            });

            if (bevelMm >= 30)
            {
                var lbl = new TextBlock
                {
                    Text = $"Vát {bevelMm:0}",
                    FontSize = 8.5, FontWeight = FontWeights.SemiBold,
                    Foreground = Hex(_darkBlueprint ? "#7DD3FC" : "#475569")
                };
                Canvas.SetLeft(lbl, isLeft ? x - 2 : x + w - 34);
                Canvas.SetTop(lbl, y + h + 3);
                DrawCanvas.Children.Add(lbl);
            }
        }

        private void DrawHatchedBand(double x, double y, double w, double h)
        {
            var bg = new Rectangle
            {
                Width = w, Height = h,
                Fill = Hex(_darkBlueprint ? "#334155" : "#CBD5E1", 85),
                Stroke = Hex(_darkBlueprint ? "#64748B" : "#64748B"),
                StrokeThickness = 0.9
            };
            Canvas.SetLeft(bg, x); Canvas.SetTop(bg, y);
            DrawCanvas.Children.Add(bg);

            // Crisp 45-degree recess hatch lines (exact Revit architectural convention)
            var hBrush = Hex(_darkBlueprint ? "#64748B" : "#64748B", 130);
            double pitch = 8.0;
            for (double sx = x; sx < x + w + h; sx += pitch)
            {
                double x1 = Math.Max(x, sx - h);
                double y1 = y + (sx - x1);
                double x2 = Math.Min(x + w, sx);
                double y2 = y + (sx - x2);
                if (x2 > x1 + 0.5)
                    DrawCanvas.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = hBrush, StrokeThickness = 0.65 });
            }
        }

        private void DrawTubeSymbol(PreviewAccessoryItem acc, Func<double, double, Point> toPx)
        {
            Point tl = toPx(acc.MinU, acc.MaxV);
            Point br = toPx(acc.MaxU, acc.MinV);
            double aw = Math.Max(4.5, Math.Min(11, br.X - tl.X));
            double ah = Math.Max(8, br.Y - tl.Y);
            double cx = 0.5 * (tl.X + br.X);

            var tubeColor = Hex(_darkBlueprint ? "#64748B" : "#64748B", _darkBlueprint ? (byte)190 : (byte)170);
            var tubeFill = Hex(_darkBlueprint ? "#475569" : "#94A3B8", 38);

            var r = new Rectangle
            {
                Width = aw, Height = ah,
                Fill = tubeFill, Stroke = tubeColor, StrokeThickness = 0.9,
                StrokeDashArray = new DoubleCollection { 3, 2 }
            };
            Canvas.SetLeft(r, cx - aw * 0.5);
            Canvas.SetTop(r, tl.Y);
            DrawCanvas.Children.Add(r);

            // Grout port dot at top of bottom GroutTube
            if (acc.Kind == PreviewAccessoryKind.GroutTube)
            {
                var port = new Ellipse { Width = 4.2, Height = 4.2, Fill = Hex(_darkBlueprint ? "#CBD5E1" : "#1E293B") };
                Canvas.SetLeft(port, cx - 2.1);
                Canvas.SetTop(port, tl.Y + 1.5);
                DrawCanvas.Children.Add(port);
            }
        }

        private void DrawCastInPlateSymbol(PreviewAccessoryItem acc, Func<double, double, Point> toPx)
        {
            Point tl = toPx(acc.MinU, acc.MaxV);
            Point br = toPx(acc.MaxU, acc.MinV);
            double aw = Math.Max(9, br.X - tl.X);
            double ah = Math.Max(9, br.Y - tl.Y);
            double cx = 0.5 * (tl.X + br.X);
            double cy = 0.5 * (tl.Y + br.Y);

            var plate = new Rectangle
            {
                Width = aw, Height = ah,
                Fill = Hex("#F59E0B", _darkBlueprint ? (byte)200 : (byte)155),
                Stroke = Hex(_darkBlueprint ? "#FDE68A" : "#B45309"),
                StrokeThickness = 1.2, RadiusX = 1, RadiusY = 1
            };
            Canvas.SetLeft(plate, cx - aw * 0.5);
            Canvas.SetTop(plate, cy - ah * 0.5);
            DrawCanvas.Children.Add(plate);

            // Center weld/anchor crosshair
            var crossBrush = Hex(_darkBlueprint ? "#FEF3C7" : "#78350F", 190);
            double cRad = Math.Min(aw, ah) * 0.28;
            DrawCanvas.Children.Add(new Line { X1 = cx - cRad, Y1 = cy, X2 = cx + cRad, Y2 = cy, Stroke = crossBrush, StrokeThickness = 0.8 });
            DrawCanvas.Children.Add(new Line { X1 = cx, Y1 = cy - cRad, X2 = cx, Y2 = cy + cRad, Stroke = crossBrush, StrokeThickness = 0.8 });
        }

        private void DrawLifterSymbol(PreviewAccessoryItem acc, Func<double, double, Point> toPx)
        {
            Point topPt = toPx(acc.CenterU, acc.MaxV);
            var col = Hex(_darkBlueprint ? "#38BDF8" : "#0369A1");
            // Lifting eye circle + vertical shaft + flared foot
            var eye = new Ellipse { Width = 6, Height = 6, Stroke = col, StrokeThickness = 1.2, Fill = Hex("#38BDF8", 60) };
            Canvas.SetLeft(eye, topPt.X - 3);
            Canvas.SetTop(eye, topPt.Y + 2);
            DrawCanvas.Children.Add(eye);

            DrawCanvas.Children.Add(new Line { X1 = topPt.X, Y1 = topPt.Y + 8, X2 = topPt.X, Y2 = topPt.Y + 14, Stroke = col, StrokeThickness = 1.2 });
            DrawCanvas.Children.Add(new Line { X1 = topPt.X - 3.5, Y1 = topPt.Y + 16, X2 = topPt.X, Y2 = topPt.Y + 13, Stroke = col, StrokeThickness = 1.1 });
            DrawCanvas.Children.Add(new Line { X1 = topPt.X + 3.5, Y1 = topPt.Y + 16, X2 = topPt.X, Y2 = topPt.Y + 13, Stroke = col, StrokeThickness = 1.1 });
        }

        private void DrawBracingSymbol(PreviewAccessoryItem acc, Func<double, double, Point> toPx)
        {
            Point cp = toPx(acc.CenterU, acc.CenterV);
            var col = Hex(_darkBlueprint ? "#C084FC" : "#7C3AED");
            var ring = new Ellipse { Width = 9, Height = 9, Fill = Hex("#7C3AED", 140), Stroke = col, StrokeThickness = 1.2 };
            Canvas.SetLeft(ring, cp.X - 4.5); Canvas.SetTop(ring, cp.Y - 4.5);
            DrawCanvas.Children.Add(ring);
            DrawCanvas.Children.Add(new Line { X1 = cp.X - 6, Y1 = cp.Y, X2 = cp.X + 6, Y2 = cp.Y, Stroke = col, StrokeThickness = 0.9 });
            DrawCanvas.Children.Add(new Line { X1 = cp.X, Y1 = cp.Y - 6, X2 = cp.X, Y2 = cp.Y + 6, Stroke = col, StrokeThickness = 0.9 });
        }

        private void DrawFerruleSymbol(PreviewAccessoryItem acc, Func<double, double, Point> toPx)
        {
            Point cp = toPx(acc.CenterU, acc.CenterV);
            var col = Hex(_darkBlueprint ? "#F87171" : "#DC2626");
            var dot = new Ellipse { Width = 5.4, Height = 5.4, Fill = col, Stroke = Hex(_darkBlueprint ? "#FEF2F2" : "#7F1D1D"), StrokeThickness = 0.6 };
            Canvas.SetLeft(dot, cp.X - 2.7); Canvas.SetTop(dot, cp.Y - 2.7);
            DrawCanvas.Children.Add(dot);
            DrawCanvas.Children.Add(new Line { X1 = cp.X - 4.2, Y1 = cp.Y, X2 = cp.X + 4.2, Y2 = cp.Y, Stroke = col, StrokeThickness = 0.7 });
            DrawCanvas.Children.Add(new Line { X1 = cp.X, Y1 = cp.Y - 4.2, X2 = cp.X, Y2 = cp.Y + 4.2, Stroke = col, StrokeThickness = 0.7 });
        }

        private void DrawCadOverallDimensions(double x0, double y0, double wPx, double hPx, double lengthMm, double heightMm)
        {
            var dimStroke = Hex(_darkBlueprint ? "#64748B" : "#475569");
            var dimText = Hex(_darkBlueprint ? "#E2E8F0" : "#0F172A");

            // Top Horizontal Overall Dim (L)
            double dimY = y0 - 16;
            DrawCanvas.Children.Add(new Line { X1 = x0, Y1 = y0 - 3, X2 = x0, Y2 = dimY - 4, Stroke = dimStroke, StrokeThickness = 0.8 });
            DrawCanvas.Children.Add(new Line { X1 = x0 + wPx, Y1 = y0 - 3, X2 = x0 + wPx, Y2 = dimY - 4, Stroke = dimStroke, StrokeThickness = 0.8 });
            DrawCanvas.Children.Add(new Line { X1 = x0 - 4, Y1 = dimY, X2 = x0 + wPx + 4, Y2 = dimY, Stroke = dimStroke, StrokeThickness = 1.0 });
            // 45° Architectural Ticks
            DrawCanvas.Children.Add(new Line { X1 = x0 - 3.5, Y1 = dimY + 3.5, X2 = x0 + 3.5, Y2 = dimY - 3.5, Stroke = dimText, StrokeThickness = 1.4 });
            DrawCanvas.Children.Add(new Line { X1 = x0 + wPx - 3.5, Y1 = dimY + 3.5, X2 = x0 + wPx + 3.5, Y2 = dimY - 3.5, Stroke = dimText, StrokeThickness = 1.4 });

            var lblL = new TextBlock
            {
                Text = $"{lengthMm:0}",
                FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = dimText,
                Background = Hex(_darkBlueprint ? "#0B1220" : "#F1F5F9", 210),
                Padding = new Thickness(4, 0, 4, 0)
            };
            lblL.Measure(new Size(200, 30));
            Canvas.SetLeft(lblL, x0 + (wPx - lblL.DesiredSize.Width) * 0.5);
            Canvas.SetTop(lblL, dimY - lblL.DesiredSize.Height - 1);
            DrawCanvas.Children.Add(lblL);

            // Left Vertical Overall Dim (H)
            double dimX = x0 - 18;
            DrawCanvas.Children.Add(new Line { X1 = x0 - 3, Y1 = y0, X2 = dimX - 4, Y2 = y0, Stroke = dimStroke, StrokeThickness = 0.8 });
            DrawCanvas.Children.Add(new Line { X1 = x0 - 3, Y1 = y0 + hPx, X2 = dimX - 4, Y2 = y0 + hPx, Stroke = dimStroke, StrokeThickness = 0.8 });
            DrawCanvas.Children.Add(new Line { X1 = dimX, Y1 = y0 - 4, X2 = dimX, Y2 = y0 + hPx + 4, Stroke = dimStroke, StrokeThickness = 1.0 });
            DrawCanvas.Children.Add(new Line { X1 = dimX - 3.5, Y1 = y0 + 3.5, X2 = dimX + 3.5, Y2 = y0 - 3.5, Stroke = dimText, StrokeThickness = 1.4 });
            DrawCanvas.Children.Add(new Line { X1 = dimX - 3.5, Y1 = y0 + hPx + 3.5, X2 = dimX + 3.5, Y2 = y0 + hPx - 3.5, Stroke = dimText, StrokeThickness = 1.4 });

            var lblH = new TextBlock
            {
                Text = $"{heightMm:0}",
                FontSize = 10.2, FontWeight = FontWeights.Bold, Foreground = dimText,
                RenderTransform = new RotateTransform(-90)
            };
            lblH.Measure(new Size(120, 30));
            Canvas.SetLeft(lblH, dimX - 16);
            Canvas.SetTop(lblH, y0 + (hPx + lblH.DesiredSize.Width) * 0.5);
            DrawCanvas.Children.Add(lblH);
        }

        private void DrawFullSectionMarker(
            TemplateViewportInfo sec, string code, double yTmpl, double yEff,
            double wPx, double hPx, double effZMm, double tmplZMm,
            bool isSelected, bool isHovered, double cw)
        {
            double xLeft = _elevOffX - 42;
            double xRight = _elevOffX + wPx + 24;
            bool modified = Math.Abs(effZMm - tmplZMm) >= 5;
            string col = _darkBlueprint ? (isSelected ? "#2DD4BF" : "#14B8A6") : (isSelected ? "#0F766E" : "#0D9488");

            // Ghost dashed line at original template cut height
            if (Math.Abs(yEff - yTmpl) > 2.5)
            {
                DrawCanvas.Children.Add(new Line
                {
                    X1 = xLeft + 10, Y1 = yTmpl, X2 = xRight, Y2 = yTmpl,
                    Stroke = Hex("#94A3B8", 160), StrokeThickness = 1.0,
                    StrokeDashArray = new DoubleCollection { 3, 3 }
                });
            }

            // Soft interactive glow when hovered or dragged
            if (isHovered || (_dragKind == DragKind.SectionFullZ && _dragTargetId == sec.ViewId))
            {
                DrawCanvas.Children.Add(new Line
                {
                    X1 = xLeft, Y1 = yEff, X2 = xRight, Y2 = yEff,
                    Stroke = Hex(col, 65), StrokeThickness = 9.0
                });
            }

            // Cut line (dash-dot CAD pattern)
            DrawCanvas.Children.Add(new Line
            {
                X1 = xLeft + 12, Y1 = yEff, X2 = xRight, Y2 = yEff,
                Stroke = Hex(col), StrokeThickness = isSelected ? 2.4 : 1.9,
                StrokeDashArray = new DoubleCollection { 10, 3, 2, 3 }
            });

            // Revit-authentic section head (pointing triangle + bubble) on Left & directional tail flag on Right
            DrawRevitSectionHead(xLeft, yEff, code, col);
            DrawRevitSectionTail(xRight, yEff, col);

            // Live Z-height witness tick from B.O.P on the right side when selected
            if (isSelected)
            {
                double botY = _elevOffY + hPx;
                double wx = xRight + 10;
                DrawCanvas.Children.Add(new Line { X1 = wx, Y1 = yEff, X2 = wx, Y2 = botY, Stroke = Hex(col, 150), StrokeThickness = 1.0, StrokeDashArray = new DoubleCollection { 2, 2 } });
                DrawCanvas.Children.Add(new Line { X1 = wx - 3, Y1 = botY, X2 = wx + 3, Y2 = botY, Stroke = Hex(col, 180), StrokeThickness = 1.2 });
            }

            string tagText = modified ? $"Z = {effZMm:0} mm" : $"Z = {effZMm:0}";
            DrawSectionTag(Math.Min(cw - 76, xRight + 10), yEff - 10, tagText, col, modified);

            _hitBoxes.Add(new HitBox
            {
                Kind = DragKind.SectionFullZ,
                TargetId = sec.ViewId,
                Bounds = new Rect(xLeft - 14, yEff - 13, (xRight - xLeft) + 32, 26)
            });
        }

        private void DrawLocalSectionMarker(
            TemplateViewportInfo sec, string code,
            double x0, double x1, double yEff,
            double tx0, double tx1, double ty,
            double effZMm, double tmplZMm, double effAnchorNormU,
            bool isSelected, bool isHovered, double cw)
        {
            string col = _darkBlueprint ? (isSelected ? "#FB923C" : "#F97316") : (isSelected ? "#C2410C" : "#EA580C");
            double boxW = Math.Max(30, x1 - x0);
            bool modified = Math.Abs(effZMm - tmplZMm) >= 5 || Math.Abs(effAnchorNormU - sec.DetailAnchorNormU) >= 0.02;

            // Ghost outline of original template position
            if (Math.Abs(yEff - ty) > 2.5 || Math.Abs(x0 - tx0) > 2.5)
            {
                var ghost = new Rectangle
                {
                    Width = Math.Max(18, tx1 - tx0), Height = 22,
                    Stroke = Hex("#94A3B8", 160), StrokeThickness = 1.0,
                    StrokeDashArray = new DoubleCollection { 3, 3 }, Fill = Hex("#94A3B8", 22), RadiusX = 3, RadiusY = 3
                };
                Canvas.SetLeft(ghost, tx0); Canvas.SetTop(ghost, ty - 11);
                DrawCanvas.Children.Add(ghost);
            }

            // Soft hover halo
            if (isHovered || (_dragKind == DragKind.SectionLocalZU && _dragTargetId == sec.ViewId))
            {
                var halo = new Rectangle
                {
                    Width = boxW + 8, Height = 34,
                    Fill = Hex(col, 42), RadiusX = 5, RadiusY = 5
                };
                Canvas.SetLeft(halo, x0 - 4); Canvas.SetTop(halo, yEff - 17);
                DrawCanvas.Children.Add(halo);
            }

            // Translucent detail capture frame + crisp corner brackets
            var cropRect = new Rectangle
            {
                Width = boxW, Height = 26,
                Fill = Hex(col, isSelected ? (byte)36 : (byte)22),
                Stroke = Hex(col, 190),
                StrokeThickness = isSelected ? 1.6 : 1.2,
                StrokeDashArray = new DoubleCollection { 4, 2 },
                RadiusX = 3, RadiusY = 3
            };
            Canvas.SetLeft(cropRect, x0); Canvas.SetTop(cropRect, yEff - 13);
            DrawCanvas.Children.Add(cropRect);

            // Cut line + Revit section head + tail flag
            DrawCanvas.Children.Add(new Line { X1 = x0 - 4, Y1 = yEff, X2 = x1 + 4, Y2 = yEff, Stroke = Hex(col), StrokeThickness = 2.2 });
            DrawRevitSectionHead(x0 - 11, yEff, code, col);
            DrawRevitSectionTail(x1 + 5, yEff, col);

            string sideLbl = effAnchorNormU < 0.25 ? "Trái" : effAnchorNormU > 0.75 ? "Phải" : "Giữa";
            double tagX = Math.Max(8, Math.Min(cw - 115, x0));
            double tagY = yEff - 31;
            if (tagY < 4) tagY = yEff + 16;
            DrawSectionTag(tagX, tagY, $"{code}: Z={effZMm:0} ({sideLbl})", col, modified);

            // Priority hit-box (index 0)
            _hitBoxes.Insert(0, new HitBox
            {
                Kind = DragKind.SectionLocalZU,
                TargetId = sec.ViewId,
                Bounds = new Rect(x0 - 24, yEff - 17, boxW + 38, 34)
            });
        }

        private void DrawRevitSectionHead(double cx, double cy, string code, string hex)
        {
            // Revit-style downward pointing triangle (top-down cut direction) behind circular bubble
            var tri = new Polygon
            {
                Fill = Hex(hex),
                Points = new PointCollection
                {
                    new Point(cx - 12, cy),
                    new Point(cx + 12, cy),
                    new Point(cx, cy + 14)
                }
            };
            DrawCanvas.Children.Add(tri);

            var circle = new Ellipse
            {
                Width = 17, Height = 17,
                Fill = Hex(_darkBlueprint ? "#0F172A" : "#FFFFFF"),
                Stroke = Hex(hex), StrokeThickness = 1.8
            };
            Canvas.SetLeft(circle, cx - 8.5);
            Canvas.SetTop(circle, cy - 8.5);
            DrawCanvas.Children.Add(circle);

            var tb = new TextBlock
            {
                Text = code, FontSize = 9.2, FontWeight = FontWeights.Bold,
                Foreground = Hex(hex), TextAlignment = TextAlignment.Center, Width = 17
            };
            Canvas.SetLeft(tb, cx - 8.5);
            Canvas.SetTop(tb, cy - 6.3);
            DrawCanvas.Children.Add(tb);
        }

        private void DrawRevitSectionTail(double x, double y, string hex)
        {
            var flag = new Polygon
            {
                Fill = Hex(hex),
                Points = new PointCollection
                {
                    new Point(x, y),
                    new Point(x + 6, y),
                    new Point(x + 6, y + 7)
                }
            };
            DrawCanvas.Children.Add(flag);
        }

        private void DrawSectionTag(double x, double y, string text, string hex, bool highlight)
        {
            var bd = new Border
            {
                Background = highlight ? Hex(hex, 238) : Hex(_darkBlueprint ? "#0F172A" : "#FFFFFF", 232),
                BorderBrush = Hex(hex),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1.5, 5, 1.5),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 9.2,
                    FontWeight = FontWeights.Bold,
                    Foreground = highlight ? Brushes.White : Hex(hex)
                }
            };
            Canvas.SetLeft(bd, Math.Max(4, x));
            Canvas.SetTop(bd, Math.Max(4, y));
            DrawCanvas.Children.Add(bd);
        }

        // =========================================================================
        // MODE 2: ENHANCED A3 SHEET BLUEPRINT (MINIATURE SCHEMATICS + DRAG IN TAB 1)
        // =========================================================================

        private void RedrawSheetA3Mode()
        {
            string extra = (IsInteractiveTab1 && _assemblyPreview != null)
                ? $"  •  Đang chỉnh A3 cho {_assemblyPreview.AssemblyName}"
                : string.Empty;
            LblHeader.Text = $"SHEET MẪU: {_snapshot.SheetNumber} — {_snapshot.SummaryText}{extra}";

            double cw = DrawCanvas.ActualWidth;
            double ch = DrawCanvas.ActualHeight;
            if (cw < 40 || ch < 40) return;

            _sheetMinX = _snapshot.SheetMinX;
            _sheetMaxX = _snapshot.SheetMaxX;
            _sheetMinY = _snapshot.SheetMinY;
            _sheetMaxY = _snapshot.SheetMaxY;
            double sW = Math.Max(0.5, _sheetMaxX - _sheetMinX);
            double sH = Math.Max(0.5, _sheetMaxY - _sheetMinY);

            double pad = 18.0;
            _sheetScale = Math.Min((cw - 2 * pad) / sW, (ch - 2 * pad) / sH);
            double paperW = sW * _sheetScale;
            double paperH = sH * _sheetScale;
            double offX = (cw - paperW) * 0.5;
            double offY = (ch - paperH) * 0.5;

            Point ToScreen(double x, double y) => new Point(
                offX + (x - _sheetMinX) * _sheetScale,
                offY + (_sheetMaxY - y) * _sheetScale);

            // Paper shadow & crisp A3 drafting sheet
            var shadow = new Rectangle
            {
                Width = paperW, Height = paperH,
                Fill = Hex(_darkBlueprint ? "#000000" : "#64748B", _darkBlueprint ? (byte)120 : (byte)65),
                RadiusX = 3, RadiusY = 3
            };
            Canvas.SetLeft(shadow, offX + 5); Canvas.SetTop(shadow, offY + 5);
            DrawCanvas.Children.Add(shadow);

            var paper = new Rectangle
            {
                Width = paperW, Height = paperH,
                Fill = Hex(_darkBlueprint ? "#132036" : "#FFFFFF"),
                Stroke = Hex(_darkBlueprint ? "#64748B" : "#1E293B"),
                StrokeThickness = 1.6
            };
            Canvas.SetLeft(paper, offX); Canvas.SetTop(paper, offY);
            DrawCanvas.Children.Add(paper);

            // Inner TitleBlock border + right-side HPCE TitleBlock schematic strip
            double m = 6.0;
            var tbBorder = new Rectangle
            {
                Width = Math.Max(8, paperW - 2 * m), Height = Math.Max(8, paperH - 2 * m),
                Stroke = Hex(_darkBlueprint ? "#334155" : "#CBD5E1"), StrokeThickness = 1.0
            };
            Canvas.SetLeft(tbBorder, offX + m); Canvas.SetTop(tbBorder, offY + m);
            DrawCanvas.Children.Add(tbBorder);

            double tbStripW = Math.Min(42, paperW * 0.14);
            var tbStrip = new Rectangle
            {
                Width = tbStripW, Height = Math.Max(8, paperH - 2 * m),
                Fill = Hex(_darkBlueprint ? "#1E293B" : "#F8FAFC"),
                Stroke = Hex(_darkBlueprint ? "#334155" : "#CBD5E1"), StrokeThickness = 0.9
            };
            Canvas.SetLeft(tbStrip, offX + paperW - m - tbStripW);
            Canvas.SetTop(tbStrip, offY + m);
            DrawCanvas.Children.Add(tbStrip);

            // 1. Draw Viewports
            foreach (TemplateViewportInfo vp in _snapshot.Viewports)
            {
                bool active = _showViews && (_selectedViewIds == null || _selectedViewIds.Contains(vp.ViewId));
                string accent = vp.Role == ViewRoleKind.PlanAsCast ? (_darkBlueprint ? "#38BDF8" : "#0284C7")
                    : vp.Role == ViewRoleKind.ReinforcementPlan ? (_darkBlueprint ? "#C084FC" : "#7C3AED")
                    : (_darkBlueprint ? "#2DD4BF" : "#0D9488");

                ViewportSheetOverride vpOv = null;
                if (IsInteractiveTab1) _activeOverride?.ViewportOverrides.TryGetValue(vp.ViewId, out vpOv);
                double dx = vpOv?.DeltaSheetXFt ?? 0.0;
                double dy = vpOv?.DeltaSheetYFt ?? 0.0;
                bool shifted = Math.Abs(dx) > 1e-4 || Math.Abs(dy) > 1e-4;
                bool hovered = IsInteractiveTab1 && _hoveredKind == DragKind.SheetViewport && _hoveredTargetId == vp.ViewId;

                Point op1 = ToScreen(vp.OutlineMinX, vp.OutlineMaxY);
                Point op2 = ToScreen(vp.OutlineMaxX, vp.OutlineMinY);
                double rw = Math.Max(36, Math.Abs(op2.X - op1.X));
                double rh = Math.Max(24, Math.Abs(op2.Y - op1.Y));
                double orx = Math.Min(op1.X, op2.X);
                double ory = Math.Min(op1.Y, op2.Y);

                if (shifted && active)
                {
                    var ghost = new Rectangle
                    {
                        Width = rw, Height = rh, Stroke = Hex("#94A3B8", 170), StrokeThickness = 1.0,
                        StrokeDashArray = new DoubleCollection { 3, 3 }, Fill = Hex("#94A3B8", 20), RadiusX = 3, RadiusY = 3
                    };
                    Canvas.SetLeft(ghost, orx); Canvas.SetTop(ghost, ory);
                    DrawCanvas.Children.Add(ghost);
                }

                Point p1 = ToScreen(vp.OutlineMinX + dx, vp.OutlineMaxY + dy);
                Point p2 = ToScreen(vp.OutlineMaxX + dx, vp.OutlineMinY + dy);
                double rx = Math.Min(p1.X, p2.X);
                double ry = Math.Min(p1.Y, p2.Y);

                string badge = string.Empty;
                if (active && _mode == ShopDrawingTabMode.SheetAndAutoDim && vp.Role == ViewRoleKind.PlanAsCast)
                    badge = "\n[+ AUTO DIM PRO]";
                else if (active && _mode == ShopDrawingTabMode.FullClone)
                    badge = "\n[+ CLONE 2D/DIM]";
                else if (active && shifted)
                    badge = $"\nΔ({dx * 304.8:+0;-0;0}, {dy * 304.8:+0;-0;0} mm)";

                DrawSheetBox(rx, ry, rw, rh, active ? accent : "#94A3B8",
                    active ? (byte)(hovered ? 68 : (shifted ? 50 : 28)) : (byte)12,
                    $"{vp.ViewName} (1:{vp.Scale}){badge}", active ? 1.0 : 0.45,
                    dashed: !active, isHovered: hovered, drawTableLines: false);

                if (IsInteractiveTab1 && active && _activeOverride != null)
                {
                    _hitBoxes.Insert(0, new HitBox
                    {
                        Kind = DragKind.SheetViewport,
                        TargetId = vp.ViewId,
                        Bounds = new Rect(rx, ry, rw, rh)
                    });
                }
            }

            // 2. Draw Schedules
            foreach (TemplateScheduleInfo sc in _snapshot.Schedules)
            {
                bool active = _showSchedules && (_selectedSchedIds == null || _selectedSchedIds.Contains(sc.ScheduleViewId));
                ScheduleSheetOverride scOv = null;
                if (IsInteractiveTab1) _activeOverride?.ScheduleOverrides.TryGetValue(sc.ScheduleViewId, out scOv);
                double dx = scOv?.DeltaSheetXFt ?? 0.0;
                double dy = scOv?.DeltaSheetYFt ?? 0.0;
                bool shifted = Math.Abs(dx) > 1e-4 || Math.Abs(dy) > 1e-4;
                bool hovered = IsInteractiveTab1 && _hoveredKind == DragKind.SheetSchedule && _hoveredTargetId == sc.ScheduleViewId;

                Point origPt = ToScreen(sc.PointX, sc.PointY);
                double rw = Math.Max(56, sc.ApproxWidthFt * _sheetScale);
                double rh = Math.Max(28, sc.ApproxHeightFt * _sheetScale);

                if (shifted && active)
                {
                    var ghost = new Rectangle
                    {
                        Width = rw, Height = rh, Stroke = Hex("#94A3B8", 170), StrokeThickness = 1.0,
                        StrokeDashArray = new DoubleCollection { 3, 3 }, Fill = Hex("#94A3B8", 20), RadiusX = 3, RadiusY = 3
                    };
                    Canvas.SetLeft(ghost, origPt.X); Canvas.SetTop(ghost, origPt.Y);
                    DrawCanvas.Children.Add(ghost);
                }

                Point pTopLeft = ToScreen(sc.PointX + dx, sc.PointY + dy);
                string deltaTxt = (active && shifted) ? $"\nΔ({dx * 304.8:+0;-0;0}, {dy * 304.8:+0;-0;0})" : string.Empty;

                DrawSheetBox(pTopLeft.X, pTopLeft.Y, rw, rh,
                    active ? (_darkBlueprint ? "#FBBF24" : "#D97706") : "#94A3B8",
                    active ? (byte)(hovered ? 72 : (shifted ? 54 : 34)) : (byte)12,
                    $"SCHEDULE\n{sc.ScheduleName}{deltaTxt}", active ? 1.0 : 0.45,
                    dashed: !active, isHovered: hovered, drawTableLines: true);

                if (IsInteractiveTab1 && active && _activeOverride != null)
                {
                    _hitBoxes.Insert(0, new HitBox
                    {
                        Kind = DragKind.SheetSchedule,
                        TargetId = sc.ScheduleViewId,
                        Bounds = new Rect(pTopLeft.X, pTopLeft.Y, rw, rh)
                    });
                }
            }

            // 3. Draw Legends
            foreach (TemplateLegendInfo lg in _snapshot.Legends)
            {
                bool active = _showLegends && (_selectedLegendIds == null || _selectedLegendIds.Contains(lg.LegendViewId));
                Point p1 = ToScreen(lg.OutlineMinX, lg.OutlineMaxY);
                Point p2 = ToScreen(lg.OutlineMaxX, lg.OutlineMinY);
                double rw = Math.Max(42, Math.Abs(p2.X - p1.X));
                double rh = Math.Max(22, Math.Abs(p2.Y - p1.Y));
                double rx = Math.Min(p1.X, p2.X);
                double ry = Math.Min(p1.Y, p2.Y);

                DrawSheetBox(rx, ry, rw, rh,
                    active ? "#10B981" : "#94A3B8",
                    active ? (byte)32 : (byte)12,
                    $"LEGEND\n{lg.LegendName}", active ? 1.0 : 0.45,
                    dashed: !active, isHovered: false, drawTableLines: false);
            }
        }

        private void DrawSheetBox(
            double x, double y, double w, double h, string hex, byte fillAlpha,
            string label, double opacity, bool dashed, bool isHovered, bool drawTableLines)
        {
            var rect = new Rectangle
            {
                Width = w, Height = h,
                Fill = Hex(hex, fillAlpha), Stroke = Hex(hex),
                StrokeThickness = isHovered ? 2.4 : (dashed ? 1.0 : 1.5),
                RadiusX = 3.5, RadiusY = 3.5, Opacity = opacity
            };
            if (dashed) rect.StrokeDashArray = new DoubleCollection { 4, 2 };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            DrawCanvas.Children.Add(rect);

            // Subtle miniature table rows inside Schedule boxes or title line inside Viewport boxes
            if (drawTableLines && h > 24 && !dashed)
            {
                var lineBrush = Hex(hex, 70);
                DrawCanvas.Children.Add(new Line { X1 = x + 3, Y1 = y + 9, X2 = x + w - 3, Y2 = y + 9, Stroke = lineBrush, StrokeThickness = 0.8 });
                if (h > 34)
                    DrawCanvas.Children.Add(new Line { X1 = x + 3, Y1 = y + h - 8, X2 = x + w - 3, Y2 = y + h - 8, Stroke = lineBrush, StrokeThickness = 0.6 });
            }
            else if (!drawTableLines && h > 28 && !dashed)
            {
                // Tiny View Title underline bar at bottom of Viewport box
                var titleLine = new Line { X1 = x + 8, Y1 = y + h - 5, X2 = x + Math.Min(w - 8, 52), Y2 = y + h - 5, Stroke = Hex(hex, 120), StrokeThickness = 1.2 };
                DrawCanvas.Children.Add(titleLine);
            }

            var tb = new TextBlock
            {
                Text = label, FontSize = 8.9, FontWeight = FontWeights.SemiBold,
                Foreground = Hex(hex), TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Width = Math.Max(24, w - 6), Opacity = opacity
            };
            Canvas.SetLeft(tb, x + 3);
            Canvas.SetTop(tb, y + Math.Max(2, (h - 24) * 0.42));
            DrawCanvas.Children.Add(tb);
        }

        // =========================================================================
        // MOUSE DRAG, HOVER, ZOOM & PAN (TAB 1 INTERACTIVE STUDIO)
        // =========================================================================

        private void DrawCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsInteractiveTab1) return;

            if (e.ClickCount == 2 && _viewMode == PreviewCanvasViewMode.ElevationSection)
            {
                ResetZoomPan();
                return;
            }

            if (_activeOverride == null) return;
            Point pos = e.GetPosition(DrawCanvas);

            foreach (HitBox hb in _hitBoxes)
            {
                if (!hb.Bounds.Contains(pos)) continue;

                _dragKind = hb.Kind;
                _dragTargetId = hb.TargetId;
                _dragStartPx = pos;

                if (_dragKind == DragKind.SectionFullZ || _dragKind == DragKind.SectionLocalZU)
                {
                    SelectSectionInCombo(_dragTargetId);
                    if (_dragKind == DragKind.SectionLocalZU && _elevScale > 1e-4)
                    {
                        var sec = GetSelectedSectionTemplate();
                        SectionPlacementOverride ov = null;
                        _activeOverride.SectionOverrides.TryGetValue(_dragTargetId, out ov);
                        double curU = (ov?.DetailAnchorNormU ?? sec?.DetailAnchorNormU ?? 0.5) * _elevWallL;
                        double clickU = (pos.X - _elevOffX) / _elevScale;
                        _dragAnchorOffsetU = clickU - curU;
                    }
                }
                else if (_dragKind == DragKind.SheetViewport)
                {
                    if (_activeOverride.ViewportOverrides.TryGetValue(_dragTargetId, out var vo))
                    { _dragOrigDx = vo.DeltaSheetXFt; _dragOrigDy = vo.DeltaSheetYFt; }
                    else { _dragOrigDx = 0; _dragOrigDy = 0; }
                }
                else if (_dragKind == DragKind.SheetSchedule)
                {
                    if (_activeOverride.ScheduleOverrides.TryGetValue(_dragTargetId, out var so))
                    { _dragOrigDx = so.DeltaSheetXFt; _dragOrigDy = so.DeltaSheetYFt; }
                    else { _dragOrigDx = 0; _dragOrigDy = 0; }
                }

                DrawCanvas.CaptureMouse();
                Redraw();
                e.Handled = true;
                return;
            }
        }

        private void DrawCanvas_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsInteractiveTab1 || _viewMode != PreviewCanvasViewMode.ElevationSection) return;
            _dragKind = DragKind.PanView;
            _dragStartPx = e.GetPosition(DrawCanvas);
            _panStartX = _panOffsetX;
            _panStartY = _panOffsetY;
            DrawCanvas.Cursor = Cursors.Hand;
            DrawCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void DrawCanvas_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragKind == DragKind.PanView)
            {
                EndDrag();
                DrawCanvas.Cursor = Cursors.Arrow;
            }
        }

        private void DrawCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!IsInteractiveTab1 || _viewMode != PreviewCanvasViewMode.ElevationSection || _assemblyPreview == null)
                return;

            double factor = e.Delta > 0 ? 1.15 : 0.87;
            _zoomFactor = Math.Max(0.55, Math.Min(4.0, _zoomFactor * factor));
            UpdateToolbarVisibility();
            Redraw();
            e.Handled = true;
        }

        private void DrawCanvas_MouseMove(object sender, MouseEventArgs e)
        {
            if (!IsInteractiveTab1)
            {
                DrawCanvas.Cursor = Cursors.Arrow;
                return;
            }

            Point pos = e.GetPosition(DrawCanvas);

            if (_dragKind == DragKind.PanView)
            {
                _panOffsetX = _panStartX + (pos.X - _dragStartPx.X);
                _panOffsetY = _panStartY + (pos.Y - _dragStartPx.Y);
                Redraw();
                return;
            }

            if (_dragKind == DragKind.None)
            {
                HitBox hover = _hitBoxes.FirstOrDefault(h => h.Bounds.Contains(pos));
                long newHovId = hover?.TargetId ?? -1;
                DragKind newHovKind = hover?.Kind ?? DragKind.None;

                if (hover == null) DrawCanvas.Cursor = Cursors.Arrow;
                else if (hover.Kind == DragKind.SectionFullZ) DrawCanvas.Cursor = Cursors.SizeNS;
                else DrawCanvas.Cursor = Cursors.SizeAll;

                if (newHovId != _hoveredTargetId || newHovKind != _hoveredKind)
                {
                    _hoveredTargetId = newHovId;
                    _hoveredKind = newHovKind;
                    Redraw();
                }
                return;
            }

            if (_activeOverride == null) return;

            if ((_dragKind == DragKind.SectionFullZ || _dragKind == DragKind.SectionLocalZU) && _elevScale > 1e-4)
            {
                double vFt = _elevWallH - (pos.Y - _elevOffY) / _elevScale;
                double vMmSnap = Math.Round((vFt * 304.8) / 10.0) * 10.0;
                double zRatio = Math.Max(0.05, Math.Min(0.95, (vMmSnap / 304.8) / _elevWallH));

                var secOv = GetOrCreateSectionOverride(_dragTargetId);
                if (secOv != null)
                {
                    secOv.CutPlaneNormAlongViewDir = ShopDrawingMath.CutNormFromBottomHeightRatio(zRatio);

                    if (_dragKind == DragKind.SectionLocalZU)
                    {
                        double uFt = (pos.X - _elevOffX) / _elevScale - _dragAnchorOffsetU;
                        double uNorm = Math.Max(0.0, Math.Min(1.0, uFt / _elevWallL));
                        if (uNorm < 0.07) uNorm = 0.04;
                        else if (uNorm > 0.93) uNorm = 0.96;
                        else if (Math.Abs(uNorm - 0.50) < 0.025) uNorm = 0.50;
                        secOv.DetailAnchorNormU = uNorm;
                    }
                }

                UpdateToolbarVisibility();
                SyncControlBarValues();
                Redraw();
                OverrideChanged?.Invoke();
            }
            else if (_dragKind == DragKind.SheetViewport && _sheetScale > 1e-4)
            {
                double dxFt = _dragOrigDx + (pos.X - _dragStartPx.X) / _sheetScale;
                double dyFt = _dragOrigDy - (pos.Y - _dragStartPx.Y) / _sheetScale;
                _activeOverride.ViewportOverrides[_dragTargetId] = new ViewportSheetOverride
                {
                    TemplateViewId = _dragTargetId,
                    DeltaSheetXFt = dxFt,
                    DeltaSheetYFt = dyFt
                };
                UpdateToolbarVisibility();
                Redraw();
                OverrideChanged?.Invoke();
            }
            else if (_dragKind == DragKind.SheetSchedule && _sheetScale > 1e-4)
            {
                double dxFt = _dragOrigDx + (pos.X - _dragStartPx.X) / _sheetScale;
                double dyFt = _dragOrigDy - (pos.Y - _dragStartPx.Y) / _sheetScale;
                _activeOverride.ScheduleOverrides[_dragTargetId] = new ScheduleSheetOverride
                {
                    TemplateScheduleViewId = _dragTargetId,
                    DeltaSheetXFt = dxFt,
                    DeltaSheetYFt = dyFt
                };
                UpdateToolbarVisibility();
                Redraw();
                OverrideChanged?.Invoke();
            }
        }

        private void DrawCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => EndDrag();

        private void DrawCanvas_MouseLeave(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed && e.RightButton != MouseButtonState.Pressed)
            {
                EndDrag();
                if (_hoveredTargetId != -1)
                {
                    _hoveredTargetId = -1;
                    _hoveredKind = DragKind.None;
                    Redraw();
                }
            }
        }

        private void EndDrag()
        {
            if (_dragKind != DragKind.None)
            {
                _dragKind = DragKind.None;
                _dragTargetId = -1;
                if (DrawCanvas.IsMouseCaptured) DrawCanvas.ReleaseMouseCapture();
                Redraw();
            }
        }

        private void ResetZoomPan()
        {
            _zoomFactor = 1.0;
            _panOffsetX = 0.0;
            _panOffsetY = 0.0;
            UpdateToolbarVisibility();
            Redraw();
        }

        // =========================================================================
        // TOOLBAR & NUMERIC CONTROL HANDLERS
        // =========================================================================

        private void SelectSectionInCombo(long viewId)
        {
            if (_selectedSectionViewId == viewId) return;
            _selectedSectionViewId = viewId;
            _suppressControlEvents = true;
            try
            {
                if (CboEditSection.ItemsSource is IEnumerable<SectionComboItem> items)
                {
                    var match = items.FirstOrDefault(x => x.ViewId == viewId);
                    if (match != null) CboEditSection.SelectedItem = match;
                }
            }
            finally
            {
                _suppressControlEvents = false;
            }
            SyncControlBarValues();
        }

        private void BtnModeElevation_Click(object sender, RoutedEventArgs e)
        {
            _viewMode = PreviewCanvasViewMode.ElevationSection;
            UpdateToolbarVisibility();
            SyncControlBarValues();
            Redraw();
        }

        private void BtnModeSheet_Click(object sender, RoutedEventArgs e)
        {
            _viewMode = PreviewCanvasViewMode.SheetA3;
            UpdateToolbarVisibility();
            Redraw();
        }

        private void BtnToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            _darkBlueprint = !_darkBlueprint;
            UpdateToolbarVisibility();
            Redraw();
        }

        private void BtnFitView_Click(object sender, RoutedEventArgs e) => ResetZoomPan();
        private void BtnApplyAll_Click(object sender, RoutedEventArgs e) => ApplyOverrideToAllRequested?.Invoke();
        private void BtnResetOverride_Click(object sender, RoutedEventArgs e) => ResetOverrideRequested?.Invoke();

        private void CboEditSection_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressControlEvents) return;
            if (CboEditSection.SelectedItem is SectionComboItem item)
            {
                _selectedSectionViewId = item.ViewId;
                SyncControlBarValues();
                Redraw();
            }
        }

        private void TxtSectionNumeric_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ApplyNumericSectionInputs();
                e.Handled = true;
            }
        }

        private void TxtSectionNumeric_LostFocus(object sender, RoutedEventArgs e) => ApplyNumericSectionInputs();

        private void ApplyNumericSectionInputs()
        {
            if (_suppressControlEvents || !IsInteractiveTab1 || _activeOverride == null || _assemblyPreview == null) return;
            var secVp = GetSelectedSectionTemplate();
            if (secVp == null) return;

            bool changed = false;
            if (double.TryParse(TxtSectionZ.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double zMm) && _assemblyPreview.HeightMm > 10)
            {
                double zRatio = Math.Max(0.05, Math.Min(0.95, zMm / _assemblyPreview.HeightMm));
                var ov = GetOrCreateSectionOverride(secVp.ViewId);
                ov.CutPlaneNormAlongViewDir = ShopDrawingMath.CutNormFromBottomHeightRatio(zRatio);
                changed = true;
            }

            if (secVp.IsLocalDetailCrop &&
                double.TryParse(TxtSectionW.Text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double wMm) && wMm >= 150)
            {
                var ov = GetOrCreateSectionOverride(secVp.ViewId);
                ov.DetailCropWidthFt = wMm / 304.8;
                changed = true;
            }

            if (changed)
            {
                UpdateToolbarVisibility();
                SyncControlBarValues();
                Redraw();
                OverrideChanged?.Invoke();
            }
        }

        private void SnapSelectedLocalSectionU(double uNorm)
        {
            if (!IsInteractiveTab1 || _activeOverride == null) return;
            var secVp = GetSelectedSectionTemplate();
            if (secVp == null || !secVp.IsLocalDetailCrop) return;
            var ov = GetOrCreateSectionOverride(secVp.ViewId);
            ov.DetailAnchorNormU = uNorm;
            UpdateToolbarVisibility();
            SyncControlBarValues();
            Redraw();
            OverrideChanged?.Invoke();
        }

        private void BtnSnapLeft_Click(object sender, RoutedEventArgs e) => SnapSelectedLocalSectionU(0.04);
        private void BtnSnapCenter_Click(object sender, RoutedEventArgs e) => SnapSelectedLocalSectionU(0.50);
        private void BtnSnapRight_Click(object sender, RoutedEventArgs e) => SnapSelectedLocalSectionU(0.96);
    }
}
