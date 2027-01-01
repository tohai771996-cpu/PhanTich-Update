using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using HT.PrecastModel.Core.ShopDrawing;

namespace HT.PrecastModel.Revit.ShopDrawing
{
    public sealed class SynthesizedViewPair
    {
        public TemplateViewportInfo TemplateInfo { get; set; }
        public View SourceView { get; set; }
        public View TargetView { get; set; }
        public Viewport TargetViewport { get; set; }
    }

    public sealed class SheetBuildOutcome
    {
        public ViewSheet TargetSheet { get; set; }
        public Wall TargetWall { get; set; }
        public WallFrame3D TargetWallFrame { get; set; }
        public List<SynthesizedViewPair> ViewPairs { get; } = new List<SynthesizedViewPair>();
        public int ViewsCreated { get; set; }
        public int SchedulesCreated { get; set; }
        public int LegendsPlaced { get; set; }
    }

    /// <summary>
    /// Swallows benign Revit warnings during batch Sheet/View/Schedule creation and 2D cloning.
    /// </summary>
    public sealed class SilentFailuresPreprocessor : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            bool resolvedAnyError = false;
            Document doc = failuresAccessor.GetDocument();
            foreach (FailureMessageAccessor fma in failuresAccessor.GetFailureMessages())
            {
                if (fma.GetSeverity() == FailureSeverity.Warning)
                {
                    failuresAccessor.DeleteWarning(fma);
                }
                else if (fma.GetSeverity() == FailureSeverity.Error)
                {
                    // Only attempt element deletion for real, valid Dimension IDs (> 0) to avoid infinite -1 loops
                    List<ElementId> realIds = fma.GetFailingElementIds()?
                        .Where(id => id != null && id.Value > 0 && doc?.GetElement(id) != null)
                        .ToList() ?? new List<ElementId>();

                    if (realIds.Count > 0 && realIds.All(id => doc.GetElement(id) is Dimension))
                    {
                        try
                        {
                            failuresAccessor.DeleteElements(realIds);
                            resolvedAnyError = true;
                            continue;
                        }
                        catch { }
                    }

                    if (realIds.Count > 0 && fma.HasResolutions())
                    {
                        try
                        {
                            failuresAccessor.ResolveFailure(fma);
                            resolvedAnyError = true;
                        }
                        catch { }
                    }
                }
            }
            return resolvedAnyError
                ? FailureProcessingResult.ProceedWithCommit
                : FailureProcessingResult.Continue;
        }
    }

    /// <summary>
    /// Tab 1 Engine (Package A): Synthesizes Assembly Detail Views (3D Wall-Frame aligned),
    /// Assembly Schedules (Part List, Wall Schedule + column widths), Legends, and TitleBlock flags
    /// on a target Assembly Sheet matching a reference Template Sheet (e.g. L1P010).
    /// </summary>
    public static class SheetLayoutBuilderService
    {
        public static SheetBuildOutcome BuildOrSyncAssemblySheet(
            Document doc,
            SheetTemplateSnapshot tmpl,
            AssemblyInstance targetAsm,
            ShopDrawingRunOptions opts)
        {
            var outcome = new SheetBuildOutcome();
            if (doc == null || tmpl == null || targetAsm == null || opts == null)
                return outcome;

            Wall targetWall = SheetTemplateAnalyzer.FindMainWall(doc, targetAsm);
            WallFrame3D targetFrame = SheetTemplateAnalyzer.ComputeWallFrame3D(doc, targetAsm, targetWall, opts.FlipViewDirection);
            if (targetWall == null || targetFrame == null)
                return outcome;

            outcome.TargetWall = targetWall;
            outcome.TargetWallFrame = targetFrame;

            string asmName = targetAsm.AssemblyTypeName ?? targetAsm.Name ?? $"ASM_{targetAsm.Id.Value}";

            // 1. Find or create Assembly Sheet
            ViewSheet targetSheet = new FilteredElementCollector(doc)
                .OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>()
                .FirstOrDefault(s => s.AssociatedAssemblyInstanceId == targetAsm.Id);

            ElementId tbTypeId = tmpl.TitleBlockTypeId > 0
                ? new ElementId(tmpl.TitleBlockTypeId)
                : ElementId.InvalidElementId;

            if (targetSheet == null)
            {
                targetSheet = AssemblyViewUtils.CreateSheet(doc, targetAsm.Id, tbTypeId);
                try { targetSheet.Name = tmpl.SheetName; } catch { }
                TrySetUniqueSheetNumber(doc, targetSheet, asmName);
            }
            else if (opts.ExistingPolicy == ExistingSheetPolicy.RebuildFresh)
            {
                ClearExistingSheetContent(doc, targetSheet, targetAsm.Id);
            }

            outcome.TargetSheet = targetSheet;

            // 2. Sync TitleBlock Type & Full Instance Parameters (Int / Double / String, Clone 3.0 Engine 5)
            if (opts.CopyTitleBlockFlags)
            {
                FamilyInstance dstTb = new FilteredElementCollector(doc, targetSheet.Id)
                    .OfCategory(BuiltInCategory.OST_TitleBlocks)
                    .WhereElementIsNotElementType()
                    .OfType<FamilyInstance>()
                    .FirstOrDefault();

                if (dstTb != null)
                {
                    if (tbTypeId != ElementId.InvalidElementId && dstTb.GetTypeId() != tbTypeId)
                    {
                        try { dstTb.ChangeTypeId(tbTypeId); } catch { }
                    }
                    foreach (var kv in tmpl.TitleBlockIntParams)
                    {
                        Parameter p = dstTb.LookupParameter(kv.Key);
                        if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer)
                        {
                            try { p.Set(kv.Value); } catch { }
                        }
                    }
                    foreach (var kv in tmpl.TitleBlockDoubleParams)
                    {
                        Parameter p = dstTb.LookupParameter(kv.Key);
                        if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                        {
                            try { p.Set(kv.Value); } catch { }
                        }
                    }
                    foreach (var kv in tmpl.TitleBlockStringParams)
                    {
                        Parameter p = dstTb.LookupParameter(kv.Key);
                        if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String && kv.Value != null)
                        {
                            try { p.Set(kv.Value); } catch { }
                        }
                    }
                }
            }

            // Collect existing views/viewports on targetSheet for FillMissingOnly matching
            var existingVps = targetSheet.GetAllViewports()
                .Select(id => doc.GetElement(id) as Viewport)
                .Where(vp => vp != null)
                .ToList();

            // Tab 1 (LayoutOnly) & Tab 2 (SheetAndAutoDim) per-assembly interactive Section & A3 Sheet overrides
            AssemblyLayoutOverride asmOv = null;
            if ((opts.Mode == ShopDrawingTabMode.LayoutOnly || opts.Mode == ShopDrawingTabMode.SheetAndAutoDim) &&
                opts.AssemblyOverrides != null &&
                opts.AssemblyOverrides.TryGetValue(targetAsm.Id.Value, out AssemblyLayoutOverride foundOv) &&
                foundOv != null && foundOv.HasAnyOverride)
            {
                asmOv = foundOv;
            }

            // 3. Create or Match Assembly Detail Views
            if (opts.IncludeViews)
            {
                foreach (TemplateViewportInfo rawTvp in tmpl.Viewports)
                {
                    if (opts.SelectedTemplateViewIds != null &&
                        opts.SelectedTemplateViewIds.Count > 0 &&
                        !opts.SelectedTemplateViewIds.Contains(rawTvp.ViewId))
                        continue;

                    SectionPlacementOverride secOv = null;
                    ViewportSheetOverride vpOv = null;
                    asmOv?.SectionOverrides.TryGetValue(rawTvp.ViewId, out secOv);
                    asmOv?.ViewportOverrides.TryGetValue(rawTvp.ViewId, out vpOv);
                    TemplateViewportInfo tvp = ShopDrawingMath.ApplyViewportOverrides(rawTvp, secOv, vpOv);

                    View srcView = doc.GetElement(new ElementId(tvp.ViewId)) as View;
                    string desiredName = ShopDrawingMath.BuildTargetViewName(tvp.ViewName, tmpl.AssemblyName, asmName);

                    // Try matching an existing viewport on target sheet by role or name
                    Viewport matchedVp = null;
                    View matchedView = null;
                    if (opts.ExistingPolicy == ExistingSheetPolicy.FillMissingOnly)
                    {
                        matchedVp = FindMatchingExistingViewport(doc, existingVps, tvp, desiredName);
                        if (matchedVp != null)
                        {
                            matchedView = doc.GetElement(matchedVp.ViewId) as View;
                            if (matchedView != null)
                            {
                                if ((opts.FlipViewDirection || secOv != null) && matchedView is ViewSection matchedSec)
                                {
                                    var (rd, ud, vd) = ShopDrawingMath.SynthesizeViewBasis(
                                        tvp.LocalRight, tvp.LocalUp, tvp.LocalViewDir, targetFrame);
                                    bool isHorizontalSection = Math.Abs(vd.Z) > 0.85;
                                    AlignSectionViewerToTargetBasis(doc, matchedSec, targetWall, targetFrame, tvp, rd, ud, vd, isHorizontalSection);
                                }
                                SyncSectionCoarserScale(matchedView, tvp);
                                SyncViewCropBoxFromTemplate(matchedView, targetWall, tvp);
                            }
                        }
                    }

                    if (matchedView == null)
                    {
                        double tmplWallHeightFt = tmpl.WallFrame != null
                            ? Math.Max(0.0, tmpl.WallFrame.HeightFt)
                            : 0.0;
                        matchedView = SynthesizeAssemblyDetailView(doc, targetAsm, targetWall, targetFrame, tvp, desiredName, tmpl.AssemblyName, asmName, tmplWallHeightFt);
                        if (matchedView != null)
                        {
                            outcome.ViewsCreated++;
                            doc.Regenerate();

                            try
                            {
                                matchedVp = Viewport.Create(
                                    doc,
                                    targetSheet.Id,
                                    matchedView.Id,
                                    new XYZ(tvp.BoxCenterX, tvp.BoxCenterY, 0.0));
                            }
                            catch
                            {
                                matchedVp = null;
                            }
                        }
                    }

                    if (matchedVp != null && matchedView != null)
                    {
                        ApplyViewportFormatting(doc, targetSheet, matchedVp, matchedView, tvp, opts.SyncDetailNumbers);
                        outcome.ViewPairs.Add(new SynthesizedViewPair
                        {
                            TemplateInfo = tvp,
                            SourceView = srcView,
                            TargetView = matchedView,
                            TargetViewport = matchedVp
                        });
                    }
                }
            }

            // 4. Create & Place Assembly Schedules (Part List, Wall Schedule)
            if (opts.IncludeSchedules)
            {
                var existingScheds = new FilteredElementCollector(doc, targetSheet.Id)
                    .OfClass(typeof(ScheduleSheetInstance))
                    .Cast<ScheduleSheetInstance>()
                    .Where(s => !s.IsTitleblockRevisionSchedule)
                    .ToList();

                foreach (TemplateScheduleInfo rawTs in tmpl.Schedules)
                {
                    if (opts.SelectedTemplateScheduleIds != null &&
                        opts.SelectedTemplateScheduleIds.Count > 0 &&
                        !opts.SelectedTemplateScheduleIds.Contains(rawTs.ScheduleViewId))
                        continue;

                    ScheduleSheetOverride scOv = null;
                    asmOv?.ScheduleOverrides.TryGetValue(rawTs.ScheduleViewId, out scOv);
                    TemplateScheduleInfo ts = ShopDrawingMath.ApplyScheduleOverride(rawTs, scOv);

                    // Check if matching schedule already exists on sheet in FillMissingOnly mode
                    ScheduleSheetInstance existingSsi = null;
                    if (opts.ExistingPolicy == ExistingSheetPolicy.FillMissingOnly)
                    {
                        existingSsi = existingScheds.FirstOrDefault(s =>
                        {
                            var vs = doc.GetElement(s.ScheduleId) as ViewSchedule;
                            return vs != null && (vs.Definition?.CategoryId?.Value ?? -1) == ts.CategoryIdValue;
                        });
                    }

                    if (existingSsi != null)
                    {
                        try { existingSsi.Point = new XYZ(ts.PointX, ts.PointY, 0.0); } catch { }
                        if (doc.GetElement(existingSsi.ScheduleId) is ViewSchedule exVs)
                            SyncScheduleProperties(doc, exVs, ts, tmpl.AssemblyName, asmName);
                        continue;
                    }

                    ViewSchedule newSched = CreateAssemblyScheduleFromTemplate(doc, targetAsm.Id, ts, tmpl.AssemblyName, asmName);
                    if (newSched != null)
                    {
                        doc.Regenerate();
                        try
                        {
                            ScheduleSheetInstance.Create(
                                doc,
                                targetSheet.Id,
                                newSched.Id,
                                new XYZ(ts.PointX, ts.PointY, 0.0));
                            outcome.SchedulesCreated++;
                        }
                        catch { }
                    }
                }
            }

            // 5. Place Template Legends
            if (opts.IncludeLegends)
            {
                var existingLegendIds = new HashSet<long>(
                    targetSheet.GetAllViewports()
                        .Select(id => (doc.GetElement(id) as Viewport)?.ViewId.Value ?? -1));

                foreach (TemplateLegendInfo leg in tmpl.Legends)
                {
                    if (opts.SelectedTemplateLegendIds != null &&
                        opts.SelectedTemplateLegendIds.Count > 0 &&
                        !opts.SelectedTemplateLegendIds.Contains(leg.LegendViewId))
                        continue;

                    if (existingLegendIds.Contains(leg.LegendViewId))
                    {
                        // Sync position of existing legend
                        Viewport exVp = targetSheet.GetAllViewports()
                            .Select(id => doc.GetElement(id) as Viewport)
                            .FirstOrDefault(vp => vp != null && vp.ViewId.Value == leg.LegendViewId);
                        if (exVp != null)
                        {
                            try { exVp.SetBoxCenter(new XYZ(leg.BoxCenterX, leg.BoxCenterY, 0.0)); } catch { }
                        }
                        continue;
                    }

                    try
                    {
                        Viewport legVp = Viewport.Create(
                            doc,
                            targetSheet.Id,
                            new ElementId(leg.LegendViewId),
                            new XYZ(leg.BoxCenterX, leg.BoxCenterY, 0.0));
                        if (legVp != null)
                        {
                            if (leg.ViewportTypeId > 0)
                            {
                                try { legVp.ChangeTypeId(new ElementId(leg.ViewportTypeId)); } catch { }
                            }
                            try { legVp.SetBoxCenter(new XYZ(leg.BoxCenterX, leg.BoxCenterY, 0.0)); } catch { }
                            outcome.LegendsPlaced++;
                        }
                    }
                    catch { }
                }
            }

            doc.Regenerate();
            ResyncViewportPositions(doc, outcome.ViewPairs);
            return outcome;
        }

        /// <summary>
        /// Re-applies exact Viewport position and absolute Sheet LabelOffset after Tab 2 / Tab 3
        /// adds dimensions &amp; 2D details so sheet viewports never drift or overlap (Lesson 19 / Engine 6).
        /// For PlanAsCast (top-anchored on A3), aligns Outline.MaxY to template OutlineMaxY so shorter
        /// panels never drop down over View Title or Section A.
        /// </summary>
        public static void ResyncViewportPositions(Document doc, IEnumerable<SynthesizedViewPair> pairs)
        {
            if (pairs == null) return;
            var list = pairs.Where(p => p?.TargetViewport != null && p.TargetViewport.IsValidObject && p.TemplateInfo != null).ToList();
            if (list.Count == 0) return;

            try { doc?.Regenerate(); } catch { }

            for (int pass = 0; pass < 2; pass++)
            {
                foreach (SynthesizedViewPair pair in list)
                {
                    Viewport vp = pair.TargetViewport;
                    TemplateViewportInfo tvp = pair.TemplateInfo;
                    try
                    {
                        if (tvp.Role == ViewRoleKind.PlanAsCast && tvp.OutlineMaxY > tvp.OutlineMinY)
                        {
                            Outline curOl = vp.GetBoxOutline();
                            XYZ curBc = vp.GetBoxCenter();
                            double dx = tvp.BoxCenterX - curBc.X;
                            double dy = tvp.OutlineMaxY - curOl.MaximumPoint.Y;
                            if (Math.Abs(dx) > 1e-4 || Math.Abs(dy) > 1e-4)
                                vp.SetBoxCenter(new XYZ(curBc.X + dx, curBc.Y + dy, 0.0));
                        }
                        else
                        {
                            double shiftX = 0.0;
                            if (tvp.Role == ViewRoleKind.SectionTopDownFull)
                            {
                                double dL = ShopDrawingMath.ComputeAdjustedSectionCropMarginFt(tvp.CropMarginLeftFt, tvp.CalloutExtraLeftFt, 4.6) - tvp.CropMarginLeftFt;
                                double dR = ShopDrawingMath.ComputeAdjustedSectionCropMarginFt(tvp.CropMarginRightFt, tvp.CalloutExtraRightFt, 3.5) - tvp.CropMarginRightFt;
                                shiftX = 0.5 * (dR - dL) / Math.Max(1, tvp.Scale);
                            }
                            vp.SetBoxCenter(new XYZ(tvp.BoxCenterX + shiftX, tvp.BoxCenterY, 0.0));
                        }
                    }
                    catch { }
                }

                try { doc?.Regenerate(); } catch { }

                foreach (SynthesizedViewPair pair in list)
                {
                    Viewport vp = pair.TargetViewport;
                    TemplateViewportInfo tvp = pair.TemplateInfo;
                    try
                    {
                        Outline dstOl = vp.GetBoxOutline();
                        double lblX = tvp.LabelSheetX - dstOl.MinimumPoint.X;
                        // If an elevation grew significantly taller downward than template (e.g. 6080mm vs 4330mm),
                        // keep View Title anchored cleanly below dstOl.MinimumPoint.Y instead of floating inside the wall!
                        bool grewTallerDown = (tvp.Role == ViewRoleKind.PlanAsCast || tvp.Role == ViewRoleKind.ReinforcementPlan) &&
                                              tvp.OutlineMinY > 0.01 &&
                                              dstOl.MinimumPoint.Y < tvp.OutlineMinY - 0.03;
                        double lblY = grewTallerDown
                            ? tvp.LabelOffsetY
                            : (tvp.LabelSheetY - dstOl.MinimumPoint.Y);
                        vp.LabelOffset = new XYZ(lblX, lblY, 0.0);
                        if (tvp.LabelLineLength > 1e-4)
                            vp.LabelLineLength = tvp.LabelLineLength;
                    }
                    catch { }
                }

                try { doc?.Regenerate(); } catch { }
            }
        }

        private static View SynthesizeAssemblyDetailView(
            Document doc,
            AssemblyInstance targetAsm,
            Wall targetWall,
            WallFrame3D targetFrame,
            TemplateViewportInfo tmplVp,
            string desiredName,
            string srcAsmName,
            string dstAsmName,
            double tmplWallHeightFt = 0.0)
        {
            var (rd, ud, vd) = ShopDrawingMath.SynthesizeViewBasis(
                tmplVp.LocalRight, tmplVp.LocalUp, tmplVp.LocalViewDir, targetFrame);

            // Guarded Bent/Skewed Wall Wing 2 alignment: if template elevation is oblique (e.g. PLAN AS CAST 2),
            // snap its ViewDirection perpendicular to the target wall's actual SecondaryWing normal!
            if (Math.Abs(vd.Z) < 0.15 && Math.Abs(tmplVp.LocalViewDir.Y) < 0.985 && Math.Abs(tmplVp.LocalViewDir.X) > 0.10)
            {
                SkewedWallProfile dstProf = SkewedWallCloneService.AnalyzeWallProfile(targetWall);
                if (dstProf.IsSkewedOrBentWall && dstProf.SecondaryWing != null)
                {
                    Vec3D w2n = dstProf.SecondaryWing.Normal.Normalize();
                    if (w2n.Dot(vd) < 0.0) w2n = w2n * -1.0;
                    vd = w2n;
                    ud = new Vec3D(0.0, 0.0, 1.0);
                    rd = ud.Cross(vd).Normalize();
                }
            }

            bool isTopDown = Math.Abs(vd.Z) > 0.85 && vd.Z < 0;
            bool isBottomUp = Math.Abs(vd.Z) > 0.85 && vd.Z > 0; // ViewDirection = +Z (ElevationTop, e.g. Section B)
            bool isHorizontalSection = isTopDown || isBottomUp;
            AssemblyDetailViewOrientation orient = isTopDown
                ? AssemblyDetailViewOrientation.ElevationBottom
                : (isBottomUp ? AssemblyDetailViewOrientation.ElevationTop : AssemblyDetailViewOrientation.ElevationFront);

            ViewSection v;
            try
            {
                v = AssemblyViewUtils.CreateDetailSection(doc, targetAsm.Id, orient);
            }
            catch
            {
                return null;
            }
            if (v == null) return null;

            // Change ViewFamilyType to SECTION SHOP (or template's VFT)
            if (tmplVp.ViewFamilyTypeId > 0)
            {
                try
                {
                    ElementId vftId = new ElementId(tmplVp.ViewFamilyTypeId);
                    if (v.GetTypeId() != vftId && doc.GetElement(vftId) is ViewFamilyType)
                        v.ChangeTypeId(vftId);
                }
                catch { }
            }

            doc.Regenerate();

            // Align view orientation & cut plane via associated OST_Viewers element (Lesson 19)
            AlignSectionViewerToTargetBasis(doc, v, targetWall, targetFrame, tmplVp, rd, ud, vd, isHorizontalSection);

            // Apply ViewTemplate & Scale (with adaptive auto-scale for much taller bent/skewed panels so PLAN clears SECTION A/B!)
            int targetScale = tmplVp.Scale;
            if (tmplVp.Role == ViewRoleKind.PlanAsCast &&
                tmplWallHeightFt > 0.5 &&
                targetFrame != null &&
                SkewedWallCloneService.IsSkewedOrBentWall(targetWall))
            {
                double dstWallHeightFt = Math.Max(0.0, targetFrame.HeightFt);
                targetScale = SkewedWallShopMath.ComputeAdaptiveElevationScale(tmplVp.Scale, tmplWallHeightFt, dstWallHeightFt);
            }

            if (tmplVp.ViewTemplateId > 0)
            {
                try
                {
                    ElementId vtId = new ElementId(tmplVp.ViewTemplateId);
                    if (doc.GetElement(vtId) is View vt && vt.IsTemplate)
                    {
                        if (targetScale != tmplVp.Scale)
                        {
                            // Try matching coarser ViewTemplate (e.g. "PLAN 1/50" for "PLAN 1/40"), else copy parameters & set scale cleanly
                            string desiredVtName = (vt.Name ?? string.Empty).Replace($"/{tmplVp.Scale}", $"/{targetScale}");
                            View altVt = !string.Equals(desiredVtName, vt.Name, StringComparison.OrdinalIgnoreCase)
                                ? new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                                    .FirstOrDefault(x => x.IsTemplate && string.Equals(x.Name, desiredVtName, StringComparison.OrdinalIgnoreCase))
                                : null;
                            if (altVt != null)
                            {
                                v.ViewTemplateId = altVt.Id;
                            }
                            else
                            {
                                v.ApplyViewTemplateParameters(vt);
                                v.Scale = targetScale;
                            }
                        }
                        else
                        {
                            v.ViewTemplateId = vtId;
                        }
                    }
                }
                catch { }
            }

            try { v.Scale = targetScale; } catch { }
            SyncSectionCoarserScale(v, tmplVp);

            // Mirror OST_Sections category visibility from source view when no ViewTemplate locks it
            // (eliminates stray elevation callout lines slashing across SECTION A / SECTION B on L2-WP8-style templates!)
            if (tmplVp.ViewTemplateId <= 0 && tmplVp.ViewId > 0)
            {
                try
                {
                    if (doc.GetElement(new ElementId(tmplVp.ViewId)) is View srcV)
                    {
                        ElementId secCatId = new ElementId(BuiltInCategory.OST_Sections);
                        if (srcV.GetCategoryHidden(secCatId) && !v.GetCategoryHidden(secCatId))
                            v.SetCategoryHidden(secCatId, true);
                    }
                }
                catch { }
            }

            doc.Regenerate();

            // Sync CropBox & CropView active/visible/annotation-crop state verbatim from template
            SyncViewCropBoxFromTemplate(v, targetWall, tmplVp);

            // Set unique view name & Title on Sheet (replacing source assembly code -> target assembly code per Clone 3.0)
            TrySetUniqueViewName(doc, v, desiredName);
            if (!string.IsNullOrEmpty(tmplVp.TitleOnSheet))
            {
                try
                {
                    Parameter pTos = v.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION);
                    if (pTos != null && !pTos.IsReadOnly)
                    {
                        string tosVal = ReplaceAsmCode(tmplVp.TitleOnSheet, srcAsmName, dstAsmName);
                        pTos.Set(tosVal);
                    }
                }
                catch { }
            }

            return v;
        }

        private static void SyncSectionCoarserScale(View v, TemplateViewportInfo tmplVp)
        {
            if (v == null || tmplVp == null) return;
            try
            {
                Parameter pCs = v.get_Parameter(BuiltInParameter.SECTION_COARSER_SCALE_PULLDOWN_METRIC);
                if (pCs != null && !pCs.IsReadOnly)
                    pCs.Set(Math.Max(tmplVp.SectionCoarserScale, 50));
            }
            catch { }
        }

        private static string ReplaceAsmCode(string text, string srcAsmName, string dstAsmName)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(srcAsmName) || string.IsNullOrWhiteSpace(dstAsmName))
                return text;
            if (text.IndexOf(srcAsmName, StringComparison.OrdinalIgnoreCase) < 0)
                return text;
            return System.Text.RegularExpressions.Regex.Replace(
                text,
                System.Text.RegularExpressions.Regex.Escape(srcAsmName),
                dstAsmName,
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        private static void AlignSectionViewerToTargetBasis(
            Document doc,
            ViewSection v,
            Wall targetWall,
            WallFrame3D targetFrame,
            TemplateViewportInfo tmplVp,
            Vec3D rd,
            Vec3D ud,
            Vec3D vd,
            bool isTopDown)
        {
            Element viewer = FindViewerElement(doc, v);
            if (viewer == null) return;

            XYZ curR = v.RightDirection;
            XYZ curVd = v.ViewDirection;
            XYZ targetR = SheetTemplateAnalyzer.ToXYZ(rd);
            XYZ targetVd = SheetTemplateAnalyzer.ToXYZ(vd);

            // 1. Rotate viewer around Z axis so ViewDirection / RightDirection aligns with target wall frame
            double curAng, tgtAng;
            if (isTopDown)
            {
                curAng = Math.Atan2(curR.Y, curR.X);
                tgtAng = Math.Atan2(targetR.Y, targetR.X);
            }
            else
            {
                curAng = Math.Atan2(curVd.Y, curVd.X);
                tgtAng = Math.Atan2(targetVd.Y, targetVd.X);
            }

            double delta = ShopDrawingMath.ComputeAngleDeltaRad(curAng, tgtAng);
            if (Math.Abs(delta) > 1e-4)
            {
                try
                {
                    XYZ pivot = SheetTemplateAnalyzer.ToXYZ(targetFrame.Origin);
                    Line axisZ = Line.CreateBound(pivot, pivot + XYZ.BasisZ);
                    ElementTransformUtils.RotateElement(doc, viewer.Id, axisZ, delta);
                    doc.Regenerate();
                }
                catch { }
            }

            // 2. Translate cut plane along view direction to match template's cut elevation / depth
            try
            {
                XYZ vDir = v.ViewDirection;
                BoundingBoxXYZ wbb = targetWall.get_BoundingBox(null);
                if (wbb != null)
                {
                    XYZ[] corners =
                    {
                        new XYZ(wbb.Min.X, wbb.Min.Y, wbb.Min.Z), new XYZ(wbb.Max.X, wbb.Min.Y, wbb.Min.Z),
                        new XYZ(wbb.Min.X, wbb.Max.Y, wbb.Min.Z), new XYZ(wbb.Max.X, wbb.Max.Y, wbb.Min.Z),
                        new XYZ(wbb.Min.X, wbb.Min.Y, wbb.Max.Z), new XYZ(wbb.Max.X, wbb.Min.Y, wbb.Max.Z),
                        new XYZ(wbb.Min.X, wbb.Max.Y, wbb.Max.Z), new XYZ(wbb.Max.X, wbb.Max.Y, wbb.Max.Z)
                    };
                    double dMin = corners.Min(c => c.DotProduct(vDir));
                    double dMax = corners.Max(c => c.DotProduct(vDir));
                    double desiredD;
                    if (isTopDown)
                    {
                        desiredD = SkewedWallShopMath.ComputeHorizontalSectionCutD(dMin, dMax, tmplVp.CutPlaneNormAlongViewDir, tmplVp.CutPlaneOffsetFt);
                    }
                    else if (tmplVp.CutPlaneNormAlongViewDir >= 0.05 && tmplVp.CutPlaneNormAlongViewDir <= 0.99)
                    {
                        // Oblique elevation on rotated/bent wall (e.g. PLAN AS CAST 2): origin lies inside the World AABB
                        // along ViewDirection, so map proportionally to preserve exact clearance in front of Wing 2!
                        desiredD = dMin + tmplVp.CutPlaneNormAlongViewDir * (dMax - dMin);
                    }
                    else
                    {
                        desiredD = dMax + Math.Max(0.5, tmplVp.CutPlaneOffsetFt);
                    }

                    double curD = v.Origin.DotProduct(vDir);
                    double shiftD = desiredD - curD;
                    if (Math.Abs(shiftD) > 0.01 && Math.Abs(shiftD) < 200.0)
                    {
                        ElementTransformUtils.MoveElement(doc, viewer.Id, vDir.Multiply(shiftD));
                        doc.Regenerate();
                    }
                }
            }
            catch { }
        }

        private static Element FindViewerElement(Document doc, ViewSection v)
        {
            // Fast path: in Revit, OST_Viewers element Id is typically ViewSection.Id - 1
            Element candidate = doc.GetElement(new ElementId(v.Id.Value - 1));
            if (candidate?.Category != null && candidate.Category.Id.Value == (long)BuiltInCategory.OST_Viewers)
                return candidate;

            // Fallback: find viewer with matching Name in OST_Viewers
            return new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Viewers)
                .WhereElementIsNotElementType()
                .FirstOrDefault(e => string.Equals(e.Name, v.Name, StringComparison.Ordinal));
        }

        private static ViewSchedule CreateAssemblyScheduleFromTemplate(
            Document doc,
            ElementId targetAsmId,
            TemplateScheduleInfo ts,
            string srcAsmName,
            string dstAsmName)
        {
            ViewSchedule sched = null;
            try
            {
                if (!ts.IsAssemblySchedule)
                {
                    // Non-assembly shared schedule placed directly from template
                    return doc.GetElement(new ElementId(ts.ScheduleViewId)) as ViewSchedule;
                }

                if (ts.IsMaterialTakeoff)
                {
                    sched = AssemblyViewUtils.CreateMaterialTakeoff(doc, targetAsmId);
                }
                else if (ts.IsPartList)
                {
                    sched = AssemblyViewUtils.CreatePartList(doc, targetAsmId);
                }
                else
                {
                    ElementId catId = new ElementId(ts.CategoryIdValue);
                    sched = AssemblyViewUtils.CreateSingleCategorySchedule(doc, targetAsmId, catId);
                }
            }
            catch
            {
                return null;
            }
            if (sched == null) return null;

            SyncScheduleProperties(doc, sched, ts, srcAsmName, dstAsmName);
            return sched;
        }

        private static void SyncScheduleProperties(
            Document doc,
            ViewSchedule sched,
            TemplateScheduleInfo ts,
            string srcAsmName,
            string dstAsmName)
        {
            if (sched == null || ts == null) return;
            if (sched.Id.Value == ts.ScheduleViewId) return;

            // 1. Apply ViewTemplate (copies fields, filters, formatting, headers, appearance)
            if (ts.ViewTemplateId > 0)
            {
                try
                {
                    ElementId vtId = new ElementId(ts.ViewTemplateId);
                    if (doc.GetElement(vtId) is View vt && vt.IsTemplate)
                        sched.ViewTemplateId = vtId;
                }
                catch { }
            }

            // 2. Sync Schedule ViewName (replacing template assembly code with target assembly code — Clone 3.0)
            if (!string.IsNullOrWhiteSpace(ts.ScheduleName))
            {
                string desiredName = ReplaceAsmCode(ts.ScheduleName.Trim(), srcAsmName, dstAsmName);
                if (!string.Equals(sched.Name?.Trim(), desiredName, StringComparison.Ordinal))
                {
                    bool renamed = false;
                    try { sched.Name = desiredName; renamed = true; } catch { }
                    if (!renamed && !string.IsNullOrWhiteSpace(dstAsmName) &&
                        desiredName.IndexOf(dstAsmName, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        try { sched.Name = $"{desiredName} - {dstAsmName}"; renamed = true; } catch { }
                    }
                    if (!renamed)
                    {
                        for (int suf = 1; suf <= 50; suf++)
                        {
                            try { sched.Name = $"{desiredName}_{suf}"; break; } catch { }
                        }
                    }
                }
            }

            // 3. Sync Title on Sheet (VIEW_DESCRIPTION)
            if (!string.IsNullOrEmpty(ts.TitleOnSheet))
            {
                try
                {
                    Parameter pDesc = sched.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION);
                    if (pDesc != null && !pDesc.IsReadOnly)
                        pDesc.Set(ReplaceAsmCode(ts.TitleOnSheet, srcAsmName, dstAsmName));
                }
                catch { }
            }

            doc.Regenerate();

            // 4. Sync Header Cell (0,0) & Exact Column Widths
            try
            {
                TableData td = sched.GetTableData();
                if (!string.IsNullOrEmpty(ts.HeaderTitle))
                {
                    TableSectionData hd = td?.GetSectionData(SectionType.Header);
                    if (hd != null && hd.NumberOfRows > 0 && hd.NumberOfColumns > 0)
                    {
                        string targetHeader = ReplaceAsmCode(ts.HeaderTitle, srcAsmName, dstAsmName);
                        if (!string.Equals(sched.GetCellText(SectionType.Header, 0, 0), targetHeader, StringComparison.Ordinal))
                        {
                            try { hd.SetCellText(0, 0, targetHeader); } catch { }
                        }
                    }
                }

                if (ts.ColumnWidthsFt.Count > 0)
                {
                    TableSectionData body = td?.GetSectionData(SectionType.Body);
                    if (body != null)
                    {
                        int nCols = Math.Min(body.NumberOfColumns, ts.ColumnWidthsFt.Count);
                        for (int c = 0; c < nCols; c++)
                        {
                            if (ts.ColumnWidthsFt[c] > 1e-4)
                                body.SetColumnWidth(c, ts.ColumnWidthsFt[c]);
                        }
                    }
                }
            }
            catch { }
        }

        private static Viewport FindMatchingExistingViewport(
            Document doc,
            List<Viewport> existingVps,
            TemplateViewportInfo tvp,
            string desiredName)
        {
            foreach (Viewport vp in existingVps)
            {
                if (!(doc.GetElement(vp.ViewId) is View v) || v.ViewType == ViewType.Legend)
                    continue;

                if (string.Equals(v.Name, desiredName, StringComparison.OrdinalIgnoreCase))
                    return vp;

                Box2DFt crop = SheetTemplateAnalyzer.GetViewCropBox2D(v);
                ViewRoleKind role = ShopDrawingMath.ClassifyViewRole(v.Name, SheetTemplateAnalyzer.ToVec3D(v.ViewDirection), crop.Width < 4.0);
                if (role == tvp.Role)
                {
                    // Avoid confusing Section A (full) with Section B (detail)
                    if (tvp.Role == ViewRoleKind.SectionTopDownDetail && v.Scale > 20) continue;
                    if (tvp.Role == ViewRoleKind.SectionTopDownFull && v.Scale <= 15) continue;
                    return vp;
                }
            }
            return null;
        }

        private static void ApplyViewportFormatting(
            Document doc,
            ViewSheet sheet,
            Viewport vp,
            View v,
            TemplateViewportInfo tvp,
            bool syncDetailNumber)
        {
            if (tvp.ViewportTypeId > 0 && vp.GetTypeId().Value != tvp.ViewportTypeId)
            {
                try { vp.ChangeTypeId(new ElementId(tvp.ViewportTypeId)); } catch { }
            }

            if (syncDetailNumber && !string.IsNullOrEmpty(tvp.DetailNumber))
            {
                try
                {
                    Parameter pNum = v.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER);
                    if (pNum != null && !pNum.IsReadOnly && pNum.AsString() != tvp.DetailNumber)
                    {
                        // Resolve conflict if another viewport on the same sheet holds tvp.DetailNumber
                        foreach (ElementId otherId in sheet.GetAllViewports())
                        {
                            if (otherId == vp.Id) continue;
                            if (doc.GetElement(otherId) is Viewport ovp && doc.GetElement(ovp.ViewId) is View ov)
                            {
                                Parameter op = ov.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER);
                                if (op != null && op.AsString() == tvp.DetailNumber)
                                {
                                    op.Set(tvp.DetailNumber + "_TMP");
                                    break;
                                }
                            }
                        }
                        pNum.Set(tvp.DetailNumber);
                    }
                }
                catch { }
            }

            try
            {
                vp.SetBoxCenter(new XYZ(tvp.BoxCenterX, tvp.BoxCenterY, 0.0));
                Outline dstOl = vp.GetBoxOutline();
                double lblX = tvp.LabelSheetX - dstOl.MinimumPoint.X;
                double lblY = tvp.LabelSheetY - dstOl.MinimumPoint.Y;
                vp.LabelOffset = new XYZ(lblX, lblY, 0.0);
                if (tvp.LabelLineLength > 1e-4)
                    vp.LabelLineLength = tvp.LabelLineLength;
            }
            catch { }
        }

        private static void SyncViewCropBoxFromTemplate(View v, Wall targetWall, TemplateViewportInfo tmplVp)
        {
            if (v == null || targetWall == null || tmplVp == null) return;
            try
            {
                // Temporarily enable CropBoxActive so Revit accepts CropBox bounds update
                try { v.CropBoxActive = true; } catch { }

                Box2DFt targetWall2D = SheetTemplateAnalyzer.ProjectWallOntoView(targetWall, v);
                Box2DFt targetCrop2D = ShopDrawingMath.ComputeTargetCropBox(tmplVp, targetWall2D);

                BoundingBoxXYZ cb = v.CropBox;
                Transform inv = cb.Transform.Inverse;
                XYZ vr = v.RightDirection;
                XYZ vu = v.UpDirection;
                XYZ origin = v.Origin;
                double oU = origin.DotProduct(vr);
                double oV = origin.DotProduct(vu);

                XYZ pWorldMin = origin + vr.Multiply(targetCrop2D.MinU - oU) + vu.Multiply(targetCrop2D.MinV - oV);
                XYZ pWorldMax = origin + vr.Multiply(targetCrop2D.MaxU - oU) + vu.Multiply(targetCrop2D.MaxV - oV);
                XYZ pLocMin = inv.OfPoint(pWorldMin);
                XYZ pLocMax = inv.OfPoint(pWorldMax);

                double minX = Math.Min(pLocMin.X, pLocMax.X);
                double maxX = Math.Max(pLocMin.X, pLocMax.X);
                double minY = Math.Min(pLocMin.Y, pLocMax.Y);
                double maxY = Math.Max(pLocMin.Y, pLocMax.Y);
                if (maxX - minX > 0.1 && maxY - minY > 0.1)
                {
                    cb.Min = new XYZ(minX, minY, cb.Min.Z);
                    cb.Max = new XYZ(maxX, maxY, cb.Max.Z);
                    v.CropBox = cb;
                }

                Parameter pFar = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
                if (pFar != null && !pFar.IsReadOnly && tmplVp.FarClipOffsetFt > 0.1)
                {
                    double targetFar = tmplVp.FarClipOffsetFt;
                    // For elevation views, guarantee FarClip never cuts off the back of an oblique/bent wall
                    if (Math.Abs(v.ViewDirection.Z) < 0.85)
                    {
                        BoundingBoxXYZ wbbFar = targetWall.get_BoundingBox(null);
                        if (wbbFar != null)
                        {
                            XYZ vdFar = v.ViewDirection;
                            XYZ[] cFar =
                            {
                                new XYZ(wbbFar.Min.X, wbbFar.Min.Y, wbbFar.Min.Z), new XYZ(wbbFar.Max.X, wbbFar.Min.Y, wbbFar.Min.Z),
                                new XYZ(wbbFar.Min.X, wbbFar.Max.Y, wbbFar.Min.Z), new XYZ(wbbFar.Max.X, wbbFar.Max.Y, wbbFar.Min.Z),
                                new XYZ(wbbFar.Min.X, wbbFar.Min.Y, wbbFar.Max.Z), new XYZ(wbbFar.Max.X, wbbFar.Min.Y, wbbFar.Max.Z),
                                new XYZ(wbbFar.Min.X, wbbFar.Max.Y, wbbFar.Max.Z), new XYZ(wbbFar.Max.X, wbbFar.Max.Y, wbbFar.Max.Z)
                            };
                            double minAlongVd = cFar.Min(c => c.DotProduct(vdFar));
                            double neededDepth = (v.Origin.DotProduct(vdFar) - minAlongVd) + 0.5;
                            if (neededDepth > targetFar && neededDepth < 50.0)
                                targetFar = neededDepth;
                        }
                    }
                    pFar.Set(targetFar);
                }

                // Restore exact CropBoxActive, CropBoxVisible, and AnnotationCrop state from template!
                try { v.CropBoxActive = tmplVp.CropBoxActive; } catch { }
                try { v.CropBoxVisible = tmplVp.CropBoxVisible; } catch { }
                try
                {
                    Parameter pAnn = v.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
                    if (pAnn != null && !pAnn.IsReadOnly)
                        pAnn.Set(tmplVp.AnnotationCropActive);
                }
                catch { }
            }
            catch { }
        }

        private static void ClearExistingSheetContent(Document doc, ViewSheet sheet, ElementId asmId)
        {
            var toDelete = new List<ElementId>();

            foreach (ElementId vpid in sheet.GetAllViewports())
            {
                if (doc.GetElement(vpid) is Viewport vp)
                {
                    View v = doc.GetElement(vp.ViewId) as View;
                    toDelete.Add(vp.Id);
                    if (v != null && v.ViewType != ViewType.Legend && v.AssociatedAssemblyInstanceId == asmId)
                        toDelete.Add(v.Id);
                }
            }

            foreach (ScheduleSheetInstance ssi in new FilteredElementCollector(doc, sheet.Id)
                .OfClass(typeof(ScheduleSheetInstance))
                .Cast<ScheduleSheetInstance>())
            {
                if (ssi.IsTitleblockRevisionSchedule) continue;
                toDelete.Add(ssi.Id);
                if (doc.GetElement(ssi.ScheduleId) is ViewSchedule vs && vs.AssociatedAssemblyInstanceId == asmId)
                    toDelete.Add(vs.Id);
            }

            foreach (ElementId id in toDelete.Distinct())
            {
                try { if (doc.GetElement(id) != null) doc.Delete(id); }
                catch { }
            }
            doc.Regenerate();
        }

        private static void TrySetUniqueSheetNumber(Document doc, ViewSheet sheet, string baseNum)
        {
            if (string.IsNullOrWhiteSpace(baseNum)) return;
            var existing = new HashSet<string>(
                new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                    .Where(s => s.Id != sheet.Id)
                    .Select(s => s.SheetNumber ?? string.Empty),
                StringComparer.OrdinalIgnoreCase);

            string cand = baseNum;
            int idx = 1;
            while (existing.Contains(cand))
                cand = $"{baseNum}_{idx++}";

            try { sheet.SheetNumber = cand; } catch { }
        }

        private static void TrySetUniqueViewName(Document doc, View view, string baseName)
        {
            if (string.IsNullOrWhiteSpace(baseName)) return;
            var existing = new HashSet<string>(
                new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                    .Where(v => v.Id != view.Id)
                    .Select(v => v.Name ?? string.Empty),
                StringComparer.OrdinalIgnoreCase);

            string cand = baseName;
            int idx = 1;
            while (existing.Contains(cand))
                cand = $"{baseName} ({idx++})";

            try { view.Name = cand; } catch { }
        }
    }
}
