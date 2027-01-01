using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.ShopDrawing;
using HT.PrecastModel.Revit.AutoDim;

namespace HT.PrecastModel.Revit.ShopDrawing
{
    public sealed class SheetPickItem
    {
        public long SheetId { get; set; }
        public string SheetNumber { get; set; } = string.Empty;
        public string SheetName { get; set; } = string.Empty;
        public int ViewportCount { get; set; }
        public int ScheduleCount { get; set; }
        public string DisplayLabel => $"{SheetNumber} — {SheetName} ({ViewportCount}V, {ScheduleCount}S)";
        public override string ToString() => DisplayLabel;
    }

    /// <summary>
    /// Analyzes a reference Precast Shop Drawing Sheet (e.g. L1P010) and builds a complete
    /// geometric + metadata snapshot for Tabs 1, 2, and 3, plus lists target Assemblies.
    /// </summary>
    public static class SheetTemplateAnalyzer
    {
        public static List<SheetPickItem> GetAvailableTemplateSheets(Document doc)
        {
            var list = new List<SheetPickItem>();
            if (doc == null) return list;

            var sheets = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .Where(s => !s.IsPlaceholder)
                .ToList();

            var schedCountBySheet = new Dictionary<long, int>();
            foreach (ScheduleSheetInstance ssi in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (ssi.IsTitleblockRevisionSchedule) continue;
                long sid = ssi.OwnerViewId.Value;
                schedCountBySheet[sid] = schedCountBySheet.TryGetValue(sid, out int c) ? c + 1 : 1;
            }

            foreach (ViewSheet s in sheets)
            {
                int vpCount = s.GetAllViewports().Count;
                int scCount = schedCountBySheet.TryGetValue(s.Id.Value, out int c) ? c : 0;
                if (vpCount == 0 && scCount == 0) continue;
                list.Add(new SheetPickItem
                {
                    SheetId = s.Id.Value,
                    SheetNumber = s.SheetNumber ?? string.Empty,
                    SheetName = s.Name ?? string.Empty,
                    ViewportCount = vpCount,
                    ScheduleCount = scCount
                });
            }

            return list
                .OrderByDescending(x => string.Equals(x.SheetNumber, "L1P010", StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => x.ViewportCount + x.ScheduleCount)
                .ThenBy(x => x.SheetNumber, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static List<AssemblyTargetItem> GetTargetAssemblies(Document doc)
        {
            var results = new List<AssemblyTargetItem>();
            if (doc == null) return results;

            var sheetByAsmId = new Dictionary<long, ViewSheet>();
            var schedCountBySheet = new Dictionary<long, int>();

            foreach (ScheduleSheetInstance ssi in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            {
                if (ssi.IsTitleblockRevisionSchedule) continue;
                long sid = ssi.OwnerViewId.Value;
                schedCountBySheet[sid] = schedCountBySheet.TryGetValue(sid, out int c) ? c + 1 : 1;
            }

            foreach (ViewSheet s in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
            {
                if (s.AssociatedAssemblyInstanceId != ElementId.InvalidElementId)
                    sheetByAsmId[s.AssociatedAssemblyInstanceId.Value] = s;
            }

            foreach (AssemblyInstance asm in new FilteredElementCollector(doc).OfClass(typeof(AssemblyInstance)).Cast<AssemblyInstance>())
            {
                ICollection<ElementId> members = asm.GetMemberIds();
                bool hasWall = members.Any(id => doc.GetElement(id) is Wall);
                if (!hasWall) continue;

                string asmName = asm.AssemblyTypeName ?? asm.Name ?? $"ASM_{asm.Id.Value}";
                var item = new AssemblyTargetItem
                {
                    AssemblyId = asm.Id.Value,
                    AssemblyName = asmName,
                    MemberCount = members.Count,
                    HasWall = true
                };

                if (sheetByAsmId.TryGetValue(asm.Id.Value, out ViewSheet existingSheet))
                {
                    item.ExistingSheetId = existingSheet.Id.Value;
                    item.ExistingSheetNumber = existingSheet.SheetNumber ?? string.Empty;
                    int nonLegendVps = 0;
                    foreach (ElementId vpid in existingSheet.GetAllViewports())
                    {
                        if (doc.GetElement(vpid) is Viewport vp &&
                            doc.GetElement(vp.ViewId) is View v &&
                            v.ViewType != ViewType.Legend)
                        {
                            nonLegendVps++;
                        }
                    }
                    item.ExistingViewCount = nonLegendVps;
                    item.ExistingScheduleCount = schedCountBySheet.TryGetValue(existingSheet.Id.Value, out int sc) ? sc : 0;
                }

                results.Add(item);
            }

            return results
                .OrderByDescending(a => !a.HasSheet)
                .ThenByDescending(a => a.IsIncomplete)
                .ThenBy(a => a.AssemblyName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static Wall FindMainWall(Document doc, AssemblyInstance asm)
        {
            if (doc == null || asm == null) return null;
            Wall best = null;
            double maxLen = -1.0;
            foreach (ElementId mid in asm.GetMemberIds())
            {
                if (doc.GetElement(mid) is Wall w)
                {
                    double len = (w.Location as LocationCurve)?.Curve?.Length ?? 0.0;
                    if (len > maxLen)
                    {
                        maxLen = len;
                        best = w;
                    }
                }
            }
            return best;
        }

        /// <summary>
        /// Computes orthonormal 3D wall frame (Wx, Wy, Wz) with smart AS CAST face detection
        /// (Clone 3.0 rules: eccentricity + Transform.BasisZ scoring + optional 180-deg Flip).
        /// </summary>
        public static WallFrame3D ComputeWallFrame3D(Document doc, AssemblyInstance asm, Wall explicitWall = null, bool flipOrientation = false)
        {
            Wall wall = explicitWall ?? FindMainWall(doc, asm);
            if (wall == null) return null;

            bool isCurvedWall = wall.Location is LocationCurve lcWall && lcWall.Curve is Arc;
            XYZ n0;
            if (isCurvedWall)
            {
                // Curved wall: Wall.Orientation is unreliable (often returns (1,0,0)); use Arc midpoint radial bisector.
                Arc wallArc = (Arc)((LocationCurve)wall.Location).Curve;
                XYZ arcMid = wallArc.Evaluate(0.5, true);
                Vec3D radMid = CurvedWallShopMath.ComputeArcRadialMidDir(ToVec3D(wallArc.Center), ToVec3D(arcMid));
                n0 = ToXYZ(radMid);
            }
            else
            {
                XYZ orient = wall.Orientation;
                n0 = new XYZ(orient.X, orient.Y, 0);
                if (n0.GetLength() < 1e-6)
                    n0 = XYZ.BasisY;
                else
                    n0 = n0.Normalize();
            }

            // Collect solid vertices of wall for accurate origin & spans
            var wallPts = new List<XYZ>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = false, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (obj is Solid s && s.Volume > 1e-6)
                        {
                            foreach (Edge e in s.Edges)
                            {
                                if (isCurvedWall)
                                {
                                    // Tessellate curved edges so the arc apex is included in wallPts spans!
                                    foreach (XYZ tp in e.Tessellate())
                                        wallPts.Add(tp);
                                    continue;
                                }
                                Curve c = e.AsCurve();
                                if (c == null) continue;
                                wallPts.Add(c.GetEndPoint(0));
                                wallPts.Add(c.GetEndPoint(1));
                            }
                        }
                    }
                }
            }
            catch { }

            if (wallPts.Count == 0)
            {
                BoundingBoxXYZ bb = wall.get_BoundingBox(null);
                if (bb == null) return null;
                wallPts.Add(bb.Min);
                wallPts.Add(bb.Max);
                wallPts.Add(new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z));
                wallPts.Add(new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z));
            }

            double minD0 = wallPts.Min(p => p.DotProduct(n0));
            double maxD0 = wallPts.Max(p => p.DotProduct(n0));
            double midD0 = 0.5 * (minD0 + maxD0);
            double halfT = Math.Max(0.5 * (maxD0 - minD0), 0.1);

            // Smart AS CAST face detection via eccentricity + Transform.BasisZ (Clone 3.0 Engine 5)
            double faceScore = 0.0;
            if (asm != null)
            {
                foreach (ElementId mid in asm.GetMemberIds())
                {
                    if (!(doc.GetElement(mid) is FamilyInstance fi)) continue;
                    string famLow = $"{fi.Symbol?.FamilyName ?? string.Empty} {AutoDimReferenceResolver.GetSymbolName(fi.Symbol)}".ToLowerInvariant();
                    double tierWeight = 0.0;
                    if (famLow.Contains("bracing") || famLow.Contains("prop") || famLow.Contains("strongback") ||
                        famLow.Contains("cast in plate") || famLow.Contains("cp1") || famLow.Contains("cip") ||
                        famLow.Contains("recess"))
                    {
                        tierWeight = 5.0;
                    }
                    else if (famLow.Contains("ferrule") || famLow.Contains("dowel"))
                    {
                        tierWeight = 1.0;
                    }
                    if (tierWeight <= 0.0) continue;

                    XYZ pt = (fi.Location as LocationPoint)?.Point;
                    if (pt == null)
                    {
                        BoundingBoxXYZ fbb = fi.get_BoundingBox(null);
                        if (fbb != null) pt = (fbb.Min + fbb.Max) * 0.5;
                    }
                    if (pt == null) continue;

                    double relD = (pt.DotProduct(n0) - midD0) / halfT;
                    double tzDot = 0.0;
                    try
                    {
                        XYZ tz = fi.GetTransform()?.BasisZ;
                        if (tz != null && tz.GetLength() > 1e-6)
                            tzDot = tz.Normalize().DotProduct(n0);
                    }
                    catch { }

                    if (Math.Abs(relD) < 0.08 && Math.Abs(tzDot) < 0.85)
                        continue;

                    double sgn = Math.Abs(relD) >= 0.08 ? (relD > 0 ? 1.0 : -1.0) : (tzDot > 0 ? 1.0 : -1.0);
                    double mag = Math.Min(Math.Max(Math.Abs(relD), Math.Abs(tzDot)), 5.0);
                    faceScore += tierWeight * (tierWeight > 1.0 ? mag : 1.0) * sgn;
                }
            }

            XYZ wy = faceScore > 0.0 ? n0 : -n0;
            if (flipOrientation)
                wy = -wy;
            XYZ wz = XYZ.BasisZ;
            XYZ wx = wz.CrossProduct(wy).Normalize();

            double minWx = wallPts.Min(p => p.DotProduct(wx));
            double maxWx = wallPts.Max(p => p.DotProduct(wx));
            double minWy = wallPts.Min(p => p.DotProduct(wy));
            double maxWy = wallPts.Max(p => p.DotProduct(wy));
            double minWz = wallPts.Min(p => p.DotProduct(wz));
            double maxWz = wallPts.Max(p => p.DotProduct(wz));

            XYZ origin = wx.Multiply(0.5 * (minWx + maxWx))
                       + wy.Multiply(0.5 * (minWy + maxWy))
                       + wz.Multiply(0.5 * (minWz + maxWz));

            return ShopDrawingMath.BuildWallFrame(
                ToVec3D(origin),
                ToVec3D(wy),
                minWx, maxWx,
                minWy, maxWy,
                minWz, maxWz);
        }

        public static SheetTemplateSnapshot AnalyzeTemplateSheet(Document doc, ViewSheet sheet)
        {
            if (doc == null || sheet == null) return null;

            var snap = new SheetTemplateSnapshot
            {
                SheetId = sheet.Id.Value,
                SheetNumber = sheet.SheetNumber ?? string.Empty,
                SheetName = sheet.Name ?? string.Empty
            };

            // 1. TitleBlock & Yes/No Flags
            FamilyInstance tb = new FilteredElementCollector(doc, sheet.Id)
                .OfCategory(BuiltInCategory.OST_TitleBlocks)
                .WhereElementIsNotElementType()
                .OfType<FamilyInstance>()
                .FirstOrDefault();

            if (tb != null)
            {
                snap.TitleBlockTypeId = tb.GetTypeId().Value;
                string famName = tb.Symbol?.FamilyName ?? "TitleBlock";
                string symName = AutoDimReferenceResolver.GetSymbolName(tb.Symbol);
                snap.TitleBlockLabel = $"{famName} : {symName}";

                BoundingBoxXYZ tbb = tb.get_BoundingBox(sheet);
                if (tbb != null)
                {
                    snap.SheetMinX = tbb.Min.X;
                    snap.SheetMaxX = tbb.Max.X;
                    snap.SheetMinY = tbb.Min.Y;
                    snap.SheetMaxY = tbb.Max.Y;
                }

                var skipTbParams = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "sheet number", "sheet name", "assembly name", "mark"
                };
                foreach (Parameter p in tb.Parameters)
                {
                    if (p.IsReadOnly || p.Definition == null) continue;
                    string pname = p.Definition.Name?.Trim() ?? string.Empty;
                    if (string.IsNullOrEmpty(pname) || skipTbParams.Contains(pname)) continue;
                    try
                    {
                        if (p.StorageType == StorageType.Integer)
                        {
                            int val = p.AsInteger();
                            snap.TitleBlockIntParams[pname] = val;
                            try
                            {
                                if (p.Definition.GetDataType() == SpecTypeId.Boolean.YesNo)
                                    snap.TitleBlockYesNoFlags[pname] = val;
                            }
                            catch { }
                        }
                        else if (p.StorageType == StorageType.Double)
                        {
                            snap.TitleBlockDoubleParams[pname] = p.AsDouble();
                        }
                        else if (p.StorageType == StorageType.String)
                        {
                            string sval = p.AsString();
                            if (sval != null)
                                snap.TitleBlockStringParams[pname] = sval;
                        }
                    }
                    catch { }
                }
            }

            // 2. Resolve Template Assembly & WallFrame3D
            AssemblyInstance tmplAsm = sheet.AssociatedAssemblyInstanceId != ElementId.InvalidElementId
                ? doc.GetElement(sheet.AssociatedAssemblyInstanceId) as AssemblyInstance
                : null;

            if (tmplAsm == null)
            {
                foreach (ElementId vpid in sheet.GetAllViewports())
                {
                    if (doc.GetElement(vpid) is Viewport vp &&
                        doc.GetElement(vp.ViewId) is View v &&
                        v.AssociatedAssemblyInstanceId != ElementId.InvalidElementId)
                    {
                        tmplAsm = doc.GetElement(v.AssociatedAssemblyInstanceId) as AssemblyInstance;
                        if (tmplAsm != null) break;
                    }
                }
            }

            Wall tmplWall = null;
            if (tmplAsm != null)
            {
                snap.AssemblyId = tmplAsm.Id.Value;
                snap.AssemblyName = tmplAsm.AssemblyTypeName ?? tmplAsm.Name ?? snap.SheetNumber;
                tmplWall = FindMainWall(doc, tmplAsm);
                snap.WallFrame = ComputeWallFrame3D(doc, tmplAsm, tmplWall);
            }

            // 3. Viewports (Detail/Section Views + Legends)
            foreach (ElementId vpid in sheet.GetAllViewports())
            {
                if (!(doc.GetElement(vpid) is Viewport vp)) continue;
                if (!(doc.GetElement(vp.ViewId) is View v)) continue;

                XYZ bc = vp.GetBoxCenter();
                Outline ol = vp.GetBoxOutline();

                if (v.ViewType == ViewType.Legend)
                {
                    snap.Legends.Add(new TemplateLegendInfo
                    {
                        ViewportId = vp.Id.Value,
                        LegendViewId = v.Id.Value,
                        LegendName = v.Name ?? string.Empty,
                        ViewportTypeId = vp.GetTypeId().Value,
                        BoxCenterX = bc.X,
                        BoxCenterY = bc.Y,
                        OutlineMinX = ol.MinimumPoint.X,
                        OutlineMaxX = ol.MaximumPoint.X,
                        OutlineMinY = ol.MinimumPoint.Y,
                        OutlineMaxY = ol.MaximumPoint.Y
                    });
                    continue;
                }

                // Detail / Section / Elevation view
                var vInfo = new TemplateViewportInfo
                {
                    ViewportId = vp.Id.Value,
                    ViewId = v.Id.Value,
                    ViewName = v.Name ?? string.Empty,
                    Scale = Math.Max(1, v.Scale),
                    ViewTemplateId = v.ViewTemplateId != ElementId.InvalidElementId ? v.ViewTemplateId.Value : -1,
                    ViewTemplateName = v.ViewTemplateId != ElementId.InvalidElementId
                        ? (doc.GetElement(v.ViewTemplateId)?.Name ?? "Template")
                        : "None",
                    ViewFamilyTypeId = v.GetTypeId().Value,
                    ViewportTypeId = vp.GetTypeId().Value,
                    ViewportTypeName = AutoDimReferenceResolver.GetSymbolName(doc.GetElement(vp.GetTypeId())),
                    DetailNumber = v.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString() ?? string.Empty,
                    TitleOnSheet = v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString() ?? string.Empty,
                    BoxCenterX = bc.X,
                    BoxCenterY = bc.Y,
                    OutlineMinX = ol.MinimumPoint.X,
                    OutlineMaxX = ol.MaximumPoint.X,
                    OutlineMinY = ol.MinimumPoint.Y,
                    OutlineMaxY = ol.MaximumPoint.Y,
                    LabelOffsetX = vp.LabelOffset.X,
                    LabelOffsetY = vp.LabelOffset.Y,
                    LabelRelCenterX = (ol.MinimumPoint.X + vp.LabelOffset.X) - bc.X,
                    LabelRelCenterY = (ol.MinimumPoint.Y + vp.LabelOffset.Y) - bc.Y,
                    LabelSheetX = ol.MinimumPoint.X + vp.LabelOffset.X,
                    LabelSheetY = ol.MinimumPoint.Y + vp.LabelOffset.Y,
                    LabelLineLength = vp.LabelLineLength,
                    CropBoxActive = v.CropBoxActive,
                    CropBoxVisible = v.CropBoxVisible,
                    AnnotationCropActive = v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.AsInteger() ?? 0,
                    SectionCoarserScale = v.get_Parameter(BuiltInParameter.SECTION_COARSER_SCALE_PULLDOWN_METRIC)?.AsInteger() ?? 50
                };

                // Extract NamePrefix (e.g. "PLAN - ")
                int dashIdx = vInfo.ViewName.IndexOf(" - ", StringComparison.Ordinal);
                vInfo.NamePrefix = dashIdx > 0 ? vInfo.ViewName.Substring(0, dashIdx + 3) : string.Empty;

                // Project view orientation & cropbox into template WallFrame3D
                if (snap.WallFrame != null && tmplWall != null)
                {
                    Vec3D vr = ToVec3D(v.RightDirection);
                    Vec3D vu = ToVec3D(v.UpDirection);
                    Vec3D vd = ToVec3D(v.ViewDirection);

                    vInfo.LocalRight = ShopDrawingMath.WorldDirToWallLocal(vr, snap.WallFrame);
                    vInfo.LocalUp = ShopDrawingMath.WorldDirToWallLocal(vu, snap.WallFrame);
                    vInfo.LocalViewDir = ShopDrawingMath.WorldDirToWallLocal(vd, snap.WallFrame);

                    Box2DFt wall2D = ProjectWallOntoView(tmplWall, v);
                    Box2DFt crop2D = GetViewCropBox2D(v);

                    vInfo.CropWidthFt = crop2D.Width;
                    vInfo.CropHeightFt = crop2D.Height;
                    vInfo.IsLocalDetailCrop = v.CropBoxActive && wall2D.Width > 0.5 && crop2D.Width < 0.70 * wall2D.Width;

                    // Preserve exact signed margins relative to wall (no forced clamping!)
                    vInfo.CropMarginLeftFt = wall2D.MinU - crop2D.MinU;
                    vInfo.CropMarginRightFt = crop2D.MaxU - wall2D.MaxU;
                    vInfo.CropMarginBottomFt = wall2D.MinV - crop2D.MinV;
                    vInfo.CropMarginTopFt = crop2D.MaxV - wall2D.MaxV;

                    vInfo.DetailAnchorNormU = wall2D.Width > 1e-4
                        ? Math.Max(0.0, Math.Min(1.0, (crop2D.CenterU - wall2D.MinU) / wall2D.Width))
                        : 0.5;
                    vInfo.DetailAnchorNormV = wall2D.Height > 1e-4
                        ? Math.Max(0.0, Math.Min(1.0, (crop2D.CenterV - wall2D.MinV) / wall2D.Height))
                        : 0.5;

                    // Cut plane normalized position along viewDir
                    BoundingBoxXYZ wbb = tmplWall.get_BoundingBox(null);
                    if (wbb != null)
                    {
                        XYZ[] corners =
                        {
                            new XYZ(wbb.Min.X, wbb.Min.Y, wbb.Min.Z), new XYZ(wbb.Max.X, wbb.Min.Y, wbb.Min.Z),
                            new XYZ(wbb.Min.X, wbb.Max.Y, wbb.Min.Z), new XYZ(wbb.Max.X, wbb.Max.Y, wbb.Min.Z),
                            new XYZ(wbb.Min.X, wbb.Min.Y, wbb.Max.Z), new XYZ(wbb.Max.X, wbb.Min.Y, wbb.Max.Z),
                            new XYZ(wbb.Min.X, wbb.Max.Y, wbb.Max.Z), new XYZ(wbb.Max.X, wbb.Max.Y, wbb.Max.Z)
                        };
                        double dMin = corners.Min(c => c.DotProduct(v.ViewDirection));
                        double dMax = corners.Max(c => c.DotProduct(v.ViewDirection));
                        double dSpan = Math.Max(1e-4, dMax - dMin);
                        double origD = v.Origin.DotProduct(v.ViewDirection);
                        vInfo.CutPlaneNormAlongViewDir = (origD - dMin) / dSpan;
                        vInfo.CutPlaneOffsetFt = origD - 0.5 * (dMin + dMax);
                    }

                    Parameter pFar = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                    if (pFar != null && pFar.HasValue)
                        vInfo.FarClipOffsetFt = Math.Max(0.2, pFar.AsDouble());

                    vInfo.Role = ShopDrawingMath.ClassifyViewRole(vInfo.ViewName, vd, vInfo.IsLocalDetailCrop);
                }
                else
                {
                    vInfo.Role = ShopDrawingMath.ClassifyViewRole(vInfo.ViewName, ToVec3D(v.ViewDirection), false);
                }

                snap.Viewports.Add(vInfo);
            }

            // Sort viewports cleanly: PLAN, A, B, REO
            snap.Viewports.Sort((a, b) => a.Role.CompareTo(b.Role));

            // Option 4A: measure Section A callout marker extra reach on PLAN so target Section A clears vertical dims
            if (tmplWall != null)
            {
                TemplateViewportInfo planVp = snap.Viewports.FirstOrDefault(v => v.Role == ViewRoleKind.PlanAsCast);
                View planView = planVp != null ? doc.GetElement(new ElementId(planVp.ViewId)) as View : null;
                if (planView != null)
                {
                    Box2DFt planWall2D = ProjectWallOntoView(tmplWall, planView);
                    XYZ pVr = planView.RightDirection;
                    double defaultHeadOverhangFt = 0.0693 * Math.Max(1, planView.Scale); // ~845 mm at 1:40

                    foreach (TemplateViewportInfo secVp in snap.Viewports.Where(v => v.Role == ViewRoleKind.SectionTopDownFull))
                    {
                        try
                        {
                            Element viewer = doc.GetElement(new ElementId(secVp.ViewId - 1));
                            if (viewer?.Category == null || viewer.Category.Id.Value != (long)BuiltInCategory.OST_Viewers)
                            {
                                viewer = new FilteredElementCollector(doc)
                                    .OfCategory(BuiltInCategory.OST_Viewers)
                                    .WhereElementIsNotElementType()
                                    .FirstOrDefault(e => string.Equals(e.Name, secVp.ViewName, StringComparison.Ordinal));
                            }
                            BoundingBoxXYZ vbb = viewer?.get_BoundingBox(planView);
                            if (vbb != null)
                            {
                                XYZ[] vcs =
                                {
                                    new XYZ(vbb.Min.X, vbb.Min.Y, vbb.Min.Z), new XYZ(vbb.Max.X, vbb.Min.Y, vbb.Min.Z),
                                    new XYZ(vbb.Min.X, vbb.Max.Y, vbb.Min.Z), new XYZ(vbb.Max.X, vbb.Max.Y, vbb.Min.Z),
                                    new XYZ(vbb.Min.X, vbb.Min.Y, vbb.Max.Z), new XYZ(vbb.Max.X, vbb.Min.Y, vbb.Max.Z),
                                    new XYZ(vbb.Min.X, vbb.Max.Y, vbb.Max.Z), new XYZ(vbb.Max.X, vbb.Max.Y, vbb.Max.Z)
                                };
                                double vMinU = vcs.Min(c => c.DotProduct(pVr));
                                double vMaxU = vcs.Max(c => c.DotProduct(pVr));
                                double viewerLeftFt = planWall2D.MinU - vMinU;
                                double viewerRightFt = vMaxU - planWall2D.MaxU;
                                secVp.CalloutExtraLeftFt = Math.Max(0.0, viewerLeftFt - secVp.CropMarginLeftFt - defaultHeadOverhangFt);
                                secVp.CalloutExtraRightFt = Math.Max(0.0, viewerRightFt - secVp.CropMarginRightFt - defaultHeadOverhangFt);
                            }
                        }
                        catch { }
                    }
                }
            }

            // 4. Schedules on Sheet
            foreach (ScheduleSheetInstance ssi in new FilteredElementCollector(doc, sheet.Id)
                .OfClass(typeof(ScheduleSheetInstance))
                .Cast<ScheduleSheetInstance>())
            {
                if (ssi.IsTitleblockRevisionSchedule) continue;
                if (!(doc.GetElement(ssi.ScheduleId) is ViewSchedule vs)) continue;

                string sName = vs.Name ?? string.Empty;
                string sNameLow = sName.ToLowerInvariant();
                Parameter pAsmSched = vs.get_Parameter(BuiltInParameter.VIEW_ASSOCIATED_ASSEMBLY_INSTANCE_ID);
                bool isAsmSched = pAsmSched != null && pAsmSched.AsElementId() != ElementId.InvalidElementId;

                var sInfo = new TemplateScheduleInfo
                {
                    SheetInstanceId = ssi.Id.Value,
                    ScheduleViewId = vs.Id.Value,
                    ScheduleName = sName,
                    TitleOnSheet = vs.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.AsString() ?? string.Empty,
                    CategoryIdValue = vs.Definition?.CategoryId?.Value ?? -1,
                    IsMaterialTakeoff = sNameLow.Contains("material") || sNameLow.Contains("takeoff"),
                    IsAssemblySchedule = isAsmSched,
                    ViewTemplateId = vs.ViewTemplateId != ElementId.InvalidElementId ? vs.ViewTemplateId.Value : -1,
                    ViewTemplateName = vs.ViewTemplateId != ElementId.InvalidElementId
                        ? (doc.GetElement(vs.ViewTemplateId)?.Name ?? "Template")
                        : "None",
                    PointX = ssi.Point.X,
                    PointY = ssi.Point.Y
                };

                try
                {
                    TableData td = vs.GetTableData();
                    TableSectionData hd = td?.GetSectionData(SectionType.Header);
                    if (hd != null && hd.NumberOfRows > 0 && hd.NumberOfColumns > 0)
                        sInfo.HeaderTitle = vs.GetCellText(SectionType.Header, 0, 0) ?? string.Empty;

                    TableSectionData body = td?.GetSectionData(SectionType.Body);
                    if (body != null)
                    {
                        for (int col = 0; col < body.NumberOfColumns; col++)
                            sInfo.ColumnWidthsFt.Add(body.GetColumnWidth(col));
                    }
                }
                catch { }

                BoundingBoxXYZ sbb = ssi.get_BoundingBox(sheet);
                if (sbb != null)
                {
                    sInfo.ApproxWidthFt = Math.Max(0.1, sbb.Max.X - sbb.Min.X);
                    sInfo.ApproxHeightFt = Math.Max(0.08, sbb.Max.Y - sbb.Min.Y);
                }

                snap.Schedules.Add(sInfo);
            }

            return snap;
        }

        public static Box2DFt ProjectWallOntoView(Wall wall, View view)
        {
            if (wall == null || view == null) return new Box2DFt();
            XYZ vr = view.RightDirection;
            XYZ vu = view.UpDirection;

            var pts = new List<XYZ>();
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { View = view, ComputeReferences = false, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    foreach (GeometryObject obj in geom)
                    {
                        if (obj is Solid s && s.Volume > 1e-6)
                        {
                            foreach (Edge e in s.Edges)
                            {
                                if (wall.Location is LocationCurve lcProj && lcProj.Curve is Arc)
                                {
                                    foreach (XYZ tp in e.Tessellate())
                                        pts.Add(tp);
                                    continue;
                                }
                                Curve c = e.AsCurve();
                                if (c == null) continue;
                                pts.Add(c.GetEndPoint(0));
                                pts.Add(c.GetEndPoint(1));
                            }
                        }
                    }
                }
            }
            catch { }

            if (pts.Count == 0)
            {
                BoundingBoxXYZ bb = wall.get_BoundingBox(null);
                if (bb == null) return new Box2DFt();
                pts.Add(new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z));
                pts.Add(new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z));
                pts.Add(new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z));
                pts.Add(new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z));
                pts.Add(new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z));
                pts.Add(new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z));
                pts.Add(new XYZ(bb.Min.X, bb.Max.Y, bb.Max.Z));
                pts.Add(new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z));
            }

            return new Box2DFt
            {
                MinU = pts.Min(p => p.DotProduct(vr)),
                MaxU = pts.Max(p => p.DotProduct(vr)),
                MinV = pts.Min(p => p.DotProduct(vu)),
                MaxV = pts.Max(p => p.DotProduct(vu))
            };
        }

        public static Box2DFt GetViewCropBox2D(View view)
        {
            BoundingBoxXYZ cb = view?.CropBox;
            if (cb == null) return new Box2DFt();
            Transform tf = cb.Transform;
            XYZ pMin = tf.OfPoint(cb.Min);
            XYZ pMax = tf.OfPoint(cb.Max);
            XYZ vr = view.RightDirection;
            XYZ vu = view.UpDirection;
            double u1 = pMin.DotProduct(vr), u2 = pMax.DotProduct(vr);
            double v1 = pMin.DotProduct(vu), v2 = pMax.DotProduct(vu);
            return new Box2DFt
            {
                MinU = Math.Min(u1, u2),
                MaxU = Math.Max(u1, u2),
                MinV = Math.Min(v1, v2),
                MaxV = Math.Max(v1, v2)
            };
        }

        public static Vec3D ToVec3D(XYZ p) => new Vec3D(p.X, p.Y, p.Z);
        public static XYZ ToXYZ(Vec3D v) => new XYZ(v.X, v.Y, v.Z);

        /// <summary>
        /// Extracts lightweight, pure-C# elevation geometry of a target Assembly (projected onto its
        /// 3D AS CAST wall frame) for Tab 1 interactive Live View so users can position Section A / B
        /// directly over real wall bevels, openings, recesses, CP1 plates, tubes, and ferrules.
        /// </summary>
        public static AssemblyElevationPreviewData ExtractAssemblyPreviewData(
            Document doc,
            AssemblyInstance asm,
            bool flipOrientation = false)
        {
            if (doc == null || asm == null || !asm.IsValidObject) return null;
            Wall wall = FindMainWall(doc, asm);
            WallFrame3D frame = ComputeWallFrame3D(doc, asm, wall, flipOrientation);
            if (wall == null || frame == null || frame.LengthFt < 0.1 || frame.HeightFt < 0.1)
                return null;

            XYZ wx = ToXYZ(frame.Wx);
            XYZ wy = ToXYZ(frame.Wy);
            XYZ wz = ToXYZ(frame.Wz);

            var data = new AssemblyElevationPreviewData
            {
                AssemblyId = asm.Id.Value,
                AssemblyName = asm.AssemblyTypeName ?? asm.Name ?? $"ASM_{asm.Id.Value}",
                LengthFt = frame.LengthFt,
                HeightFt = frame.HeightFt,
                ThicknessFt = frame.ThicknessFt,
                FrontFaceMinU = 0.0,
                FrontFaceMaxU = frame.LengthFt
            };

            // Classify wall geometry kind for Tab 1 & Tab 2 Live Preview badges & fold lines
            if (wall.Location is LocationCurve lcPrev && lcPrev.Curve is Arc prevArc)
            {
                data.WallKind = WallGeometryKind.Curved;
                data.CurvedRadiusMm = prevArc.Radius * 304.8;
                data.CurvedSweepDeg = (prevArc.Length / Math.Max(1e-4, prevArc.Radius)) * 180.0 / Math.PI;
            }
            else
            {
                SkewedWallProfile skewProf = SkewedWallCloneService.AnalyzeWallProfile(wall);
                if (skewProf.IsSkewedOrBentWall)
                {
                    data.WallKind = WallGeometryKind.SkewedBent;
                    data.BendAngleDeg = skewProf.BendAngleDeg;
                }
            }

            // 1. Inspect wall solid for front-face bevel line, inner openings, and horizontal recess bands
            try
            {
                GeometryElement geom = wall.get_Geometry(new Options { ComputeReferences = false, IncludeNonVisibleObjects = false });
                if (geom != null)
                {
                    PlanarFace largestFront = null;
                    double maxFrontArea = 0.0;
                    var horizFaceVs = new List<(double v, double minU, double maxU)>();

                    foreach (GeometryObject obj in geom)
                    {
                        if (!(obj is Solid s) || s.Faces.Size == 0) continue;
                        foreach (Face f in s.Faces)
                        {
                            if (!(f is PlanarFace pf)) continue;
                            double nDotY = pf.FaceNormal.DotProduct(wy);
                            if (nDotY > 0.85 && pf.Area > maxFrontArea)
                            {
                                maxFrontArea = pf.Area;
                                largestFront = pf;
                            }
                            else if (Math.Abs(pf.FaceNormal.DotProduct(wz)) > 0.95)
                            {
                                double vRel = pf.Origin.DotProduct(wz) - frame.MinWz;
                                if (vRel > 0.15 && vRel < frame.HeightFt - 0.15)
                                {
                                    var pts = new List<XYZ>();
                                    foreach (EdgeArray ea in pf.EdgeLoops)
                                        foreach (Edge e in ea)
                                        {
                                            foreach (XYZ tp in e.Tessellate())
                                                pts.Add(tp);
                                        }
                                    if (pts.Count >= 2)
                                    {
                                        double u0 = pts.Min(p => p.DotProduct(wx)) - frame.MinWx;
                                        double u1 = pts.Max(p => p.DotProduct(wx)) - frame.MinWx;
                                        if (u1 - u0 > 0.30 * frame.LengthFt)
                                            horizFaceVs.Add((vRel, Math.Max(0.0, u0), Math.Min(frame.LengthFt, u1)));
                                    }
                                }
                            }
                        }
                    }

                    if (largestFront != null && largestFront.EdgeLoops.Size > 0)
                    {
                        var loops = new List<(double minU, double maxU, double minV, double maxV)>();
                        for (int i = 0; i < largestFront.EdgeLoops.Size; i++)
                        {
                            EdgeArray ea = largestFront.EdgeLoops.get_Item(i);
                            double u0 = double.MaxValue, u1 = double.MinValue;
                            double v0 = double.MaxValue, v1 = double.MinValue;
                            foreach (Edge e in ea)
                            {
                                Curve c = e.AsCurve();
                                if (c == null) continue;
                                foreach (XYZ p in c.Tessellate())
                                {
                                    double u = p.DotProduct(wx) - frame.MinWx;
                                    double v = p.DotProduct(wz) - frame.MinWz;
                                    if (u < u0) u0 = u; if (u > u1) u1 = u;
                                    if (v < v0) v0 = v; if (v > v1) v1 = v;
                                }
                            }
                            if (u1 > u0 && v1 > v0) loops.Add((u0, u1, v0, v1));
                        }

                        if (loops.Count > 0)
                        {
                            data.FrontFaceMinU = Math.Max(0.0, loops.Min(l => l.minU));
                            data.FrontFaceMaxU = Math.Min(frame.LengthFt, loops.Max(l => l.maxU));

                            for (int i = 0; i < loops.Count; i++)
                            {
                                var li = loops[i];
                                bool isInner = false;
                                for (int j = 0; j < loops.Count; j++)
                                {
                                    if (i == j) continue;
                                    var lj = loops[j];
                                    if (li.minU > lj.minU + 0.02 && li.maxU < lj.maxU - 0.02 &&
                                        li.minV > lj.minV + 0.02 && li.maxV < lj.maxV - 0.02)
                                    {
                                        isInner = true;
                                        break;
                                    }
                                }
                                if (isInner && Math.Min(li.maxU - li.minU, li.maxV - li.minV) > 0.40) // > 120 mm
                                {
                                    data.Openings.Add(new Box2DFt
                                    {
                                        MinU = li.minU, MaxU = li.maxU, MinV = li.minV, MaxV = li.maxV
                                    });
                                }
                            }
                        }
                    }

                    // Extract interior vertical fold-crease lines for bent/skewed dual-wing panels
                    if (data.WallKind == WallGeometryKind.SkewedBent)
                    {
                        var creaseUs = new List<double>();
                        foreach (GeometryObject obj in geom)
                        {
                            if (!(obj is Solid s) || s.Volume <= 1e-6) continue;
                            foreach (Edge e in s.Edges)
                            {
                                if (!(e.AsCurve() is Line ln) || Math.Abs(ln.Direction.Normalize().Z) < 0.95) continue;
                                if (ln.Length < 0.35 * frame.HeightFt) continue;
                                double uRel = ln.GetEndPoint(0).DotProduct(wx) - frame.MinWx;
                                if (uRel > 0.15 && uRel < frame.LengthFt - 0.15)
                                    creaseUs.Add(uRel);
                            }
                        }
                        foreach (double cu in CurvedWallShopMath.DeduplicateByCoord(creaseUs, x => x, tolFt: 0.08))
                            data.FoldCreaseUOffsetsFt.Add(cu);
                    }

                    // Pair horizontal recess top/bottom faces (supports tall recesses up to 790mm such as SL3-CP007 660mm!)
                    var distinctVs = new List<(double v, double minU, double maxU)>();
                    foreach (var hf in horizFaceVs.OrderBy(x => x.v))
                    {
                        if (distinctVs.Count == 0 || Math.Abs(hf.v - distinctVs[distinctVs.Count - 1].v) > 0.08)
                            distinctVs.Add(hf);
                    }
                    for (int i = 0; i + 1 < distinctVs.Count; i++)
                    {
                        double dv = distinctVs[i + 1].v - distinctVs[i].v;
                        if (dv >= 0.25 && dv <= 2.60) // ~75mm..790mm recess band
                        {
                            data.Recesses.Add(new Box2DFt
                            {
                                MinU = Math.Min(distinctVs[i].minU, distinctVs[i + 1].minU),
                                MaxU = Math.Max(distinctVs[i].maxU, distinctVs[i + 1].maxU),
                                MinV = distinctVs[i].v,
                                MaxV = distinctVs[i + 1].v
                            });
                            i++;
                        }
                    }
                }
            }
            catch { }

            // 2. Collect assembly FamilyInstance accessories projected onto (Wx, Wz)
            foreach (ElementId mid in asm.GetMemberIds())
            {
                if (!(doc.GetElement(mid) is FamilyInstance fi)) continue;
                string fam = fi.Symbol?.FamilyName ?? string.Empty;
                string typ = AutoDimReferenceResolver.GetSymbolName(fi.Symbol);
                string low = $"{fam} {typ} {fi.Name ?? string.Empty}".ToLowerInvariant();

                // GEMINI.md Lesson 11: exclude void cutouts except void tubes
                if (low.Contains("void") && !low.Contains("tube"))
                    continue;

                PreviewAccessoryKind kind = PreviewAccessoryKind.Other;
                if (low.Contains("cast in plate") || low.Contains("cp1") || low.Contains("cip"))
                    kind = PreviewAccessoryKind.CastInPlate;
                else if (low.Contains("grout tube"))
                    kind = PreviewAccessoryKind.GroutTube;
                else if (low.Contains("void tube"))
                    kind = PreviewAccessoryKind.VoidTube;
                else if (low.Contains("bracing") || low.Contains("prop") || low.Contains("strongback"))
                    kind = PreviewAccessoryKind.Bracing;
                else if (low.Contains("ferrule"))
                    kind = PreviewAccessoryKind.Ferrule;
                else if (low.Contains("lifter"))
                    kind = PreviewAccessoryKind.Lifter;

                BoundingBoxXYZ bb = fi.get_BoundingBox(null);
                double u0, u1, v0, v1;
                if (bb != null)
                {
                    XYZ[] cs =
                    {
                        new XYZ(bb.Min.X, bb.Min.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Min.Z),
                        new XYZ(bb.Min.X, bb.Max.Y, bb.Min.Z), new XYZ(bb.Max.X, bb.Max.Y, bb.Min.Z),
                        new XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z), new XYZ(bb.Max.X, bb.Min.Y, bb.Max.Z),
                        new XYZ(bb.Min.X, bb.Max.Y, bb.Max.Z), new XYZ(bb.Max.X, bb.Max.Y, bb.Max.Z)
                    };
                    u0 = cs.Min(c => c.DotProduct(wx)) - frame.MinWx;
                    u1 = cs.Max(c => c.DotProduct(wx)) - frame.MinWx;
                    v0 = cs.Min(c => c.DotProduct(wz)) - frame.MinWz;
                    v1 = cs.Max(c => c.DotProduct(wz)) - frame.MinWz;
                }
                else if (fi.Location is LocationPoint lp && lp.Point != null)
                {
                    double uc = lp.Point.DotProduct(wx) - frame.MinWx;
                    double vc = lp.Point.DotProduct(wz) - frame.MinWz;
                    u0 = uc - 0.15; u1 = uc + 0.15; v0 = vc - 0.15; v1 = vc + 0.15;
                }
                else continue;

                // Keep braces/props as compact point marker so prop diagonal bars don't stretch the preview box
                if (kind == PreviewAccessoryKind.Bracing && fi.Location is LocationPoint lpb && lpb.Point != null)
                {
                    double uc = lpb.Point.DotProduct(wx) - frame.MinWx;
                    double vc = lpb.Point.DotProduct(wz) - frame.MinWz;
                    u0 = uc - 0.18; u1 = uc + 0.18; v0 = vc - 0.18; v1 = vc + 0.18;
                }

                data.Accessories.Add(new PreviewAccessoryItem
                {
                    Kind = kind,
                    MinU = Math.Max(-0.3, u0),
                    MaxU = Math.Min(frame.LengthFt + 0.3, u1),
                    MinV = Math.Max(-0.3, v0),
                    MaxV = Math.Min(frame.HeightFt + 0.3, v1),
                    Label = fam
                });
            }

            return data;
        }
    }
}
