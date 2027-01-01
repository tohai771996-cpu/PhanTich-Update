using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Core.Services;

namespace HT.PrecastModel.UI
{
    /// <summary>
    /// Shop-drawing quality CAD Dimension & Annotation Overlay rendered directly on top of
    /// the real Orthographic 3D elevation with exact sub-pixel alignment.
    /// Features architectural 45-degree ticks, witness lines, auto-centered halo pill labels,
    /// and a quartered black/white Revit-style CG symbol.
    /// </summary>
    public static class PreviewCanvasRenderer
    {
        private static readonly Brush OverallBrush = FreezeBrush(Color.FromRgb(15, 23, 42));
        private static readonly Brush OutlineBrush = FreezeBrush(Color.FromRgb(71, 85, 105));
        private static readonly Brush GroutBrush = FreezeBrush(Color.FromRgb(220, 38, 38));
        private static readonly Brush VoidBrush = FreezeBrush(Color.FromRgb(37, 99, 235));
        private static readonly Brush TopLifterBrush = FreezeBrush(Color.FromRgb(180, 118, 4));
        private static readonly Brush EdgeLifterBrush = FreezeBrush(Color.FromRgb(21, 128, 61));
        private static readonly Brush FaceLifterBrush = FreezeBrush(Color.FromRgb(234, 88, 12));
        private static readonly Brush FerruleBrush = FreezeBrush(Color.FromRgb(13, 148, 136));
        private static readonly Brush BracingBrush = FreezeBrush(Color.FromRgb(126, 34, 206));
        private static readonly Brush PillBgBrush = FreezeBrush(Color.FromArgb(238, 255, 255, 255));

        private static SolidColorBrush FreezeBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static void RenderCadDimensionsOverlay(
            Canvas canvas,
            PlacementPlan plan,
            double viewportW,
            double viewportH,
            double orthoWidthMeters,
            double panXMeters,
            double panZMeters,
            double viewDirYSign,
            bool showDimensions,
            bool showCg,
            bool drawUnrolledCurvedBody = false,
            double rebateBandHalfHeightMm = 0.0)
        {
            if (canvas == null || plan == null)
                return;

            canvas.Children.Clear();
            if (viewportW <= 1 || viewportH <= 1 || plan.WallLengthMm <= 0 || plan.WallHeightMm <= 0)
                return;

            Point ToPx(double xMm, double zMm)
            {
                var (px, py) = PreviewTransformMath.OrthoWallMmToScreenPx(
                    xMm, zMm,
                    plan.WallLengthMm, plan.WallHeightMm,
                    viewportW, viewportH,
                    orthoWidthMeters, panXMeters, panZMeters, viewDirYSign);
                return new Point(px, py);
            }

            Point pBot0 = ToPx(0, 0);
            Point pTopL = ToPx(plan.WallLengthMm, plan.WallHeightMm);

            double wallLeftPx = Math.Min(pBot0.X, pTopL.X);
            double wallRightPx = Math.Max(pBot0.X, pTopL.X);
            double wallTopPx = Math.Min(pBot0.Y, pTopL.Y);
            double wallBottomPx = Math.Max(pBot0.Y, pTopL.Y);

            // 1. Optional Unrolled Curved Wall body + detailed 2D components (when wall is curved)
            if (drawUnrolledCurvedBody)
            {
                var wallFill = new Rectangle
                {
                    Width = Math.Max(1.0, wallRightPx - wallLeftPx),
                    Height = Math.Max(1.0, wallBottomPx - wallTopPx),
                    Fill = FreezeBrush(Color.FromArgb(145, 203, 213, 225)),
                    Stroke = OverallBrush,
                    StrokeThickness = 1.6
                };
                Canvas.SetLeft(wallFill, wallLeftPx);
                Canvas.SetTop(wallFill, wallTopPx);
                canvas.Children.Add(wallFill);

                if (rebateBandHalfHeightMm > 1.0)
                {
                    double fStart = plan.FerruleFaceLengthMm > 1.0 ? plan.FerruleFaceStartMm : 0.0;
                    double fEnd = plan.FerruleFaceLengthMm > 1.0 ? (plan.FerruleFaceStartMm + plan.FerruleFaceLengthMm) : plan.WallLengthMm;
                    double fZ = plan.FerruleCenterZMm > 0.1 ? plan.FerruleCenterZMm : plan.RecessZMm;
                    Point rb1 = ToPx(fStart, fZ + rebateBandHalfHeightMm);
                    Point rb2 = ToPx(fEnd, fZ - rebateBandHalfHeightMm);
                    var rbRect = new Rectangle
                    {
                        Width = Math.Max(2.0, Math.Abs(rb2.X - rb1.X)),
                        Height = Math.Max(2.0, Math.Abs(rb2.Y - rb1.Y)),
                        Fill = FreezeBrush(Color.FromArgb(65, 20, 184, 166)),
                        Stroke = FerruleBrush,
                        StrokeThickness = 0.9,
                        StrokeDashArray = new DoubleCollection { 4, 3 }
                    };
                    Canvas.SetLeft(rbRect, Math.Min(rb1.X, rb2.X));
                    Canvas.SetTop(rbRect, Math.Min(rb1.Y, rb2.Y));
                    canvas.Children.Add(rbRect);
                }

                // Draw realistic unrolled 2D component silhouettes
                double pxPerMm = (viewportW / Math.Max(1e-6, orthoWidthMeters)) / 1000.0;
                void DrawComp(double xMm, double zMm, Brush fill, double wPx, double hPx, bool anchorTop = false, bool anchorBottom = false)
                {
                    Point p = ToPx(xMm, zMm);
                    var r = new Rectangle { Width = wPx, Height = hPx, Fill = fill, Stroke = OverallBrush, StrokeThickness = 0.8, RadiusX = 1.5, RadiusY = 1.5 };
                    Canvas.SetLeft(r, p.X - wPx / 2.0);
                    double top = anchorTop ? p.Y : (anchorBottom ? p.Y - hPx : p.Y - hPx / 2.0);
                    Canvas.SetTop(r, top);
                    canvas.Children.Add(r);
                }

                double tubeH = Math.Max(28, Math.Min(110, 950 * pxPerMm));
                if (plan.PlaceGrout)
                    foreach (double x in plan.GroutXMm) DrawComp(x, 0, GroutBrush, 8, tubeH, anchorBottom: true);
                if (plan.PlaceVoid)
                    foreach (double x in plan.VoidXMm) DrawComp(x, plan.WallHeightMm, VoidBrush, 8, tubeH, anchorTop: true);
                if (plan.PlaceTopLifter)
                    foreach (double x in plan.TopLifterXMm) DrawComp(x, plan.WallHeightMm, TopLifterBrush, 14, 18, anchorTop: true);
                if (plan.PlaceEdgeLifter)
                {
                    bool hasL = plan.EdgePosition == EdgeLifterPosition.Left || plan.EdgePosition == EdgeLifterPosition.Both;
                    bool hasR = plan.EdgePosition == EdgeLifterPosition.Right || plan.EdgePosition == EdgeLifterPosition.Both;
                    foreach (double z in plan.EdgeLifterZMm)
                    {
                        if (hasL) DrawComp(0, z, EdgeLifterBrush, 16, 12);
                        if (hasR) DrawComp(plan.WallLengthMm, z, EdgeLifterBrush, 16, 12);
                    }
                }
                if (plan.PlaceFerrule)
                {
                    double fZ = plan.FerruleCenterZMm > 0.1 ? plan.FerruleCenterZMm : plan.RecessZMm;
                    foreach (double x in plan.FerruleXMm) DrawComp(x, fZ, FerruleBrush, 9, 14);
                }
                if (plan.PlaceBracing)
                    foreach (double x in plan.BracingXMm) DrawComp(x, plan.BracingZMm, BracingBrush, 14, 14);
                if (plan.PlaceFaceLifter)
                {
                    foreach (double z in plan.FaceLifterZMm)
                        foreach (double x in plan.FaceLifterXMm)
                            DrawComp(x, z, FaceLifterBrush, 14, 14);
                }
            }
            else
            {
                // Subtle architectural border hairline around exact straight wall envelope
                var outlineRect = new Rectangle
                {
                    Width = Math.Max(1.0, wallRightPx - wallLeftPx),
                    Height = Math.Max(1.0, wallBottomPx - wallTopPx),
                    Stroke = OutlineBrush,
                    StrokeThickness = 1.0,
                    StrokeDashArray = new DoubleCollection { 6, 3 },
                    Opacity = 0.55
                };
                Canvas.SetLeft(outlineRect, wallLeftPx);
                Canvas.SetTop(outlineRect, wallTopPx);
                canvas.Children.Add(outlineRect);
            }

            // 2. Revit-style quartered CG symbol + coordinate readout
            if (showCg)
            {
                double cgXMm = plan.WallLengthMm / 2.0;
                double cgZMm = plan.WallHeightMm / 2.0;
                DrawCgTarget(canvas, ToPx(cgXMm, cgZMm), cgXMm, cgZMm);
            }

            if (!showDimensions)
                return;

            // Helper to draw a horizontal CAD dimension string with witness lines + 45 deg ticks + centered pills
            void DrawHorizontalDimString(IEnumerable<double> xCoordsMm, double anchorZMm, double dimLineYPx, Brush brush, bool bold = false)
            {
                List<double> cleanMm = PrecastCalculator.GetCleanSortedPoints(xCoordsMm);
                if (cleanMm.Count < 2) return;

                // Map to screen X and sort left-to-right on screen (handles Front & Back flip seamlessly!)
                var nodes = cleanMm
                    .Select(xMm => (xMm, pt: ToPx(xMm, anchorZMm)))
                    .OrderBy(item => item.pt.X)
                    .ToList();

                // Main continuous dimension line
                AddLine(canvas, nodes[0].pt.X - 6, dimLineYPx, nodes[nodes.Count - 1].pt.X + 6, dimLineYPx, brush, bold ? 1.4 : 1.1);

                // Witness lines + 45° architectural ticks
                foreach (var node in nodes)
                {
                    double dir = Math.Sign(dimLineYPx - node.pt.Y);
                    if (Math.Abs(dimLineYPx - node.pt.Y) > 6.0)
                    {
                        double yStart = node.pt.Y + dir * 4.0;
                        double yEnd = dimLineYPx + dir * 5.0;
                        AddDashedWitnessLine(canvas, node.pt.X, yStart, node.pt.X, yEnd, brush);
                    }
                    AddArchTick(canvas, node.pt.X, dimLineYPx, brush, bold ? 1.8 : 1.5);
                }

                // Centered halo pill labels for every segment
                for (int i = 0; i < nodes.Count - 1; i++)
                {
                    double distMm = Math.Abs(nodes[i + 1].xMm - nodes[i].xMm);
                    if (distMm < 0.5) continue;

                    double midX = (nodes[i].pt.X + nodes[i + 1].pt.X) / 2.0;
                    double segPx = Math.Abs(nodes[i + 1].pt.X - nodes[i].pt.X);
                    // Stagger label slightly if very narrow segment
                    double yOffset = (segPx < 28 && i % 2 == 1) ? -22.0 : -11.0;
                    AddCenteredDimPill(canvas, midX, dimLineYPx + yOffset, ((int)Math.Round(distMm)).ToString(), brush, bold);
                }
            }

            // Helper to draw a vertical CAD dimension string with witness lines + 45 deg ticks + centered pills
            void DrawVerticalDimString(IEnumerable<double> zCoordsMm, double anchorXMm, double dimLineXPx, Brush brush, bool labelOnLeft, bool bold = false)
            {
                List<double> cleanMm = PrecastCalculator.GetCleanSortedPoints(zCoordsMm);
                if (cleanMm.Count < 2) return;

                var nodes = cleanMm
                    .Select(zMm => (zMm, pt: ToPx(anchorXMm, zMm)))
                    .OrderBy(item => item.pt.Y)
                    .ToList();

                AddLine(canvas, dimLineXPx, nodes[0].pt.Y - 6, dimLineXPx, nodes[nodes.Count - 1].pt.Y + 6, brush, bold ? 1.4 : 1.1);

                foreach (var node in nodes)
                {
                    double dir = Math.Sign(dimLineXPx - node.pt.X);
                    if (Math.Abs(dimLineXPx - node.pt.X) > 6.0)
                    {
                        double xStart = node.pt.X + dir * 4.0;
                        double xEnd = dimLineXPx + dir * 5.0;
                        AddDashedWitnessLine(canvas, xStart, node.pt.Y, xEnd, node.pt.Y, brush);
                    }
                    AddArchTick(canvas, dimLineXPx, node.pt.Y, brush, bold ? 1.8 : 1.5);
                }

                for (int i = 0; i < nodes.Count - 1; i++)
                {
                    double distMm = Math.Abs(nodes[i + 1].zMm - nodes[i].zMm);
                    if (distMm < 0.5) continue;

                    double midY = (nodes[i].pt.Y + nodes[i + 1].pt.Y) / 2.0;
                    double xCenter = labelOnLeft ? dimLineXPx - 20.0 : dimLineXPx + 20.0;
                    AddCenteredDimPill(canvas, xCenter, midY, ((int)Math.Round(distMm)).ToString(), brush, bold);
                }
            }

            // === TOP DIMENSIONS ===
            double topTier = wallTopPx - 26.0;
            if (plan.PlaceVoid && plan.VoidXMm.Count > 0)
            {
                var pts = new List<double> { 0, plan.WallLengthMm };
                pts.AddRange(plan.VoidXMm);
                DrawHorizontalDimString(pts, plan.WallHeightMm, topTier, VoidBrush);
                topTier -= 28.0;
            }
            if (plan.PlaceTopLifter && plan.TopLifterXMm.Count > 0)
            {
                var pts = new List<double> { 0, plan.WallLengthMm };
                pts.AddRange(plan.TopLifterXMm);
                DrawHorizontalDimString(pts, plan.WallHeightMm, topTier, TopLifterBrush);
                topTier -= 28.0;
            }
            DrawHorizontalDimString(new[] { 0.0, plan.WallLengthMm }, plan.WallHeightMm, topTier, OverallBrush, bold: true);

            // === BOTTOM DIMENSIONS (GROUT) ===
            if (plan.PlaceGrout && plan.GroutXMm.Count > 0)
            {
                var pts = new List<double> { 0, plan.WallLengthMm };
                pts.AddRange(plan.GroutXMm);
                DrawHorizontalDimString(pts, 0.0, wallBottomPx + 28.0, GroutBrush);
            }

            // === SIDE DIMENSIONS (EDGE LIFTERS, BRACING Z, OVERALL HEIGHT) ===
            // Determine which wall end (0 vs L) is currently on screen-left vs screen-right
            bool p0IsScreenLeft = pBot0.X <= pTopL.X;
            bool hasLeftEnd = plan.EdgePosition == EdgeLifterPosition.Left || plan.EdgePosition == EdgeLifterPosition.Both;
            bool hasRightEnd = plan.EdgePosition == EdgeLifterPosition.Right || plan.EdgePosition == EdgeLifterPosition.Both;

            bool screenLeftHasEdge = p0IsScreenLeft ? hasLeftEnd : hasRightEnd;
            bool screenRightHasEdge = p0IsScreenLeft ? hasRightEnd : hasLeftEnd;

            double screenLeftAnchorMm = p0IsScreenLeft ? 0.0 : plan.WallLengthMm;
            double screenRightAnchorMm = p0IsScreenLeft ? plan.WallLengthMm : 0.0;

            double leftTierX = wallLeftPx - 28.0;
            if (plan.PlaceFaceLifter && plan.FaceLifterZMm.Count > 0)
            {
                var pts = new List<double> { 0, plan.WallHeightMm };
                pts.AddRange(plan.FaceLifterZMm);
                DrawVerticalDimString(pts, screenLeftAnchorMm, leftTierX, FaceLifterBrush, labelOnLeft: true);
                leftTierX -= 42.0;
            }
            if (plan.PlaceBracing)
            {
                DrawVerticalDimString(new[] { 0.0, plan.BracingZMm, plan.WallHeightMm }, screenLeftAnchorMm, leftTierX, BracingBrush, labelOnLeft: true);
                leftTierX -= 42.0;
            }
            if (plan.PlaceEdgeLifter && screenLeftHasEdge && plan.EdgeLifterZMm.Count > 0)
            {
                var pts = new List<double> { 0, plan.WallHeightMm };
                pts.AddRange(plan.EdgeLifterZMm);
                DrawVerticalDimString(pts, screenLeftAnchorMm, leftTierX, EdgeLifterBrush, labelOnLeft: true);
            }

            double rightTierX = wallRightPx + 28.0;
            if (plan.PlaceEdgeLifter && screenRightHasEdge && plan.EdgeLifterZMm.Count > 0)
            {
                var pts = new List<double> { 0, plan.WallHeightMm };
                pts.AddRange(plan.EdgeLifterZMm);
                DrawVerticalDimString(pts, screenRightAnchorMm, rightTierX, EdgeLifterBrush, labelOnLeft: false);
                rightTierX += 42.0;
            }
            DrawVerticalDimString(new[] { 0.0, plan.WallHeightMm }, screenRightAnchorMm, rightTierX, OverallBrush, labelOnLeft: false, bold: true);

            // === IN-WALL DIMENSIONS (BRACING X, FACE LIFTER X & FERRULE X) ===
            double? bracingDimY = null;
            if (plan.PlaceBracing && plan.BracingXMm.Count > 0)
            {
                var pts = new List<double> { 0, plan.WallLengthMm };
                pts.AddRange(plan.BracingXMm);
                double yBrace = ToPx(0, plan.BracingZMm).Y + 26.0;
                bracingDimY = yBrace;
                DrawHorizontalDimString(pts, plan.BracingZMm, yBrace, BracingBrush);
            }

            double? faceLifterDimY = null;
            if (plan.PlaceFaceLifter && plan.FaceLifterXMm.Count > 0 && plan.FaceLifterZMm.Count > 0)
            {
                double flZ = plan.FaceLifterZMm.Min();
                var pts = new List<double> { 0, plan.WallLengthMm };
                pts.AddRange(plan.FaceLifterXMm);
                double yFace = ToPx(0, flZ).Y + 26.0;
                if (bracingDimY.HasValue && Math.Abs(yFace - bracingDimY.Value) < 24.0)
                    yFace = bracingDimY.Value + 26.0;
                faceLifterDimY = yFace;
                DrawHorizontalDimString(pts, flZ, yFace, FaceLifterBrush);
            }

            if (plan.PlaceFerrule && plan.FerruleXMm.Count > 0)
            {
                double fStart = plan.FerruleFaceLengthMm > 1.0 ? plan.FerruleFaceStartMm : 0.0;
                double fEnd = plan.FerruleFaceLengthMm > 1.0 ? (plan.FerruleFaceStartMm + plan.FerruleFaceLengthMm) : plan.WallLengthMm;
                double fZ = plan.FerruleCenterZMm > 0.1 ? plan.FerruleCenterZMm : plan.RecessZMm;
                var pts = new List<double> { fStart, fEnd };
                pts.AddRange(plan.FerruleXMm);
                double yFerrule = ToPx(fStart, fZ).Y + 26.0;
                if (bracingDimY.HasValue && Math.Abs(yFerrule - bracingDimY.Value) < 24.0)
                    yFerrule = bracingDimY.Value + 26.0;
                if (faceLifterDimY.HasValue && Math.Abs(yFerrule - faceLifterDimY.Value) < 24.0)
                    yFerrule = faceLifterDimY.Value + 26.0;
                DrawHorizontalDimString(pts, fZ, yFerrule, FerruleBrush);
            }
        }

        private static void DrawCgTarget(Canvas canvas, Point center, double cgXMm, double cgZMm)
        {
            const double r = 9.0;

            // White circle backing
            var circle = new Ellipse
            {
                Width = r * 2.0,
                Height = r * 2.0,
                Fill = Brushes.White,
                Stroke = OverallBrush,
                StrokeThickness = 1.4
            };
            Canvas.SetLeft(circle, center.X - r);
            Canvas.SetTop(circle, center.Y - r);
            canvas.Children.Add(circle);

            // Black Q1 (top-right) and Q3 (bottom-left) quadrants for classic engineering CG symbol
            AddCgQuadrant(canvas, center, r, startX: 0, startY: -r, endX: r, endY: 0);
            AddCgQuadrant(canvas, center, r, startX: 0, startY: r, endX: -r, endY: 0);

            // Crosshair lines extending slightly past circle
            AddLine(canvas, center.X - r - 6, center.Y, center.X + r + 6, center.Y, OverallBrush, 1.2);
            AddLine(canvas, center.X, center.Y - r - 6, center.X, center.Y + r + 6, OverallBrush, 1.2);

            // Crisp CG badge
            string label = $"CG ({(int)Math.Round(cgXMm)}, {(int)Math.Round(cgZMm)})";
            AddCenteredDimPill(canvas, center.X + r + 42, center.Y - 12, label, OverallBrush, bold: true);
        }

        private static void AddCgQuadrant(Canvas canvas, Point c, double r, double startX, double startY, double endX, double endY)
        {
            var fig = new PathFigure { StartPoint = c, IsClosed = true };
            fig.Segments.Add(new LineSegment(new Point(c.X + startX, c.Y + startY), true));
            fig.Segments.Add(new ArcSegment(
                new Point(c.X + endX, c.Y + endY),
                new Size(r, r), 0, false, SweepDirection.Clockwise, true));

            var geom = new PathGeometry();
            geom.Figures.Add(fig);
            canvas.Children.Add(new Path { Data = geom, Fill = OverallBrush });
        }

        private static void AddLine(Canvas canvas, double x1, double y1, double x2, double y2, Brush stroke, double thickness)
        {
            canvas.Children.Add(new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = stroke,
                StrokeThickness = thickness
            });
        }

        private static void AddDashedWitnessLine(Canvas canvas, double x1, double y1, double x2, double y2, Brush stroke)
        {
            canvas.Children.Add(new Line
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                Stroke = stroke,
                StrokeThickness = 0.85,
                StrokeDashArray = new DoubleCollection { 3, 3 },
                Opacity = 0.50
            });
        }

        private static void AddArchTick(Canvas canvas, double cx, double cy, Brush stroke, double thickness)
        {
            const double d = 4.2;
            // Classic 45-degree bottom-left to top-right Revit architectural tick
            AddLine(canvas, cx - d, cy + d, cx + d, cy - d, stroke, thickness);
        }

        private static void AddCenteredDimPill(Canvas canvas, double centerX, double centerY, string text, Brush foreground, bool bold)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = foreground,
                FontSize = bold ? 10.5 : 9.8,
                FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI")
            };

            var pill = new Border
            {
                Background = PillBgBrush,
                BorderBrush = foreground,
                BorderThickness = new Thickness(0.6),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 1, 4, 1),
                Child = tb
            };

            pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Size sz = pill.DesiredSize;
            Canvas.SetLeft(pill, centerX - sz.Width / 2.0);
            Canvas.SetTop(pill, centerY - sz.Height / 2.0);
            canvas.Children.Add(pill);
        }
    }
}
