using System.Collections.Generic;

namespace HT.PrecastModel.Core.Models
{
    /// <summary>
    /// Single Source of Truth consumed by both PreviewCanvasRenderer (2D WPF)
    /// and PrecastPlacementService (3D Revit API).
    /// All coordinates are in millimeters relative to the wall's local (0..L, 0..H) frame.
    /// </summary>
    public sealed class PlacementPlan
    {
        public double WallLengthMm { get; set; }
        public double WallHeightMm { get; set; }
        public double RecessZMm { get; set; }

        public bool PlaceGrout { get; set; }
        public List<double> GroutXMm { get; set; } = new List<double>();

        public bool PlaceVoid { get; set; }
        public List<double> VoidXMm { get; set; } = new List<double>();

        public bool PlaceTopLifter { get; set; }
        public List<double> TopLifterXMm { get; set; } = new List<double>();

        public bool PlaceEdgeLifter { get; set; }
        public EdgeLifterPosition EdgePosition { get; set; }
        public List<double> EdgeLifterZMm { get; set; } = new List<double>();

        public bool PlaceFerrule { get; set; }
        public double FerruleFaceStartMm { get; set; }
        public double FerruleFaceLengthMm { get; set; }
        public double FerruleFaceHeightMm { get; set; }
        public double FerruleCenterZMm { get; set; }
        public List<double> FerruleXMm { get; set; } = new List<double>();

        public bool PlaceBracing { get; set; }
        public double BracingZMm { get; set; }
        public List<double> BracingXMm { get; set; } = new List<double>();

        public bool PlaceFaceLifter { get; set; }
        public List<double> FaceLifterXMm { get; set; } = new List<double>();
        public List<double> FaceLifterZMm { get; set; } = new List<double>();
    }
}
