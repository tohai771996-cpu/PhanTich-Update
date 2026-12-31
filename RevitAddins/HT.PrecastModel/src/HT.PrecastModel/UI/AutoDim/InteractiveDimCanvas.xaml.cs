using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HT.PrecastModel.Core.AutoDim;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace HT.PrecastModel.UI.AutoDim
{
    public partial class InteractiveDimCanvas : UserControl
    {
        private ScannedWallModel _model;
        private AutoDimLayoutPlan _plan;
        private HashSet<string> _checkedFamilies;

        private bool _darkBlueprint;
        private bool _hasFitOnce;
        private double _scalePxPerFt = 30.0;
        private double _baseFitScale = 30.0;
        private double _panCenterU;
        private double _panCenterV;

        private bool _isPanning;
        private Point _lastMouse;
        private Point _mouseDownPos;

        private string _hoveredChainId;
        private long? _hoveredElementId;
        private readonly List<(Rect hitRect, string chainId, string tooltip)> _chainHits = new List<(Rect, string, string)>();
        private readonly List<(Rect hitRect, long elemId, string famName, string tooltip)> _elemHits = new List<(Rect, long, string, string)>();

        public event Action<List<long>> ElementsClickedInPreview;
        public event Action<bool> ThemeChanged;

        public bool DarkBlueprint
        {
            get => _darkBlueprint;
            set
            {
                _darkBlueprint = value;
                if (TglTheme != null)
                {
                    TglTheme.IsChecked = value;
                    TglTheme.Content = value ? "Dark Blueprint" : "Light CAD Sheet";
                }
                Redraw();
            }
        }

        public InteractiveDimCanvas()
        {
            InitializeComponent();
        }

        public void SetData(ScannedWallModel model, AutoDimLayoutPlan plan, HashSet<string> checkedFamilies, bool resetView = false)
        {
            bool wallChanged = _model == null || model == null || _model.ViewIdValue != model.ViewIdValue || _model.WallIdValue != model.WallIdValue;
            _model = model;
            _plan = plan;
            _checkedFamilies = checkedFamilies;
            _hoveredChainId = null;
            _hoveredElementId = null;

            RebuildLegend();

            if (resetView || wallChanged || !_hasFitOnce)
            {
                FitToView();
                _hasFitOnce = model != null && model.HasWall;
            }
            else
            {
                Redraw();
            }
        }

        public void FitToView()
        {
            if (_model == null || !_model.HasWall || _plan == null)
            {
                Redraw();
                return;
            }

            double vw = StageHost.ActualWidth;
            double vh = StageHost.ActualHeight;
            if (vw < 40 || vh < 40)
            {
                Redraw();
                return;
            }

            double rangeU = Math.Max(0.5, _plan.BoundsMaxU - _plan.BoundsMinU);
            double rangeV = Math.Max(0.5, _plan.BoundsMaxV - _plan.BoundsMinV);
            const double pad = 44.0;
            _scalePxPerFt = Math.Min((vw - 2 * pad) / rangeU, (vh - 2 * pad) / rangeV);
            _baseFitScale = Math.Max(1e-3, _scalePxPerFt);
            _panCenterU = 0.5 * (_plan.BoundsMinU + _plan.BoundsMaxU);
            _panCenterV = 0.5 * (_plan.BoundsMinV + _plan.BoundsMaxV);

            UpdateZoomText();
            Redraw();
        }

        private void UpdateZoomText()
        {
            if (TxtZoomPct != null && _baseFitScale > 1e-6)
                TxtZoomPct.Text = $"{(int)Math.Round((_scalePxPerFt / _baseFitScale) * 100.0)}%";
        }

        private Point WorldToScreen(double u, double v, double vw, double vh)
        {
            double sx = vw * 0.5 + (u - _panCenterU) * _scalePxPerFt;
            double sy = vh * 0.5 - (v - _panCenterV) * _scalePxPerFt;
            return new Point(sx, sy);
        }

        private (double u, double v) ScreenToWorld(Point pt, double vw, double vh)
        {
            double u = _panCenterU + (pt.X - vw * 0.5) / _scalePxPerFt;
            double v = _panCenterV - (pt.Y - vh * 0.5) / _scalePxPerFt;
            return (u, v);
        }

        private static SolidColorBrush HexBrush(string hex, byte alpha = 255)
        {
            string h = (hex ?? "#0284C7").TrimStart('#');
            if (h.Length != 6) h = "0284C7";
            byte r = Convert.ToByte(h.Substring(0, 2), 16);
            byte g = Convert.ToByte(h.Substring(2, 2), 16);
            byte b = Convert.ToByte(h.Substring(4, 2), 16);
            var br = new SolidColorBrush(Color.FromArgb(alpha, r, g, b));
            br.Freeze();
            return br;
        }

        private void RebuildLegend()
        {
            if (PnlLegend == null) return;
            PnlLegend.Children.Clear();
            if (_model == null || _model.FamilyGroups.Count == 0) return;

            foreach (ScannedFamilyGroup grp in _model.FamilyGroups)
            {
                bool active = _checkedFamilies == null || _checkedFamilies.Contains(grp.FamilyName);
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                if (grp.Category == AutoDimFamilyCategory.VoidTube || grp.Category == AutoDimFamilyCategory.GroutTube)
                {
                    sp.Children.Add(new Rectangle
                    {
                        Width = 7,
                        Height = 12,
                        Stroke = HexBrush(grp.ColorHex),
                        Fill = HexBrush(grp.ColorHex, 55),
                        StrokeThickness = 1.2,
                        StrokeDashArray = new DoubleCollection { 2.5, 1.5 },
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 5, 0)
                    });
                }
                else
                {
                    sp.Children.Add(new Ellipse
                    {
                        Width = 9,
                        Height = 9,
                        Fill = HexBrush(grp.ColorHex),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 5, 0)
                    });
                }
                sp.Children.Add(new TextBlock
                {
                    Text = $"{grp.FamilyName} ({grp.Count})",
                    FontSize = 10.5,
                    Foreground = HexBrush(active ? "#1E293B" : "#94A3B8"),
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var chip = new Border
                {
                    Background = HexBrush(active ? "#FFFFFF" : "#F1F5F9"),
                    BorderBrush = HexBrush(active ? "#CBD5E1" : "#E2E8F0"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 2, 7, 2),
                    Margin = new Thickness(0, 0, 6, 4),
                    Opacity = active ? 1.0 : 0.65,
                    Cursor = Cursors.Hand,
                    Child = sp,
                    ToolTip = "Click to select these elements in Revit"
                };
                var idsCopy = grp.ElementIds.ToList();
                chip.MouseLeftButtonUp += (_, __) => ElementsClickedInPreview?.Invoke(idsCopy);
                PnlLegend.Children.Add(chip);
            }
        }

        public void Redraw()
        {
            if (DrawCanvas == null || StageHost == null) return;
            DrawCanvas.Children.Clear();
            _chainHits.Clear();
            _elemHits.Clear();

            StageHost.Background = _darkBlueprint ? HexBrush("#0F172A") : HexBrush("#FFFFFF");

            if (_model == null || !_model.HasWall || _plan == null)
            {
                TxtEmpty.Visibility = Visibility.Visible;
                TxtMetricsBadge.Text = "0 Dim Chains";
                TxtTelemetry.Text = "No active wall scanned";
                return;
            }

            TxtEmpty.Visibility = Visibility.Collapsed;
            double vw = StageHost.ActualWidth;
            double vh = StageHost.ActualHeight;
            if (vw < 40 || vh < 40) return;

            bool showGrid = ChkGrid?.IsChecked != false;
            bool showLabels = ChkLabels?.IsChecked != false;
            bool anyHover = _hoveredChainId != null || _hoveredElementId.HasValue;

            // 1. Subtle CAD background grid (500 mm spacing)
            if (showGrid)
            {
                double gridStepFt = 500.0 * AutoDimLayoutEngine.MmToFeet;
                if (gridStepFt * _scalePxPerFt < 18.0) gridStepFt = 1000.0 * AutoDimLayoutEngine.MmToFeet;
                Brush gridBrush = _darkBlueprint ? HexBrush("#1E293B") : HexBrush("#F1F5F9");

                var (uLeft, vTop) = ScreenToWorld(new Point(0, 0), vw, vh);
                var (uRight, vBot) = ScreenToWorld(new Point(vw, vh), vw, vh);

                double uStart = Math.Floor(uLeft / gridStepFt) * gridStepFt;
                for (double u = uStart; u <= uRight; u += gridStepFt)
                {
                    Point p = WorldToScreen(u, 0, vw, vh);
                    DrawCanvas.Children.Add(new Line { X1 = p.X, Y1 = 0, X2 = p.X, Y2 = vh, Stroke = gridBrush, StrokeThickness = 1.0 });
                }
                double vStart = Math.Floor(vBot / gridStepFt) * gridStepFt;
                for (double v = vStart; v <= vTop; v += gridStepFt)
                {
                    Point p = WorldToScreen(0, v, vw, vh);
                    DrawCanvas.Children.Add(new Line { X1 = 0, Y1 = p.Y, X2 = vw, Y2 = p.Y, Stroke = gridBrush, StrokeThickness = 1.0 });
                }
            }

            // 2. Wall Outer Profile
            var wallPts = new PointCollection();
            foreach (Point2DFt wp in _model.WallOuterLoop)
                wallPts.Add(WorldToScreen(wp.U, wp.V, vw, vh));

            DrawCanvas.Children.Add(new Polygon
            {
                Points = wallPts,
                Fill = _darkBlueprint ? HexBrush("#1E293B", 230) : HexBrush("#E2E8F0", 165),
                Stroke = _darkBlueprint ? HexBrush("#94A3B8") : HexBrush("#0F172A"),
                StrokeThickness = 2.0
            });

            // 3. Wall Openings (Inner Holes)
            foreach (ScannedOpening2D op in _model.Openings)
            {
                var hPts = new PointCollection();
                foreach (Point2DFt hp in op.Polygon)
                    hPts.Add(WorldToScreen(hp.U, hp.V, vw, vh));
                DrawCanvas.Children.Add(new Polygon
                {
                    Points = hPts,
                    Fill = _darkBlueprint ? HexBrush("#0F172A") : HexBrush("#FFFFFF"),
                    Stroke = _darkBlueprint ? HexBrush("#94A3B8") : HexBrush("#475569"),
                    StrokeThickness = 1.5,
                    StrokeDashArray = new DoubleCollection { 5, 3 }
                });
            }

            // 3b. Dummy Joints (Shallow FF / NF reveal grooves rendered as crisp dashed strips)
            foreach (ScannedDummyJoint2D dj in _model.DummyJoints)
            {
                Point p1 = WorldToScreen(dj.MinU, dj.MaxV, vw, vh);
                Point p2 = WorldToScreen(dj.MaxU, dj.MinV, vw, vh);
                double rw = Math.Max(4.0, Math.Abs(p2.X - p1.X));
                double rh = Math.Max(4.0, Math.Abs(p2.Y - p1.Y));
                double rx = Math.Min(p1.X, p2.X);
                double ry = Math.Min(p1.Y, p2.Y);

                var djRect = new Rectangle
                {
                    Width = rw,
                    Height = rh,
                    Fill = HexBrush("#DC2626", (byte)(_darkBlueprint ? 45 : 28)),
                    Stroke = HexBrush("#DC2626", 190),
                    StrokeThickness = 1.2,
                    StrokeDashArray = new DoubleCollection { 4, 2.5 }
                };
                Canvas.SetLeft(djRect, rx);
                Canvas.SetTop(djRect, ry);
                DrawCanvas.Children.Add(djRect);
            }

            // 3c. Horizontal Wall Recesses (Rebates rendered as subtle shaded horizontal strips)
            foreach (ScannedWallRecess2D rec in _model.Recesses)
            {
                Point p1 = WorldToScreen(rec.MinU, rec.MaxV, vw, vh);
                Point p2 = WorldToScreen(rec.MaxU, rec.MinV, vw, vh);
                double rw = Math.Max(6.0, Math.Abs(p2.X - p1.X));
                double rh = Math.Max(4.0, Math.Abs(p2.Y - p1.Y));
                double rx = Math.Min(p1.X, p2.X);
                double ry = Math.Min(p1.Y, p2.Y);

                var recRect = new Rectangle
                {
                    Width = rw,
                    Height = rh,
                    Fill = HexBrush("#64748B", (byte)(_darkBlueprint ? 55 : 38)),
                    Stroke = HexBrush("#475569", 180),
                    StrokeThickness = 1.1
                };
                Canvas.SetLeft(recRect, rx);
                Canvas.SetTop(recRect, ry);
                DrawCanvas.Children.Add(recRect);
            }

            // 4. Scanned Elements (Tubes, Plates, Lifters, Ferrules)
            var colorByFam = _model.FamilyGroups.ToDictionary(g => g.FamilyName, g => g.ColorHex);
            foreach (ScannedElement2D el in _model.Elements)
            {
                if (_checkedFamilies != null && !_checkedFamilies.Contains(el.FamilyName))
                    continue;

                string cHex = colorByFam.TryGetValue(el.FamilyName, out string hx) ? hx : "#0284C7";
                bool isHovered = _hoveredElementId.HasValue && _hoveredElementId.Value == el.ElementIdValue;
                double op = anyHover && !isHovered && _hoveredElementId.HasValue ? 0.35 : 1.0;

                if (el.IsTube)
                {
                    double hFt = el.HeightFt > 0.1 ? el.HeightFt : 1100.0 * AutoDimLayoutEngine.MmToFeet;
                    double wFt = el.WidthFt > 0.05 ? el.WidthFt : 65.0 * AutoDimLayoutEngine.MmToFeet;
                    double vTop = el.Category == AutoDimFamilyCategory.VoidTube ? _model.WallMaxV : (_model.WallMinV + hFt);
                    double vBot = el.Category == AutoDimFamilyCategory.VoidTube ? (_model.WallMaxV - hFt) : _model.WallMinV;

                    Point pTop = WorldToScreen(el.U, vTop, vw, vh);
                    Point pBot = WorldToScreen(el.U, vBot, vw, vh);
                    double slotW = Math.Max(7.0, wFt * _scalePxPerFt);
                    double slotH = Math.Max(12.0, Math.Abs(pBot.Y - pTop.Y));
                    double rx = pTop.X - slotW * 0.5;
                    double ry = Math.Min(pTop.Y, pBot.Y);

                    var rect = new Rectangle
                    {
                        Width = slotW,
                        Height = slotH,
                        Stroke = HexBrush(cHex),
                        Fill = HexBrush(cHex, (byte)(isHovered ? 130 : 55)),
                        StrokeThickness = isHovered ? 2.4 : 1.5,
                        StrokeDashArray = new DoubleCollection { 4, 2.5 },
                        Opacity = op
                    };
                    Canvas.SetLeft(rect, rx);
                    Canvas.SetTop(rect, ry);
                    DrawCanvas.Children.Add(rect);

                    string tip = $"{el.FamilyName} ({el.TypeName})  •  H={(hFt * 304.8):0} mm  •  X={(el.U - _model.WallMinU) * 304.8:0} mm";
                    _elemHits.Add((new Rect(rx - 3, ry - 3, slotW + 6, slotH + 6), el.ElementIdValue, el.FamilyName, tip));
                }
                else if (el.IsPlate && el.UMin.HasValue && el.UMax.HasValue && el.VMin.HasValue && el.VMax.HasValue)
                {
                    Point p1 = WorldToScreen(el.UMin.Value, el.VMax.Value, vw, vh);
                    Point p2 = WorldToScreen(el.UMax.Value, el.VMin.Value, vw, vh);
                    double rw = Math.Max(8.0, Math.Abs(p2.X - p1.X));
                    double rh = Math.Max(8.0, Math.Abs(p2.Y - p1.Y));
                    double rx = Math.Min(p1.X, p2.X);
                    double ry = Math.Min(p1.Y, p2.Y);

                    var rect = new Rectangle
                    {
                        Width = rw,
                        Height = rh,
                        Fill = HexBrush(cHex, (byte)(isHovered ? 165 : 85)),
                        Stroke = HexBrush(cHex),
                        StrokeThickness = isHovered ? 2.4 : 1.5,
                        Opacity = op
                    };
                    Canvas.SetLeft(rect, rx);
                    Canvas.SetTop(rect, ry);
                    DrawCanvas.Children.Add(rect);

                    string tip = $"{el.FamilyName}  •  {el.WidthFt * 304.8:0} × {el.HeightFt * 304.8:0} mm";
                    _elemHits.Add((new Rect(rx - 3, ry - 3, rw + 6, rh + 6), el.ElementIdValue, el.FamilyName, tip));
                }
                else
                {
                    Point cp = WorldToScreen(el.U, el.V, vw, vh);
                    double r = isHovered ? 6.5 : 4.5;
                    var dot = new Ellipse
                    {
                        Width = r * 2,
                        Height = r * 2,
                        Fill = HexBrush(cHex),
                        Stroke = _darkBlueprint ? Brushes.White : HexBrush("#0F172A"),
                        StrokeThickness = isHovered ? 2.0 : 1.1,
                        Opacity = op
                    };
                    Canvas.SetLeft(dot, cp.X - r);
                    Canvas.SetTop(dot, cp.Y - r);
                    DrawCanvas.Children.Add(dot);

                    string tip = $"{el.FamilyName}  •  X={(el.U - _model.WallMinU) * 304.8:0} mm, Z={(el.V - _model.WallMinV) * 304.8:0} mm";
                    _elemHits.Add((new Rect(cp.X - 8, cp.Y - 8, 16, 16), el.ElementIdValue, el.FamilyName, tip));
                }
            }

            // 5. Dimension Chains (with 45-deg architectural ticks, dashed witness lines & halo pills)
            Brush witnessBrush = _darkBlueprint ? HexBrush("#475569", 145) : HexBrush("#94A3B8", 150);
            Brush pillBg = _darkBlueprint ? HexBrush("#0F172A", 232) : HexBrush("#FFFFFF", 240);

            foreach (DimChainModel ch in _plan.Chains)
            {
                bool isHover = _hoveredChainId == ch.Id;
                double alphaMult = (_hoveredChainId != null && !isHover) ? 0.28 : 1.0;

                string drawHex = ch.ColorHex;
                if (_darkBlueprint && drawHex == "#0F172A") drawHex = "#F59E0B";
                Brush lineBrush = HexBrush(drawHex);
                double strokeW = isHover ? 2.4 : (ch.IsBold ? 1.65 : 1.2);

                if (ch.Orientation == DimChainOrientation.Diagonal)
                {
                    Point p1 = WorldToScreen(ch.DiagStart.U, ch.DiagStart.V, vw, vh);
                    Point p2 = WorldToScreen(ch.DiagEnd.U, ch.DiagEnd.V, vw, vh);
                    DrawCanvas.Children.Add(new Line
                    {
                        X1 = p1.X, Y1 = p1.Y, X2 = p2.X, Y2 = p2.Y,
                        Stroke = lineBrush,
                        StrokeThickness = strokeW,
                        StrokeDashArray = new DoubleCollection { 6, 4 },
                        Opacity = alphaMult
                    });
                    if (showLabels)
                    {
                        Point mid = new Point(0.5 * (p1.X + p2.X), 0.5 * (p1.Y + p2.Y));
                        AddHaloPill(mid.X, mid.Y - 12, $"DIAG {ch.DiagLengthMm:0}", lineBrush, pillBg, true, alphaMult);
                        _chainHits.Add((new Rect(mid.X - 42, mid.Y - 24, 84, 24), ch.Id, $"Diagonal Check: {ch.DiagLengthMm:0.0} mm"));
                    }
                    continue;
                }

                if (ch.Orientation == DimChainOrientation.Horizontal)
                {
                    double yLine = WorldToScreen(0, ch.LineCoordFt, vw, vh).Y;
                    double yAnchor = WorldToScreen(0, ch.AnchorCoordFt, vw, vh).Y;
                    double xStart = WorldToScreen(ch.TickCoordsFt[0], 0, vw, vh).X;
                    double xEnd = WorldToScreen(ch.TickCoordsFt[ch.TickCoordsFt.Count - 1], 0, vw, vh).X;

                    DrawCanvas.Children.Add(new Line
                    {
                        X1 = xStart - 7, Y1 = yLine, X2 = xEnd + 7, Y2 = yLine,
                        Stroke = lineBrush, StrokeThickness = strokeW, Opacity = alphaMult
                    });

                    foreach (double u in ch.TickCoordsFt)
                    {
                        double tx = WorldToScreen(u, 0, vw, vh).X;
                        if (Math.Abs(yLine - yAnchor) > 6)
                        {
                            DrawCanvas.Children.Add(new Line
                            {
                                X1 = tx, Y1 = yAnchor, X2 = tx, Y2 = yLine,
                                Stroke = witnessBrush, StrokeThickness = 0.85,
                                StrokeDashArray = new DoubleCollection { 3, 3 }, Opacity = alphaMult
                            });
                        }
                        AddArchTick(tx, yLine, lineBrush, strokeW, alphaMult);
                    }

                    if (showLabels)
                    {
                        for (int i = 0; i < ch.Segments.Count; i++)
                        {
                            DimSegmentModel seg = ch.Segments[i];
                            double xa = WorldToScreen(seg.StartFt, 0, vw, vh).X;
                            double xb = WorldToScreen(seg.EndFt, 0, vw, vh).X;
                            double mx = 0.5 * (xa + xb);
                            double segPx = Math.Abs(xb - xa);
                            if (segPx < 10 && !isHover) continue;
                            double yOff = (segPx < 34 && i % 2 == 1) ? -22.0 : -11.0;
                            Brush lblBr = seg.IsTight ? HexBrush("#D97706") : lineBrush;
                            AddHaloPill(mx, yLine + yOff, $"{seg.LengthMm:0}", lblBr, pillBg, ch.IsBold || isHover, alphaMult);
                        }
                    }

                    string segSummary = string.Join(" / ", ch.Segments.Take(6).Select(s => $"{s.LengthMm:0}"));
                    if (ch.Segments.Count > 6) segSummary += " / …";
                    _chainHits.Add((new Rect(Math.Min(xStart, xEnd) - 6, yLine - 16, Math.Abs(xEnd - xStart) + 12, 24),
                        ch.Id, $"{ch.Name}  •  {ch.Segments.Count} segs ({segSummary} mm)"));
                }
                else // Vertical
                {
                    double xLine = WorldToScreen(ch.LineCoordFt, 0, vw, vh).X;
                    double xAnchor = WorldToScreen(ch.AnchorCoordFt, 0, vw, vh).X;
                    double yStart = WorldToScreen(0, ch.TickCoordsFt[0], vw, vh).Y;
                    double yEnd = WorldToScreen(0, ch.TickCoordsFt[ch.TickCoordsFt.Count - 1], vw, vh).Y;

                    DrawCanvas.Children.Add(new Line
                    {
                        X1 = xLine, Y1 = Math.Min(yStart, yEnd) - 7, X2 = xLine, Y2 = Math.Max(yStart, yEnd) + 7,
                        Stroke = lineBrush, StrokeThickness = strokeW, Opacity = alphaMult
                    });

                    foreach (double v in ch.TickCoordsFt)
                    {
                        double ty = WorldToScreen(0, v, vw, vh).Y;
                        if (Math.Abs(xLine - xAnchor) > 6)
                        {
                            DrawCanvas.Children.Add(new Line
                            {
                                X1 = xAnchor, Y1 = ty, X2 = xLine, Y2 = ty,
                                Stroke = witnessBrush, StrokeThickness = 0.85,
                                StrokeDashArray = new DoubleCollection { 3, 3 }, Opacity = alphaMult
                            });
                        }
                        AddArchTick(xLine, ty, lineBrush, strokeW, alphaMult);
                    }

                    if (showLabels)
                    {
                        bool onLeft = ch.Zone == DimChainZone.Left || ch.Zone == DimChainZone.Overall;
                        for (int i = 0; i < ch.Segments.Count; i++)
                        {
                            DimSegmentModel seg = ch.Segments[i];
                            double ya = WorldToScreen(0, seg.StartFt, vw, vh).Y;
                            double yb = WorldToScreen(0, seg.EndFt, vw, vh).Y;
                            double my = 0.5 * (ya + yb);
                            double segPx = Math.Abs(yb - ya);
                            if (segPx < 10 && !isHover) continue;
                            double xCenter = onLeft ? xLine - 22.0 : xLine + 22.0;
                            Brush lblBr = seg.IsTight ? HexBrush("#D97706") : lineBrush;
                            AddHaloPill(xCenter, my, $"{seg.LengthMm:0}", lblBr, pillBg, ch.IsBold || isHover, alphaMult);
                        }
                    }

                    string segSummary = string.Join(" / ", ch.Segments.Take(6).Select(s => $"{s.LengthMm:0}"));
                    if (ch.Segments.Count > 6) segSummary += " / …";
                    _chainHits.Add((new Rect(xLine - 18, Math.Min(yStart, yEnd) - 6, 36, Math.Abs(yEnd - yStart) + 12),
                        ch.Id, $"{ch.Name}  •  {ch.Segments.Count} segs ({segSummary} mm)"));
                }
            }

            // 6. Spot Elevations
            Brush spotBr = _darkBlueprint ? HexBrush("#38BDF8") : HexBrush("#0369A1");
            foreach (SpotElevationModel sp in _plan.Spots)
            {
                Point pA = WorldToScreen(sp.AnchorU, sp.AnchorV, vw, vh);
                Point pE = WorldToScreen(sp.EndU, sp.AnchorV, vw, vh);

                DrawCanvas.Children.Add(new Line
                {
                    X1 = pA.X, Y1 = pA.Y, X2 = pE.X, Y2 = pE.Y,
                    Stroke = spotBr, StrokeThickness = 1.3
                });
                var target = new Ellipse { Width = 10, Height = 10, Stroke = spotBr, StrokeThickness = 1.4, Fill = pillBg };
                Canvas.SetLeft(target, pE.X - 5);
                Canvas.SetTop(target, pE.Y - 5);
                DrawCanvas.Children.Add(target);

                if (showLabels)
                {
                    string elevSign = sp.ElevationMm >= 0 ? "+" : "";
                    AddHaloPill(pE.X - 36, pE.Y - 12, $"{sp.Label} {elevSign}{sp.ElevationMm / 1000.0:0.000}", spotBr, pillBg, true, 1.0);
                }
            }

            // 7. Update Counters & Telemetry
            string tightNote = _plan.TightSegmentCount > 0 ? $"  •  ⚠ {_plan.TightSegmentCount} tight" : "";
            TxtMetricsBadge.Text = $"{_plan.TotalDimensionChains} Dims  •  {_plan.Spots.Count} Spots{tightNote}";
            TxtTelemetry.Text = $"Wall {_model.WallWidthMm:0} × {_model.WallHeightMm:0} mm  |  Scale 1:{_model.ViewScale}  |  {_model.Openings.Count} openings";
        }

        private void AddArchTick(double cx, double cy, Brush brush, double strokeW, double opacity)
        {
            const double d = 4.2;
            DrawCanvas.Children.Add(new Line
            {
                X1 = cx - d, Y1 = cy + d, X2 = cx + d, Y2 = cy - d,
                Stroke = brush, StrokeThickness = strokeW + 0.3, Opacity = opacity
            });
        }

        private void AddHaloPill(double cx, double cy, string text, Brush fg, Brush bg, bool bold, double opacity)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = fg,
                FontSize = bold ? 10.5 : 9.6,
                FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI")
            };
            var border = new Border
            {
                Background = bg,
                BorderBrush = fg,
                BorderThickness = new Thickness(0.6),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 1, 4, 1),
                Opacity = opacity,
                Child = tb,
                IsHitTestVisible = false
            };
            border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size sz = border.DesiredSize;
            Canvas.SetLeft(border, cx - sz.Width * 0.5);
            Canvas.SetTop(border, cy - sz.Height * 0.5);
            DrawCanvas.Children.Add(border);
        }

        private void BtnFit_Click(object sender, RoutedEventArgs e) => FitToView();

        private void BtnZoomIn_Click(object sender, RoutedEventArgs e)
        {
            _scalePxPerFt = Math.Min(_baseFitScale * 12.0, _scalePxPerFt * 1.25);
            UpdateZoomText();
            Redraw();
        }

        private void BtnZoomOut_Click(object sender, RoutedEventArgs e)
        {
            _scalePxPerFt = Math.Max(_baseFitScale * 0.25, _scalePxPerFt * 0.80);
            UpdateZoomText();
            Redraw();
        }

        private void TglTheme_Changed(object sender, RoutedEventArgs e)
        {
            _darkBlueprint = TglTheme.IsChecked == true;
            TglTheme.Content = _darkBlueprint ? "Dark Blueprint" : "Light CAD Sheet";
            ThemeChanged?.Invoke(_darkBlueprint);
            Redraw();
        }

        private void ChkOption_Click(object sender, RoutedEventArgs e) => Redraw();

        private void StageHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_model != null && _model.HasWall && !_hasFitOnce)
            {
                FitToView();
                _hasFitOnce = true;
            }
            else
            {
                Redraw();
            }
        }

        private void StageHost_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && e.ChangedButton == MouseButton.Left)
            {
                FitToView();
                return;
            }
            if (e.ChangedButton == MouseButton.Left || e.ChangedButton == MouseButton.Middle)
            {
                _mouseDownPos = e.GetPosition(StageHost);
                _lastMouse = _mouseDownPos;
                _isPanning = true;
                StageHost.CaptureMouse();
            }
        }

        private void StageHost_MouseMove(object sender, MouseEventArgs e)
        {
            Point pos = e.GetPosition(StageHost);
            if (_isPanning)
            {
                double dx = pos.X - _lastMouse.X;
                double dy = pos.Y - _lastMouse.Y;
                _lastMouse = pos;
                _panCenterU -= dx / _scalePxPerFt;
                _panCenterV += dy / _scalePxPerFt;
                Redraw();
                return;
            }

            // Hover hit-test elements first, then dimension chains
            string nextChain = null;
            long? nextElem = null;
            string tip = null;

            foreach (var eh in _elemHits)
            {
                if (eh.hitRect.Contains(pos))
                {
                    nextElem = eh.elemId;
                    tip = eh.tooltip;
                    break;
                }
            }
            if (!nextElem.HasValue)
            {
                foreach (var ch in _chainHits)
                {
                    if (ch.hitRect.Contains(pos))
                    {
                        nextChain = ch.chainId;
                        tip = ch.tooltip;
                        break;
                    }
                }
            }

            if (nextChain != _hoveredChainId || nextElem != _hoveredElementId)
            {
                _hoveredChainId = nextChain;
                _hoveredElementId = nextElem;
                if (!string.IsNullOrEmpty(tip))
                {
                    TxtInspect.Text = tip;
                    InspectBadge.Visibility = Visibility.Visible;
                }
                else
                {
                    InspectBadge.Visibility = Visibility.Collapsed;
                }
                Redraw();
            }
        }

        private void StageHost_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isPanning) return;
            _isPanning = false;
            StageHost.ReleaseMouseCapture();

            Point pos = e.GetPosition(StageHost);
            if (e.ChangedButton == MouseButton.Left && (pos - _mouseDownPos).Length < 4.0)
            {
                foreach (var eh in _elemHits)
                {
                    if (eh.hitRect.Contains(pos))
                    {
                        ElementsClickedInPreview?.Invoke(new List<long> { eh.elemId });
                        break;
                    }
                }
            }
        }

        private void StageHost_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_hoveredChainId != null || _hoveredElementId.HasValue)
            {
                _hoveredChainId = null;
                _hoveredElementId = null;
                InspectBadge.Visibility = Visibility.Collapsed;
                Redraw();
            }
        }

        private void StageHost_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_model == null || !_model.HasWall) return;
            double vw = StageHost.ActualWidth;
            double vh = StageHost.ActualHeight;
            Point mouse = e.GetPosition(StageHost);
            var (uBefore, vBefore) = ScreenToWorld(mouse, vw, vh);

            double factor = e.Delta > 0 ? 1.18 : 0.85;
            _scalePxPerFt = Math.Max(_baseFitScale * 0.25, Math.Min(_baseFitScale * 14.0, _scalePxPerFt * factor));

            // Keep point under cursor anchored
            _panCenterU = uBefore - (mouse.X - vw * 0.5) / _scalePxPerFt;
            _panCenterV = vBefore + (mouse.Y - vh * 0.5) / _scalePxPerFt;

            UpdateZoomText();
            Redraw();
        }
    }
}
