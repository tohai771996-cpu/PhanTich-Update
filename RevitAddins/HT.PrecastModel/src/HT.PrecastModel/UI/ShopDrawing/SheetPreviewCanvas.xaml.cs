using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using HT.PrecastModel.Core.ShopDrawing;

namespace HT.PrecastModel.UI.ShopDrawing
{
    public partial class SheetPreviewCanvas : UserControl
    {
        private SheetTemplateSnapshot _snapshot;
        private ShopDrawingTabMode _mode = ShopDrawingTabMode.LayoutOnly;
        private HashSet<long> _selectedViewIds;
        private HashSet<long> _selectedSchedIds;
        private HashSet<long> _selectedLegendIds;
        private bool _showViews = true;
        private bool _showSchedules = true;
        private bool _showLegends = true;

        public SheetPreviewCanvas()
        {
            InitializeComponent();
        }

        public void UpdatePreview(
            SheetTemplateSnapshot snap,
            ShopDrawingTabMode mode,
            bool showViews,
            bool showSchedules,
            bool showLegends,
            HashSet<long> selectedViewIds = null,
            HashSet<long> selectedSchedIds = null,
            HashSet<long> selectedLegendIds = null)
        {
            _snapshot = snap;
            _mode = mode;
            _showViews = showViews;
            _showSchedules = showSchedules;
            _showLegends = showLegends;
            _selectedViewIds = selectedViewIds;
            _selectedSchedIds = selectedSchedIds;
            _selectedLegendIds = selectedLegendIds;
            Redraw();
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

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

        private void Redraw()
        {
            if (DrawCanvas == null) return;
            DrawCanvas.Children.Clear();

            LblModeBadge.Text = _mode == ShopDrawingTabMode.LayoutOnly
                ? "TAB 1: LAYOUT & SHEET (GÓI A)"
                : _mode == ShopDrawingTabMode.SheetAndAutoDim
                    ? "TAB 2: SHEET + AUTO DIM PRO (GÓI B)"
                    : "TAB 3: FULL CLONE 3.0 (GÓI C)";
            LblModeBadge.Foreground = Hex(_mode == ShopDrawingTabMode.LayoutOnly ? "#38BDF8"
                : _mode == ShopDrawingTabMode.SheetAndAutoDim ? "#34D399" : "#C084FC");

            if (_snapshot == null)
            {
                LblHeader.Text = "A3 SHEET BLUEPRINT PREVIEW — Chọn Sheet mẫu";
                return;
            }

            LblHeader.Text = $"SHEET MẪU: {_snapshot.SheetNumber} — {_snapshot.SummaryText}";

            double cw = DrawCanvas.ActualWidth;
            double ch = DrawCanvas.ActualHeight;
            if (cw < 40 || ch < 40) return;

            double minX = _snapshot.SheetMinX;
            double maxX = _snapshot.SheetMaxX;
            double minY = _snapshot.SheetMinY;
            double maxY = _snapshot.SheetMaxY;
            double sW = Math.Max(0.5, maxX - minX);
            double sH = Math.Max(0.5, maxY - minY);

            double pad = 16.0;
            double scale = Math.Min((cw - 2 * pad) / sW, (ch - 2 * pad) / sH);
            double paperW = sW * scale;
            double paperH = sH * scale;
            double offX = (cw - paperW) * 0.5;
            double offY = (ch - paperH) * 0.5;

            Point ToScreen(double x, double y) => new Point(
                offX + (x - minX) * scale,
                offY + (maxY - y) * scale);

            // Paper shadow + sheet background
            var shadow = new Rectangle
            {
                Width = paperW,
                Height = paperH,
                Fill = Hex("#94A3B8", 90),
                RadiusX = 3,
                RadiusY = 3
            };
            Canvas.SetLeft(shadow, offX + 4);
            Canvas.SetTop(shadow, offY + 4);
            DrawCanvas.Children.Add(shadow);

            var paper = new Rectangle
            {
                Width = paperW,
                Height = paperH,
                Fill = Brushes.White,
                Stroke = Hex("#334155"),
                StrokeThickness = 1.5
            };
            Canvas.SetLeft(paper, offX);
            Canvas.SetTop(paper, offY);
            DrawCanvas.Children.Add(paper);

            // Inner TitleBlock border
            var tbBorder = new Rectangle
            {
                Width = Math.Max(4, paperW - 10),
                Height = Math.Max(4, paperH - 10),
                Stroke = Hex("#CBD5E1"),
                StrokeThickness = 1.0
            };
            Canvas.SetLeft(tbBorder, offX + 5);
            Canvas.SetTop(tbBorder, offY + 5);
            DrawCanvas.Children.Add(tbBorder);

            // 1. Draw Viewports
            foreach (TemplateViewportInfo vp in _snapshot.Viewports)
            {
                bool active = _showViews && (_selectedViewIds == null || _selectedViewIds.Contains(vp.ViewId));
                string accent = vp.Role == ViewRoleKind.PlanAsCast ? "#0284C7"
                    : vp.Role == ViewRoleKind.ReinforcementPlan ? "#7C3AED"
                    : "#0D9488";

                Point p1 = ToScreen(vp.OutlineMinX, vp.OutlineMaxY);
                Point p2 = ToScreen(vp.OutlineMaxX, vp.OutlineMinY);
                double rw = Math.Max(34, Math.Abs(p2.X - p1.X));
                double rh = Math.Max(22, Math.Abs(p2.Y - p1.Y));
                double rx = Math.Min(p1.X, p2.X);
                double ry = Math.Min(p1.Y, p2.Y);

                string badge = string.Empty;
                if (active && _mode == ShopDrawingTabMode.SheetAndAutoDim && vp.Role == ViewRoleKind.PlanAsCast)
                    badge = "\n[+ AUTO DIM PRO]";
                else if (active && _mode == ShopDrawingTabMode.FullClone)
                    badge = "\n[+ CLONE 2D/DIM]";

                DrawBox(rx, ry, rw, rh,
                    active ? accent : "#94A3B8",
                    active ? (byte)36 : (byte)15,
                    $"{vp.ViewName} (1:{vp.Scale}){badge}",
                    active ? 1.0 : 0.45,
                    dashed: !active);
            }

            // 2. Draw Schedules
            foreach (TemplateScheduleInfo sc in _snapshot.Schedules)
            {
                bool active = _showSchedules && (_selectedSchedIds == null || _selectedSchedIds.Contains(sc.ScheduleViewId));
                Point pTopLeft = ToScreen(sc.PointX, sc.PointY);
                double rw = Math.Max(54, sc.ApproxWidthFt * scale);
                double rh = Math.Max(28, sc.ApproxHeightFt * scale);

                DrawBox(pTopLeft.X, pTopLeft.Y, rw, rh,
                    active ? "#D97706" : "#94A3B8",
                    active ? (byte)42 : (byte)15,
                    $"SCHEDULE\n{sc.ScheduleName}",
                    active ? 1.0 : 0.45,
                    dashed: !active);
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

                DrawBox(rx, ry, rw, rh,
                    active ? "#10B981" : "#94A3B8",
                    active ? (byte)36 : (byte)15,
                    $"LEGEND\n{lg.LegendName}",
                    active ? 1.0 : 0.45,
                    dashed: !active);
            }
        }

        private void DrawBox(double x, double y, double w, double h, string hex, byte fillAlpha, string label, double opacity, bool dashed)
        {
            var rect = new Rectangle
            {
                Width = w,
                Height = h,
                Fill = Hex(hex, fillAlpha),
                Stroke = Hex(hex),
                StrokeThickness = dashed ? 1.0 : 1.5,
                RadiusX = 3,
                RadiusY = 3,
                Opacity = opacity
            };
            if (dashed) rect.StrokeDashArray = new DoubleCollection { 4, 2 };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            DrawCanvas.Children.Add(rect);

            var tb = new TextBlock
            {
                Text = label,
                FontSize = 9.2,
                FontWeight = FontWeights.SemiBold,
                Foreground = Hex(hex),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Width = Math.Max(24, w - 4),
                Opacity = opacity
            };
            Canvas.SetLeft(tb, x + 2);
            Canvas.SetTop(tb, y + Math.Max(2, (h - 24) * 0.4));
            DrawCanvas.Children.Add(tb);
        }
    }
}
