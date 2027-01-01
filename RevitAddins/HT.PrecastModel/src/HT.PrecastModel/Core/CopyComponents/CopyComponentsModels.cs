using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace HT.PrecastModel.Core.CopyComponents
{
    /// <summary>
    /// Lightweight Revit-independent 3D vector struct for pure math unit testing.
    /// </summary>
    public readonly struct Vec3
    {
        public double X { get; }
        public double Y { get; }
        public double Z { get; }

        public Vec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static readonly Vec3 Zero = new Vec3(0, 0, 0);
        public static readonly Vec3 BasisX = new Vec3(1, 0, 0);
        public static readonly Vec3 BasisY = new Vec3(0, 1, 0);
        public static readonly Vec3 BasisZ = new Vec3(0, 0, 1);

        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

        public Vec3 Normalize()
        {
            double len = Length;
            return len > 1e-12 ? new Vec3(X / len, Y / len, Z / len) : Zero;
        }

        public double Dot(Vec3 other) => X * other.X + Y * other.Y + Z * other.Z;

        public Vec3 Cross(Vec3 o) => new Vec3(
            Y * o.Z - Z * o.Y,
            Z * o.X - X * o.Z,
            X * o.Y - Y * o.X);

        public double DistanceTo(Vec3 o) => (this - o).Length;

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, double s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public static Vec3 operator *(double s, Vec3 a) => new Vec3(a.X * s, a.Y * s, a.Z * s);
    }

    public enum CoordinateMappingMode
    {
        NineZone,
        Center,
        Origin,
        Proportional
    }

    public enum TargetFaceFilter
    {
        All,
        NearFaceOnly,
        FarFaceOnly
    }

    public enum CopyComponentKind
    {
        Other,
        CastInPlate,
        Ferrule,
        Lifter,
        Bracing,
        GroutTube
    }

    public sealed class TargetPlacementOverride
    {
        public long TargetItemId { get; set; }
        public bool Flip180 { get; set; }
        public bool MirrorLeftRight { get; set; }
    }

    /// <summary>
    /// Pure geometric frame for either a Straight Wall/Column or a Curved Arc Wall.
    /// </summary>
    public sealed class CurvilinearFrameMetrics
    {
        public bool IsCurved { get; set; }
        public double ArcRadius { get; set; }
        public Vec3 ArcCenter { get; set; }
        public Vec3 ArcV0 { get; set; }
        public Vec3 ArcT0 { get; set; }
        public double ArcNz { get; set; } = 1.0;
        public double RadialSign { get; set; } = 1.0;

        public Vec3 Wx { get; set; } = Vec3.BasisX;
        public Vec3 Wy { get; set; } = Vec3.BasisY;
        public Vec3 Wz { get; set; } = Vec3.BasisZ;

        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double SpanU => MaxU - MinU;

        public double MinV { get; set; }
        public double MaxV { get; set; }
        public double SpanV => MaxV - MinV;

        public double MinW { get; set; }
        public double MaxW { get; set; }
        public double SpanW => MaxW - MinW;

        public CurvilinearFrameMetrics Clone()
        {
            return new CurvilinearFrameMetrics
            {
                IsCurved = IsCurved,
                ArcRadius = ArcRadius,
                ArcCenter = ArcCenter,
                ArcV0 = ArcV0,
                ArcT0 = ArcT0,
                ArcNz = ArcNz,
                RadialSign = RadialSign,
                Wx = Wx,
                Wy = Wy,
                Wz = Wz,
                MinU = MinU,
                MaxU = MaxU,
                MinV = MinV,
                MaxV = MaxV,
                MinW = MinW,
                MaxW = MaxW
            };
        }
    }

    /// <summary>
    /// Pure-C# snapshot of a single component on a panel (Revit-independent, safe for Modeless WPF).
    /// </summary>
    public sealed class CopyPreviewComponent
    {
        public long ElementId { get; set; }
        public long SymbolId { get; set; }
        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public CopyComponentKind Kind { get; set; } = CopyComponentKind.Other;
        public bool IsCurveBased { get; set; }

        public Vec3 Point { get; set; }
        public Vec3 StartPoint { get; set; }
        public Vec3 EndPoint { get; set; }
        public Vec3 Hand { get; set; } = Vec3.BasisX;
        public Vec3 Normal { get; set; } = Vec3.BasisY;

        public double U { get; set; }
        public double V { get; set; }
        public double W { get; set; }
        public double U2 { get; set; }
        public double W2 { get; set; }
        public double WidthFt { get; set; } = 150.0 / 304.8;
        public double HeightFt { get; set; } = 150.0 / 304.8;
        public bool IsNearFace { get; set; } = true;
    }

    /// <summary>
    /// Pure-C# snapshot of a Source or Target panel for Live 2D CAD Preview and shared math planning.
    /// </summary>
    public sealed class CopyPreviewPanelData
    {
        public long ItemId { get; set; }
        public long HostElementId { get; set; }
        public bool IsAssembly { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsCurved { get; set; }
        public int ArcRadiusMm { get; set; }
        public int LengthMm { get; set; }
        public int HeightMm { get; set; }
        public int ThicknessMm { get; set; }
        public CurvilinearFrameMetrics Frame { get; set; }
        public List<CopyPreviewComponent> Components { get; set; } = new List<CopyPreviewComponent>();
    }

    /// <summary>
    /// Planned 3D placement produced by CopyCoordinateMath.BuildPlannedPlacements.
    /// Used identically by both Live 2D Preview and Revit 3D Execution.
    /// </summary>
    public sealed class PlannedPlacementItem
    {
        public long SourceElementId { get; set; }
        public long SymbolId { get; set; }
        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public CopyComponentKind Kind { get; set; } = CopyComponentKind.Other;
        public bool IsCurveBased { get; set; }
        public bool IsReArrayGenerated { get; set; }

        public Vec3 TargetPoint { get; set; }
        public Vec3 TargetStartPoint { get; set; }
        public Vec3 TargetEndPoint { get; set; }
        public Vec3 TargetHand { get; set; } = Vec3.BasisX;
        public Vec3 TargetNormal { get; set; } = Vec3.BasisY;

        /// <summary>
        /// Projected coordinates in the target panel's ORIGINAL unflipped frame (for 2D Live Preview).
        /// </summary>
        public double TargetU { get; set; }
        public double TargetV { get; set; }
        public double TargetW { get; set; }
        public double TargetU2 { get; set; }
        public double TargetW2 { get; set; }
        public double WidthFt { get; set; } = 150.0 / 304.8;
        public double HeightFt { get; set; } = 150.0 / 304.8;
        public bool IsNearFace { get; set; } = true;
        public bool IsDuplicateWarning { get; set; }
    }

    public sealed class AutoReArrayDelta
    {
        public string Label { get; set; } = string.Empty;
        public CopyComponentKind Kind { get; set; } = CopyComponentKind.Other;
        public int SourceCount { get; set; }
        public int TargetCount { get; set; }
        public int SpacingMm { get; set; }
    }

    public sealed class PlannedPlacementResult
    {
        public List<PlannedPlacementItem> Items { get; set; } = new List<PlannedPlacementItem>();
        public List<AutoReArrayDelta> ReArrayDeltas { get; set; } = new List<AutoReArrayDelta>();
        public int DuplicateWarningCount { get; set; }
        public int FilteredOutByFaceCount { get; set; }
    }

    public sealed class CopyExecutionOptions
    {
        public long SourceItemId { get; set; }
        public bool SourceIsAssembly { get; set; }
        public List<long> SelectedComponentIds { get; set; } = new List<long>();
        public List<(long ItemId, bool IsAssembly)> Targets { get; set; } = new List<(long, bool)>();
        public CoordinateMappingMode Mode { get; set; } = CoordinateMappingMode.NineZone;
        public TargetFaceFilter FaceFilter { get; set; } = TargetFaceFilter.All;
        public bool EnableAutoReArray { get; set; } = false;
        public bool AddToAssembly { get; set; } = true;
        public bool CopyParameters { get; set; } = true;
        public bool SkipDuplicates { get; set; } = true;
        public bool OverwriteDuplicates { get; set; } = false;
        public bool FlipTargetOrientation { get; set; } = false;
        public Dictionary<long, TargetPlacementOverride> TargetOverrides { get; set; } = new Dictionary<long, TargetPlacementOverride>();
    }

    public sealed class CopyTargetDetail
    {
        public string TargetLabel { get; set; } = string.Empty;
        public int Created { get; set; }
        public int Skipped { get; set; }
        public int Overwritten { get; set; }
    }

    public sealed class CopyExecutionSummary
    {
        public string SourceName { get; set; } = string.Empty;
        public int TargetsProcessed { get; set; }
        public int CreatedTotal { get; set; }
        public int SkippedTotal { get; set; }
        public int OverwrittenTotal { get; set; }
        public int ReArrayRowsAdjusted { get; set; }
        public List<string> Errors { get; set; } = new List<string>();
        public List<CopyTargetDetail> Details { get; set; } = new List<CopyTargetDetail>();
        public List<string> LogLines { get; set; } = new List<string>();
        public List<long> CreatedElementIds { get; set; } = new List<long>();
        public Dictionary<long, List<long>> AddedMembersByAssembly { get; set; } = new Dictionary<long, List<long>>();
        public bool IsUndone { get; set; }
        public bool CanUndo => !IsUndone && CreatedElementIds != null && CreatedElementIds.Count > 0;
    }

    public abstract class BindableCopyItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected void OnPropertyChanged(string propName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }

    /// <summary>
    /// UI model representing either a Precast AssemblyInstance or a standalone Wall/Column.
    /// </summary>
    public sealed class HostCandidateItem : BindableCopyItem
    {
        private bool _isSelected;
        private bool _flip180;
        private bool _mirrorLeftRight;
        private string _displayName = string.Empty;

        public long ItemId { get; set; }
        public long HostElementId { get; set; }
        public bool IsAssembly { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsCurved { get; set; }
        public int ArcRadiusMm { get; set; }
        public int LengthMm { get; set; }
        public int HeightMm { get; set; }
        public int ThicknessMm { get; set; }
        public int ComponentCount { get; set; }
        public bool HasComponents => ComponentCount > 0;

        public string DisplayName
        {
            get => _displayName;
            set
            {
                if (_displayName == value) return;
                _displayName = value;
                OnPropertyChanged(nameof(DisplayName));
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
                SelectionChanged?.Invoke();
            }
        }

        public bool Flip180
        {
            get => _flip180;
            set
            {
                if (_flip180 == value) return;
                _flip180 = value;
                OnPropertyChanged(nameof(Flip180));
                OnPropertyChanged(nameof(OrientationSummary));
                OverrideChanged?.Invoke(this);
            }
        }

        public bool MirrorLeftRight
        {
            get => _mirrorLeftRight;
            set
            {
                if (_mirrorLeftRight == value) return;
                _mirrorLeftRight = value;
                OnPropertyChanged(nameof(MirrorLeftRight));
                OnPropertyChanged(nameof(OrientationSummary));
                OverrideChanged?.Invoke(this);
            }
        }

        public string OrientationSummary
        {
            get
            {
                if (_flip180 && _mirrorLeftRight) return "Flip+Mir";
                if (_flip180) return "Flip 180°";
                if (_mirrorLeftRight) return "Mirror";
                return string.Empty;
            }
        }

        public Action SelectionChanged { get; set; }
        public Action<HostCandidateItem> OverrideChanged { get; set; }
    }

    public sealed class ComponentGroupItem : BindableCopyItem
    {
        private bool _isSelected = true;

        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public CopyComponentKind Kind { get; set; } = CopyComponentKind.Other;
        public string GroupKey => $"{FamilyName}||{TypeName}";
        public List<long> ComponentIds { get; set; } = new List<long>();
        public string DisplayName => $"{FamilyName} : {TypeName}   ({ComponentIds.Count} cái)";

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
                SelectionChanged?.Invoke();
            }
        }

        public Action SelectionChanged { get; set; }
    }

    public sealed class SourceInspectionPayload
    {
        public long SourceItemId { get; set; }
        public string InfoBanner { get; set; } = string.Empty;
        public List<ComponentGroupItem> ComponentGroups { get; set; } = new List<ComponentGroupItem>();
        public CopyPreviewPanelData PreviewData { get; set; }
    }
}
