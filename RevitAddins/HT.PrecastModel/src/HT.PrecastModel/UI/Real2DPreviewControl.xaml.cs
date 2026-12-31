using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HT.PrecastModel.Core.Services;
using HT.PrecastModel.Revit;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace HT.PrecastModel.UI
{
    public partial class Real2DPreviewControl : UserControl
    {
        private const double CameraStandOffMeters = 25.0;
        private RevitMeshExtractor _meshExtractor;
        private Preview3DState _lastState;
        private List<SolidColorBrush> _wallConcreteBrushes = new List<SolidColorBrush>();

        private bool _cameraInitialized;
        private double _orthoWidthMeters = 5.0;
        private double _panXMeters;
        private double _panZMeters;
        private double _interiorSign = 1.0;

        private bool _isPanning;
        private Point _lastMousePos;

        public Real2DPreviewControl()
        {
            InitializeComponent();
        }

        public void Initialize(RevitMeshExtractor meshExtractor)
        {
            _meshExtractor = meshExtractor;
        }

        public void UpdateScene(Preview3DState state)
        {
            _lastState = state;
            if (state?.WallContext == null || state.Plan == null || state.Settings == null)
                return;

            _interiorSign = state.WallContext.Frame.InteriorNormalSign;

            RebuildOrthoMeshes(state);

            if (!_cameraInitialized && SheetHost.ActualWidth > 10 && SheetHost.ActualHeight > 10)
            {
                FitToSheet();
                _cameraInitialized = true;
            }
            else
            {
                UpdateCameraAndDimensions();
            }
        }

        private double GetCurrentViewDirYSign()
        {
            bool backSide = TglFaceSide?.IsChecked == true;
            // Front (AS CAST): camera sits at +interiorSign*D looking toward -interiorSign
            return backSide ? _interiorSign : -_interiorSign;
        }

        private void RebuildOrthoMeshes(Preview3DState state)
        {
            if (state.WallContext.IsCurvedWall)
            {
                // Curved wall uses unrolled arc-length Shop-Drawing elevation in 2D tab so arc dimensions have zero foreshortening
                OrthoViewport.Visibility = System.Windows.Visibility.Collapsed;
                string label = state.SelectedHostFace?.Label ?? "Curved Wall";
                TxtSceneInfo.Text = $"Unrolled Curved 2D  •  {label}";
                return;
            }

            OrthoViewport.Visibility = System.Windows.Visibility.Visible;
            double concreteOpacity = SldConcreteOpacity?.Value ?? 0.48;
            bool useColorCoded = TglColorMode?.IsChecked == true;

            Scene3DBuildResult stats = Scene3DBuilder.PopulateScene(
                OrthoSceneGroup,
                _meshExtractor,
                state,
                concreteOpacity,
                useColorCoded,
                includeFloorPlane: false,
                includeCgMarker3D: false);

            _wallConcreteBrushes = stats.WallConcreteBrushes;
            TxtSceneInfo.Text = stats.BuildTelemetryText();
        }

        private void FitToSheet()
        {
            if (_lastState?.WallContext == null || _lastState.Plan == null)
                return;

            double vw = SheetHost.ActualWidth;
            double vh = SheetHost.ActualHeight;
            if (vw <= 10 || vh <= 10)
                return;

            double wallL = _lastState.Plan.WallLengthMm / 1000.0;
            double wallH = _lastState.Plan.WallHeightMm / 1000.0;

            _orthoWidthMeters = PreviewTransformMath.ComputeFitOrthoWidthMeters(
                wallL, wallH, vw, vh,
                padLeftPx: 105, padRightPx: 105, padTopPx: 110, padBottomPx: 75);
            _panXMeters = 0.0;
            _panZMeters = 0.0;

            UpdateCameraAndDimensions();
        }

        private void UpdateCameraAndDimensions()
        {
            if (_lastState?.Plan == null || OrthoCamera == null)
                return;

            double vw = SheetHost.ActualWidth;
            double vh = SheetHost.ActualHeight;
            if (vw <= 10 || vh <= 10)
                return;

            bool isCurved = _lastState.WallContext?.IsCurvedWall == true;
            double viewDirY = isCurved ? (TglFaceSide?.IsChecked == true ? -1.0 : 1.0) : GetCurrentViewDirYSign();

            if (!isCurved)
            {
                OrthoCamera.Width = _orthoWidthMeters;
                OrthoCamera.Position = new Point3D(_panXMeters, -viewDirY * CameraStandOffMeters, _panZMeters);
                OrthoCamera.LookDirection = new Vector3D(0.0, viewDirY, 0.0);
                OrthoCamera.UpDirection = new Vector3D(0.0, 0.0, 1.0);
            }

            SelectableWallFace fFace = _lastState.FerruleHostFace ?? _lastState.RebateHostFace;
            double ferruleBandHalfH = (_lastState.Plan.PlaceFerrule && fFace != null && fFace.FaceHeightMm > 5.0 && fFace.FaceHeightMm < 0.92 * _lastState.Plan.WallHeightMm)
                ? fFace.FaceHeightMm / 2.0
                : 0.0;

            PreviewCanvasRenderer.RenderCadDimensionsOverlay(
                DimOverlayCanvas,
                _lastState.Plan,
                vw, vh,
                _orthoWidthMeters,
                _panXMeters,
                _panZMeters,
                viewDirY,
                showDimensions: ChkShowDims?.IsChecked != false,
                showCg: ChkShowCg?.IsChecked != false,
                drawUnrolledCurvedBody: isCurved,
                rebateBandHalfHeightMm: ferruleBandHalfH);
        }

        private void SheetHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_lastState == null) return;
            if (!_cameraInitialized && SheetHost.ActualWidth > 10 && SheetHost.ActualHeight > 10)
            {
                FitToSheet();
                _cameraInitialized = true;
            }
            else
            {
                UpdateCameraAndDimensions();
            }
        }

        private void BtnFit_Click(object sender, RoutedEventArgs e) => FitToSheet();

        private void TglFaceSide_Changed(object sender, RoutedEventArgs e)
        {
            bool backSide = TglFaceSide.IsChecked == true;
            TglFaceSide.Content = backSide ? "Back Face" : "Front (AS CAST)";
            UpdateCameraAndDimensions();
        }

        private void SldConcreteOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (TxtOpacityPct != null)
                TxtOpacityPct.Text = $"{(int)Math.Round(e.NewValue * 100)}%";

            byte alpha = (byte)Math.Max(10, Math.Min(255, (int)Math.Round(e.NewValue * 255.0)));
            foreach (SolidColorBrush brush in _wallConcreteBrushes)
            {
                Color c = brush.Color;
                brush.Color = Color.FromArgb(alpha, c.R, c.G, c.B);
            }
        }

        private void TglColorMode_Changed(object sender, RoutedEventArgs e)
        {
            bool colorCoded = TglColorMode.IsChecked == true;
            TglColorMode.Content = colorCoded ? "Color-Coded" : "Real Material";
            if (_lastState != null)
                RebuildOrthoMeshes(_lastState);
        }

        private void ChkOverlay_Click(object sender, RoutedEventArgs e) => UpdateCameraAndDimensions();

        private void SheetHost_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2 && e.ChangedButton == MouseButton.Left)
            {
                FitToSheet();
                return;
            }

            _lastMousePos = e.GetPosition(SheetHost);
            _isPanning = true;
            SheetHost.CaptureMouse();
        }

        private void SheetHost_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isPanning || SheetHost.ActualWidth <= 10)
                return;

            Point pos = e.GetPosition(SheetHost);
            double dx = pos.X - _lastMousePos.X;
            double dy = pos.Y - _lastMousePos.Y;
            _lastMousePos = pos;

            double metersPerPx = _orthoWidthMeters / SheetHost.ActualWidth;
            double screenXSign = GetCurrentViewDirYSign() >= 0.0 ? 1.0 : -1.0;

            _panXMeters -= dx * metersPerPx * screenXSign;
            _panZMeters += dy * metersPerPx;

            UpdateCameraAndDimensions();
        }

        private void SheetHost_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isPanning) return;
            _isPanning = false;
            SheetHost.ReleaseMouseCapture();
        }

        private void SheetHost_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 0.86 : 1.15;
            _orthoWidthMeters = Math.Max(0.4, Math.Min(40.0, _orthoWidthMeters * factor));
            UpdateCameraAndDimensions();
        }
    }
}
