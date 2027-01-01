using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HT.PrecastModel.Core.CopyComponents;

namespace HT.PrecastModel.UI.CopyComponents
{
    /// <summary>
    /// Interactive Dual CAD Studio 2D Elevation Preview (Source &lt;-&gt; Target Preview).
    /// Runs 100% on pure-C# CopyPreviewPanelData and CopyCoordinateMath.BuildPlannedPlacements
    /// with ZERO Revit API calls on the UI thread.
    /// </summary>
    public partial class CopyComponentsPreviewCanvas : UserControl
    {
        private CopyPreviewPanelData _sourcePanel;
        private CopyPreviewPanelData _targetPanel;
        private HashSet<long> _selectedCompIds = new HashSet<long>();
        private CoordinateMappingMode _mode = CoordinateMappingMode.NineZone;
        private TargetFaceFilter _faceFilter = TargetFaceFilter.All;
        private bool _enableAutoReArray = true;
        private bool _targetFlip180;
        private bool _targetMirrorLR;
        private bool _darkTheme;
        private bool _suppressToggleEvents;

        private double _zoom = 1.0;
        private Point _panOffset = new Point(0, 0);
        private bool _isPanning;
        private Point _panStart;

        public event Action<long, bool, bool> PreviewTargetOverrideChanged;
        public event Action<bool> ThemeChanged;

        public CopyComponentsPreviewCanvas()
        {
            InitializeComponent();

            cad_canvas.SizeChanged += (_, __) => Render();
            canvas_host.MouseWheel += OnCanvasMouseWheel;
            canvas_host.MouseLeftButtonDown += OnCanvasMouseDown;
            canvas_host.MouseMove += OnCanvasMouseMove;
            canvas_host.MouseLeftButtonUp += OnCanvasMouseUp;
            canvas_host.MouseLeave += (_, __) => { _isPanning = false; canvas_host.ReleaseMouseCapture(); };

            tgl_preview_flip.Checked += OnFlipOrMirrorToggled;
            tgl_preview_flip.Unchecked += OnFlipOrMirrorToggled;
            tgl_preview_mirror.Checked += OnFlipOrMirrorToggled;
            tgl_preview_mirror.Unchecked += OnFlipOrMirrorToggled;

            btn_theme.Click += (_, __) =>
            {
                SetTheme(!_darkTheme);
                ThemeChanged?.Invoke(_darkTheme);
            };

            btn_fit.Click += (_, __) =>
            {
                _zoom = 1.0;
                _panOffset = new Point(0, 0);
                Render();
            };

            UpdateToggleChipStyles();
        }

        public bool IsDarkTheme => _darkTheme;

        public void SetTheme(bool darkBlueprint)
        {
            _darkTheme = darkBlueprint;
            btn_theme.Content = _darkTheme ? "CAD Sáng" : "Blueprint";
            canvas_host.Background = BrushFromHex(_darkTheme ? "#0B1324" : "#F8FAFC");
            bd_legend.Background = BrushFromHex(_darkTheme ? "#0F172A" : "#F1F5F9");
            bd_legend.BorderBrush = BrushFromHex(_darkTheme ? "#1E293B" : "#E2E8F0");

            Brush legText = BrushFromHex(_darkTheme ? "#CBD5E1" : "#334155");
            Brush legMuted = BrushFromHex(_darkTheme ? "#94A3B8" : "#64748B");
            lbl_leg_1.Foreground = legText;
            lbl_leg_2.Foreground = legText;
            lbl_leg_3.Foreground = legText;
            lbl_leg_4.Foreground = legText;
            lbl_leg_5.Foreground = legText;
            lbl_leg_6.Foreground = legMuted;
            txt_rearray_badge.Foreground = BrushFromHex(_darkTheme ? "#34D399" : "#047857");

            Render();
        }

        public void SetLoading(bool loading, string message = "Đang trích xuất hình học tấm Đích...")
        {
            txt_loading.Text = message;
            bd_loading.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        }

        public void UpdateState(
            CopyPreviewPanelData sourcePanel,
            CopyPreviewPanelData targetPanel,
            IEnumerable<long> selectedComponentIds,
            CoordinateMappingMode mode,
            TargetFaceFilter faceFilter,
            bool enableAutoReArray,
            bool targetFlip180,
            bool targetMirrorLeftRight)
        {
            _sourcePanel = sourcePanel;
            _targetPanel = targetPanel;
            _selectedCompIds = selectedComponentIds != null
                ? new HashSet<long>(selectedComponentIds)
                : new HashSet<long>();
            _mode = mode;
            _faceFilter = faceFilter;
            _enableAutoReArray = enableAutoReArray;
            _targetFlip180 = targetFlip180;
            _targetMirrorLR = targetMirrorLeftRight;

            _suppressToggleEvents = true;
            try
            {
                bool hasTarget = _targetPanel != null;
                tgl_preview_flip.IsEnabled = hasTarget;
                tgl_preview_mirror.IsEnabled = hasTarget;
                tgl_preview_flip.IsChecked = hasTarget && _targetFlip180;
                tgl_preview_mirror.IsChecked = hasTarget && _targetMirrorLR;
            }
            finally
            {
                _suppressToggleEvents = false;
            }

            UpdateToggleChipStyles();
            Render();
        }

        private void OnFlipOrMirrorToggled(object sender, RoutedEventArgs e)
        {
            if (_suppressToggleEvents || _targetPanel == null) return;
            _targetFlip180 = tgl_preview_flip.IsChecked == true;
            _targetMirrorLR = tgl_preview_mirror.IsChecked == true;
            UpdateToggleChipStyles();
            Render();
            PreviewTargetOverrideChanged?.Invoke(_targetPanel.ItemId, _targetFlip180, _targetMirrorLR);
        }

        private void UpdateToggleChipStyles()
        {
            if (tgl_preview_flip.IsChecked == true)
            {
                tgl_preview_flip.Background = BrushFromHex("#D97706");
                tgl_preview_flip.Foreground = Brushes.White;
                tgl_preview_flip.BorderBrush = BrushFromHex("#F59E0B");
            }
            else
            {
                tgl_preview_flip.Background = BrushFromHex("#1E293B");
                tgl_preview_flip.Foreground = BrushFromHex("#CBD5E1");
                tgl_preview_flip.BorderBrush = BrushFromHex("#334155");
            }

            if (tgl_preview_mirror.IsChecked == true)
            {
                tgl_preview_mirror.Background = BrushFromHex("#7C3AED");
                tgl_preview_mirror.Foreground = Brushes.White;
                tgl_preview_mirror.BorderBrush = BrushFromHex("#A78BFA");
            }
            else
            {
                tgl_preview_mirror.Background = BrushFromHex("#1E293B");
                tgl_preview_mirror.Foreground = BrushFromHex("#CBD5E1");
                tgl_preview_mirror.BorderBrush = BrushFromHex("#334155");
            }
        }

        private void OnCanvasMouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
            double newZoom = Math.Max(0.55, Math.Min(4.5, _zoom * factor));
            _zoom = newZoom;
            Render();
        }

        private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                _isPanning = true;
                _panStart = e.GetPosition(canvas_host);
                canvas_host.CaptureMouse();
            }
        }

        private void OnCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isPanning) return;
            Point cur = e.GetPosition(canvas_host);
            _panOffset = new Point(_panOffset.X + (cur.X - _panStart.X), _panOffset.Y + (cur.Y - _panStart.Y));
            _panStart = cur;
            Render();
        }

        private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_isPanning)
            {
                _isPanning = false;
                canvas_host.ReleaseMouseCapture();
            }
        }

        public void Render()
        {
            cad_canvas.Children.Clear();
            double cw = cad_canvas.ActualWidth;
            double ch = cad_canvas.ActualHeight;
            if (cw < 40 || ch < 40) return;

            DrawGridBackground(cw, ch);

            if (_sourcePanel?.Frame == null)
            {
                txt_header_title.Text = "NGUỒN ↔ ĐÍCH PREVIEW";
                txt_stats_pill.Text = "Chọn một Assembly / Tường nguồn để hiển thị Live Preview 2D";
                txt_rearray_badge.Text = string.Empty;
                DrawCenteredHint(cw, ch, "Chưa có dữ liệu hình học của tấm Nguồn.");
                return;
            }

            // Compute planned placements on UI thread using pure-C# shared math engine
            PlannedPlacementResult plan = null;
            if (_targetPanel?.Frame != null)
            {
                plan = CopyCoordinateMath.BuildPlannedPlacements(
                    _sourcePanel.Frame,
                    _targetPanel.Frame,
                    _sourcePanel.Components,
                    _targetPanel.Components,
                    _mode,
                    _faceFilter,
                    _enableAutoReArray,
                    _targetFlip180,
                    _targetMirrorLR,
                    _selectedCompIds);
            }

            UpdateHeaderAndStats(plan);

            // Split layout: Left = Source (44%), Center = Transfer Bridge (12%), Right = Target (44%)
            double padX = 18;
            double topMargin = 26;
            double bottomMargin = 28;
            double bridgeW = Math.Max(78, Math.Min(116, cw * 0.12));
            double halfW = Math.Max(120, (cw - padX * 2 - bridgeW) * 0.5);
            double availH = Math.Max(60, ch - topMargin - bottomMargin);

            // Shared physical scale (px/ft) across Source & Target so size differences are visually authentic
            double maxSpanU = Math.Max(1.0, Math.Max(
                _sourcePanel.Frame.SpanU,
                _targetPanel?.Frame != null ? _targetPanel.Frame.SpanU : _sourcePanel.Frame.SpanU));
            double maxSpanW = Math.Max(1.0, Math.Max(
                _sourcePanel.Frame.SpanW,
                _targetPanel?.Frame != null ? _targetPanel.Frame.SpanW : _sourcePanel.Frame.SpanW));

            double scaleU = (halfW - 44) / maxSpanU;
            double scaleW = (availH - 18) / maxSpanW;
            double pxPerFt = Math.Max(4.0, Math.Min(scaleU, scaleW)) * _zoom;

            var leftZone = new Rect(padX + _panOffset.X, topMargin + _panOffset.Y, halfW, availH);
            var rightZone = new Rect(padX + halfW + bridgeW + _panOffset.X, topMargin + _panOffset.Y, halfW, availH);
            double bridgeCenterX = padX + halfW + bridgeW * 0.5 + _panOffset.X;
            double bridgeCenterY = topMargin + availH * 0.5 + _panOffset.Y;

            // 1) Draw Source Panel
            DrawSourceElevation(leftZone, pxPerFt);

            // 2) Draw Center Transfer Arrow & Active Mode Pills
            DrawTransferBridge(bridgeCenterX, bridgeCenterY);

            // 3) Draw Target Panel (or placeholder)
            if (_targetPanel?.Frame != null)
            {
                DrawTargetElevation(rightZone, pxPerFt, plan);
            }
            else
            {
                DrawTargetPlaceholder(rightZone);
            }
        }

        private void UpdateHeaderAndStats(PlannedPlacementResult plan)
        {
            string srcTitle = _sourcePanel.Name + (_sourcePanel.IsCurved ? $" (Cong R={_sourcePanel.ArcRadiusMm})" : string.Empty);
            if (_targetPanel == null)
            {
                txt_header_title.Text = $"NGUỒN: {srcTitle}";
                int selCount = _sourcePanel.Components.Count(c => _selectedCompIds.Count == 0 || _selectedCompIds.Contains(c.ElementId));
                txt_stats_pill.Text = $"Đang chọn {selCount} phụ kiện • Click vào một tấm Đích bên dưới để xem trước";
                txt_rearray_badge.Text = string.Empty;
                return;
            }

            string dstTitle = _targetPanel.Name + (_targetPanel.IsCurved ? $" (Cong R={_targetPanel.ArcRadiusMm})" : string.Empty);
            txt_header_title.Text = $"{srcTitle}  →  {dstTitle}";

            int plannedCnt = plan?.Items.Count ?? 0;
            int dupCnt = plan?.DuplicateWarningCount ?? 0;
            int filteredCnt = plan?.FilteredOutByFaceCount ?? 0;
            int existingCnt = _targetPanel.Components?.Count ?? 0;

            var parts = new List<string> { $"Dự kiến đặt: {plannedCnt}", $"Có sẵn: {existingCnt}" };
            if (dupCnt > 0) parts.Add($"⚠ Trùng <25mm: {dupCnt}");
            if (filteredCnt > 0) parts.Add($"Lọc mặt ẩn: {filteredCnt}");
            txt_stats_pill.Text = string.Join("  •  ", parts);

            if (plan != null && plan.ReArrayDeltas.Count > 0)
            {
                string summary = string.Join(" | ", plan.ReArrayDeltas.Take(2).Select(d =>
                    $"Re-Array {ShortLabel(d.Label)}: {d.SourceCount}→{d.TargetCount} (@{d.SpacingMm}mm)"));
                txt_rearray_badge.Text = summary;
            }
            else
            {
                txt_rearray_badge.Text = string.Empty;
            }
        }

        private void DrawGridBackground(double cw, double ch)
        {
            Brush minorBrush = BrushFromHex(_darkTheme ? "#142038" : "#EEF2F7");
            Brush majorBrush = BrushFromHex(_darkTheme ? "#1C2E4F" : "#E2E8F0");
            double step = 20.0;

            for (double x = 0; x < cw; x += step)
            {
                bool isMajor = ((int)Math.Round(x / step) % 5) == 0;
                cad_canvas.Children.Add(new Line
                {
                    X1 = x, Y1 = 0, X2 = x, Y2 = ch,
                    Stroke = isMajor ? majorBrush : minorBrush,
                    StrokeThickness = isMajor ? 0.8 : 0.5
                });
            }
            for (double y = 0; y < ch; y += step)
            {
                bool isMajor = ((int)Math.Round(y / step) % 5) == 0;
                cad_canvas.Children.Add(new Line
                {
                    X1 = 0, Y1 = y, X2 = cw, Y2 = y,
                    Stroke = isMajor ? majorBrush : minorBrush,
                    StrokeThickness = isMajor ? 0.8 : 0.5
                });
            }
        }

        private void DrawSourceElevation(Rect zone, double pxPerFt)
        {
            CurvilinearFrameMetrics fr = _sourcePanel.Frame;
            double pw = Math.Max(16, fr.SpanU * pxPerFt);
            double ph = Math.Max(16, fr.SpanW * pxPerFt);
            double left = zone.Left + (zone.Width - pw) * 0.5;
            double bottom = zone.Bottom - (zone.Height - ph) * 0.5;
            double top = bottom - ph;

            DrawPanelBody(left, top, pw, ph, _sourcePanel, isSource: true);

            // Draw source components (selected = vivid, unselected = faint)
            foreach (CopyPreviewComponent c in _sourcePanel.Components)
            {
                bool isSel = _selectedCompIds.Count == 0 || _selectedCompIds.Contains(c.ElementId);
                bool passesFace = CopyCoordinateMath.PassesFaceFilter(c.V, fr.MinV, fr.MaxV, _faceFilter);
                bool active = isSel && passesFace;

                double sx = left + (c.U - fr.MinU) * pxPerFt;
                double sy = bottom - (c.W - fr.MinW) * pxPerFt;

                if (c.IsCurveBased)
                {
                    double sx2 = left + (c.U2 - fr.MinU) * pxPerFt;
                    double sy2 = bottom - (c.W2 - fr.MinW) * pxPerFt;
                    DrawCurveSymbol(sx, sy, sx2, sy2, c.Kind, c.IsNearFace, active ? 0.95 : 0.22,
                        $"{c.FamilyName} : {c.TypeName}\nMặt: {(c.IsNearFace ? "NF" : "FF")} | Curve");
                }
                else
                {
                    double uMm = Math.Round((c.U - fr.MinU) * CopyCoordinateMath.FeetToMm);
                    double wMm = Math.Round((c.W - fr.MinW) * CopyCoordinateMath.FeetToMm);
                    DrawComponentSymbol(sx, sy, c.WidthFt * pxPerFt, c.HeightFt * pxPerFt,
                        c.Kind, c.IsNearFace, active ? 0.95 : 0.2,
                        isGhostExisting: false, isDuplicate: false, isReArray: false,
                        $"[NGUỒN] {c.FamilyName} : {c.TypeName}\nMặt: {(c.IsNearFace ? "NF" : "FF")} | U={uMm}mm, H={wMm}mm");
                }
            }
        }

        private void DrawTargetElevation(Rect zone, double pxPerFt, PlannedPlacementResult plan)
        {
            CurvilinearFrameMetrics fr = _targetPanel.Frame;
            double pw = Math.Max(16, fr.SpanU * pxPerFt);
            double ph = Math.Max(16, fr.SpanW * pxPerFt);
            double left = zone.Left + (zone.Width - pw) * 0.5;
            double bottom = zone.Bottom - (zone.Height - ph) * 0.5;
            double top = bottom - ph;

            DrawPanelBody(left, top, pw, ph, _targetPanel, isSource: false);

            // Layer 1: Existing components on target (faint ghost layer)
            if (_targetPanel.Components != null)
            {
                foreach (CopyPreviewComponent ex in _targetPanel.Components)
                {
                    double x = left + (ex.U - fr.MinU) * pxPerFt;
                    double y = bottom - (ex.W - fr.MinW) * pxPerFt;
                    if (ex.IsCurveBased)
                    {
                        double x2 = left + (ex.U2 - fr.MinU) * pxPerFt;
                        double y2 = bottom - (ex.W2 - fr.MinW) * pxPerFt;
                        DrawCurveSymbol(x, y, x2, y2, ex.Kind, ex.IsNearFace, 0.28,
                            $"[CÓ SẴN] {ex.FamilyName} : {ex.TypeName}");
                    }
                    else
                    {
                        DrawComponentSymbol(x, y, ex.WidthFt * pxPerFt, ex.HeightFt * pxPerFt,
                            ex.Kind, ex.IsNearFace, 0.30,
                            isGhostExisting: true, isDuplicate: false, isReArray: false,
                            $"[CÓ SẴN TRÊN ĐÍCH] {ex.FamilyName} : {ex.TypeName}");
                    }
                }
            }

            // Layer 2: Projected new components from BuildPlannedPlacements
            if (plan != null)
            {
                foreach (PlannedPlacementItem item in plan.Items)
                {
                    double x = left + (item.TargetU - fr.MinU) * pxPerFt;
                    double y = bottom - (item.TargetW - fr.MinW) * pxPerFt;
                    double uMm = Math.Round((item.TargetU - fr.MinU) * CopyCoordinateMath.FeetToMm);
                    double wMm = Math.Round((item.TargetW - fr.MinW) * CopyCoordinateMath.FeetToMm);
                    string tag = item.IsDuplicateWarning ? "[⚠ TRÙNG <25mm] "
                        : item.IsReArrayGenerated ? "[AUTO RE-ARRAY] " : "[MỚI] ";
                    string tip = $"{tag}{item.FamilyName} : {item.TypeName}\nMặt: {(item.IsNearFace ? "NF" : "FF")} | U={uMm}mm, H={wMm}mm";

                    if (item.IsCurveBased)
                    {
                        double x2 = left + (item.TargetU2 - fr.MinU) * pxPerFt;
                        double y2 = bottom - (item.TargetW2 - fr.MinW) * pxPerFt;
                        DrawCurveSymbol(x, y, x2, y2, item.Kind, item.IsNearFace, 0.98, tip);
                    }
                    else
                    {
                        DrawComponentSymbol(x, y, item.WidthFt * pxPerFt, item.HeightFt * pxPerFt,
                            item.Kind, item.IsNearFace, 0.98,
                            isGhostExisting: false,
                            isDuplicate: item.IsDuplicateWarning,
                            isReArray: item.IsReArrayGenerated,
                            tip);
                    }
                }
            }
        }

        private void DrawPanelBody(double left, double top, double pw, double ph, CopyPreviewPanelData panel, bool isSource)
        {
            Brush fill = BrushFromHex(_darkTheme
                ? (isSource ? "#152540" : "#13293D")
                : (isSource ? "#E2E8F0" : "#EAF2F8"));
            Brush stroke = BrushFromHex(_darkTheme
                ? (isSource ? "#60A5FA" : "#38BDF8")
                : (isSource ? "#334155" : "#0369A1"));
            Brush dimBrush = BrushFromHex(_darkTheme ? "#93C5FD" : "#475569");
            Brush titleBrush = BrushFromHex(_darkTheme ? "#F8FAFC" : "#0F172A");

            // Concrete Panel Body
            var rect = new Rectangle
            {
                Width = pw,
                Height = ph,
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = 1.6,
                RadiusX = panel.IsCurved ? 6 : 0,
                RadiusY = panel.IsCurved ? 6 : 0
            };
            Canvas.SetLeft(rect, left);
            Canvas.SetTop(rect, top);
            cad_canvas.Children.Add(rect);

            // Subtle centerline crosshair
            Brush clBrush = BrushFromHex(_darkTheme ? "#2B4670" : "#CBD5E1");
            cad_canvas.Children.Add(new Line
            {
                X1 = left + pw * 0.5, Y1 = top - 5, X2 = left + pw * 0.5, Y2 = top + ph + 5,
                Stroke = clBrush, StrokeThickness = 0.8,
                StrokeDashArray = new DoubleCollection { 6, 3, 2, 3 }
            });

            // Curved wall subtle arch banner inside top border
            if (panel.IsCurved)
            {
                var arcHint = new TextBlock
                {
                    Text = $"◠ CONG R={panel.ArcRadiusMm} mm",
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = BrushFromHex(_darkTheme ? "#FBBF24" : "#B45309")
                };
                Canvas.SetLeft(arcHint, left + 5);
                Canvas.SetTop(arcHint, top + 3);
                cad_canvas.Children.Add(arcHint);
            }

            // Header Title above panel
            string roleTag = isSource ? "NGUỒN" : "ĐÍCH";
            var titleTb = new TextBlock
            {
                Text = $"{roleTag}: {panel.Name}  (T={panel.ThicknessMm}mm)",
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = titleBrush
            };
            titleTb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(titleTb, left + (pw - titleTb.DesiredSize.Width) * 0.5);
            Canvas.SetTop(titleTb, top - 19);
            cad_canvas.Children.Add(titleTb);

            // Bottom Length Dimension Line
            double dimY = top + ph + 11;
            cad_canvas.Children.Add(new Line { X1 = left, Y1 = dimY, X2 = left + pw, Y2 = dimY, Stroke = dimBrush, StrokeThickness = 0.9 });
            cad_canvas.Children.Add(new Line { X1 = left, Y1 = dimY - 3, X2 = left, Y2 = dimY + 3, Stroke = dimBrush, StrokeThickness = 0.9 });
            cad_canvas.Children.Add(new Line { X1 = left + pw, Y1 = dimY - 3, X2 = left + pw, Y2 = dimY + 3, Stroke = dimBrush, StrokeThickness = 0.9 });

            var dimLTb = new TextBlock
            {
                Text = $"{panel.LengthMm} mm",
                FontSize = 10,
                FontFamily = new FontFamily("Consolas"),
                FontWeight = FontWeights.SemiBold,
                Foreground = dimBrush,
                Background = BrushFromHex(_darkTheme ? "#0B1324" : "#F8FAFC"),
                Padding = new Thickness(3, 0, 3, 0)
            };
            dimLTb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(dimLTb, left + (pw - dimLTb.DesiredSize.Width) * 0.5);
            Canvas.SetTop(dimLTb, dimY - 7);
            cad_canvas.Children.Add(dimLTb);

            // Right Height Dimension text
            var dimHTb = new TextBlock
            {
                Text = $"H={panel.HeightMm}",
                FontSize = 9.5,
                FontFamily = new FontFamily("Consolas"),
                Foreground = dimBrush
            };
            Canvas.SetLeft(dimHTb, left + pw + 4);
            Canvas.SetTop(dimHTb, top + ph * 0.5 - 6);
            cad_canvas.Children.Add(dimHTb);
        }

        private void DrawTransferBridge(double cx, double cy)
        {
            Brush arrowBrush = BrushFromHex(_darkTheme ? "#38BDF8" : "#0284C7");
            var line = new Line { X1 = cx - 22, Y1 = cy, X2 = cx + 18, Y2 = cy, Stroke = arrowBrush, StrokeThickness = 2.2 };
            cad_canvas.Children.Add(line);

            var head = new Polygon
            {
                Points = new PointCollection
                {
                    new Point(cx + 24, cy),
                    new Point(cx + 14, cy - 6),
                    new Point(cx + 14, cy + 6)
                },
                Fill = arrowBrush
            };
            cad_canvas.Children.Add(head);

            // Mode pill above arrow
            string modeShort = _mode == CoordinateMappingMode.Proportional ? "Tỷ lệ %"
                : _mode == CoordinateMappingMode.Center ? "Center"
                : _mode == CoordinateMappingMode.Origin ? "Origin"
                : "9-Zone";
            AddBadge(cx, cy - 26, modeShort, _darkTheme ? "#1E3A5F" : "#E0F2FE", _darkTheme ? "#7DD3FC" : "#0369A1");

            // Active modifiers below arrow
            var mods = new List<string>();
            if (_faceFilter == TargetFaceFilter.NearFaceOnly) mods.Add("Chỉ NF");
            else if (_faceFilter == TargetFaceFilter.FarFaceOnly) mods.Add("Chỉ FF");
            if (_enableAutoReArray) mods.Add("Re-Array");
            if (_targetFlip180) mods.Add("Flip 180°");
            if (_targetMirrorLR) mods.Add("Mirror");

            double offsetY = cy + 12;
            foreach (string mod in mods.Take(3))
            {
                string bg = mod.Contains("Flip") ? "#FEF3C7" : mod.Contains("Mirror") ? "#F3E8FF" : "#DCFCE7";
                string fg = mod.Contains("Flip") ? "#B45309" : mod.Contains("Mirror") ? "#6D28D9" : "#15803D";
                if (_darkTheme)
                {
                    bg = mod.Contains("Flip") ? "#451A03" : mod.Contains("Mirror") ? "#3B0764" : "#064E3B";
                    fg = mod.Contains("Flip") ? "#FCD34D" : mod.Contains("Mirror") ? "#D8B4FE" : "#6EE7B7";
                }
                AddBadge(cx, offsetY, mod, bg, fg);
                offsetY += 18;
            }
        }

        private void AddBadge(double centerX, double topY, string text, string bgHex, string fgHex)
        {
            var bd = new Border
            {
                Background = BrushFromHex(bgHex),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 1, 5, 1),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 9.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = BrushFromHex(fgHex)
                }
            };
            bd.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(bd, centerX - bd.DesiredSize.Width * 0.5);
            Canvas.SetTop(bd, topY);
            cad_canvas.Children.Add(bd);
        }

        private void DrawTargetPlaceholder(Rect zone)
        {
            Brush borderBrush = BrushFromHex(_darkTheme ? "#334155" : "#CBD5E1");
            Brush textBrush = BrushFromHex(_darkTheme ? "#64748B" : "#94A3B8");
            var rect = new Rectangle
            {
                Width = Math.Max(80, zone.Width - 20),
                Height = Math.Max(60, zone.Height - 16),
                Stroke = borderBrush,
                StrokeThickness = 1.4,
                StrokeDashArray = new DoubleCollection { 5, 4 },
                Fill = Brushes.Transparent,
                RadiusX = 6,
                RadiusY = 6
            };
            Canvas.SetLeft(rect, zone.Left + 10);
            Canvas.SetTop(rect, zone.Top + 8);
            cad_canvas.Children.Add(rect);

            var tb = new TextBlock
            {
                Text = "Click vào 1 tấm Đích ở danh sách bên dưới\nđể xem trước vị trí đặt 2D trực tiếp",
                TextAlignment = TextAlignment.Center,
                FontSize = 11.5,
                Foreground = textBrush
            };
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tb, zone.Left + (zone.Width - tb.DesiredSize.Width) * 0.5);
            Canvas.SetTop(tb, zone.Top + (zone.Height - tb.DesiredSize.Height) * 0.5);
            cad_canvas.Children.Add(tb);
        }

        private void DrawCenteredHint(double cw, double ch, string text)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = BrushFromHex(_darkTheme ? "#94A3B8" : "#64748B"),
                FontSize = 12
            };
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(tb, (cw - tb.DesiredSize.Width) * 0.5);
            Canvas.SetTop(tb, (ch - tb.DesiredSize.Height) * 0.5);
            cad_canvas.Children.Add(tb);
        }

        private void DrawCurveSymbol(
            double x1, double y1, double x2, double y2,
            CopyComponentKind kind, bool isNearFace, double opacity, string tooltip)
        {
            Brush col = GetKindBrush(kind);
            var ln = new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                Stroke = col,
                StrokeThickness = 3.0,
                Opacity = opacity,
                ToolTip = tooltip
            };
            if (!isNearFace)
                ln.StrokeDashArray = new DoubleCollection { 4, 2 };
            cad_canvas.Children.Add(ln);
        }

        private void DrawComponentSymbol(
            double cx,
            double cy,
            double rawW,
            double rawH,
            CopyComponentKind kind,
            bool isNearFace,
            double opacity,
            bool isGhostExisting,
            bool isDuplicate,
            bool isReArray,
            string tooltip)
        {
            Brush stroke = isGhostExisting ? BrushFromHex(_darkTheme ? "#94A3B8" : "#64748B") : GetKindBrush(kind);
            DoubleCollection dash = !isNearFace ? new DoubleCollection { 2.5, 1.8 } : null;

            double w = Math.Max(7.0, Math.Min(24.0, rawW));
            double h = Math.Max(7.0, Math.Min(24.0, rawH));

            // Duplicate warning amber halo
            if (isDuplicate)
            {
                var halo = new Ellipse
                {
                    Width = Math.Max(w, h) + 8,
                    Height = Math.Max(w, h) + 8,
                    Stroke = BrushFromHex("#F59E0B"),
                    StrokeThickness = 2.0,
                    Fill = new SolidColorBrush(Color.FromArgb(45, 245, 158, 11)),
                    ToolTip = tooltip
                };
                Canvas.SetLeft(halo, cx - halo.Width * 0.5);
                Canvas.SetTop(halo, cy - halo.Height * 0.5);
                cad_canvas.Children.Add(halo);
            }
            else if (isReArray)
            {
                var ring = new Ellipse
                {
                    Width = Math.Max(w, h) + 5,
                    Height = Math.Max(w, h) + 5,
                    Stroke = BrushFromHex(_darkTheme ? "#34D399" : "#10B981"),
                    StrokeThickness = 1.1,
                    StrokeDashArray = new DoubleCollection { 2, 2 },
                    Opacity = 0.85
                };
                Canvas.SetLeft(ring, cx - ring.Width * 0.5);
                Canvas.SetTop(ring, cy - ring.Height * 0.5);
                cad_canvas.Children.Add(ring);
            }

            if (kind == CopyComponentKind.Ferrule)
            {
                double d = Math.Max(7.0, Math.Min(11.0, Math.Min(w, h)));
                var el = new Ellipse
                {
                    Width = d, Height = d,
                    Stroke = stroke, StrokeThickness = 1.6,
                    StrokeDashArray = dash,
                    Fill = isNearFace && !isGhostExisting ? WithAlpha(stroke, 70) : Brushes.Transparent,
                    Opacity = opacity,
                    ToolTip = tooltip
                };
                Canvas.SetLeft(el, cx - d * 0.5);
                Canvas.SetTop(el, cy - d * 0.5);
                cad_canvas.Children.Add(el);
            }
            else if (kind == CopyComponentKind.Bracing)
            {
                double r = 5.5;
                var diamond = new Polygon
                {
                    Points = new PointCollection
                    {
                        new Point(cx, cy - r),
                        new Point(cx + r, cy),
                        new Point(cx, cy + r),
                        new Point(cx - r, cy)
                    },
                    Stroke = stroke,
                    StrokeThickness = 1.6,
                    StrokeDashArray = dash,
                    Fill = isNearFace && !isGhostExisting ? WithAlpha(stroke, 75) : Brushes.Transparent,
                    Opacity = opacity,
                    ToolTip = tooltip
                };
                cad_canvas.Children.Add(diamond);
            }
            else if (kind == CopyComponentKind.GroutTube)
            {
                double tw = 5.5;
                double th = Math.Max(11.0, Math.Min(22.0, h));
                var pill = new Rectangle
                {
                    Width = tw, Height = th,
                    RadiusX = 2.5, RadiusY = 2.5,
                    Stroke = stroke, StrokeThickness = 1.5,
                    StrokeDashArray = dash,
                    Fill = isNearFace && !isGhostExisting ? WithAlpha(stroke, 85) : Brushes.Transparent,
                    Opacity = opacity,
                    ToolTip = tooltip
                };
                Canvas.SetLeft(pill, cx - tw * 0.5);
                Canvas.SetTop(pill, cy - th * 0.5);
                cad_canvas.Children.Add(pill);
            }
            else if (kind == CopyComponentKind.Lifter)
            {
                double lw = 8.0;
                double lh = Math.Max(11.0, Math.Min(18.0, h));
                var rect = new Rectangle
                {
                    Width = lw, Height = lh,
                    RadiusX = 2, RadiusY = 2,
                    Stroke = stroke, StrokeThickness = 1.8,
                    Fill = !isGhostExisting ? WithAlpha(stroke, 80) : Brushes.Transparent,
                    Opacity = opacity,
                    ToolTip = tooltip
                };
                Canvas.SetLeft(rect, cx - lw * 0.5);
                Canvas.SetTop(rect, cy - lh * 0.5);
                cad_canvas.Children.Add(rect);
            }
            else
            {
                // Cast-in Plate / Other: CAD rectangle + diagonal cross
                double rw = Math.Max(8.0, Math.Min(20.0, w));
                double rh = Math.Max(8.0, Math.Min(16.0, h));
                var rect = new Rectangle
                {
                    Width = rw, Height = rh,
                    Stroke = stroke, StrokeThickness = 1.5,
                    StrokeDashArray = dash,
                    Fill = isNearFace && !isGhostExisting ? WithAlpha(stroke, 55) : Brushes.Transparent,
                    Opacity = opacity,
                    ToolTip = tooltip
                };
                Canvas.SetLeft(rect, cx - rw * 0.5);
                Canvas.SetTop(rect, cy - rh * 0.5);
                cad_canvas.Children.Add(rect);

                if (!isGhostExisting && kind == CopyComponentKind.CastInPlate)
                {
                    cad_canvas.Children.Add(new Line
                    {
                        X1 = cx - rw * 0.45, Y1 = cy - rh * 0.45,
                        X2 = cx + rw * 0.45, Y2 = cy + rh * 0.45,
                        Stroke = stroke, StrokeThickness = 0.8, Opacity = opacity
                    });
                }
            }
        }

        private Brush GetKindBrush(CopyComponentKind kind)
        {
            if (_darkTheme)
            {
                switch (kind)
                {
                    case CopyComponentKind.CastInPlate: return BrushFromHex("#38BDF8");
                    case CopyComponentKind.Ferrule: return BrushFromHex("#2DD4BF");
                    case CopyComponentKind.Lifter: return BrushFromHex("#F87171");
                    case CopyComponentKind.Bracing: return BrushFromHex("#C084FC");
                    case CopyComponentKind.GroutTube: return BrushFromHex("#34D399");
                    default: return BrushFromHex("#CBD5E1");
                }
            }

            switch (kind)
            {
                case CopyComponentKind.CastInPlate: return BrushFromHex("#0284C7");
                case CopyComponentKind.Ferrule: return BrushFromHex("#0D9488");
                case CopyComponentKind.Lifter: return BrushFromHex("#DC2626");
                case CopyComponentKind.Bracing: return BrushFromHex("#7C3AED");
                case CopyComponentKind.GroutTube: return BrushFromHex("#059669");
                default: return BrushFromHex("#475569");
            }
        }

        private static string ShortLabel(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "Row";
            string trimmed = s.Trim();
            return trimmed.Length > 18 ? trimmed.Substring(0, 17) + "…" : trimmed;
        }

        private static SolidColorBrush WithAlpha(Brush b, byte alpha)
        {
            if (b is SolidColorBrush sb)
                return new SolidColorBrush(Color.FromArgb(alpha, sb.Color.R, sb.Color.G, sb.Color.B));
            return new SolidColorBrush(Color.FromArgb(alpha, 2, 132, 199));
        }

        private static SolidColorBrush BrushFromHex(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
    }
}
