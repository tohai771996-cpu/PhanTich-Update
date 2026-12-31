using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace HT.PrecastModel.Core.AutoDim
{
    public enum AutoDimFamilyCategory
    {
        VoidTube,
        GroutTube,
        BracingFerrule,
        StandardFerrule,
        Lifter,
        CastInPlate,
        Generic
    }

    public enum DimChainOrientation
    {
        Horizontal,
        Vertical,
        Diagonal
    }

    public enum DimChainZone
    {
        Top,
        Bottom,
        Left,
        Right,
        Internal,
        Opening,
        DummyJoint,
        Recess,
        Overall,
        Diagonal
    }

    public readonly struct Point2DFt
    {
        public double U { get; }
        public double V { get; }

        public Point2DFt(double u, double v)
        {
            U = u;
            V = v;
        }
    }

    public sealed class ScannedOpening2D
    {
        public List<Point2DFt> Polygon { get; } = new List<Point2DFt>();
        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }
        public double CenterU => 0.5 * (MinU + MaxU);
        public double CenterV => 0.5 * (MinV + MaxV);
        public double WidthMm => Math.Abs(MaxU - MinU) * 304.8;
        public double HeightMm => Math.Abs(MaxV - MinV) * 304.8;
    }

    public sealed class ScannedDummyJoint2D
    {
        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }
        public bool IsVertical { get; set; } = true;
        public string FaceSide { get; set; } = "FF"; // "FF" (Far Face) or "NF" (Near Face)
        public double CenterU => 0.5 * (MinU + MaxU);
        public double CenterV => 0.5 * (MinV + MaxV);
        public double WidthMm => Math.Abs(MaxU - MinU) * 304.8;
        public double HeightMm => Math.Abs(MaxV - MinV) * 304.8;
    }

    public sealed class ScannedWallRecess2D
    {
        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }
        public double DepthMm { get; set; }
        public string FaceSide { get; set; } = "NF";
        public double CenterU => 0.5 * (MinU + MaxU);
        public double CenterV => 0.5 * (MinV + MaxV);
        public double WidthMm => Math.Abs(MaxU - MinU) * 304.8;
        public double HeightMm => Math.Abs(MaxV - MinV) * 304.8;
    }

    public sealed class ScannedElement2D
    {
        public long ElementIdValue { get; set; }
        public string FamilyName { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public AutoDimFamilyCategory Category { get; set; }
        public double U { get; set; }
        public double V { get; set; }
        public double? UMin { get; set; }
        public double? UMax { get; set; }
        public double? VMin { get; set; }
        public double? VMax { get; set; }
        public double WidthFt { get; set; }
        public double HeightFt { get; set; }
        public bool IsTube => Category == AutoDimFamilyCategory.VoidTube || Category == AutoDimFamilyCategory.GroutTube;
        public bool IsPlate => Category == AutoDimFamilyCategory.CastInPlate;
    }

    public sealed class ScannedFamilyGroup
    {
        public string FamilyName { get; set; } = string.Empty;
        public AutoDimFamilyCategory Category { get; set; }
        public string ColorHex { get; set; } = "#0284C7";
        public List<long> ElementIds { get; } = new List<long>();
        public int Count => ElementIds.Count;
        public bool IsChecked { get; set; } = true;
    }

    public sealed class ScannedWallModel
    {
        public long ViewIdValue { get; set; }
        public string ViewName { get; set; } = string.Empty;
        public string AssemblyName { get; set; } = "None";
        public long WallIdValue { get; set; }
        public int ViewScale { get; set; } = 20;

        public List<Point2DFt> WallOuterLoop { get; } = new List<Point2DFt>();
        public List<ScannedOpening2D> Openings { get; } = new List<ScannedOpening2D>();
        public List<ScannedDummyJoint2D> DummyJoints { get; } = new List<ScannedDummyJoint2D>();
        public List<ScannedWallRecess2D> Recesses { get; } = new List<ScannedWallRecess2D>();
        public List<ScannedElement2D> Elements { get; } = new List<ScannedElement2D>();
        public List<ScannedFamilyGroup> FamilyGroups { get; } = new List<ScannedFamilyGroup>();
        public List<long> AllScannedElementIds { get; } = new List<long>();

        public double WallMinU { get; set; }
        public double WallMaxU { get; set; }
        public double WallMinV { get; set; }
        public double WallMaxV { get; set; }

        public double WallWidthMm => Math.Max(0.0, (WallMaxU - WallMinU) * 304.8);
        public double WallHeightMm => Math.Max(0.0, (WallMaxV - WallMinV) * 304.8);
        public bool HasWall => WallOuterLoop.Count >= 3 && WallWidthMm > 1.0 && WallHeightMm > 1.0;
    }

    public sealed class DimSegmentModel
    {
        public double StartFt { get; set; }
        public double EndFt { get; set; }
        public double LengthMm => Math.Abs(EndFt - StartFt) * 304.8;
        public bool IsTight => LengthMm > 0.5 && LengthMm < 85.0;
    }

    public sealed class DimChainModel
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string FamilyName { get; set; } = string.Empty;
        public DimChainOrientation Orientation { get; set; }
        public DimChainZone Zone { get; set; }
        public string ColorHex { get; set; } = "#0284C7";
        public bool IsBold { get; set; }
        public int LayerIndex { get; set; }

        /// <summary>
        /// For Horizontal chains: V position of dimension line (ft).
        /// For Vertical chains: U position of dimension line (ft).
        /// </summary>
        public double LineCoordFt { get; set; }

        /// <summary>
        /// Wall anchor coordinate for drawing witness lines (V for Horizontal, U for Vertical).
        /// </summary>
        public double AnchorCoordFt { get; set; }

        public List<double> TickCoordsFt { get; } = new List<double>();
        public List<DimSegmentModel> Segments { get; } = new List<DimSegmentModel>();

        // Diagonal endpoints
        public Point2DFt DiagStart { get; set; }
        public Point2DFt DiagEnd { get; set; }
        public double DiagLengthMm => Math.Sqrt(
            Math.Pow(DiagEnd.U - DiagStart.U, 2) + Math.Pow(DiagEnd.V - DiagStart.V, 2)) * 304.8;
    }

    public sealed class SpotElevationModel
    {
        public string Label { get; set; } = string.Empty;
        public string TypeName { get; set; } = string.Empty;
        public bool IsTop { get; set; }
        public double AnchorU { get; set; }
        public double AnchorV { get; set; }
        public double BendU { get; set; }
        public double EndU { get; set; }
        public double ElevationMm { get; set; }
    }

    public sealed class AutoDimLayoutPlan
    {
        public List<DimChainModel> Chains { get; } = new List<DimChainModel>();
        public List<SpotElevationModel> Spots { get; } = new List<SpotElevationModel>();

        public double BoundsMinU { get; set; }
        public double BoundsMaxU { get; set; }
        public double BoundsMinV { get; set; }
        public double BoundsMaxV { get; set; }

        public int TightSegmentCount { get; set; }
        public int TotalDimensionChains => Chains.Count;
    }

    [DataContract]
    public sealed class AutoDimSettings
    {
        [DataMember(Name = "top_offset")] public double TopOffsetMm { get; set; } = 450.0;
        [DataMember(Name = "bottom_offset")] public double BottomOffsetMm { get; set; } = 450.0;
        [DataMember(Name = "left_offset")] public double LeftOffsetMm { get; set; } = 600.0;
        [DataMember(Name = "layer_spacing")] public double LayerSpacingMm { get; set; } = 250.0;

        [DataMember(Name = "include_overall")] public bool IncludeOverall { get; set; } = true;
        [DataMember(Name = "include_diagonal")] public bool IncludeDiagonal { get; set; } = true;
        [DataMember(Name = "include_openings")] public bool IncludeOpenings { get; set; } = true;
        [DataMember(Name = "include_dummy_joints")] public bool IncludeDummyJoints { get; set; } = true;
        [DataMember(Name = "include_recesses")] public bool IncludeRecesses { get; set; } = true;
        [DataMember(Name = "spot_elev_top")] public bool SpotElevTop { get; set; } = true;
        [DataMember(Name = "spot_elev_bottom")] public bool SpotElevBottom { get; set; } = true;

        [DataMember(Name = "dim_type_name")] public string DimTypeName { get; set; } = string.Empty;
        [DataMember(Name = "spot_type_top_name")] public string SpotTypeTopName { get; set; } = string.Empty;
        [DataMember(Name = "spot_type_bottom_name")] public string SpotTypeBottomName { get; set; } = string.Empty;

        [DataMember(Name = "dark_blueprint")] public bool DarkBlueprint { get; set; } = false;
        [DataMember(Name = "auto_scan_on_view_switch")] public bool AutoScanOnViewSwitch { get; set; } = true;

        [DataMember(Name = "family_checked")] public Dictionary<string, bool> FamilyChecked { get; set; } = new Dictionary<string, bool>();
    }
}
