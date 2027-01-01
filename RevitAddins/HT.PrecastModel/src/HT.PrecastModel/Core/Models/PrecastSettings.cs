using System;
using System.Globalization;
using System.Runtime.Serialization;

namespace HT.PrecastModel.Core.Models
{
    public enum EdgeLifterPosition
    {
        Left = 0,
        Right = 1,
        Both = 2
    }

    public enum HostFaceMode
    {
        FrontInteriorFace = 0,
        EdgeTopBottomFace = 1,
        BackExteriorFace = 2,
        CustomPickedFace = 3
    }

    /// <summary>
    /// Persistent settings matching 1:1 with %APPDATA%\HT_Tool\Precast_Model.json
    /// created by the original pyRevit tool.
    /// </summary>
    [DataContract]
    public sealed class PrecastSettings
    {
        [DataMember(Name = "grout_fs")]
        public string GroutFamilyName { get; set; } = string.Empty;

        [DataMember(Name = "void_fs")]
        public string VoidFamilyName { get; set; } = string.Empty;

        [DataMember(Name = "top_lifter_fs")]
        public string TopLifterFamilyName { get; set; } = string.Empty;

        [DataMember(Name = "edge_lifter_fs")]
        public string EdgeLifterFamilyName { get; set; } = string.Empty;

        [DataMember(Name = "face_lifter_fs", IsRequired = false, EmitDefaultValue = false)]
        public string FaceLifterFamilyName { get; set; } = string.Empty;

        [DataMember(Name = "ferrule_fs")]
        public string FerruleFamilyName { get; set; } = string.Empty;

        [DataMember(Name = "bracing_fs")]
        public string BracingFamilyName { get; set; } = string.Empty;

        [DataMember(Name = "chk_grout")]
        public bool PlaceGrout { get; set; } = true;

        [DataMember(Name = "chk_void")]
        public bool PlaceVoid { get; set; } = true;

        [DataMember(Name = "chk_top_lifter")]
        public bool PlaceTopLifter { get; set; } = true;

        [DataMember(Name = "chk_edge_lifter")]
        public bool PlaceEdgeLifter { get; set; } = true;

        [DataMember(Name = "chk_face_lifter", IsRequired = false, EmitDefaultValue = false)]
        public bool PlaceFaceLifter { get; set; } = false;

        [DataMember(Name = "chk_ferrule")]
        public bool PlaceFerrule { get; set; } = true;

        [DataMember(Name = "chk_bracing")]
        public bool PlaceBracing { get; set; } = true;

        [DataMember(Name = "chk_grout_equal")]
        public bool GroutEqualEdge { get; set; }

        [DataMember(Name = "chk_void_equal")]
        public bool VoidEqualEdge { get; set; }

        [DataMember(Name = "grout_edge_l")]
        public string GroutEdgeLeft { get; set; } = "150";

        [DataMember(Name = "grout_edge_r")]
        public string GroutEdgeRight { get; set; } = "150";

        [DataMember(Name = "void_edge_l")]
        public string VoidEdgeLeft { get; set; } = "150";

        [DataMember(Name = "void_edge_r")]
        public string VoidEdgeRight { get; set; } = "150";

        [DataMember(Name = "chk_top_custom")]
        public bool TopLifterCustom { get; set; }

        [DataMember(Name = "chk_edge_custom")]
        public bool EdgeLifterCustom { get; set; }

        [DataMember(Name = "top_custom_dist")]
        public string TopLifterCustomDist { get; set; } = "900";

        [DataMember(Name = "edge_custom_dist")]
        public string EdgeLifterCustomDist { get; set; } = "1200";

        [DataMember(Name = "top_custom_qty")]
        public string TopLifterCustomQty { get; set; } = "2";

        [DataMember(Name = "edge_custom_qty")]
        public string EdgeLifterCustomQty { get; set; } = "2";

        [DataMember(Name = "chk_face_custom_x", IsRequired = false, EmitDefaultValue = false)]
        public bool FaceLifterCustomX { get; set; }

        [DataMember(Name = "face_custom_qty_x", IsRequired = false, EmitDefaultValue = false)]
        public string FaceLifterCustomQtyX { get; set; } = "2";

        [DataMember(Name = "face_custom_dist_x", IsRequired = false, EmitDefaultValue = false)]
        public string FaceLifterCustomDistX { get; set; } = "900";

        [DataMember(Name = "chk_face_custom_z", IsRequired = false, EmitDefaultValue = false)]
        public bool FaceLifterCustomZ { get; set; }

        [DataMember(Name = "face_custom_qty_z", IsRequired = false, EmitDefaultValue = false)]
        public string FaceLifterCustomQtyZ { get; set; } = "2";

        [DataMember(Name = "face_custom_dist_z", IsRequired = false, EmitDefaultValue = false)]
        public string FaceLifterCustomDistZ { get; set; } = "700";

        [DataMember(Name = "face_offset_z", IsRequired = false, EmitDefaultValue = false)]
        public string FaceLifterOffsetZ { get; set; } = "0";

        [DataMember(Name = "chk_brace_custom")]
        public bool BracingCustom { get; set; }

        [DataMember(Name = "chk_brace_height_custom")]
        public bool BracingHeightCustom { get; set; }

        [DataMember(Name = "brace_custom_qty")]
        public string BracingCustomQty { get; set; } = "2";

        [DataMember(Name = "brace_custom_dist")]
        public string BracingCustomDist { get; set; } = "900";

        [DataMember(Name = "brace_custom_height")]
        public string BracingCustomHeight { get; set; } = "1500";

        [DataMember(Name = "grout_offset")]
        public string GroutOffset { get; set; } = "0";

        [DataMember(Name = "void_offset")]
        public string VoidOffset { get; set; } = "0";

        [DataMember(Name = "top_lifter_offset")]
        public string TopLifterOffset { get; set; } = "0";

        [DataMember(Name = "edge_lifter_offset")]
        public string EdgeLifterOffset { get; set; } = "0";

        [DataMember(Name = "ferrule_offset")]
        public string FerruleOffset { get; set; } = "0";

        [DataMember(Name = "grout_qty")]
        public string GroutQty { get; set; } = "5";

        [DataMember(Name = "grout_spacing")]
        public string GroutSpacing { get; set; } = "600";

        [DataMember(Name = "void_qty")]
        public string VoidQty { get; set; } = "5";

        [DataMember(Name = "void_spacing")]
        public string VoidSpacing { get; set; } = "600";

        [DataMember(Name = "ferrule_start")]
        public string FerruleStart { get; set; } = "150";

        [DataMember(Name = "ferrule_end")]
        public string FerruleEnd { get; set; } = "150";

        [DataMember(Name = "ferrule_spacing")]
        public string FerruleSpacing { get; set; } = "600";

        [DataMember(Name = "prop_param")]
        public string PropParamName { get; set; } = "Prop Height";

        [DataMember(Name = "edge_pos")]
        public int EdgePositionIndex { get; set; }

        [DataMember(Name = "host_face_mode", IsRequired = false, EmitDefaultValue = false)]
        public int HostFaceModeIndex { get; set; }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            FaceLifterFamilyName = string.Empty;
            PlaceFaceLifter = false;
            FaceLifterCustomX = false;
            FaceLifterCustomQtyX = "2";
            FaceLifterCustomDistX = "900";
            FaceLifterCustomZ = false;
            FaceLifterCustomQtyZ = "2";
            FaceLifterCustomDistZ = "700";
            FaceLifterOffsetZ = "0";
        }

        public EdgeLifterPosition EdgePosition =>
            EdgePositionIndex switch
            {
                1 => EdgeLifterPosition.Right,
                2 => EdgeLifterPosition.Both,
                _ => EdgeLifterPosition.Left
            };

        public HostFaceMode HostFace =>
            HostFaceModeIndex switch
            {
                1 => HostFaceMode.EdgeTopBottomFace,
                2 => HostFaceMode.BackExteriorFace,
                3 => HostFaceMode.CustomPickedFace,
                _ => HostFaceMode.FrontInteriorFace
            };

        public static double ParseDoubleOrDefault(string raw, double fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;
            var normalized = raw.Trim().Replace(',', '.');
            return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var val)
                ? val
                : fallback;
        }

        public static int ParseIntOrDefault(string raw, int fallback)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return fallback;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val)
                ? val
                : fallback;
        }

        public static bool TryParseStrictDouble(string raw, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            var normalized = raw.Trim().Replace(',', '.');
            return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value);
        }

        public static bool TryParseStrictInt(string raw, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        public PrecastSettings Clone()
        {
            return (PrecastSettings)MemberwiseClone();
        }
    }
}
