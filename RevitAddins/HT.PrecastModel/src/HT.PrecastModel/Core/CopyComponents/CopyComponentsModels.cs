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
        Origin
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

    public sealed class CopyExecutionOptions
    {
        public long SourceItemId { get; set; }
        public bool SourceIsAssembly { get; set; }
        public List<long> SelectedComponentIds { get; set; } = new List<long>();
        public List<(long ItemId, bool IsAssembly)> Targets { get; set; } = new List<(long, bool)>();
        public CoordinateMappingMode Mode { get; set; } = CoordinateMappingMode.NineZone;
        public bool AddToAssembly { get; set; } = true;
        public bool CopyParameters { get; set; } = true;
        public bool SkipDuplicates { get; set; } = true;
        public bool OverwriteDuplicates { get; set; } = false;
        public bool FlipTargetOrientation { get; set; } = false;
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
        public List<string> Errors { get; set; } = new List<string>();
        public List<CopyTargetDetail> Details { get; set; } = new List<CopyTargetDetail>();
        public List<string> LogLines { get; set; } = new List<string>();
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

        public Action SelectionChanged { get; set; }
    }

    public sealed class ComponentGroupItem : BindableCopyItem
    {
        private bool _isSelected = true;

        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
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
            }
        }
    }

    public sealed class SourceInspectionPayload
    {
        public long SourceItemId { get; set; }
        public string InfoBanner { get; set; } = string.Empty;
        public List<ComponentGroupItem> ComponentGroups { get; set; } = new List<ComponentGroupItem>();
    }
}
