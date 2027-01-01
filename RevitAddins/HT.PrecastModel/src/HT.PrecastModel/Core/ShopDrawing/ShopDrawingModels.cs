using System;
using System.Collections.Generic;
using HT.PrecastModel.Core.AutoDim;

namespace HT.PrecastModel.Core.ShopDrawing
{
    public enum ShopDrawingTabMode
    {
        LayoutOnly = 0,     // Tab 1: Sheet + Views + Schedules + Legends + TitleBlock
        SheetAndAutoDim = 1,// Tab 2: Tab 1 + Auto Dim Pro on PLAN
        FullClone = 2       // Tab 3: Tab 1 + Full Clone 3.0 (2D Details, Groups, Tags, Spots, Dims)
    }

    public enum ExistingSheetPolicy
    {
        FillMissingOnly = 0,
        RebuildFresh = 1
    }

    public enum ViewRoleKind
    {
        PlanAsCast,
        ReinforcementPlan,
        SectionTopDownFull,
        SectionTopDownDetail,
        ElevationSide,
        Other
    }

    public readonly struct Vec3D
    {
        public double X { get; }
        public double Y { get; }
        public double Z { get; }

        public Vec3D(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

        public Vec3D Normalize()
        {
            double len = Length;
            return len > 1e-12 ? new Vec3D(X / len, Y / len, Z / len) : new Vec3D(0, 0, 0);
        }

        public double Dot(Vec3D o) => X * o.X + Y * o.Y + Z * o.Z;

        public Vec3D Cross(Vec3D o) => new Vec3D(
            Y * o.Z - Z * o.Y,
            Z * o.X - X * o.Z,
            X * o.Y - Y * o.X);

        public static Vec3D operator +(Vec3D a, Vec3D b) => new Vec3D(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3D operator -(Vec3D a, Vec3D b) => new Vec3D(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3D operator *(Vec3D a, double s) => new Vec3D(a.X * s, a.Y * s, a.Z * s);
        public static Vec3D operator -(Vec3D a) => new Vec3D(-a.X, -a.Y, -a.Z);
    }

    public sealed class WallFrame3D
    {
        public Vec3D Origin { get; set; }   // Center of wall bounding box in 3D
        public Vec3D Wx { get; set; }       // Along wall length (right when facing AS CAST)
        public Vec3D Wy { get; set; }       // Outward normal of AS CAST face
        public Vec3D Wz { get; set; }       // Vertical up (0, 0, 1)
        public double LengthFt { get; set; }
        public double ThicknessFt { get; set; }
        public double HeightFt { get; set; }
        public double MinWx { get; set; }
        public double MaxWx { get; set; }
        public double MinWy { get; set; }
        public double MaxWy { get; set; }
        public double MinWz { get; set; }
        public double MaxWz { get; set; }
    }

    public sealed class Box2DFt
    {
        public double MinU { get; set; }
        public double MaxU { get; set; }
        public double MinV { get; set; }
        public double MaxV { get; set; }

        public double Width => Math.Max(0.0, MaxU - MinU);
        public double Height => Math.Max(0.0, MaxV - MinV);
        public double CenterU => 0.5 * (MinU + MaxU);
        public double CenterV => 0.5 * (MinV + MaxV);
    }

    public sealed class TemplateViewportInfo
    {
        public long ViewportId { get; set; }
        public long ViewId { get; set; }
        public string ViewName { get; set; } = string.Empty;
        public string NamePrefix { get; set; } = string.Empty; // e.g. "PLAN - ", "A - ", "B - ", "REO - "
        public ViewRoleKind Role { get; set; }
        public int Scale { get; set; } = 40;
        public long ViewTemplateId { get; set; } = -1;
        public string ViewTemplateName { get; set; } = "None";
        public long ViewFamilyTypeId { get; set; } = -1;
        public long ViewportTypeId { get; set; } = -1;
        public string ViewportTypeName { get; set; } = string.Empty;
        public string DetailNumber { get; set; } = string.Empty;
        public string TitleOnSheet { get; set; } = string.Empty;

        // Sheet placement (ft)
        public double BoxCenterX { get; set; }
        public double BoxCenterY { get; set; }
        public double OutlineMinX { get; set; }
        public double OutlineMaxX { get; set; }
        public double OutlineMinY { get; set; }
        public double OutlineMaxY { get; set; }
        public double LabelOffsetX { get; set; }
        public double LabelOffsetY { get; set; }
        public double LabelRelCenterX { get; set; }
        public double LabelRelCenterY { get; set; }
        public double LabelSheetX { get; set; }
        public double LabelSheetY { get; set; }
        public double LabelLineLength { get; set; }

        // CropView state preserved verbatim from template view
        public bool CropBoxActive { get; set; } = true;
        public bool CropBoxVisible { get; set; } = false;
        public int AnnotationCropActive { get; set; } = 0;
        public int SectionCoarserScale { get; set; } = 50;

        // Local 3D projection relative to Template WallFrame3D
        public Vec3D LocalRight { get; set; }
        public Vec3D LocalUp { get; set; }
        public Vec3D LocalViewDir { get; set; }

        // CropBox margins relative to template wall projected onto (Rs, Us)
        public double CropMarginLeftFt { get; set; }
        public double CropMarginRightFt { get; set; }
        public double CropMarginBottomFt { get; set; }
        public double CropMarginTopFt { get; set; }
        // Optional extra left/right viewer callout extent measured on PLAN (Option 4A for Section A)
        public double CalloutExtraLeftFt { get; set; }
        public double CalloutExtraRightFt { get; set; }
        // True if this local detail view (e.g. Section B) frames Cast-In Plates (CP1) in the template
        public bool DetailFramesCastInPlate { get; set; }
        public double CropWidthFt { get; set; }
        public double CropHeightFt { get; set; }
        public bool IsLocalDetailCrop { get; set; } // e.g. Section B 1:10 (< 70% wall span)
        public double DetailAnchorNormU { get; set; } // 0 = left edge, 0.5 = center, 1 = right edge
        public double DetailAnchorNormV { get; set; }

        // Cut plane relative position along LocalViewDir (normalized 0..1 across wall span along viewDir, plus offset)
        public double CutPlaneNormAlongViewDir { get; set; } = 0.5;
        public double CutPlaneOffsetFt { get; set; }
        public double FarClipOffsetFt { get; set; } = 1.0;
        public bool IsSelected { get; set; } = true;
    }

    public sealed class TemplateLegendInfo
    {
        public long ViewportId { get; set; }
        public long LegendViewId { get; set; }
        public string LegendName { get; set; } = string.Empty;
        public long ViewportTypeId { get; set; } = -1;
        public double BoxCenterX { get; set; }
        public double BoxCenterY { get; set; }
        public double OutlineMinX { get; set; }
        public double OutlineMaxX { get; set; }
        public double OutlineMinY { get; set; }
        public double OutlineMaxY { get; set; }
        public bool IsSelected { get; set; } = true;
    }

    public sealed class TemplateScheduleInfo
    {
        public long SheetInstanceId { get; set; }
        public long ScheduleViewId { get; set; }
        public string ScheduleName { get; set; } = string.Empty;
        public string TitleOnSheet { get; set; } = string.Empty;
        public string HeaderTitle { get; set; } = string.Empty;
        public long CategoryIdValue { get; set; } = -1; // -1 = PartList (MultiCategory), -2000011 = OST_Walls
        public bool IsPartList => CategoryIdValue == -1;
        public bool IsMaterialTakeoff { get; set; }
        public bool IsAssemblySchedule { get; set; } = true;
        public long ViewTemplateId { get; set; } = -1;
        public string ViewTemplateName { get; set; } = "None";
        public List<double> ColumnWidthsFt { get; } = new List<double>();
        public double PointX { get; set; }
        public double PointY { get; set; }
        public double ApproxWidthFt { get; set; } = 0.35;
        public double ApproxHeightFt { get; set; } = 0.25;
        public bool IsSelected { get; set; } = true;
    }

    public sealed class SheetTemplateSnapshot
    {
        public long SheetId { get; set; }
        public string SheetNumber { get; set; } = string.Empty;
        public string SheetName { get; set; } = string.Empty;
        public long AssemblyId { get; set; } = -1;
        public string AssemblyName { get; set; } = string.Empty;

        public long TitleBlockTypeId { get; set; } = -1;
        public string TitleBlockLabel { get; set; } = string.Empty;
        public double SheetMinX { get; set; }
        public double SheetMaxX { get; set; } = 1.378; // A3 ~420 mm
        public double SheetMinY { get; set; }
        public double SheetMaxY { get; set; } = 0.974; // A3 ~297 mm

        public Dictionary<string, int> TitleBlockYesNoFlags { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> TitleBlockIntParams { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, double> TitleBlockDoubleParams { get; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> TitleBlockStringParams { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public WallFrame3D WallFrame { get; set; }

        public List<TemplateViewportInfo> Viewports { get; } = new List<TemplateViewportInfo>();
        public List<TemplateLegendInfo> Legends { get; } = new List<TemplateLegendInfo>();
        public List<TemplateScheduleInfo> Schedules { get; } = new List<TemplateScheduleInfo>();

        public string SummaryText =>
            $"{Viewports.Count} Views  |  {Schedules.Count} Schedules  |  {Legends.Count} Legends  |  {TitleBlockLabel}";
    }

    public sealed class AssemblyTargetItem
    {
        public long AssemblyId { get; set; }
        public string AssemblyName { get; set; } = string.Empty;
        public long ExistingSheetId { get; set; } = -1;
        public string ExistingSheetNumber { get; set; } = string.Empty;
        public int ExistingViewCount { get; set; }
        public int ExistingScheduleCount { get; set; }
        public int MemberCount { get; set; }
        public bool HasWall { get; set; }
        public bool IsChecked { get; set; }
        public bool HasCustomLayout { get; set; }

        public bool HasSheet => ExistingSheetId > 0;
        public bool IsIncomplete => !HasSheet || ExistingViewCount < 4 || ExistingScheduleCount < 2;
        public string StatusBadge
        {
            get
            {
                string baseBadge = !HasSheet
                    ? "Chưa có Sheet"
                    : (IsIncomplete ? $"Thiếu ({ExistingViewCount}V / {ExistingScheduleCount}S)" : $"Đủ ({ExistingViewCount}V / {ExistingScheduleCount}S)");
                return HasCustomLayout ? $"{baseBadge} • ✎" : baseBadge;
            }
        }
    }

    public sealed class ShopDrawingRunOptions
    {
        public ShopDrawingTabMode Mode { get; set; } = ShopDrawingTabMode.LayoutOnly;
        public ExistingSheetPolicy ExistingPolicy { get; set; } = ExistingSheetPolicy.FillMissingOnly;
        public long TemplateSheetId { get; set; }
        public List<long> TargetAssemblyIds { get; } = new List<long>();

        // Tab 1 options (shared across all 3 tabs)
        public bool IncludeViews { get; set; } = true;
        public bool IncludeSchedules { get; set; } = true;
        public bool IncludeLegends { get; set; } = true;
        public bool CopyTitleBlockFlags { get; set; } = true;
        public bool SyncDetailNumbers { get; set; } = true;
        public HashSet<long> SelectedTemplateViewIds { get; set; }
        public HashSet<long> SelectedTemplateScheduleIds { get; set; }
        public HashSet<long> SelectedTemplateLegendIds { get; set; }

        // Tab 1 (LayoutOnly) per-assembly interactive overrides (Section cut plane/crop + A3 Sheet drag)
        public Dictionary<long, AssemblyLayoutOverride> AssemblyOverrides { get; } = new Dictionary<long, AssemblyLayoutOverride>();

        // Tab 2 options (Auto Dim Pro)
        public AutoDimSettings AutoDimSettings { get; set; } = new AutoDimSettings();
        public long? AutoDimStyleId { get; set; }
        public long? AutoDimOverallStyleId { get; set; }
        public long? AutoDimRedStyleId { get; set; }
        public long? AutoDimSpotTopId { get; set; }
        public long? AutoDimSpotBottomId { get; set; }

        // Tab 3 options (Full Clone 3.0)
        public bool Clone2DDetailsAndGroups { get; set; } = true;
        public bool CloneDimensions { get; set; } = true;
        public bool CloneSpotElevations { get; set; } = true;
        public bool CloneIndependentTags { get; set; } = true;
        public bool ResyncViewportsAfterClone { get; set; } = true;
        public bool CleanExistingAnnotations { get; set; } = false;
        public bool FlipViewDirection { get; set; } = false;
    }

    public sealed class AssemblyRunResultItem
    {
        public long AssemblyId { get; set; }
        public string AssemblyName { get; set; } = string.Empty;
        public long SheetId { get; set; } = -1;
        public string SheetNumber { get; set; } = string.Empty;
        public bool Success { get; set; }
        public int ViewsCreated { get; set; }
        public int SchedulesCreated { get; set; }
        public int LegendsPlaced { get; set; }
        public int AutoDimsCreated { get; set; }
        public int Cloned2DCount { get; set; }
        public int ClonedDimsCount { get; set; }
        public int ClonedTagsCount { get; set; }
        public int ClonedSpotsCount { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public sealed class SectionPlacementOverride
    {
        public long TemplateViewId { get; set; }
        public double? CutPlaneNormAlongViewDir { get; set; } // 0 = top, 1 = bottom for top-down ViewDir=(0,0,-1)
        public double? DetailAnchorNormU { get; set; }        // 0 = left edge, 0.5 = center, 1 = right edge
        public double? DetailCropWidthFt { get; set; }        // optional custom local detail crop width (ft)

        public SectionPlacementOverride Clone() => new SectionPlacementOverride
        {
            TemplateViewId = TemplateViewId,
            CutPlaneNormAlongViewDir = CutPlaneNormAlongViewDir,
            DetailAnchorNormU = DetailAnchorNormU,
            DetailCropWidthFt = DetailCropWidthFt
        };
    }

    public sealed class ViewportSheetOverride
    {
        public long TemplateViewId { get; set; }
        public double DeltaSheetXFt { get; set; }
        public double DeltaSheetYFt { get; set; }

        public ViewportSheetOverride Clone() => new ViewportSheetOverride
        {
            TemplateViewId = TemplateViewId,
            DeltaSheetXFt = DeltaSheetXFt,
            DeltaSheetYFt = DeltaSheetYFt
        };
    }

    public sealed class ScheduleSheetOverride
    {
        public long TemplateScheduleViewId { get; set; }
        public double DeltaSheetXFt { get; set; }
        public double DeltaSheetYFt { get; set; }

        public ScheduleSheetOverride Clone() => new ScheduleSheetOverride
        {
            TemplateScheduleViewId = TemplateScheduleViewId,
            DeltaSheetXFt = DeltaSheetXFt,
            DeltaSheetYFt = DeltaSheetYFt
        };
    }

    public sealed class AssemblyLayoutOverride
    {
        public long AssemblyId { get; set; }
        public Dictionary<long, SectionPlacementOverride> SectionOverrides { get; } = new Dictionary<long, SectionPlacementOverride>();
        public Dictionary<long, ViewportSheetOverride> ViewportOverrides { get; } = new Dictionary<long, ViewportSheetOverride>();
        public Dictionary<long, ScheduleSheetOverride> ScheduleOverrides { get; } = new Dictionary<long, ScheduleSheetOverride>();

        public bool HasAnyOverride =>
            SectionOverrides.Count > 0 ||
            ViewportOverrides.Count > 0 ||
            ScheduleOverrides.Count > 0;

        public AssemblyLayoutOverride CloneForAssembly(long newAssemblyId)
        {
            var copy = new AssemblyLayoutOverride { AssemblyId = newAssemblyId };
            foreach (var kv in SectionOverrides) copy.SectionOverrides[kv.Key] = kv.Value.Clone();
            foreach (var kv in ViewportOverrides) copy.ViewportOverrides[kv.Key] = kv.Value.Clone();
            foreach (var kv in ScheduleOverrides) copy.ScheduleOverrides[kv.Key] = kv.Value.Clone();
            return copy;
        }
    }

    public enum PreviewAccessoryKind
    {
        Other = 0,
        CastInPlate,
        GroutTube,
        VoidTube,
        Ferrule,
        Lifter,
        Bracing
    }

    public sealed class PreviewAccessoryItem
    {
        public PreviewAccessoryKind Kind { get; set; }
        public double MinU { get; set; } // ft relative to wall MinU (0..LengthFt)
        public double MaxU { get; set; }
        public double MinV { get; set; } // ft relative to wall MinV (0..HeightFt)
        public double MaxV { get; set; }
        public double CenterU => 0.5 * (MinU + MaxU);
        public double CenterV => 0.5 * (MinV + MaxV);
        public string Label { get; set; } = string.Empty;
    }

    public enum WallGeometryKind
    {
        Straight = 0,
        Curved = 1,
        SkewedBent = 2
    }

    /// <summary>
    /// Lightweight, pure-C# elevation geometry snapshot of a target Assembly (zero Revit objects)
    /// used by Tab 1 Live View so users can drag Section A / B directly onto real panel features.
    /// Coordinates are in feet relative to the panel's bottom-left outer corner (0..LengthFt, 0..HeightFt).
    /// </summary>
    public sealed class AssemblyElevationPreviewData
    {
        public long AssemblyId { get; set; }
        public string AssemblyName { get; set; } = string.Empty;
        public WallGeometryKind WallKind { get; set; } = WallGeometryKind.Straight;
        public double CurvedRadiusMm { get; set; }
        public double CurvedSweepDeg { get; set; }
        public double BendAngleDeg { get; set; }

        public string WallKindBadge => WallKind switch
        {
            WallGeometryKind.Curved => $"CURVED  R={CurvedRadiusMm:0}mm • {CurvedSweepDeg:0.#}°",
            WallGeometryKind.SkewedBent => $"BENT / SKEWED  {BendAngleDeg:0.#}°",
            _ => string.Empty
        };

        public double LengthFt { get; set; }
        public double HeightFt { get; set; }
        public double ThicknessFt { get; set; }
        public double LengthMm => LengthFt * 304.8;
        public double HeightMm => HeightFt * 304.8;
        public double ThicknessMm => ThicknessFt * 304.8;

        // Optional inner bevel line X offsets (ft from left=0) when front face is narrower than outer envelope
        public double FrontFaceMinU { get; set; }
        public double FrontFaceMaxU { get; set; }

        // Interior vertical fold-crease lines (ft from left=0) for bent/skewed dual-wing panels
        public List<double> FoldCreaseUOffsetsFt { get; } = new List<double>();

        public List<Box2DFt> Openings { get; } = new List<Box2DFt>();
        public List<Box2DFt> Recesses { get; } = new List<Box2DFt>();
        public List<PreviewAccessoryItem> Accessories { get; } = new List<PreviewAccessoryItem>();
    }

    public sealed class ShopDrawingRunReport
    {
        public bool OverallSuccess { get; set; }
        public ShopDrawingTabMode Mode { get; set; }
        public double ElapsedSeconds { get; set; }
        public List<AssemblyRunResultItem> Items { get; } = new List<AssemblyRunResultItem>();
        public string Summary { get; set; } = string.Empty;
    }
}
