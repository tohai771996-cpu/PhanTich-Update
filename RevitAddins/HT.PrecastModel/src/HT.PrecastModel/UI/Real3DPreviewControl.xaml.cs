using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.Models;
using HT.PrecastModel.Revit;
using Point = System.Windows.Point;
using Color = System.Windows.Media.Color;

namespace HT.PrecastModel.UI
{
    public sealed class Preview3DState
    {
        public WallPreviewContext WallContext { get; set; }
        public PlacementPlan Plan { get; set; }
        public PrecastSettings Settings { get; set; }
        public SelectableWallFace SelectedHostFace { get; set; }
        public SelectableWallFace FerruleHostFace { get; set; }
        public SelectableWallFace RebateHostFace { get; set; }
        public bool SnapFerruleToRebate { get; set; } = true;
        public FamilySymbol GroutSymbol { get; set; }
        public FamilySymbol VoidSymbol { get; set; }
        public FamilySymbol TopLifterSymbol { get; set; }
        public FamilySymbol EdgeLifterSymbol { get; set; }
        public FamilySymbol FaceLifterSymbol { get; set; }
        public FamilySymbol FerruleSymbol { get; set; }
        public FamilySymbol BracingSymbol { get; set; }
    }

    public partial class Real3DPreviewControl : UserControl
    {
        private RevitMeshExtractor _meshExtractor;
        private Preview3DState _lastState;
        private bool _cameraInitialized;

        // Spherical orbit camera state around _target (Z-up)
        private Point3D _target = new Point3D(0, 0, 0);
        private double _azimuthRad = Math.PI / 4.0;
        private double _elevationRad = 0.30;
        private double _distance = 6.0;
        private double _defaultDistance = 6.0;
        private double _interiorSign = 1.0;

        // Mouse drag tracking
        private bool _isDragging;
        private bool _isPanning;
        private Point _lastMousePos;

        // Live-updated concrete brushes & hit-test map for clickable 3D wall faces
        private List<SolidColorBrush> _wallConcreteBrushes = new List<SolidColorBrush>();
        private Dictionary<GeometryModel3D, SelectableWallFace> _wallFaceHitMap = new Dictionary<GeometryModel3D, SelectableWallFace>();
        private SelectableWallFace _hoveredFace;

        public event Action<SelectableWallFace> HostFacePicked;
        public event Action<SelectableWallFace> FerruleFacePicked;

        public void StartPickFerruleFace()
        {
            if (TglPickFace != null) TglPickFace.IsChecked = false;
            if (TglPickFerruleFace != null) TglPickFerruleFace.IsChecked = true;
        }

        public void StopPickModes()
        {
            if (TglPickFace != null) TglPickFace.IsChecked = false;
            if (TglPickFerruleFace != null) TglPickFerruleFace.IsChecked = false;
        }

        public Real3DPreviewControl()
        {
            InitializeComponent();
            UpdateCamera();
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

            WallPreviewContext ctx = state.WallContext;
            _interiorSign = ctx.Frame.InteriorNormalSign;

            if (!_cameraInitialized)
            {
                double maxDimM = Math.Max(ctx.Metrics.LengthMm, ctx.Metrics.HeightMm) / 1000.0;
                _defaultDistance = Math.Max(2.5, maxDimM * 1.95);
                SetPresetIso();
                _cameraInitialized = true;
            }

            RebuildScene3D(state);
        }

        private void RebuildScene3D(Preview3DState state)
        {
            double concreteOpacity = SldConcreteOpacity?.Value ?? 0.45;
            bool useColorCoded = TglColorMode.IsChecked == true;
            bool showCg = ChkShowCg.IsChecked == true;

            bool isFerruleHoverMode = IsPickFerruleModeActive();
            Scene3DBuildResult stats = Scene3DBuilder.PopulateScene(
                SceneGroup,
                _meshExtractor,
                state,
                concreteOpacity,
                useColorCoded,
                includeFloorPlane: true,
                includeCgMarker3D: showCg,
                enableFacePicking: true,
                hoveredFace: _hoveredFace,
                hoverForFerrule: isFerruleHoverMode);

            _wallConcreteBrushes = stats.WallConcreteBrushes;
            _wallFaceHitMap = stats.WallFaceHitMap;
            TxtSceneInfo.Text = stats.BuildTelemetryText();

            if (TxtActiveFace != null)
            {
                string activeLabel = state.SelectedHostFace?.Label ?? "Front (Interior)";
                SelectableWallFace fFace = state.FerruleHostFace ?? state.RebateHostFace;
                if (_hoveredFace != null)
                {
                    string targetRole = isFerruleHoverMode ? "Ferrule Host" : "Main Host";
                    TxtActiveFace.Text = $"Click to set {targetRole}: {_hoveredFace.DisplayLabel}";
                }
                else if (state.Plan.PlaceFerrule && fFace != null)
                {
                    TxtActiveFace.Text = $"Host: {activeLabel}   |   Ferrule: {fFace.Label} (L={fFace.HostLengthMm:0}, H={fFace.FaceHeightMm:0}mm)";
                }
                else
                {
                    TxtActiveFace.Text = $"Host Face: {activeLabel}";
                }
            }
        }

        private SelectableWallFace HitTestWallFace(Point ptInViewport)
        {
            if (_wallFaceHitMap == null || _wallFaceHitMap.Count == 0)
                return null;

            SelectableWallFace closestFace = null;
            double minDist = double.MaxValue;

            VisualTreeHelper.HitTest(
                MainViewport,
                null,
                result =>
                {
                    if (result is RayMeshGeometry3DHitTestResult rayHit &&
                        rayHit.ModelHit is GeometryModel3D gm &&
                        _wallFaceHitMap.TryGetValue(gm, out SelectableWallFace face) &&
                        rayHit.DistanceToRayOrigin < minDist)
                    {
                        minDist = rayHit.DistanceToRayOrigin;
                        closestFace = face;
                    }
                    return HitTestResultBehavior.Continue;
                },
                new PointHitTestParameters(ptInViewport));

            return closestFace;
        }

        private bool IsPickMainModeActive() =>
            TglPickFace?.IsChecked == true || (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        private bool IsPickFerruleModeActive() =>
            TglPickFerruleFace?.IsChecked == true || (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

        private void TglPickFace_Changed(object sender, RoutedEventArgs e)
        {
            bool picking = TglPickFace.IsChecked == true;
            if (picking && TglPickFerruleFace != null && TglPickFerruleFace.IsChecked == true)
                TglPickFerruleFace.IsChecked = false;
            ViewportHost.Cursor = (picking || TglPickFerruleFace?.IsChecked == true) ? Cursors.Cross : Cursors.Arrow;
            TglPickFace.Content = picking ? "Picking Main..." : "Pick Face";
            if (!picking && _hoveredFace != null)
            {
                _hoveredFace = null;
                if (_lastState != null) RebuildScene3D(_lastState);
            }
        }

        private void TglPickFerruleFace_Changed(object sender, RoutedEventArgs e)
        {
            bool picking = TglPickFerruleFace.IsChecked == true;
            if (picking && TglPickFace != null && TglPickFace.IsChecked == true)
                TglPickFace.IsChecked = false;
            ViewportHost.Cursor = (picking || TglPickFace?.IsChecked == true) ? Cursors.Cross : Cursors.Arrow;
            TglPickFerruleFace.Content = picking ? "Picking Ferrule..." : "Pick Ferrule";
            if (!picking && _hoveredFace != null)
            {
                _hoveredFace = null;
                if (_lastState != null) RebuildScene3D(_lastState);
            }
        }

        private void UpdateCamera()
        {
            if (MainCamera == null) return;

            double cosEl = Math.Cos(_elevationRad);
            double x = _target.X + _distance * cosEl * Math.Sin(_azimuthRad);
            double y = _target.Y + _distance * cosEl * Math.Cos(_azimuthRad);
            double z = _target.Z + _distance * Math.Sin(_elevationRad);

            MainCamera.Position = new Point3D(x, y, z);
            MainCamera.LookDirection = new Vector3D(_target.X - x, _target.Y - y, _target.Z - z);
        }

        private void SetPresetIso()
        {
            _target = new Point3D(0, 0, 0);
            _distance = _defaultDistance;
            _azimuthRad = _interiorSign > 0 ? 0.58 : Math.PI - 0.58;
            _elevationRad = 0.30;
            UpdateCamera();
        }

        private void BtnIso_Click(object sender, RoutedEventArgs e) => SetPresetIso();

        private void BtnFront_Click(object sender, RoutedEventArgs e)
        {
            _target = new Point3D(0, 0, 0);
            _distance = _defaultDistance;
            _azimuthRad = _interiorSign > 0 ? 0.0 : Math.PI;
            _elevationRad = 0.0;
            UpdateCamera();
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            _target = new Point3D(0, 0, 0);
            _distance = _defaultDistance;
            _azimuthRad = _interiorSign > 0 ? Math.PI : 0.0;
            _elevationRad = 0.0;
            UpdateCamera();
        }

        private void BtnTop_Click(object sender, RoutedEventArgs e)
        {
            _target = new Point3D(0, 0, 0);
            _distance = _defaultDistance;
            _azimuthRad = _interiorSign > 0 ? 0.0 : Math.PI;
            _elevationRad = 1.48;
            UpdateCamera();
        }

        private void BtnLeft_Click(object sender, RoutedEventArgs e)
        {
            _target = new Point3D(0, 0, 0);
            _distance = _defaultDistance;
            _azimuthRad = -Math.PI / 2.0;
            _elevationRad = 0.05;
            UpdateCamera();
        }

        private void BtnRight_Click(object sender, RoutedEventArgs e)
        {
            _target = new Point3D(0, 0, 0);
            _distance = _defaultDistance;
            _azimuthRad = Math.PI / 2.0;
            _elevationRad = 0.05;
            UpdateCamera();
        }

        private void BtnFit_Click(object sender, RoutedEventArgs e) => SetPresetIso();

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
                RebuildScene3D(_lastState);
        }

        private void ChkShowCg_Click(object sender, RoutedEventArgs e)
        {
            if (_lastState != null)
                RebuildScene3D(_lastState);
        }

        private void ViewportHost_MouseDown(object sender, MouseButtonEventArgs e)
        {
            bool pickFerrule = IsPickFerruleModeActive();
            bool pickMain = !pickFerrule && IsPickMainModeActive();
            if (e.ChangedButton == MouseButton.Left && (pickFerrule || pickMain))
            {
                SelectableWallFace hitFace = HitTestWallFace(e.GetPosition(MainViewport));
                if (hitFace != null)
                {
                    _hoveredFace = null;
                    if (pickFerrule)
                    {
                        if (TglPickFerruleFace != null) TglPickFerruleFace.IsChecked = false;
                        FerruleFacePicked?.Invoke(hitFace);
                    }
                    else
                    {
                        HostFacePicked?.Invoke(hitFace);
                    }
                    return;
                }
            }

            if (e.ClickCount == 2 && e.ChangedButton == MouseButton.Left)
            {
                SetPresetIso();
                return;
            }

            _lastMousePos = e.GetPosition(ViewportHost);
            _isDragging = true;
            _isPanning = e.ChangedButton == MouseButton.Middle ||
                         (e.ChangedButton == MouseButton.Left && (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
            ViewportHost.CaptureMouse();
        }

        private void ViewportHost_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging)
            {
                bool pickModeActive = IsPickMainModeActive() || IsPickFerruleModeActive();
                if (pickModeActive && _lastState != null)
                {
                    SelectableWallFace hit = HitTestWallFace(e.GetPosition(MainViewport));
                    int prevIdx = _hoveredFace?.FaceIndex ?? -1;
                    int nextIdx = hit?.FaceIndex ?? -1;
                    if (prevIdx != nextIdx)
                    {
                        _hoveredFace = hit;
                        RebuildScene3D(_lastState);
                    }
                }
                else if (_hoveredFace != null && _lastState != null)
                {
                    _hoveredFace = null;
                    RebuildScene3D(_lastState);
                }
                return;
            }

            Point pos = e.GetPosition(ViewportHost);
            double dx = pos.X - _lastMousePos.X;
            double dy = pos.Y - _lastMousePos.Y;
            _lastMousePos = pos;

            if (_isPanning)
            {
                Vector3D look = MainCamera.LookDirection;
                look.Normalize();
                Vector3D right = Vector3D.CrossProduct(look, MainCamera.UpDirection);
                if (right.LengthSquared > 1e-9) right.Normalize();
                Vector3D up = Vector3D.CrossProduct(right, look);
                if (up.LengthSquared > 1e-9) up.Normalize();

                double panScale = _distance * 0.0016;
                _target -= right * (dx * panScale);
                _target += up * (dy * panScale);
            }
            else
            {
                _azimuthRad -= dx * 0.009;
                _elevationRad = Math.Max(-1.48, Math.Min(1.48, _elevationRad + dy * 0.009));
            }

            UpdateCamera();
        }

        private void ViewportHost_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            ViewportHost.ReleaseMouseCapture();
        }

        private void ViewportHost_MouseLeave(object sender, MouseEventArgs e)
        {
            if (_hoveredFace != null && _lastState != null)
            {
                _hoveredFace = null;
                RebuildScene3D(_lastState);
            }
        }

        private void ViewportHost_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            double factor = e.Delta > 0 ? 0.88 : 1.13;
            _distance = Math.Max(0.4, Math.Min(60.0, _distance * factor));
            UpdateCamera();
        }
    }
}
